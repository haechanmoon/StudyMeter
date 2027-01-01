using Windows.Media;
using Playback = Windows.Media.Control.GlobalSystemMediaTransportControlsSessionPlaybackStatus;
namespace StudyMeter;

public static partial class SensorChecks
{
#if METER_SENSOR_TEST
    public static void Main() => Run();
#endif
    // Explicit diagnostic only. Do not start StudySensors, a timer, a store,
    // networking or any camera/OCR checks. Report no content or identifiers.
    public static int CheckChatTitle(string folder)
    {
        using var deadline = new CancellationTokenSource(TimeSpan.FromSeconds(45));
        var stop = deadline.Token;
        bool available = false;
        try
        {
            available = Task.Run(async () =>
            {
                while (!stop.IsCancellationRequested)
                {
                    var front = DesktopForeground.Current;
                    if (front.IsCurrent && front.AppId() == "chatgpt")
                    {
                        using var sample = CancellationTokenSource.CreateLinkedTokenSource(stop);
                        sample.CancelAfter(1700);
                        try
                        {
                            if (WindowProbe.ChatAppTitle(front, sample.Token) != null &&
                                !sample.IsCancellationRequested && front.IsCurrent) return true;
                        }
                        catch (Exception) { /* A provider can disappear during a window switch. */ }
                    }
                    await Task.Delay(800, stop);
                }
                return false;
            }, stop).WaitAsync(stop).GetAwaiter().GetResult();
        }
        catch (OperationCanceledException) { }
        try
        {
            var directory = Directory.CreateDirectory(folder);
            var output = Path.Combine(directory.FullName, "chat-title-check.json");
            if (File.Exists(output) && File.GetAttributes(output).HasFlag(FileAttributes.ReparsePoint)) return 2;
            File.WriteAllText(output, System.Text.Json.JsonSerializer.Serialize(new { titleAvailable = available }));
            return available ? 0 : 1;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException)
        {
            return 2;
        }
    }

    // Synthetic input only. No device, real window, camera or account access.
    public static void Run()
    {
        int checks = 0;
        void Check(bool ok, string label)
        {
            if (!ok) throw new InvalidOperationException("Sensor check failed: " + label);
            checks++;
        }
        Check(BrowserContinuity.Cadence(1) == 400 && BrowserContinuity.Cadence(2) == 900 &&
              BrowserContinuity.Cadence(3) == 2000 && BrowserContinuity.Cadence(0) == 2000, "bounded recheck");
        foreach (var label in new[] { "주소창 및 검색창", "주소 표시줄 및 검색 창", "Address and search bar" })
        {
            Check(WindowProbe.AddressBar("", "", label, true, false), "localized toolbar without a class");
            Check(!WindowProbe.AddressBar("", "", label, false, false), "untrusted page label");
        }
        Check(WindowProbe.AddressBar("view_1012", "", "", true, true) &&
              !WindowProbe.AddressBar("view_1012", "", "", true, false), "scoped Chrome location container");
        Check(WindowProbe.SkipBranch("BookmarkBarView") && WindowProbe.SkipBranch("BookmarkButton") &&
              !WindowProbe.SkipBranch("AvatarToolbarButton") && !WindowProbe.SkipBranch("EdgeAvatarToolbarButton"),
              "ignore bookmarks without skipping private profile indicators");
        Check(WindowProbe.ProfileHidden("Guest") && !WindowProbe.ProfileHidden("Guest lecture"), "guest profile");
        foreach (string term in new[] { "Incognito", "게스트", "시크릿 모드", "Guest mode", "InPrivate" })
        {
            string lesson = "web-101 " + term + " explained - Google Chrome";
            Check(!WindowProbe.AmbiguousMode(lesson, lesson, true), "verified ordinary lesson");
            Check(WindowProbe.AmbiguousMode(lesson, lesson, false), "no profile evidence");
            Check(WindowProbe.AmbiguousMode(lesson, lesson + " (" + term + ")", true), "private root suffix");
            Check(WindowProbe.AmbiguousMode("Course - Google Chrome (" + term + ")", "", true), "protected mode after browser");
            Check(WindowProbe.AmbiguousMode("Course - " + term + " - Google Chrome", "", true), "protected mode before browser");
        }
        foreach (string browser in new[] { " - Chrome", " — Microsoft\u200b Edge", " - Microsoft\u00a0Edge", " - Google Chrome" })
        {
            var caption = "QA-45 게스트 역할" + browser;
            Check(!WindowProbe.AmbiguousMode(caption, caption, true), "localized browser name");
            Check(WindowProbe.AmbiguousMode(caption, caption, false), "avatar required regardless of locale");
        }
        Check(WindowProbe.AmbiguousMode("Plain - Google Chrome", "시크릿 모드", true), "independent privacy label");
        var state = new DesktopPause();
        Check(!state.Suspended, "initially awake");
        state.Session(7);
        state.Power(4);
        state.Display(0);
        state.Session(8);
        Check(state.Suspended, "sleep + display block an unlock");
        state.Power(18);
        Check(state.Suspended, "automatic wake does not imply visible display");
        state.Display(2);
        Check(!state.Suspended, "dimmed but active");
        state.Session(2);
        state.Display(0);
        state.Display(1);
        Check(state.Suspended, "session switched");
        state.Session(1);
        Check(!state.Suspended, "session restored");
        // Independent sleep/display/lock causes can be restored in any order.
        foreach (var first in new[] { 0, 1, 2 })
            foreach (var second in new[] { 0, 1, 2 }.Where(x => x != first))
                foreach (var resume in new[] { 6, 7, 18 })
                {
                    int third = 3 - first - second;
                    var s = new DesktopPause();
                    s.Session(7);
                    s.Power(4);
                    s.Display(0);
                    foreach (int action in new[] { first, second, third })
                    {
                        if (action == 0) s.Session(8);
                        if (action == 1) s.Power(resume);
                        if (action == 2) s.Display(1);
                        Check(s.Suspended == (action != third), "independent resume conditions");
                    }
                }
        foreach (uint idleMs in new uint[] { 0, 1, 59999, 60000, 60001, 179999, 180000, 180001, 5600000 })
            foreach (uint now in new uint[] { 0, 1000, 60000, 190000, 2300000, uint.MaxValue - 30, uint.MaxValue })
                Check(DesktopForeground.IdleFor(now, unchecked(now - idleMs)) == idleMs / 1000d, "idle counter wrap");

        string[] hosts = ["codetree.ai","www.acmicpc.net","login.uricpa.com","youtube.com",
            "chat.openai.com","chatgpt.com","www.chatgpt.com","chatgpt.com.other.net","uricpa.com.example.org","noturicpa.com"];
        foreach (var prefix in new[] { "http://", "https://", "" })
            foreach (var host in hosts)
                foreach (var path in new[] { "/", "/docs?q=private", "/c/abcdef-123456", "/g/g-room/c/c-234?x=1#y" })
                {
                    var parsed = WindowProbe.Parse(prefix + host + path, "점근 표기법 - Google Chrome");
                    bool conversation = prefix != "http://" && (host is "chatgpt.com" or "www.chatgpt.com" or "chat.openai.com") && path.Contains("/c/");
                    Check(parsed.Domain == host && parsed.ToString() == host, "only hostname retained");
                    Check(parsed.Title == (conversation ? "점근 표기법" : null), "only chat conversation has title");
                }
        foreach (string other in new[]{"file:///C:/documents/a","chrome://history","edge://settings","http://localhost",
                     "http://user:pw@chatgpt.com","https://@chatgpt.com","http://localhost:5000","C:\\Downloads\\file",
                     "https://127.0.0.1","about:blank","data:text/html,sample","https://","Search phrase","\\share\\doc",
                     "chatgpt.com\\path","http://a.example:999999","", "abc.com\n/c/fake"})
            Check(WindowProbe.Parse(other, "비밀").Domain == "", "unusable address");
        foreach (string mode in new[] { "InPrivate", "Incognito", "시크릿 모드", "无痕", "シークレット", "Guest mode" })
            Check(WindowProbe.Parse("https://chatgpt.com/c/abc", mode + " - title").Domain == "", "private mode");
        Check(WindowProbe.Parse("chatgpt.com/c/abc", "chatgpt.com/c/abc").Title == null, "URL is not a title");
        foreach (string path in new[]{":8080/c/abcd",":444/c/abcd","/g/other/c/abc","/g/g-/c/abc",
            "/share/abc","/?url=/c/abc","/#/c/abc","/c/a%2Fb","/%63/abc","/g/../c/abc","/c/-","/c/_","/c/abc/other"})
            Check(WindowProbe.Parse("https://chatgpt.com" + path, "제목").Title == null, "reject ambiguous conversation routes");
        Check(WindowProbe.Parse("https://chatgpt.com:443/g/g-ab_cd/c/xx_12", "제목").Title == "제목", "secure route");
        Check(WindowProbe.Parse("chatgpt.com/c/abc", "메모 — Microsoft Edge").Title == "메모", "Edge heading");
        Check(WindowProbe.Parse("chatgpt.com/c/abc", "메모 — 프로필 — Microsoft Edge").Title == "메모", "Edge profile");
        Check(WindowProbe.Parse("chatgpt.com/c/abc", "ChatGPT - Google Chrome", () => "자료구조").Title == "자료구조",
            "generic Chrome caption reads the active document name");
        Check(WindowProbe.Parse("chatgpt.com/g/g-study/c/abc", "ChatGPT — 프로필 — Microsoft Edge", () => "자료구조").Title == "자료구조",
            "generic Edge caption reads the active document name");
        Check(WindowProbe.Parse("chatgpt.com", "ChatGPT - Google Chrome", () => throw new InvalidOperationException()).Title == null,
            "no document name on the homepage");
        Check(ConversationTitle.Desktop("ChatGPT", "ChatGPT", "ChatGPT", () => "자료구조") == "자료구조",
            "desktop selected conversation fallback");
        foreach (var type in new MediaPlaybackType?[]{MediaPlaybackType.Video, MediaPlaybackType.Music, null, MediaPlaybackType.Image})
        foreach (var status in new[]{Playback.Playing, Playback.Paused, Playback.Stopped, Playback.Closed})
            Check(WindowProbe.Playing(status, type) == (status == Playback.Playing && type != MediaPlaybackType.Image),
                "browser WebM, pause or stop");
        Check(WindowProbe.BrowserSession("Chrome", "chrome") && !WindowProbe.BrowserSession("Chrome", "msedge"), "Chrome media");
        Check(WindowProbe.BrowserSession("Microsoft.MicrosoftEdge", "msedge") &&
             !WindowProbe.BrowserSession("AnotherBrowser", "msedge"), "Edge media");
        foreach (var id in new[] { "Chrome", "Chrome.exe", "Google.Chrome.Default", "Chrome.123456" })
            Check(WindowProbe.BrowserSession(id, "chrome") && !WindowProbe.BrowserSession(id, "msedge"), "Chrome variants");
        foreach (var id in new[] { "msedge", "MSEdge.EXE", "Microsoft.MicrosoftEdge.Stable", "Microsoft.MicrosoftEdge_1!App" })
            Check(WindowProbe.BrowserSession(id, "msedge") && !WindowProbe.BrowserSession(id, "chrome"), "Edge variants");
        foreach (var id in new[] { "FakeGoogle.Chrome.Video", "Microsoft.MicrosoftEdgeWebView", "ChromePlayer", "chrome-x", "not-msedge", "" })
            Check(!WindowProbe.BrowserSession(id, "msedge") && !WindowProbe.BrowserSession(id, "chrome"), "unrelated media sources");
        foreach (var id in new[]{"1password","bitwarden","keepass","keepassxc","lastpass","authenticator","credentialuibroker",
                    "logonui","lockapp","consent","outlook","thunderbird","olk","mail","studymeter"})
            Check(WindowProbe.Name(id).Length == 0, "skip sensitive and own apps");
        foreach (var (id, name) in new[]{("windowsterminal","Windows Terminal"),("pwsh","PowerShell"),("chatgpt","ChatGPT"),
                    ("goodnotesapp","Goodnotes"),("idea64","IntelliJ IDEA"),("code","Visual Studio Code"),("msedge","Microsoft Edge"),
                    ("chrome","Google Chrome"),("slack","Slack"),("kakaotalk","KakaoTalk")})
            Check(WindowProbe.Name(id) == name, "native application title mapping");
        foreach (var app in new[]{"chrome","msedge","msedgewebview2","chatgpt","goodnotes","1password","bitwarden","signal",
            "kakaotalk","discord","explorer","slack","olk","terminal","firefox","mstsc","keepassxc","authenticator","logonui",""})
            Check(!ForegroundOcr.Eligible(app), "no OCR on protected app");
        Check(ForegroundOcr.Eligible("notepad"), "ordinary unknown app may be eligible");
        foreach (int used in new[] { int.MinValue, -1, 0, 1, 4095, 4096, 4097, int.MaxValue })
            foreach (bool visible in new[] { true, false })
                foreach (bool readOnly in new[] { true, false })
                    foreach (bool hidden in new[] { true, false })
                    {
                        int remaining = ForegroundOcr.ReadingLimit(used, visible, readOnly, hidden);
                        if (used < 0 || used >= 4096 || !visible || !readOnly || hidden)
                            Check(remaining == 0, "offscreen, editable, mixed, hidden or over-limit document is never read");
                        else Check(remaining > 0 && remaining + used == 4096, "bounded visible document");
                    }
        Check(ForegroundOcr.Size(159, 900) == null && ForegroundOcr.Size(int.MaxValue, 300) == null, "unsafe window dimensions");
        foreach (int width in new[] { 160, 320, 800, 1280, 1920, 2560, 3440, 3840 })
            foreach (int height in new[] { 160, 600, 720, 1080, 1440, 2160 })
            {
                var size = ForegroundOcr.Size(width, height);
                Check(size.HasValue && size.Value.Width <= Math.Min(width, 1280) && size.Value.Height <= Math.Min(height, 1280),
                      "local OCR bounds");
            }
        Console.WriteLine($"PASS {checks} synthetic Windows sensor assertions");
    }
}
