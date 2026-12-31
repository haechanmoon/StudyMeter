using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Input;
using System.Windows.Media.Animation;
using System.Windows.Media.Imaging;
using System.Windows.Controls.Primitives;
using static StudyMeter.UI;

namespace StudyMeter;

internal sealed class Preferences
{
    public bool Onboarded { get; set; }
    public int OnboardingStep { get; set; }
    public bool Running { get; set; }
    public bool Camera { get; set; }
    public string? Device { get; set; }
    public bool Ocr { get; set; }
    public bool AutoUpdate { get; set; } = true;
    public string? Room { get; set; }
    public HashSet<string> Alerts { get; set; } = [];
    public Dictionary<string, DateTimeOffset> LastAlert { get; set; } = [];
    public DateTimeOffset LastCheck { get; set; }
    public static Preferences Load(string path)
    {
        try { return System.Text.Json.JsonSerializer.Deserialize<Preferences>(File.ReadAllBytes(path)) ?? new(); }
        catch (IOException) { return new(); }
        catch (System.Text.Json.JsonException) { return new(); }
    }
}

internal static class Launcher
{
    internal const string AppInstance = @"Local\StudyMeter.Windows.2";
    internal static readonly string Root = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "StudyMeter");
    internal static byte[] Protect(byte[] bytes) => System.Security.Cryptography.ProtectedData.Protect(bytes, null, System.Security.Cryptography.DataProtectionScope.CurrentUser);
    internal static byte[] Read(byte[] bytes) => System.Security.Cryptography.ProtectedData.Unprotect(bytes, null, System.Security.Cryptography.DataProtectionScope.CurrentUser);
    internal static void Write(string path, byte[] bytes)
    {
        string temp = path + ".new"; File.WriteAllBytes(temp, bytes); File.Move(temp, path, true);
    }
    public static RoomClient? Connect(string folder)
    {
        using var file = typeof(Desk).Assembly.GetManifestResourceStream("StudyMeter.Cloud");
        if (file == null) return null;
        using var reader = System.Xml.XmlReader.Create(file, new() { DtdProcessing = System.Xml.DtdProcessing.Ignore, XmlResolver = null });
        var list = System.Xml.Linq.XDocument.Load(reader).Descendants("dict").Single().Elements().ToArray();
        var cfg = list.Chunk(2).ToDictionary(a => a[0].Value, a => a[1].Value);
        var auth = Path.Combine(folder, "account.dat");
        return new RoomClient(cfg["URL"], cfg["PublishableKey"], () => File.Exists(auth) ? Read(File.ReadAllBytes(auth)) : null,
            bytes => Write(auth, Protect(bytes)));
    }
    [STAThread]
    public static int Main(string[] args)
    {
        if (Updater.TryApply(args)) return 0;
        var app = new Application { ShutdownMode = ShutdownMode.OnExplicitShutdown };
        if (args.Length > 0 && args[0] == "--soak-check") return Desk.CheckSoak(args);
        if (args is ["--check-seating"]) return SeatingCheck.Run();
        if (args is ["--ui-check", var folder]) return Desk.CheckUI(folder);
        if (args is ["--check-chat-title", var reportFolder]) return SensorChecks.CheckChatTitle(reportFolder);
        if (args is ["--taskbar-check", var taskbarFolder]) return Desk.CheckTaskbar(taskbarFolder);
        if (args is ["--laptop-check", var output])
        {
            int overlay = Desk.CheckTaskbar(output);
            int title = SensorChecks.CheckChatTitle(output);
            return overlay | title;
        }
        using var mutex = new Mutex(true, AppInstance, out bool first);
        using var activate = new EventWaitHandle(false, EventResetMode.AutoReset, @"Local\StudyMeter.Activate.2");
        if (!first) { activate.Set(); return 0; }
        try
        {
            Directory.CreateDirectory(Root);
            var window = new Desk(Root);
            app.MainWindow = window;
            var wait = ThreadPool.RegisterWaitForSingleObject(activate, (_, _) => app.Dispatcher.InvokeAsync(window.OpenDesk), null, Timeout.Infinite, false);
            app.SessionEnding += (_, _) => window.Checkpoint();
            app.Exit += (_, _) => { wait.Unregister(null); window.SaveExit(); };
            if (args.Contains("--background") && window.Ready) new System.Windows.Interop.WindowInteropHelper(window).EnsureHandle();
            else window.Show();
            window.Begin();
            return app.Run();
        }
        catch (Exception e)
        {
            MessageBox.Show("StudyMeter를 열지 못했어요.\n" + UI.ErrorText(e), "StudyMeter", MessageBoxButton.OK, MessageBoxImage.Error);
            return 1;
        }
    }
}
