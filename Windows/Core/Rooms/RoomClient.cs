using System.Text.Json;

namespace StudyMeter;

/// <summary>One authenticated StudyMeter profile and one private socket for all its rooms.</summary>
public sealed class RoomClient : IAsyncDisposable
{
    private sealed record Snapshot(string Name, bool Sharing, RoomPeer[] Members,
        string? Me, StudyRoom[]? Rooms, string? Partial, string? CreatedRoom);

    private readonly IRoomNetwork network;
    private readonly CancellationTokenSource lifetime = new();
    private readonly SemaphoreSlim gate = new(1, 1);
    private readonly SemaphoreSlim signal = new(0, 1);
    private readonly object pending = new();
    private readonly HashSet<string> pendingPeers = [];
    private readonly Dictionary<string, DateTimeOffset> startSent = [];
    private Task? worker;
    private Task? listener;
    private CancellationTokenSource? listening;
    private bool refresh, resync;
    private volatile bool disconnected;
    private volatile RoomState state = RoomState.Empty;
    private volatile RoomShare? current;
    private RoomShare? published;
    private DateTimeOffset publishedAt, retryAt;
    private Snapshot? raw;
    private int disposed;

    public RoomState State => state;
    public event Action? Changed;
    public event Action<RoomPeer>? StudyStarted;

    public RoomClient(string projectUrl, string publishableKey, Func<byte[]?> load, Action<byte[]> save)
        : this(new RoomNetwork(projectUrl, publishableKey, load, save)) { }

    internal RoomClient(IRoomNetwork network) => this.network = network;

    public void Start()
    {
        lock (pending)
        {
            if (worker != null || disposed != 0) return;
            refresh = resync = network.HasSession;
            worker = Task.Run(PumpAsync);
            Wake();
        }
    }

    /// <summary>Call on each local measurement change, including pause and system lock.</summary>
    public void Publish(string day, int minutes, int? weekMinutes, long? tierUnits, bool studying, int? runMinutes)
    {
        if (minutes is < 0 or > 1440 || day != RoomProtocol.DayKey(DateTimeOffset.UtcNow)) return;
        var sample = new RoomShare(day, minutes, weekMinutes, RoomProtocol.Tier(tierUnits), studying,
            studying ? runMinutes : null);
        if (sample == current) return;
        current = sample;
        Wake();
    }

    public Task<StudyRoom> CreateAsync(string name, string roomName) =>
        Request(async token =>
        {
            var fields = new Dictionary<string, string>
            {
                ["name"] = RoomProtocol.Name(name),
                ["roomName"] = RoomProtocol.Name(roomName, true)
            };
            if (state.Rooms.Any(r => r.Name.Equals(fields["roomName"], StringComparison.OrdinalIgnoreCase)))
                throw new RoomException("roomName");
            var result = await FullAsync("createRoom", fields, token);
            return state.Rooms.FirstOrDefault(room => room.Id == result.CreatedRoom) ?? throw new RoomException("room");
        });

    public Task<RoomPreview> PreviewAsync(string code) =>
        Request(async token =>
        {
            var result = await network.CallAsync("previewRoom", new() { ["code"] = RoomProtocol.Code(code) }, token);
            var preview = RoomProtocol.Read<RoomPreview>(result);
            if (string.IsNullOrWhiteSpace(preview.Id) || string.IsNullOrWhiteSpace(preview.Name) ||
                string.IsNullOrWhiteSpace(preview.OwnerName) || preview.Count is < 1 or > 10)
                throw new RoomException("network");
            return preview;
        });

    public Task JoinAsync(string name, string code, string room) =>
        Request(token => FullAsync("joinRoom", new()
        {
            ["name"] = RoomProtocol.Name(name), ["room"] = room, ["code"] = RoomProtocol.Code(code)
        }, token));
    public Task RenameAsync(string name) =>
        Request(token => FullAsync("rename", new() { ["name"] = RoomProtocol.Name(name) }, token));
    public Task InviteAsync(string room) => Mutate("roomInvite", room);
    public Task RevokeAsync(string room) => Mutate("roomRevoke", room);
    public Task PolicyAsync(string room, bool allow) => Mutate("roomPolicy", room, "allow", allow ? "true" : "false");
    public Task RemoveAsync(string room, string id) => Mutate("roomRemove", room, "id", id);
    public Task LeaveAsync(string room) => Mutate("leaveRoom", room);

    private Task Mutate(string operation, string room, string? key = null, string? value = null) =>
        Request(token =>
        {
            var args = new Dictionary<string, string> { ["room"] = room };
            if (key != null && value != null) args[key] = value;
            return FullAsync(operation, args, token);
        });

    public Task RefreshAsync() => Request(async token =>
    {
        if (network.HasSession) await FullAsync("read", [], token);
        return true;
    });

    public Task FlushAsync() => Request(async token =>
    {
        await PushAsync(token);
        return true;
    });

    // Serialize UI edits, realtime reads and publication. A late update can never
    // resurrect a removed member or replace the response to a newer action.
    private async Task<T> Request<T>(Func<CancellationToken, Task<T>> operation)
    {
        if (disposed != 0) throw new RoomException("network");
        Start();
        var token = lifetime.Token;
        await gate.WaitAsync(token).ConfigureAwait(false);
        try
        {
            var result = await operation(token).ConfigureAwait(false);
            Wake();
            return result;
        }
        catch (RoomException error)
        {
            if (error.Code is "network" or "auth" or "disabled" or "limited" or "storage")
                MarkFailure(error);
            else if (error.Code is "room" or "member" or "denied") Invalidate(null, true);
            throw;
        }
        finally { gate.Release(); }
    }

    private void Wake()
    {
        if (disposed == 0 && signal.CurrentCount == 0)
        {
            try { signal.Release(); } catch (SemaphoreFullException) { }
        }
    }

    private void Invalidate(string? id, bool reconnecting)
    {
        lock (pending)
        {
            if (id == null || !state.Members.Any(p => p.Id == id))
            {
                refresh = true;
                resync |= reconnecting;
                pendingPeers.Clear();
            }
            else if (!refresh) pendingPeers.Add(id);
        }
        Wake();
    }

    private void MarkFailure(RoomException error)
    {
        retryAt = DateTimeOffset.UtcNow.AddSeconds(error.Code == "limited" ? 90 : 45);
        if (network.HasSession) Invalidate(null, true);
        SetError(error.Message);
    }

    private void SetError(string? error)
    {
        if (state.Error == error) return;
        state = state with { Error = error };
        Changed?.Invoke();
    }

    private async Task PumpAsync()
    {
        var token = lifetime.Token;
        try
        {
            while (!token.IsCancellationRequested)
            {
                // Local aging is free. No list polling on the ten-second clock.
                await signal.WaitAsync(TimeSpan.FromSeconds(10), token).ConfigureAwait(false);
                await gate.WaitAsync(token).ConfigureAwait(false);
                try
                {
                    var now = DateTimeOffset.UtcNow;
                    Project(now, false, false);
                    if (now < retryAt) continue;
                    if (!network.HasSession) continue;
                    bool full, silent;
                    string? peer;
                    lock (pending)
                    {
                        full = refresh;
                        silent = resync;
                        refresh = resync = false;
                        peer = pendingPeers.FirstOrDefault();
                        if (peer != null) pendingPeers.Remove(peer);
                        if (pendingPeers.Count > 0) Wake();
                    }
                    if (full) await FullAsync("read", [], token, !silent).ConfigureAwait(false);
                    else if (peer != null) await PeerAsync(peer, token).ConfigureAwait(false);
                    await PushAsync(token).ConfigureAwait(false);
                }
                catch (RoomException error) { MarkFailure(error); }
                finally { gate.Release(); }
            }
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested) { }
    }

    private async Task PushAsync(CancellationToken token)
    {
        if (raw == null) return;
        if (state.Members.Count == 0)
        {
            if (raw.Sharing) await FullAsync("hide", [], token).ConfigureAwait(false);
            return;
        }
        var sample = current;
        var now = DateTimeOffset.UtcNow;
        if (sample == null || sample.Day != RoomProtocol.DayKey(now)) return;
        var legacy = state.Members.Any(p => !p.Sparse && p.State is "study" or "rest");
        if (raw.Sharing && !sample.Due(published, (now - publishedAt).TotalSeconds, legacy)) return;

        bool sharing = raw.Sharing;
        var result = await network.CallAsync(sharing ? "update" : "share", sample.Fields(), token).ConfigureAwait(false);
        if (!sharing || !result.TryGetProperty("ack", out var ack) || ack.ValueKind != JsonValueKind.True)
        {
            await ApplyAsync(result, false, token).ConfigureAwait(false);
            if (state.Members.Count == 0)
            {
                if (raw.Sharing) await FullAsync("hide", [], token).ConfigureAwait(false);
                return;
            }
        }
        published = sample;
        publishedAt = now;
    }

    private async Task<Snapshot> FullAsync(string op, Dictionary<string, string> fields, CancellationToken token,
        bool notify = false)
    {
        var value = await network.CallAsync(op, fields, token).ConfigureAwait(false);
        return await ApplyAsync(value, notify, token).ConfigureAwait(false);
    }

    private async Task<Snapshot> ApplyAsync(JsonElement reply, bool notify, CancellationToken token)
    {
        var next = RoomProtocol.Read<Snapshot>(reply);
        if (next.Partial != null || next.Rooms == null || next.Members == null || string.IsNullOrEmpty(next.Me)
            || next.Name == null || next.Rooms.Any(r => r == null || r.Ids == null || string.IsNullOrEmpty(r.Id) ||
                string.IsNullOrWhiteSpace(r.Name) || !r.Ids.Contains(r.Owner)) ||
            next.Members.Any(p => p == null || string.IsNullOrEmpty(p.Id) || p.Name == null))
            throw new RoomException("network");

        // Filter independently of the RPC. Stale direct links, our own account
        // and repeated IDs across rooms must never be shown or counted.
        var rooms = next.Rooms.Where(r => r.Ids.Contains(next.Me)).DistinctBy(r => r.Id)
            .Select(r => r with { Ids = Array.AsReadOnly(r.Ids.Distinct().ToArray()) }).ToArray();
        var visible = rooms.SelectMany(r => r.Ids).ToHashSet();
        visible.Remove(next.Me);
        var members = next.Members.Where(p => visible.Contains(p.Id)).DistinctBy(p => p.Id).ToArray();
        raw = next with { Rooms = rooms, Members = members };
        retryAt = default;
        if (!next.Sharing || members.Length == 0) published = null;
        await ListenAsync(rooms.Length > 0, token).ConfigureAwait(false);
        Project(DateTimeOffset.UtcNow, notify, true);
        return raw;
    }

    private async Task PeerAsync(string id, CancellationToken token)
    {
        if (raw == null) return;
        var data = await network.CallAsync("read", new() { ["peer"] = id }, token).ConfigureAwait(false);
        var one = RoomProtocol.Read<Snapshot>(data);
        var index = Array.FindIndex(raw.Members, p => p.Id == id);
        if (index < 0 || one.Partial != id || one.Sharing != raw.Sharing ||
            one.Members is not [{ } member] || member.Id != id || member.Name == null)
        {
            await FullAsync("read", [], token).ConfigureAwait(false);
            return;
        }
        raw.Members[index] = member;
        Project(DateTimeOffset.UtcNow, true, false);
    }

    private void Project(DateTimeOffset now, bool notify, bool full)
    {
        if (raw == null) return;
        var peers = raw.Members.Select(m => m.Visible(now)).ToArray();
        var rooms = raw.Rooms!.Select(r => r.ExpiresAt <= now && r.Code != null
            ? r with { Code = null, ExpiresAt = null } : r).ToArray();
        var previous = state;
        string? error = now < retryAt ? previous.Error : disconnected ? "스터디방에 다시 연결하고 있어요." : null;
        if (!full && previous.Error == error && peers.SequenceEqual(previous.Members) &&
            rooms.SequenceEqual(previous.Rooms)) return;
        state = new(raw.Name, raw.Me!, Array.AsReadOnly(rooms), Array.AsReadOnly(peers), error);
        Changed?.Invoke();
        if (!notify || current?.Studying == true || disconnected) return;
        foreach (var peer in peers)
        {
            var old = previous.Members.FirstOrDefault(p => p.Id == peer.Id);
            if (old == null || !peer.StartedAfter(old, now) ||
                startSent.TryGetValue(peer.Id, out var prior) && now - prior < TimeSpan.FromHours(1)) continue;
            startSent[peer.Id] = now;
            StudyStarted?.Invoke(peer);
        }
    }

    private async Task ListenAsync(bool needed, CancellationToken token)
    {
        if (!needed && listening != null)
        {
            listening.Cancel();
            if (listener != null) await listener.ConfigureAwait(false);
            listening.Dispose();
            listening = null;
            listener = null;
            disconnected = false;
        }
        if (needed && listening == null)
        {
            listening = CancellationTokenSource.CreateLinkedTokenSource(token);
            listener = ReconnectAsync(listening.Token);
        }
    }

    private async Task ReconnectAsync(CancellationToken token)
    {
        int seconds = 2;
        while (!token.IsCancellationRequested)
        {
            var began = DateTimeOffset.UtcNow;
            try
            {
                await network.SubscribeAsync((peer, first) =>
                {
                    disconnected = false;
                    Invalidate(peer, first);
                }, token).ConfigureAwait(false);
            }
            catch (OperationCanceledException) when (token.IsCancellationRequested) { return; }
            catch { /* Transport failures never stop the local meter. */ }
            if (token.IsCancellationRequested) return;
            disconnected = true;
            Wake();
            if ((DateTimeOffset.UtcNow - began).TotalSeconds > 45) seconds = 2;
            try { await Task.Delay(TimeSpan.FromSeconds(seconds), token).ConfigureAwait(false); }
            catch (OperationCanceledException) { return; }
            seconds = Math.Min(seconds * 2, 120);
        }
    }

    public async ValueTask DisposeAsync()
    {
        if (Interlocked.Exchange(ref disposed, 1) != 0) return;
        lifetime.Cancel();
        if (worker != null) await worker.ConfigureAwait(false);
        await gate.WaitAsync().ConfigureAwait(false);
        try
        {
            await ListenAsync(false, CancellationToken.None).ConfigureAwait(false);
            network.Dispose();
            lifetime.Dispose();
        }
        finally { gate.Release(); }
    }
}
