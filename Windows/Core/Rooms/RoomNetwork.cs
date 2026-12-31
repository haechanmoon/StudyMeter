using System.Globalization;
using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Net.WebSockets;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace StudyMeter;

internal interface IRoomNetwork : IDisposable
{
    bool HasSession { get; }
    Task<JsonElement> CallAsync(string op, Dictionary<string, string> fields, CancellationToken token);
    Task SubscribeAsync(Action<string?, bool> changed, CancellationToken token);
}

// The app provides a per-user encrypted store. No admin credentials, cookie jar,
// redirected requests or raw server messages are used by this client.
internal sealed class RoomNetwork : IRoomNetwork
{
    private sealed record Account(string Project, Guid Id, string Access, string Refresh, long Expiry);
    private readonly SemaphoreSlim auth = new(1, 1);
    private readonly HttpClient http;
    private readonly Uri origin;
    private readonly string key;
    private readonly Action<byte[]> save;
    private readonly string? configurationError;
    private volatile Account? account;
    public bool HasSession => account != null;

    public RoomNetwork(string projectUrl, string publishableKey, Func<byte[]?> load, Action<byte[]> save,
        HttpMessageHandler? testHttp = null)
    {
        if (!Regex.IsMatch(projectUrl, @"\Ahttps://[a-z0-9-]+\.supabase\.co/?\z") ||
            !Regex.IsMatch(publishableKey, @"\Asb_publishable_[A-Za-z0-9_-]{15,150}\z"))
            throw new RoomException("config");
        origin = new Uri(projectUrl);
        key = publishableKey;
        this.save = save;
        http = new HttpClient(testHttp ?? new HttpClientHandler
        {
            AllowAutoRedirect = false,
            UseCookies = false
        })
        {
            BaseAddress = origin,
            Timeout = TimeSpan.FromSeconds(12),
            MaxResponseContentBufferSize = 2 * 1024 * 1024
        };
        try
        {
            var data = load();
            if (data == null) return;
            var session = JsonSerializer.Deserialize<Account>(data);
            if (session == null || session.Project != origin.Host || session.Id == Guid.Empty ||
                string.IsNullOrWhiteSpace(session.Access) || string.IsNullOrWhiteSpace(session.Refresh))
                throw new RoomException("storage");
            account = session;
        }
        catch { configurationError = "storage"; }
    }

    private async Task<JsonElement> PostAsync(string path, object body, string? bearer, CancellationToken token)
    {
        using var request = new HttpRequestMessage(HttpMethod.Post, path) { Content = JsonContent.Create(body) };
        request.Headers.Add("apikey", key);
        if (bearer != null) request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", bearer);
        using var reply = await http.SendAsync(request, token).ConfigureAwait(false);
        if (!reply.IsSuccessStatusCode)
        {
            throw new RoomException(reply.StatusCode switch
            {
                HttpStatusCode.TooManyRequests => "limited",
                HttpStatusCode.Unauthorized or HttpStatusCode.Forbidden => "auth",
                HttpStatusCode.BadRequest or HttpStatusCode.Conflict or HttpStatusCode.UnprocessableEntity
                    => bearer == null ? "auth" : "invalid",
                _ => "network"
            });
        }
        return await reply.Content.ReadFromJsonAsync<JsonElement>(token).ConfigureAwait(false);
    }

    private async Task<Account> SessionAsync(string? rejected, CancellationToken token)
    {
        await auth.WaitAsync(token).ConfigureAwait(false);
        try
        {
            if (configurationError != null) throw new RoomException(configurationError);
            var old = account;
            var now = DateTimeOffset.UtcNow.ToUnixTimeSeconds();
            if (old != null && old.Access != rejected && old.Expiry > now + 75) return old;

            // Socket and foreground refresh share the same rotation. Complete the
            // write even if a room empties and the listener no longer needs it.
            var result = old == null
                ? await PostAsync("/auth/v1/signup", new { }, null, token).ConfigureAwait(false)
                : await PostAsync("/auth/v1/token?grant_type=refresh_token",
                    new { refresh_token = old.Refresh }, null, CancellationToken.None).ConfigureAwait(false);
            var user = result.GetProperty("user").GetProperty("id").GetGuid();
            var access = result.GetProperty("access_token").GetString();
            var refresh = result.GetProperty("refresh_token").GetString();
            var expiry = result.TryGetProperty("expires_at", out var at) && at.ValueKind == JsonValueKind.Number
                ? at.GetInt64() : now + result.GetProperty("expires_in").GetInt32();
            if (string.IsNullOrWhiteSpace(access) || string.IsNullOrWhiteSpace(refresh) ||
                user == Guid.Empty || old != null && old.Id != user || expiry <= now)
                throw new RoomException("auth");

            var next = new Account(origin.Host, user, access, refresh, expiry);
            try { save(JsonSerializer.SerializeToUtf8Bytes(next)); }
            catch { throw new RoomException("storage"); }
            account = next;
            return next;
        }
        finally { auth.Release(); }
    }

    public async Task<JsonElement> CallAsync(string op, Dictionary<string, string> fields, CancellationToken token)
    {
        try
        {
            if (configurationError != null) throw new RoomException(configurationError);
            if (!HasSession && op is not ("previewRoom" or "joinRoom" or "createRoom" or "rename"))
                throw new RoomException("auth");
            var identity = await SessionAsync(null, token).ConfigureAwait(false);
            var body = new { op, args = new Dictionary<string, string>(fields) { ["rooms"] = "1" } };
            const string rpc = "/rest/v1/rpc/meter_action";
            JsonElement value;
            try { value = await PostAsync(rpc, body, identity.Access, token).ConfigureAwait(false); }
            catch (RoomException error) when (error.Code == "auth")
            {
                var next = await SessionAsync(identity.Access, token).ConfigureAwait(false);
                value = await PostAsync(rpc, body, next.Access, token).ConfigureAwait(false);
            }
            if (value.TryGetProperty("error", out var failure))
                throw new RoomException(failure.GetString() ?? "invalid");
            if (value.TryGetProperty("me", out var me) && me.GetGuid() != identity.Id)
                throw new RoomException("auth");
            return value;
        }
        catch (RoomException) { throw; }
        catch (OperationCanceledException) when (token.IsCancellationRequested) { throw; }
        catch { throw new RoomException("network"); }
    }

    // Only a fresh, access-controlled RPC row can change study status.
    // Broadcast payload fields other than the invalidated UUID are ignored.
    internal static bool TryChange(JsonElement packet, string topic, out string? peer)
    {
        peer = null;
        if (Text(packet, "topic") != topic || Text(packet, "event") != "broadcast" ||
            !packet.TryGetProperty("payload", out var payload) || Text(payload, "event") != "changed") return false;
        if (payload.TryGetProperty("payload", out var data) && Guid.TryParse(Text(data, "peer"), out var id))
            peer = id.ToString("D");
        return true;
    }

    private static string? Text(JsonElement data, string name) =>
        data.ValueKind == JsonValueKind.Object && data.TryGetProperty(name, out var value) &&
        value.ValueKind == JsonValueKind.String ? value.GetString() : null;

    public async Task SubscribeAsync(Action<string?, bool> changed, CancellationToken token)
    {
        if (!HasSession) throw new RoomException(configurationError ?? "auth");
        var identity = await SessionAsync(null, token).ConfigureAwait(false);
        var topic = "realtime:meter:" + identity.Id.ToString("D");
        var endpoint = new Uri($"wss://{origin.Host}/realtime/v1/websocket?apikey={key}&vsn=1.0.0");
        using var socket = new ClientWebSocket();
        socket.Options.KeepAliveInterval = Timeout.InfiniteTimeSpan;
        using var lifetime = CancellationTokenSource.CreateLinkedTokenSource(token);
        lifetime.CancelAfter(TimeSpan.FromSeconds(14));
        await socket.ConnectAsync(endpoint, lifetime.Token).ConfigureAwait(false);
        var options = new
        {
            @private = true,
            broadcast = new { ack = false, self = false },
            presence = new { key = "", enabled = false },
            postgres_changes = Array.Empty<object>()
        };
        var join = new
        {
            topic, @event = "phx_join", @ref = "1", join_ref = "1",
            payload = new { config = options, access_token = identity.Access }
        };
        await socket.SendAsync(JsonSerializer.SerializeToUtf8Bytes(join).AsMemory(), WebSocketMessageType.Text,
            true, lifetime.Token).ConfigureAwait(false);

        // Receive and heartbeat share one loop. Never cancel a pending Receive
        // just to send a heartbeat, which would tear down the entire socket.
        var buffer = new byte[65536];
        var joined = false;
        int serial = 1, used = 0;
        string? ping = null;
        Task? heartbeat = null;
        try
        {
            while (true)
            {
                var frame = socket.ReceiveAsync(buffer.AsMemory(used), lifetime.Token).AsTask();
                while (heartbeat != null && await Task.WhenAny(frame, heartbeat).ConfigureAwait(false) == heartbeat)
                {
                    lifetime.Token.ThrowIfCancellationRequested();
                    if (ping != null || identity.Expiry <= DateTimeOffset.UtcNow.ToUnixTimeSeconds() + 50) return;
                    ping = (++serial).ToString(CultureInfo.InvariantCulture);
                    var beat = new { topic = "phoenix", @event = "heartbeat", @ref = ping, payload = new { } };
                    await socket.SendAsync(JsonSerializer.SerializeToUtf8Bytes(beat).AsMemory(), WebSocketMessageType.Text,
                        true, lifetime.Token).ConfigureAwait(false);
                    heartbeat = Task.Delay(TimeSpan.FromSeconds(25), lifetime.Token);
                }
                var part = await frame.ConfigureAwait(false);
                if (part.MessageType != WebSocketMessageType.Text) return;
                used += part.Count;
                if (!part.EndOfMessage)
                {
                    if (used == buffer.Length) return;
                    continue;
                }
                using var document = JsonDocument.Parse(buffer.AsMemory(0, used));
                used = 0;
                var packet = document.RootElement;
                var channel = Text(packet, "topic");
                var evt = Text(packet, "event");
                var reference = Text(packet, "ref");
                if (channel == "phoenix" && evt == "phx_reply" && reference == ping)
                {
                    ping = null;
                    continue;
                }
                if (channel != topic || !packet.TryGetProperty("payload", out var payload)) continue;
                if (evt == "phx_reply" && reference == "1" && !joined)
                {
                    if (Text(payload, "status") != "ok") return;
                    joined = true;
                    lifetime.CancelAfter(Timeout.Infinite);
                    heartbeat = Task.Delay(TimeSpan.FromSeconds(14), lifetime.Token);
                    changed(null, true);
                }
                else if (evt is "phx_error" or "phx_close" || evt == "system" && Text(payload, "status") == "error")
                    return;
                else if (joined && TryChange(packet, topic, out var id))
                    changed(id, false);
            }
        }
        finally { lifetime.Cancel(); }
    }

    public void Dispose() => http.Dispose();
}
