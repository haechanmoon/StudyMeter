using System.Windows;
using System.Windows.Automation;
using System.Windows.Automation.Peers;
using System.Windows.Automation.Provider;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;
using System.Windows.Media.Imaging;

namespace StudyMeter;

// Compiled into a disposable test build only. All events stay inside this
// process. Never move the system pointer, start a probe, or touch real history.
internal sealed partial class Desk
{
    [STAThread]
    static int Main()
    {
        var app = new Application { ShutdownMode = ShutdownMode.OnExplicitShutdown };
        var scratch = Directory.CreateTempSubdirectory("study-window-check-");
        try
        {
            var w = new Desk(scratch.FullName, true) { ShowInTaskbar = false, ShowActivated = false };
            w.Show();
            w.ExerciseControls();
            CheckWritingMotion();
            CheckWorkAreas(scratch.FullName);
            CheckPreviewExclusion(scratch.FullName);
            w.Checkpoint();
            if (w.leaving || !w.IsVisible) throw new InvalidOperationException("Checkpoint closed the app");
            // Exercise the actual explicit quit handler in this isolated WPF process.
            bool shutdown = false;
            app.Exit += (_, _) => shutdown = true;
            var quit = w.Quit();
            app.Run();
            if (quit.IsFaulted || !w.exited || !shutdown || w.trayPanel != null)
                throw new InvalidOperationException("Explicit shutdown incomplete", quit.Exception);
            Console.WriteLine("PASS checkpoint keeps app usable, Quit releases tray and exits dispatcher");
            return 0;
        }
        catch (Exception e)
        {
            Console.Error.WriteLine(e);
            return 1;
        }
        finally { scratch.Delete(true); if (!app.Dispatcher.HasShutdownStarted) app.Shutdown(); }
    }

    static void CheckPreviewExclusion(string root)
    {
        foreach (var (instance, reason) in new[] {
            (Launcher.AppInstance, "app running"), (PreviewInstance, "preview already running") })
        {
            using var occupied = new Mutex(false, instance);
            var folder = Path.Combine(root,reason);
            if (CheckTaskbar(folder) != 2) throw new InvalidOperationException("Second strip was allowed");
            using var result = System.Text.Json.JsonDocument.Parse(File.ReadAllText(Path.Combine(folder, "strip.json")));
            if (result.RootElement.GetProperty("states")[0].GetString()!=reason ||
                result.RootElement.GetProperty("ok").GetBoolean() ||
                Directory.EnumerateFiles(folder, "*.png").Any())
                throw new InvalidOperationException("Wrong taskbar conflict result");
            Console.WriteLine($"PASS taskbar conflict: {reason}");
        }
        // A normal launch must also preempt a diagnostic already running.
        var next = Path.Combine(root,"late");
        Mutex? live = null;
        var start = new DispatcherTimer { Interval=TimeSpan.FromMilliseconds(200) };
        start.Tick += (_,_) => { start.Stop(); live = new Mutex(false, Launcher.AppInstance); };
        try
        {
            start.Start();
            if (CheckTaskbar(next)!=2 || !File.ReadAllText(Path.Combine(next,"strip.json")).Contains("app started during preview"))
                throw new InvalidOperationException("Live app did not take priority");
        }
        finally { start.Stop(); live?.Dispose(); }
        Console.WriteLine("PASS taskbar conflict: live app takes priority");
    }

    // Render the shipping WPF label itself, with and without a live peer.
    static void CheckWritingMotion()
    {
        var output = Path.Combine(Directory.GetCurrentDirectory(), "taskbar-samples");
        Directory.CreateDirectory(output);
        foreach (int dpi in new[] { 96, 120, 144, 192 })
        foreach (bool dark in new[] { false, true })
        foreach (int peers in new[] { 0, 2 })
        {
            var content = TaskbarMark.Label(318, true, peers, dark, out var pen);
            content.Measure(new Size(double.PositiveInfinity, 39));
            int width = (int)Math.Ceiling((content.DesiredSize.Width+16)*dpi/96d);
            int height = (int)Math.Round(39*dpi/96d);
            var bounds = new Rect(0,0,width*96d/dpi,height*96d/dpi);
            var host = new Border { Background = dark ? UI.Paint(0x151f32) : UI.Paint(0xe5f0fb),
                Child = content, Padding = new Thickness(7,0,7,0) };
            host.Measure(bounds.Size);
            host.Arrange(bounds);
            host.UpdateLayout();
            int poses=0;
            byte[]? last = null;
            for (int i=0;i<TaskbarMark.Frames;i++)
            {
                pen.Frame=i;
                host.UpdateLayout();
                var picture = new RenderTargetBitmap(width,height,dpi,dpi,PixelFormats.Pbgra32);
                picture.Render(host);
                byte[] pixels = new byte[width*height*4];
                picture.CopyPixels(pixels,width*4,0);
                if (last==null || !last.SequenceEqual(pixels)) poses++;
                last=pixels;
                if (dpi!=120 || peers==0 && i>0) continue;
                var encoder=new PngBitmapEncoder();
                encoder.Frames.Add(BitmapFrame.Create(picture));
                string theme=dark?"dark":"light";
                using var stream=File.Create(Path.Combine(output,$"{theme}-{peers}-{i:00}.png"));
                encoder.Save(stream);
            }
            if (peers==0 ? poses!=1 : poses<45)
                throw new InvalidOperationException($"Unexpected taskbar rendering at {dpi} dpi with {peers} peers: {poses} poses");
            Console.WriteLine($"PASS handwriting at {dpi} dpi, dark={dark}, others={peers}: {poses} image changes in 72 frames");
        }
    }

    void ExerciseControls()
    {
        if (!demo || cloud != null || sensors != null || tray != null) throw new InvalidOperationException();
        static void Expect(bool value, string reason)
        {
            if (!value) throw new InvalidOperationException(reason);
        }
        static IEnumerable<Button> Walk(DependencyObject v)
        {
            if (v is Button b) yield return b;
            for (int i = 0; i < VisualTreeHelper.GetChildrenCount(v); i++)
                foreach (var inner in Walk(VisualTreeHelper.GetChild(v, i))) yield return inner;
        }
        int hits = 0, actions = 0;
        void Drain() => Dispatcher.Invoke(() => { }, DispatcherPriority.ApplicationIdle);
        Button Target(string name, Window? panel = null)
        {
            panel ??= this;
            panel.UpdateLayout();
            var b = Walk(panel).FirstOrDefault(b => b.IsVisible && AutomationProperties.GetName(b) == name)
                ?? throw new InvalidOperationException("Missing " + name);
            b.BringIntoView(); Drain(); panel.UpdateLayout();
            var point = b.TranslatePoint(new Point(b.ActualWidth / 2, b.ActualHeight / 2), panel);
            var hit = panel.InputHitTest(point) as DependencyObject;
            Expect(b.IsEnabled && (hit == b || (hit is Visual && b.IsAncestorOf(hit))),
                $"Center hit missed {name} ({point}) -> {hit?.GetType().Name}");
            hits++;
            return b;
        }
        void Invoke(string name, Window? panel = null)
        {
            var target = Target(name, panel);
            var peer = UIElementAutomationPeer.CreatePeerForElement(target);
            var provider = (IInvokeProvider?)peer?.GetPattern(PatternInterface.Invoke)
                ?? throw new InvalidOperationException("Missing Invoke " + name);
            provider.Invoke(); Drain();
            actions++;
        }
        void Press(UIElement target, RoutedEvent action, int clicks)
        {
            var e = new MouseButtonEventArgs(Mouse.PrimaryDevice, Environment.TickCount, MouseButton.Left)
                { RoutedEvent = action };
            typeof(MouseButtonEventArgs).GetProperty(nameof(MouseButtonEventArgs.ClickCount))!.SetValue(e, clicks);
            target.RaiseEvent(e); Drain();
        }
        void DoubleClickTitle(int x)
        {
            UpdateLayout();
            var header = (FrameworkElement)((DockPanel)mainSlot.Child).Children[0];
            var p = header.TranslatePoint(new Point(x, 24), this);
            var hit = InputHitTest(p) as UIElement;
            Expect(hit == header || (hit != null && header.IsAncestorOf(hit)), "no caption target");
            // WPF routing only. No OS pointer injection or native drag loop.
            var before = WindowState;
            Press(hit!, Mouse.MouseDownEvent, 1);
            Press(hit!, Mouse.MouseUpEvent, 1);
            Expect(WindowState == before, "single click must not zoom");
            Press(hit!, Mouse.MouseDownEvent, 2);
            Press(hit!, Mouse.MouseUpEvent, 2);
        }
        foreach (var mode in new[] { false, true })
        {
            UI.Dark = mode;
            foreach (var size in new[] { (820,540), (1060,746) })
            {
                Width = size.Item1; Height = size.Item2;
                Draw(); Drain();
                foreach (var label in new[] { "내 티어", "설정", "스터디방 만들기", "초대 코드로 참여", "최소화", "트레이로 닫기" })
                    Target(label);
                Invoke("일별 기록"); Expect(page == 1, "history");
                Invoke("주간 통계"); Expect(page == 2, "week");
                Invoke("오늘"); Expect(page == 0, "today");
                Invoke("접기 (Ctrl+B)"); Expect(railHidden, "collapse");
                Target("내 티어");
                Invoke("사이드바"); Expect(!railHidden, "reopen");
                var anchor = Target("내 티어");
                Invoke("내 티어"); Expect(anchor.Tag is Popup { IsOpen: true }, "profile pin");
                Invoke("내 티어"); Expect(anchor.Tag is Popup { IsOpen: false }, "profile dismiss");
                Console.WriteLine($"PASS {ActualWidth}x{ActualHeight} dark={mode} button hit targets, pages, sidebar and tier");
            }
        }
        foreach (bool folded in new[] { false, true })
        {
            railHidden = folded; Draw(); Drain();
            foreach (int x in new[] { 142, 180, 218 })
            {
                DoubleClickTitle(x); Expect(WindowState == WindowState.Maximized, "double-click zoom");
                DoubleClickTitle(x); Expect(WindowState == WindowState.Normal, "double-click restore");
            }
            var date = Target("날짜 찾기");
            Press(date, Mouse.PreviewMouseDownEvent, 1);
            Expect(WindowState == WindowState.Normal, "first date click");
            RefreshMeasurements(); Drain();
            Expect(date.IsLoaded, "date target after redraw");
            Press(date, Mouse.PreviewMouseDownEvent, 2);
            Expect(WindowState == WindowState.Maximized, "date double-click zoom");
            DoubleClickTitle(182); Expect(WindowState == WindowState.Normal, "caption restore");
        }
        railHidden = false; Draw(); Drain();
        Invoke("창 크기"); Expect(WindowState == WindowState.Maximized, "zoom");
        Invoke("창 크기"); Expect(WindowState == WindowState.Normal, "restore");
        Invoke("트레이로 닫기"); Expect(!IsVisible, "hide");
        // Use the production click callback and the real WPF hit targets,
        // without placing a simulated overlay on the operating system tray.
        var status = new TaskbarStrip(OpenTray) { Left=Left, Top=Top, Width=205 };
        try
        {
            var surface = (Border)status.Content;
            status.Show();
            foreach (int peers in new[] { 0, 2 })
            {
                var label = TaskbarMark.Label(318, true, peers, false, out _);
                label.HorizontalAlignment = HorizontalAlignment.Center;
                surface.Child = label;
                Drain(); status.UpdateLayout();
                foreach (FrameworkElement part in label.Children)
                {
                    var point = part.TranslatePoint(new Point(part.ActualWidth/2,part.ActualHeight/2),status);
                    var hit = status.InputHitTest(point) as UIElement;
                    Expect(hit!=null && surface.IsAncestorOf(hit), "taskbar part missed");
                    Press(hit!,Mouse.MouseUpEvent,1);
                    Expect(trayPanel?.IsVisible==true && trayHeading?.Child!=null, "taskbar part didn't open tray");
                    Press(hit!,Mouse.MouseUpEvent,1);
                    Expect(trayPanel?.IsVisible==false, "taskbar part didn't close tray");
                }
            }
            Console.WriteLine("PASS taskbar book, duration, writer and count open and close the tray");
        }
        finally { status.Close(); }
        OpenTray(); Drain();
        Expect(trayPanel?.IsVisible == true, "tray opens");
        Invoke("측정 시작", trayPanel); Expect(prefs.Running, "start");
        Invoke("측정 정지", trayPanel); Expect(!prefs.Running, "stop");
        Invoke("전체 기록", trayPanel);
        Expect(IsVisible && trayPanel?.IsVisible == false && !prefs.Running, "restore main from tray");
        Console.WriteLine($"PASS {hits} center hit tests, {actions} automation invocations, 6 caption and 2 date routed zoom/restore cycles, tray start/stop and restore");
    }
}
