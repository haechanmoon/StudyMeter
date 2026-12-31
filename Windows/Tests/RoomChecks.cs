using System.Collections.Concurrent;
using System.Diagnostics;
using System.Net;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace StudyMeter;

public static class RoomChecks
{
    private static int checks;

    private static void Verify(bool ok, string detail)
    {
        if (!ok) throw new InvalidOperationException("Room check failed: " + detail);
        Interlocked.Increment(ref checks);
    }

    private static async Task Eventually(Func<bool> condition, string label, int seconds = 4)
    {
        var timer = Stopwatch.StartNew();
        while (!condition() && timer.Elapsed.TotalSeconds < seconds)
            await Task.Delay(20);
        Verify(condition(), label);
    }

    private static async Task Reject(Func<Task> operation, string code)
    {
        try { await operation(); }
        catch (RoomException error) when (error.Code == code) { Verify(true, code); return; }
        Verify(false, code);
    }

    public static async Task Run()
    {
        checks = 0;
        Projection();
        await Interactions();
        await AlertCooldown();
        await Network();
        Console.WriteLine($"PASS room sharing, local aging, permission boundaries, ranks and reconnect ({checks} checks)");
    }

    // Optional only. Start a separate test client compiled with -D METER_TEST.
    // The Mac process creates two rooms, both clients join the same rooms and
    // compare status via socket-triggered reads. No real account paths or codes
    // are read from either machine. Never log the process pipe or reply bodies.
    public static async Task Live(string projectUrl, string publishableKey)
    {
        var command = Environment.GetEnvironmentVariable("STUDYMETER_SWIFT_PEER");
        if (!OperatingSystem.IsMacOS() || string.IsNullOrWhiteSpace(command) ||
            !Path.IsPathFullyQualified(command) || !File.Exists(command))
            throw new InvalidOperationException("Set STUDYMETER_SWIFT_PEER to the isolated MacRoomPeer test binary.");
        var instant = DateTimeOffset.UtcNow;
        if (RoomProtocol.Day(instant) != RoomProtocol.Day(instant.AddMinutes(3)))
            throw new InvalidOperationException("Run after the 05:00 KST rollover.");
        string day = RoomProtocol.DayKey(instant);
        var network = new RoomNetwork(projectUrl, publishableKey, () => null, _ => { });
        await using var client = new RoomClient(network);
        using var mac = Process.Start(new ProcessStartInfo(command, "--live")
        {
            UseShellExecute = false,
            RedirectStandardInput = true,
            RedirectStandardOutput = true
        }) ?? throw new InvalidOperationException("Mac peer did not start.");
        async Task Send(string action)
        {
            await mac.StandardInput.WriteLineAsync(action);
            Verify(await mac.StandardOutput.ReadLineAsync().WaitAsync(TimeSpan.FromSeconds(35)) == "OK",
                "Mac reply to " + action);
        }
        try
        {
            string[] codes = (await mac.StandardOutput.ReadLineAsync().WaitAsync(TimeSpan.FromSeconds(55)) ?? "").Split(' ');
            Verify(codes.Length == 2 && codes.All(s => Regex.IsMatch(s, "^[0-9A-F]{8}$")), "Mac room setup");
            client.Start();
            var first = await client.PreviewAsync(codes[0]);
            Verify(first.Count == 1 && first.OwnerName == "Mac QA" && client.State.Rooms.Count == 0, "isolated preview");
            await client.JoinAsync("Windows QA", codes[0], first.Id);
            client.Publish(day, 31, 431, 7200000L, true, 6);
            await client.FlushAsync();
            await Send("study");
            await Eventually(() => client.State.Members is [{ Studying: true, Minutes: 17, WeekMinutes: 317,
                RunMinutes: 4, TierUnits: 3600000L }], "Swift to .NET start", 25);
            var second = await client.PreviewAsync(codes[1]);
            await client.JoinAsync("Windows QA", codes[1], second.Id);
            Verify(client.State.Rooms.Count == 2 && client.State.Count == 1, "multi-room deduplication");
            await client.InviteAsync(first.Id);
            Verify(client.State.Rooms.Single(r => r.Id == first.Id).Code != null, "member invite");
            await Send("restrict");
            await Eventually(() => client.State.Rooms.Any(r => r.Id == first.Id && !r.AllowInvites && r.Code == null),
                "owner policy and revocation", 25);
            await Reject(() => client.InviteAsync(first.Id), "denied");
            client.Publish(day, 32, 432, 7560000L, false, null);
            await client.FlushAsync();
            await Send("rest");
            await Eventually(() => client.State.Members is [{ State: "rest", Minutes: 18, WeekMinutes: 318 }] &&
                client.State.Count == 0, "Swift to .NET stop", 25);
            await client.LeaveAsync(first.Id);
            Verify(client.State.Members.Count == 1 && client.State.Rooms.Count == 1, "leave with overlapping membership");
            await Send("remove");
            await Eventually(() => client.State.Rooms.Count == 0 && client.State.Members.Count == 0, "owner removal", 25);
            await client.FlushAsync();
            Console.WriteLine("PASS Mac Swift ↔ Windows .NET room preview, join, realtime start/stop, privacy, permissions and exit");
        }
        finally
        {
            // Closing stdin lets the Swift helper clean up its own transient rooms even after test failures.
            mac.StandardInput.Close();
            try
            {
                await mac.WaitForExitAsync().WaitAsync(TimeSpan.FromSeconds(70));
                Verify(mac.ExitCode == 0, "Mac peer profile cleanup");
            }
            finally
            {
                if (network.HasSession)
                {
                    var removed = await network.CallAsync("forget", [], CancellationToken.None);
                    Verify(removed.GetProperty("rooms").GetArrayLength() == 0, "Windows peer profile cleanup");
                }
            }
            Console.WriteLine("PASS transient StudyMeter profiles and rooms removed");
        }
    }

    private static void Projection()
    {
        var now = DateTimeOffset.Parse("2026-12-28T02:00:00Z", System.Globalization.CultureInfo.InvariantCulture);
        var peer = new RoomPeer("a", "소연", 100, 480, 360001, "study", 7, now, true);
        for (int second = 0; second <= 420; ++second)
        {
            var at = now.AddSeconds(second);
            var visible = peer.Visible(at);
            int n = second < 360 ? second / 60 : 0;
            Verify(visible.Minutes == 100 + n && visible.WeekMinutes == 480 + n && visible.Studying == (second < 360)
                && visible.TierUnits == 360000 && visible.RunMinutes == (second < 360 ? 7 + n : null), "local clock");
            Verify((peer with { Sparse = false }).Visible(at).Studying == (second < 180), "legacy peer expiry");
        }
        Verify((peer with { State = "private" }).Visible(now) is
            { RunMinutes: null, Minutes: null, UpdatedAt: null, WeekMinutes: null, TierUnits: null }, "private row");
        Verify(peer.Visible(now.AddDays(1)) is { Minutes: 0, WeekMinutes: 480, State: "offline" }, "same-week rollover");
        Verify(peer.Visible(now.AddDays(7)) is { Minutes: 0, WeekMinutes: null, State: "offline" }, "Monday rollover");
        Verify(RoomProtocol.DayKey(now.AddHours(-6).AddTicks(-1)) == "2026-12-27" &&
               RoomProtocol.DayKey(now.AddHours(-6)) == "2026-12-28", "Seoul 05:00");
        var rest = peer with { State = "rest", UpdatedAt = now.AddSeconds(-30) };
        Verify(peer.StartedAfter(rest, now) && !peer.StartedAfter(peer, now), "no repeated starts");
        Verify(!peer.StartedAfter(rest with { State = "offline" }, now), "resync suppression");
        Verify(!peer.StartedAfter(rest, now.AddMinutes(2)), "late notification suppression");
        var sample = new RoomShare("2026-12-28", 42, 808, 719999L, true, 35);
        for (int elapsed = 0; elapsed <= 330; elapsed++)
        {
            Verify(sample.Due(sample, elapsed, false) == (elapsed >= 300), "sparse checkpoints");
            Verify(sample.Due(sample, elapsed, true) == (elapsed >= 120), "legacy checkpoints");
        }
        Verify(sample.Fields()["tierUnits"] == "360000" &&
            sample.Fields().Keys.All(k => k is "day" or "minutes" or "weekMinutes" or "tierUnits" or "studying" or "runMinutes" or "sync"),
            "only aggregate fields");
        var paused = sample with { Studying = false, RunMinutes = null };
        Verify(paused.Due(sample, 1, false) && !paused.Due(paused, 3600, false), "immediate stop and no idle writes");
        var roles = new RoomState("나", "self",
            [new("room", "스터디방", "a", ["self", "a", "b", "c"], true)],
            [peer, peer with { Id="b", Minutes=44, WeekMinutes=null }, peer with { Id="c", Minutes=60, WeekMinutes=90 }]);
        var rows = roles.Ranks("room", false, 100, 300, null, false, null);
        Verify(rows.Select(r => r.Rank).SequenceEqual(new int?[] { 1, 1, 3, 4 }), "competition ties");
        Verify(roles.Ranks(null, true, 100, 300, null, false, null).Last().Rank == null, "missing weeks");
        Verify(roles.InRoom("foreign").Count == 0, "unknown room");
    }

    private sealed class SimulatedNetwork : IRoomNetwork
    {
        public bool HasSession { get; private set; }
        public readonly ConcurrentQueue<string> Calls = [];
        public volatile Action<string?, bool>? Signal;
        public bool Active, Removed, Missing, Disconnected;
        public bool Sharing;
        private bool joined;
        private readonly decimal baseEpoch = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds() / 1000m;
        private int sequence;
        public int Connections;
        public TaskCompletionSource Drop = new(TaskCreationOptions.RunContinuationsAsynchronously);

        public Task<JsonElement> CallAsync(string op, Dictionary<string, string> fields, CancellationToken token)
        {
            Calls.Enqueue(op + (fields.TryGetValue("peer", out var key) ? "/" + key : ""));
            HasSession = true;
            if (op == "previewRoom")
            {
                if (fields["code"] != "CAFE1234") throw new RoomException("code");
                return Task.FromResult(JsonSerializer.SerializeToElement(
                    new { id = "room", name = "모임", ownerName = "승우", count = 1 }));
            }
            if (op == "joinRoom") joined = true;
            if (op == "share") Sharing = true;
            if (op == "hide") Sharing = false;
            if (op == "update" && !Removed) return Task.FromResult(JsonSerializer.SerializeToElement(new { ack = true }));
            string[] ids = Removed ? ["me"] : ["me", "a"];
            var room = new { id = "room", name = "모임", owner = "me", ids, allowInvites = true };
            // Server updates are strictly ordered. A fake millisecond wall clock
            // makes back-to-back requests look like an already handled snapshot.
            var epoch = baseEpoch + Interlocked.Increment(ref sequence) / 1000000m;
            var peer = new { id = "a", name = "승우", state = Active ? "study" : "rest",
                minutes = 41, updatedAt = epoch, sparse = true };
            var extra = new { id = "legacy", name = "이전", state = "study", minutes = 8, updatedAt = epoch, sparse = true };
            if (fields.ContainsKey("peer"))
                return Task.FromResult(JsonSerializer.SerializeToElement(new {
                    partial = "a", members = Missing ? Array.Empty<object>() : [peer], sharing = Sharing, name = "나" }));
            return Task.FromResult(JsonSerializer.SerializeToElement(new
            {
                me = "me", name = "나", sharing = Sharing,
                rooms = joined ? new[] { room, room with { id = "2" }, room with { id = "3" } } : [],
                members = new[] { peer, extra, peer with { id = "me" }, peer }
            }));
        }

        public async Task SubscribeAsync(Action<string?, bool> changed, CancellationToken token)
        {
            Signal = changed;
            Interlocked.Increment(ref Connections);
            changed(null, true);
            if (Connections == 1) { await Drop.Task.WaitAsync(token); Disconnected = true; return; }
            await Task.Delay(Timeout.Infinite, token);
        }
        public void Dispose() { }
    }

    private static async Task AlertCooldown()
    {
        var mock = new SimulatedNetwork();
        await using var c = new RoomClient(mock);
        bool enabled = false;
        int transitions = 0, requests = 0;
        DateTimeOffset? sent = null;
        var now = DateTimeOffset.UtcNow;
        c.StudyStarted += p =>
        {
            transitions++;
            if (!c.State.CanNotify(p.Id, enabled, false, sent, now)) return;
            requests++;
            sent = now;
        };
        await c.JoinAsync("가온", "CAFE1234", "room");
        await Eventually(() => mock.Calls.Contains("read"), "initial alert reconciliation");
        await c.FlushAsync();
        async Task Peer(bool studying)
        {
            mock.Active = studying;
            mock.Signal!("a", false);
            await Eventually(() => c.State.Members.Single().Studying == studying, "peer alert transition");
            await c.FlushAsync(); // Wait for the corresponding StudyStarted handler.
        }
        await Peer(true);
        Verify(transitions == 1 && requests == 0 && sent == null, "muted starts do not consume cooldown");
        await Peer(false);
        enabled = true;
        await Peer(true);
        Verify(transitions == 2 && requests == 1 && sent == now, "first enabled start after muted start");
        await Peer(false);
        Verify(!c.State.CanNotify("a", true, false, null, now), "no delayed banner for a stopped peer");
        await Peer(true);
        Verify(transitions == 3 && requests == 1, "a sent alert suppresses the following start");
        Verify(!c.State.CanNotify("a", true, false, sent, now.AddHours(1).AddTicks(-1)) &&
            c.State.CanNotify("a", true, false, sent, now.AddHours(1)), "one-hour boundary");
        Verify(!c.State.CanNotify("a", true, true, null, now) &&
            !RoomState.Empty.CanNotify("a", true, false, null, now), "no interruption or removed member");
    }

    private static async Task Interactions()
    {
        var mock = new SimulatedNetwork();
        await using var c = new RoomClient(mock);
        var day = RoomProtocol.DayKey(DateTimeOffset.UtcNow);
        int starts = 0;
        c.StudyStarted += _ => Interlocked.Increment(ref starts);
        c.Start();
        c.Publish(day, 42, 86, 360001, true, 23);
        await c.FlushAsync();
        await Reject(() => c.PreviewAsync("ABCD-89XY"), "code");
        await Reject(() => c.CreateAsync("A\nB", "팀"), "name");
        await Reject(() => c.CreateAsync("윈도우", new string('가', 25)), "roomName");
        Verify(mock.Calls.IsEmpty, "no account on invalid input or local measuring");
        var preview = await c.PreviewAsync(" cafe-1234 ");
        Verify(preview.Count == 1 && c.State.Rooms.Count == 0 && !mock.Sharing, "preview without sharing");
        await c.JoinAsync("가온", "CAFE1234", preview.Id);
        await c.FlushAsync();
        Verify(c.State.Rooms.Count == 3 && c.State.Members.Count == 1 && mock.Sharing &&
            c.State.Members[0].Id == "a", "dedup, exclude self, no legacy rows");
        await Eventually(() => mock.Calls.Contains("read"), "socket reconciliation");
        for (int i = 0; i < 80; i++) c.Publish(day, 42, 86, 360001, true, 23);
        await c.FlushAsync();
        Verify(mock.Calls.Count(x => x == "share") == 1 && !mock.Calls.Contains("update"), "no redundant writes");
        c.Publish(day, 43, 87, 720000, false, null);
        await c.FlushAsync();
        Verify(mock.Calls.Count(x => x == "update") == 1 && mock.Connections == 1, "single socket and immediate stop");
        mock.Active = true;
        mock.Signal!("a", false);
        await Eventually(() => c.State.Count == 1 && starts == 1, "peer starts");
        Verify(c.State.Rooms.Count == 3 && mock.Calls.Contains("read/a"), "partial and room list intact");
        for (int i = 0; i < 50; ++i) mock.Signal!("a", false);
        await c.FlushAsync();
        Verify(starts == 1, "no duplicate notification");
        mock.Active = false;
        mock.Signal!("a", false);
        await Eventually(() => c.State.Count == 0, "peer stopped");
        mock.Drop.SetResult();
        await Eventually(() => mock.Disconnected, "transport disconnected");
        mock.Active = true;
        await Eventually(() => mock.Connections == 2 && c.State.Count == 1, "reconnect and reconcile", 8);
        Verify(starts == 1, "no alerts on reconnect");
        mock.Missing = mock.Removed = true;
        mock.Signal!("a", false);
        await Eventually(() => c.State.Members.Count == 0 && !mock.Sharing, "partial removal reconciles then hides");
        Verify(mock.Calls.Contains("hide") && c.State.Rooms.Count == 3 && c.State.Count == 0, "empty rooms remain");
    }

    private sealed class ScriptedHandler : HttpMessageHandler
    {
        public int Rotations, Signups, Reads;
        public string? Fault;
        public readonly Guid Id = Guid.NewGuid();
        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage req, CancellationToken token)
        {
            Verify(req.Method == HttpMethod.Post && req.RequestUri!.Host == "sample.supabase.co" &&
                req.Headers.GetValues("apikey").Single() == Key, "post only to expected origin");
            var body = JsonSerializer.Deserialize<JsonElement>(await req.Content!.ReadAsStringAsync(token));
            var path = req.RequestUri!.AbsolutePath;
            HttpResponseMessage Json(object obj) => new(HttpStatusCode.OK)
                { Content = new StringContent(JsonSerializer.Serialize(obj)) };
            if (path.StartsWith("/auth/"))
            {
                if (path.EndsWith("signup")) Interlocked.Increment(ref Signups);
                else
                {
                    Verify(body.GetProperty("refresh_token").GetString() == "refresh0", "rotating auth");
                    Interlocked.Increment(ref Rotations);
                    await Task.Yield();
                }
                return Json(new { user = new { id = Id }, access_token = "access" + Rotations,
                    refresh_token = "refresh" + Rotations, expires_in = 3600 });
            }
            Verify(path == "/rest/v1/rpc/meter_action" &&
                body.GetProperty("args").GetProperty("rooms").GetString() == "1", "rooms protocol");
            if (req.Headers.Authorization?.Parameter == "access0") return new(HttpStatusCode.Unauthorized);
            Interlocked.Increment(ref Reads);
            if (Fault == "auth") return Json(new { me = Guid.NewGuid() });
            if (Fault == "limited") return new(HttpStatusCode.TooManyRequests);
            if (Fault != null) return Json(new { error = Fault });
            return Json(new { me = Id, name = "테스트", rooms = Array.Empty<object>(), members = Array.Empty<object>() });
        }
    }

    private const string Url = "https://sample.supabase.co";
    private const string Key = "sb_publishable_01234567890123456";
    private static async Task Network()
    {
        await Reject(() => Task.FromResult(new RoomNetwork("http://sample.supabase.co", Key, () => null, _ => { })), "config");
        byte[]? persistence = null;
        var handler = new ScriptedHandler();
        using var network = new RoomNetwork(Url, Key, () => persistence, data => persistence = data, handler);
        await Reject(() => network.CallAsync("read", [], default), "auth");
        await network.CallAsync("createRoom", [], default);
        Verify(persistence != null && handler.Signups == 1 && handler.Rotations == 1 && handler.Reads == 1, "signup and retry");
        using var peer = new RoomNetwork(Url, Key, () => persistence, _ => throw new Exception(), handler);
        await Task.WhenAll(Enumerable.Range(0, 10).Select(_ => peer.CallAsync("read", [], default)));
        Verify(handler.Signups == 1 && handler.Rotations == 1 && handler.Reads == 11, "reuse saved session");
        foreach (string failure in new[] { "limited", "auth", "rate", "owner", "code", "member", "denied", "full" })
        {
            handler.Fault = failure;
            await Reject(() => peer.CallAsync("read", [], default), failure);
        }
        using var corrupt = new RoomNetwork(Url, Key, () => [0, 1], _ => { }, handler);
        await Reject(() => corrupt.CallAsync("previewRoom", [], default), "storage");
        Verify(handler.Signups == 1, "corruption never overwrites identity");
        const string topic = "realtime:meter:private";
        var change = JsonSerializer.SerializeToElement(new { topic, @event = "broadcast",
            payload = new { @event = "changed", payload = new { peer = handler.Id, minutes = 222 } } });
        Verify(!RoomNetwork.TryChange(change, "other", out _) &&
            RoomNetwork.TryChange(change, topic, out string? id) && id == handler.Id.ToString("D"), "socket topic and UUID");
    }
}
