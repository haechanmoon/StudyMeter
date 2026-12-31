using Microsoft.Win32;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Threading;
using static StudyMeter.UI;
using Forms = System.Windows.Forms;
using Gdi = System.Drawing;

namespace StudyMeter;

// No Explorer injection, child reparenting, registry writes, or reserved work
// area. Only draw over an empty horizontal gap on the primary taskbar.
internal sealed class TaskbarStrip : Window
{
    [StructLayout(LayoutKind.Sequential)] struct Bounds { public int Left, Top, Right, Bottom; }
    [StructLayout(LayoutKind.Sequential)] struct BarData
    {
        public uint Size; public nint Handle; public uint Callback, Edge; public Bounds Rect; public nint Parameter;
    }
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern nint FindWindow(string cls, string? text);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern nint FindWindowEx(nint parent, nint prev, string cls, string? text);
    [DllImport("user32.dll")] static extern bool GetWindowRect(nint handle, out Bounds rect);
    [DllImport("user32.dll")] static extern bool IsWindowVisible(nint handle);
    [DllImport("user32.dll")] static extern nint GetForegroundWindow();
    [DllImport("user32.dll", CharSet=CharSet.Unicode)] static extern int GetClassName(nint window, System.Text.StringBuilder name, int max);
    static bool IsDesktop(nint window)
    {
        var name = new System.Text.StringBuilder(64);
        return GetClassName(window,name,name.Capacity)>0 && name.ToString() is "Progman" or "WorkerW";
    }
    [DllImport("user32.dll")] static extern uint GetDpiForWindow(nint handle);
    [DllImport("shell32.dll")] static extern nuint SHAppBarMessage(uint message, ref BarData data);
    [DllImport("user32.dll", EntryPoint="GetWindowLongW")] static extern int GetStyle(nint handle, int index);
    [DllImport("user32.dll", EntryPoint="SetWindowLongW")] static extern int SetStyle(nint handle, int index, int value);
    [DllImport("user32.dll")] static extern bool SetWindowPos(nint handle, nint next, int x, int y, int w, int h, uint flags);
    [DllImport("user32.dll")] static extern nint WindowFromPoint(Gdi.Point p);
    [DllImport("user32.dll")] static extern nint GetAncestor(nint handle, uint flag);

    readonly Border canvas = Box(null, Brushes.Transparent, 5);
    readonly DispatcherTimer poll = new(DispatcherPriority.Background) { Interval = TimeSpan.FromSeconds(1) };
    readonly DispatcherTimer animate = new(DispatcherPriority.Render) { Interval = TimeSpan.FromMilliseconds(50) };
    readonly System.Diagnostics.Stopwatch phase = new();
    TaskbarMark? writer;
    nint handle;
    bool checking, closed, suspended;
    long lastProbe, lastPass;
    Area? cached;
    (int minutes, bool running, int peers, bool dark)? rendered;
    int minutes, count;
    bool running, pinned;
    internal void Highlight(bool active)
    {
        pinned = active;
        UpdateTint();
    }
    void UpdateTint()
    {
        canvas.Background = pinned || canvas.IsMouseOver
            ? new SolidColorBrush(Color.FromArgb(rendered?.dark==true ? (byte)30 : (byte)98,255,255,255))
            : Brushes.Transparent;
    }
    internal int Samples { get; private set; }
    internal string State { get; private set; } = "starting";
    internal int CurrentFrame => writer?.PaintedFrame ?? 0;
    internal record struct Area(nint Bar, int Start, int End, int Top, int Bottom, int Dpi);
    internal readonly record struct Metrics(bool OnTop, int X, int Y, int Width, int Height, int GapStart, int GapEnd, int BarTop, int BarBottom, int Dpi);
    internal Metrics MeasureStrip()
    {
        if (!IsVisible || cached is not Area a || !GetWindowRect(handle,out var b)) return default;
        bool Visible(int x) => GetAncestor(WindowFromPoint(new Gdi.Point(x,(b.Top+b.Bottom)/2)),2)==handle;
        return new(Visible((b.Left+b.Right)/2) && Visible(b.Left+8) && Visible(b.Right-8),
            b.Left,b.Top,b.Right-b.Left,b.Bottom-b.Top,a.Start,a.End,a.Top,a.Bottom,a.Dpi);
    }

    internal TaskbarStrip(Action click)
    {
        Title = "StudyMeter 공부 시간";
        WindowStyle = WindowStyle.None;
        ShowInTaskbar = false; ShowActivated = false; Focusable = false;
        ResizeMode = ResizeMode.NoResize; AllowsTransparency = true;
        WindowStartupLocation = WindowStartupLocation.Manual;
        // Keep the spaces between glyphs clickable on a layered HWND.
        Background = new SolidColorBrush(Color.FromArgb(1,0,0,0));
        Width = 130; Height = 38;
        UseLayoutRounding = true;
        // The window is not owned by the main window. Minimizing StudyMeter
        // must not minimize this label or transfer foreground input to it.
        Content = canvas;
        canvas.Cursor = Cursors.Hand;
        canvas.MouseEnter += (_,_) => UpdateTint();
        canvas.MouseLeave += (_,_) => UpdateTint();
        canvas.MouseLeftButtonUp += (_,e) => { e.Handled=true; click(); };
        canvas.MouseRightButtonUp += (_,e) => { e.Handled=true; enabledMenu?.Invoke(); };
        SourceInitialized += (_,_) =>
        {
            handle = new WindowInteropHelper(this).Handle;
            SetStyle(handle, -20, GetStyle(handle,-20) | 0x08000000 | 0x80); // NOACTIVATE | TOOLWINDOW
            HwndSource.FromHwnd(handle)?.AddHook(NoActivate);
        };
        Closed += (_,_) => { closed = true; poll.Stop(); animate.Stop(); phase.Stop(); };
        poll.Tick += (_,_) => Locate();
        animate.Tick += (_,_) => {
            if (writer == null || !IsVisible || !Motion || suspended) { animate.Stop(); return; }
            writer.Frame = (int)(phase.ElapsedMilliseconds / 50 % TaskbarMark.Frames);
            Samples++;
        };
    }
    internal Action? enabledMenu;
    static nint NoActivate(nint h, int message, nint w, nint l, ref bool handled)
    {
        if (message != 0x21) return 0; // WM_MOUSEACTIVATE
        handled = true; return 3;
    }
    internal void Set(int time, bool on, int peers, bool sleep)
    {
        if (closed) return;
        bool changed = suspended != sleep || count != peers || minutes != time || on != running;
        suspended = sleep; count = peers; minutes = time; running = on;
        if (!poll.IsEnabled) { poll.Start(); Dispatcher.InvokeAsync(Locate); }
        else if (changed) Dispatcher.InvokeAsync(Locate);
    }
    void Suppress(string reason)
    {
        State = reason;
        if (IsVisible) Hide();
        animate.Stop(); phase.Reset();
    }
    // Cache only coordinates. Read bounding boxes on a worker, never names,
    // accessible text or process contents. Win11 XAML buttons need not be HWNDs.
    static Area? ReadGap(nint bar, Bounds rect, int end, int dpi)
    {
        int start = rect.Left;
        var request = new CacheRequest { AutomationElementMode = AutomationElementMode.None };
        request.Add(AutomationElement.BoundingRectangleProperty);
        request.Add(AutomationElement.ClassNameProperty);
        request.Add(AutomationElement.ControlTypeProperty);
        var root = AutomationElement.FromHandle(bar);
        using var cache = request.Activate();
        var elements = root.FindAll(TreeScope.Descendants, System.Windows.Automation.Condition.TrueCondition);
        var buttons = new List<Rect>();
        foreach (AutomationElement item in elements)
        {
            var r = item.Cached.BoundingRectangle;
            if (r.IsEmpty || r.Width < 2 || r.Height < 2 || r.Top >= rect.Bottom || r.Bottom <= rect.Top ||
                r.Left < rect.Left || r.Right > rect.Right + 1 || r.Width > (rect.Right - rect.Left)*.8) continue;
            var cls = item.Cached.ClassName ?? "";
            if (cls.StartsWith("SystemTray.", StringComparison.Ordinal) || cls == "TrayNotifyWnd")
            {
                if (r.Left > (rect.Left + rect.Right)/2) end = Math.Min(end,(int)r.Left);
                continue;
            }
            if (item.Cached.ControlType == ControlType.Button || item.Cached.ControlType == ControlType.ListItem ||
                item.Cached.ControlType == ControlType.MenuItem || cls.Contains("TaskListButton", StringComparison.Ordinal))
                buttons.Add(r);
        }
        if (end == rect.Right || end <= rect.Left || buttons.Count == 0) return null;
        foreach (var r in buttons)
            if (r.Left < end - 1) start = Math.Max(start,(int)Math.Ceiling(r.Right));
        if (start == rect.Left) return null;
        return new(bar,start,end,rect.Top,rect.Bottom,dpi);
    }
    internal static Gdi.Rectangle Layout(Area area, double width)
    {
        double scale = area.Dpi / 96d;
        int gap = (int)Math.Ceiling(7*scale);
        int w = (int)Math.Ceiling((width+16)*scale), h = Math.Min(area.Bottom-area.Top-2,(int)Math.Round(39*scale));
        if (area.End-area.Start < w+2*gap || h < 19 * scale) return Gdi.Rectangle.Empty;
        return new(area.End-gap-w,(area.Top+area.Bottom-h)/2,w,h);
    }
    async void Locate()
    {
        if (closed) return;
        try
        {
            if (suspended) { Suppress("sleep"); return; }
            var bar = FindWindow("Shell_TrayWnd",null);
            var data = new BarData { Size=(uint)Marshal.SizeOf<BarData>() };
            if (bar==0 || !IsWindowVisible(bar) || !GetWindowRect(bar,out var b))
            { Suppress("shell unavailable"); return; }
            if ((SHAppBarMessage(4,ref data)&1)!=0) { Suppress("auto-hide"); return; }
            if (b.Bottom-b.Top < 20 || b.Right-b.Left < b.Bottom-b.Top) { Suppress("vertical or hidden"); return; }
            var fg=GetForegroundWindow();
            if (fg!=bar && fg!=handle && !IsDesktop(fg) && GetWindowRect(fg,out var f))
            {
                var screen = Forms.Screen.FromHandle(bar).Bounds;
                if (f.Left<=screen.Left && f.Right>=screen.Right && f.Top<=screen.Top && f.Bottom>=screen.Bottom)
                { Suppress("full screen"); return; }
            }
            var tray = FindWindowEx(bar,0,"TrayNotifyWnd",null);
            int end = tray!=0 && GetWindowRect(tray,out var t) && t.Left>b.Left ? t.Left : b.Right;
            int dpi = (int)GetDpiForWindow(bar);
            if (dpi<48) dpi=96;
            if (cached is Area old && (bar != old.Bar || old.Top != b.Top || old.Bottom != b.Bottom || end < old.End || old.Dpi != dpi))
            { Suppress("repositioning"); cached=null; }
            long now=Environment.TickCount64;
            if (!checking && (cached==null || now-lastProbe>=3000))
            {
                lastProbe=now; checking=true;
                try
                {
                    var fresh=await Task.Run(()=>ReadGap(bar,b,end,dpi));
                    if (closed || suspended) return;
                    if (Environment.TickCount64-now>3000) { cached=null; Suppress("layout expired"); return; }
                    cached=fresh;
                    lastPass=Environment.TickCount64;
                }
                finally { checking=false; }
                if (closed || suspended) return;
                if (cached==null) { Suppress("gap unavailable"); return; }
                // Reevaluate shell, foreground window and DPI after the asynchronous read.
                lastProbe=lastPass;
                _ = Dispatcher.InvokeAsync(Locate);
                return;
            }
            if (cached is not Area a || now-lastPass>6000) { Suppress("waiting for layout"); return; }
            bool dark = Registry.GetValue(@"HKEY_CURRENT_USER\Software\Microsoft\Windows\CurrentVersion\Themes\Personalize","SystemUsesLightTheme",1) is 0;
            if (rendered != (minutes,running,count,dark))
            {
                bool changingPeers = rendered is { } previous && previous.peers!=count;
                rendered=(minutes,running,count,dark);
                UpdateTint();
                var label = TaskbarMark.Label(minutes,running,count,dark,out writer);
                label.Measure(new Size(double.PositiveInfinity,32)); label.HorizontalAlignment=HorizontalAlignment.Center;
                canvas.Child=label;
                if (changingPeers && count>0)
                {
                    Fade(label.Children[3],.20);
                    if (writer!=null) Fade(writer,.20);
                }
                AutomationProperties.SetName(canvas,Duration(minutes)+(count>0 ? $" · 멤버 {count}명 공부 중":""));
            }
            var bounds=Layout(a,((StackPanel)canvas.Child).DesiredSize.Width);
            if (bounds.IsEmpty) { Suppress("no room"); return; }
            if (IsVisible && WindowState==WindowState.Minimized) WindowState=WindowState.Normal;
            if (!IsVisible)
            {
                Left = bounds.Left*96d/dpi; Top = bounds.Top*96d/dpi; Width=bounds.Width*96d/dpi; Height=bounds.Height*96d/dpi;
                Show();
            }
            if (!SetWindowPos(handle,-1,bounds.X,bounds.Y,bounds.Width,bounds.Height,0x0010))
            { Suppress("placement denied"); return; }
            State="visible";
            bool play = count>0 && Motion;
            animate.IsEnabled = play;
            if (play) phase.Start();
            else { phase.Reset(); if (writer!=null) writer.Frame=0; }
        }
        catch (Exception e) when (e is System.ComponentModel.Win32Exception or COMException or
            ElementNotAvailableException or InvalidOperationException or UnauthorizedAccessException or
            ArgumentException or System.Security.SecurityException or IOException)
        { cached=null; Suppress("shell not ready"); }
    }
}
