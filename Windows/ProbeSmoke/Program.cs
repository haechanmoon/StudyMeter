using System.Diagnostics;
using System.Net;
using System.Net.Sockets;
using System.Runtime.InteropServices;
using System.Text;

namespace StudyMeter;

// A hosted agent may have no interactive input desktop. Bind the *unmodified*
// address reader to the one marked browser window we created. Never query the
// caption, controls or address of an unrelated process, even if it has focus.
internal readonly record struct DesktopForeground(nint Window, uint Pid)
{
    public static DesktopForeground Current { get; private set; }
    public bool IsCurrent => this == Current && Pid != 0 && Owner(Window) == Pid;
    public bool InForeground => Window == GetForegroundWindow();

    [DllImport("user32")] static extern uint GetWindowThreadProcessId(nint hwnd, out uint pid);
    [DllImport("user32")] static extern nint GetForegroundWindow();
    [DllImport("user32")] static extern bool IsWindowVisible(nint hwnd);
    [DllImport("user32", CharSet=CharSet.Unicode, ExactSpelling=true)]
    static extern int GetWindowTextW(nint hwnd, StringBuilder value, int length);
    delegate bool Visit(nint hwnd, nint parameter);
    [DllImport("user32")] static extern bool EnumWindows(Visit visit, nint parameter);
    static uint Owner(nint hwnd) { GetWindowThreadProcessId(hwnd, out var pid); return pid; }

    public static bool Bind(int pid, string marker)
    {
        Current = default;
        EnumWindows((hwnd, _) =>
        {
            if (Owner(hwnd) != pid || !IsWindowVisible(hwnd)) return true;
            var caption = new StringBuilder(512);
            if (GetWindowTextW(hwnd, caption, 512) == 0 ||
                !caption.ToString().Contains(marker, StringComparison.Ordinal)) return true;
            Current = new(hwnd, (uint)pid);
            return false;
        }, 0);
        return Current.IsCurrent;
    }
}

internal static class Program
{
    static readonly string Marker = "StudyMeter-QA-" + Guid.NewGuid().ToString("N");
    static readonly TaskCompletionSource Next = new(TaskCreationOptions.RunContinuationsAsynchronously);
    static int pages;

    static async Task Serve(TcpListener server, CancellationToken token)
    {
        try
        {
            while (!token.IsCancellationRequested)
                _ = Answer(await server.AcceptTcpClientAsync(token), ((IPEndPoint)server.LocalEndpoint).Port, token);
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested) { }
    }

    static async Task Answer(TcpClient client, int port, CancellationToken token)
    {
        using (client)
        try
        {
            await using var stream = client.GetStream();
            using var reader = new StreamReader(stream, Encoding.ASCII);
            string? request = await reader.ReadLineAsync(token);
            while (await reader.ReadLineAsync(token) is { Length: > 0 }) { }
            string body = "";
            if (request == "GET /next HTTP/1.1") await Next.Task.WaitAsync(token);
            else if (request == "GET /first HTTP/1.1")
            {
                body = $"<title>{Marker} A Incognito explained</title><script>fetch('/next').then(()=>location.href='http://review.localhost:{port}/second')</script>";
                Interlocked.Increment(ref pages);
            }
            else if (request == "GET /second HTTP/1.1")
            {
                body = $"<title>{Marker} B &#44172;&#49828;&#53944; CSS</title>";
                Interlocked.Increment(ref pages);
            }
            string text = $"HTTP/1.1 200 OK\r\nContent-Type: text/html\r\nContent-Length: {body.Length}\r\nConnection: close\r\n\r\n{body}";
            await stream.WriteAsync(Encoding.ASCII.GetBytes(text), token);
        }
        catch (Exception e) when (e is IOException or OperationCanceledException or SocketException) { }
    }

    static async Task<bool> Observe(Process browser, string suffix, string expected, StudyStore store, CancellationToken token)
    {
        bool bound = false;
        int passes = 0;
        int attempts = 0, denied = 0, errors = 0;
        var clock = Stopwatch.StartNew();
        while (!browser.HasExited && clock.Elapsed.TotalSeconds < 28)
        {
            await Task.Delay(400, token);
            if (!DesktopForeground.Bind(browser.Id, Marker + " " + suffix)) continue;
            bound = true;
            var front = DesktopForeground.Current;
            attempts++;
            try
            {
                using var limit = CancellationTokenSource.CreateLinkedTokenSource(token);
                limit.CancelAfter(TimeSpan.FromSeconds(3));
                var page = await Task.Run(() => WindowProbe.ReadPage(front, limit.Token, rawOnly: passes == 1), token)
                    .WaitAsync(TimeSpan.FromSeconds(8), token);
                if (page.Failed) denied++;
                if (attempts is 1 or 4 or 9) Console.WriteLine($"Read {suffix}: {page.Issue}");
                if (page.Domain != expected || page.Title != null || !WindowProbe.StillSame(front,page)) continue;
                var app = WindowProbe.Name(browser.ProcessName.ToLowerInvariant());
                var sample = new StudySample(app,page.Domain);
                bool first = suffix == "A";
                if (store.Classify(sample) != (first ? StudyKind.Study : StudyKind.Distract) ||
                    store.LectureSite(page.Domain) != first ||
                    store.Classify(sample with {IdleSeconds=3600,Video=true}) != (first ? StudyKind.Study : StudyKind.Away))
                    return false;
                if (++passes < 3) continue;
                Console.WriteLine($"PASS real {browser.ProcessName} ReadPage {expected}, normal/raw/normal with saved rules, attempts={attempts}, foreground={front.InForeground}");
                return true;
            }
            catch (TimeoutException) { Console.Error.WriteLine("Browser UI Automation timed out."); return false; }
            catch (Exception e) when (!token.IsCancellationRequested)
            {
                Console.Error.WriteLine("Browser UI Automation: " + e.GetType().Name);
                errors++;
            }
        }
        Console.Error.WriteLine($"Could not verify {expected}. served={pages}, markedWindow={bound}, attempts={attempts}, noAccess={denied}, errors={errors}, exited={browser.HasExited}");
        return false;
    }

    public static async Task<int> Main(string[] args)
    {
        if (Environment.GetEnvironmentVariable("GITHUB_ACTIONS") != "true" ||
            Environment.GetEnvironmentVariable("RUNNER_ENVIRONMENT") != "github-hosted" ||
            Environment.GetEnvironmentVariable("RUNNER_OS") != "Windows") return 90;
        string path = args switch
        {
            [] or ["chrome"] => @"Google\Chrome\Application\chrome.exe",
            ["msedge"] => @"Microsoft\Edge\Application\msedge.exe",
            _ => throw new ArgumentException("Use chrome or msedge.")
        };
        var exe = new[] { Environment.SpecialFolder.ProgramFiles, Environment.SpecialFolder.ProgramFilesX86 }
            .Select(root => Path.Combine(Environment.GetFolderPath(root), path)).FirstOrDefault(File.Exists);
        if (exe == null) { Console.Error.WriteLine("Hosted browser not installed."); return 91; }
        var profile = Directory.CreateTempSubdirectory("StudyMeter-Probe-");
        using var ct = new CancellationTokenSource(TimeSpan.FromSeconds(75));
        using var server = new TcpListener(IPAddress.Loopback, 0);
        server.Start();
        var serving = Serve(server, ct.Token);
        int port = ((IPEndPoint)server.LocalEndpoint).Port;
        if (args is ["chrome"])
        {
            // A bookmark label must not turn a normal window into a private one.
            var sub = profile.CreateSubdirectory("Default");
            File.WriteAllText(Path.Combine(sub.FullName,"Preferences"), """{"bookmark_bar":{"show_on_all_tabs":true}}""");
            File.WriteAllText(Path.Combine(sub.FullName,"Bookmarks"), """
                {"version":1,"roots":{
                "bookmark_bar":{"id":"1","name":"Bookmarks bar","type":"folder","children":[
                    {"id":"4","type":"url","name":"incognito tutorial","url":"https://example.org/"}]},
                "other":{"id":"2","name":"Other","type":"folder","children":[]},
                "synced":{"id":"3","name":"Mobile","type":"folder","children":[]}}}
                """);
        }
        var start = new ProcessStartInfo(exe) { UseShellExecute = false };
        foreach (var option in new[]
        {
            "--user-data-dir=" + profile.FullName, "--no-first-run", "--no-default-browser-check",
            "--disable-background-networking", "--disable-component-update", "--disable-sync", "--disable-default-apps",
            "--disable-background-mode", "--disable-extensions", "--no-proxy-server",
            "--host-resolver-rules=MAP *.localhost 127.0.0.1, MAP * ~NOTFOUND",
            "--lang=ko", "--window-size=960,700", "--window-position=0,0", "--new-window", $"http://study.localhost:{port}/first"
        }) start.ArgumentList.Add(option);
        using var browser = Process.Start(start) ?? throw new InvalidOperationException();
        try
        {
            var folder = Path.Combine(profile.FullName, "test-store");
            using (var initial = new StudyStore(folder))
            {
                initial.SetSite("www.study.localhost",StudyKind.Study);
                initial.SetSite("review.localhost",StudyKind.Distract);
            }
            using var store = new StudyStore(folder);
            if (!await Observe(browser, "A", "study.localhost", store, ct.Token)) return 1;
            Next.TrySetResult();
            return await Observe(browser, "B", "review.localhost", store, ct.Token) ? 0 : 2;
        }
        finally
        {
            ct.Cancel();
            await serving;
            if (!browser.HasExited)
            {
                browser.CloseMainWindow();
                if (!browser.WaitForExit(3000)) browser.Kill(entireProcessTree: true);
                browser.WaitForExit(5000);
            }
            try { profile.Delete(recursive:true); } catch (IOException) { /* Ephemeral runner removes locked profile. */ }
        }
    }
}
