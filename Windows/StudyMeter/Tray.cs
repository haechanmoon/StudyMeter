using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Threading;
using Forms = System.Windows.Forms;
using Gdi = System.Drawing;
using static StudyMeter.UI;

namespace StudyMeter;

internal sealed partial class Desk
{
    Forms.NotifyIcon? tray;
    TaskbarStrip? strip;
    Window? trayPanel;
    Gdi.Point trayAnchor;
    long trayDismissed;
    readonly List<Gdi.Icon> trayImages = [];
    readonly DispatcherTimer trayMotion = new(DispatcherPriority.Background) { Interval = TimeSpan.FromMilliseconds(180) };
    int trayMembers = -1, trayFrame;
    bool trayRunning;
    object? traySnapshot;
    Border? trayRoomHost, trayHeading;

    void SetupTray()
    {
        if (tray != null || demo || leaving) return;
        var menu = new Forms.ContextMenuStrip();
        menu.Items.Add("StudyMeter 열기", null, (_, _) => ShowFromTray());
        var toggle = menu.Items.Add("측정 시작", null, (_, _) => { if (Ready && !leaving) ToggleMeasurement(); });
        menu.Opening += (_, _) =>
        {
            toggle.Enabled = Ready;
            toggle.Text = prefs.Running ? "측정 정지" : "측정 시작";
        };
        menu.Items.Add(new Forms.ToolStripSeparator());
        menu.Items.Add("StudyMeter 종료", null, (_, _) => _ = Quit());
        tray = new Forms.NotifyIcon { ContextMenuStrip = menu };
        tray.MouseClick += (_, e) =>
        {
            if (e.Button == Forms.MouseButtons.Left && !leaving) OpenTray();
        };
        tray.BalloonTipClicked += (_, _) => ShowFromTray();
        trayMotion.Tick += TrayTick;
        UpdateTray();
        tray.Visible = true;
        strip = new TaskbarStrip(OpenTray) { enabledMenu = () => menu.Show(Forms.Cursor.Position) };
        strip.IsVisibleChanged += (_, _) => { if (!leaving) UpdateTray(); };
        UpdateTray();
    }

    void ShowFromTray()
    {
        HideTray();
        OpenDesk();
    }

    void HideTray() => trayPanel?.Hide();

    void OpenTray()
    {
        if (!Ready) { ShowFromTray(); return; }
        if (trayPanel?.IsVisible == true) { HideTray(); return; }
        // A second click on the notification area can deactivate the panel
        // just before the icon receives its corresponding click.
        if (Environment.TickCount64 - trayDismissed < 180) return;
        if (trayPanel == null)
        {
            var panel = trayPanel = new Window
            {
                Title = "StudyMeter",
                WindowStyle = WindowStyle.None,
                ResizeMode = ResizeMode.NoResize,
                ShowInTaskbar = false,
                Topmost = true,
                Width = 320,
                SizeToContent = SizeToContent.Height,
                AllowsTransparency = true,
                Background = Brushes.Transparent,
                WindowStartupLocation = WindowStartupLocation.Manual,
                UseLayoutRounding = true,
                FontFamily = Face
            };
            panel.IsVisibleChanged += (_, _) => strip?.Highlight(panel.IsVisible);
            panel.Deactivated += (_, _) =>
            {
                if (!leaving && panel.IsVisible) { trayDismissed = Environment.TickCount64; HideTray(); }
            };
            panel.PreviewKeyDown += (_, e) => { if (e.Key == Key.Escape)
                {
                    e.Handled = true;
                    if (choicePopup?.IsOpen == true) choicePopup.IsOpen=false;
                    else HideTray();
                } };
            panel.SizeChanged += (_, _) => { if (panel.IsVisible) PlaceTray(panel); };
        }
        if (demo) { trayPanel.Left = Left; trayPanel.Top = Top; trayPanel.ShowActivated = false; }
        else trayAnchor = Forms.Cursor.Position;
        traySnapshot = null;
        RefreshPanel();
        trayPanel.Show();
        PlaceTray(trayPanel);
        if (!demo) trayPanel.Activate();
    }

    // Screen and cursor coordinates are physical pixels. Keep the whole
    // panel on the same display as the click, including negative coordinates.
    void PlaceTray(Window panel)
    {
        if (demo) return;
        var hwnd = new WindowInteropHelper(panel).Handle;
        if (hwnd == 0 || !GetWindowRect(hwnd, out var bounds)) return;
        var area = Forms.Screen.FromPoint(trayAnchor).WorkingArea;
        var dpi = VisualTreeHelper.GetDpi(panel);
        double maxHeight = Math.Max(100, (area.Height - 16) / dpi.DpiScaleY);
        if (panel.MaxHeight != maxHeight) panel.MaxHeight = maxHeight;
        int w = bounds.Right - bounds.Left, h = bounds.Bottom - bounds.Top;
        int left = Math.Clamp(trayAnchor.X - w / 2, area.Left + 8, Math.Max(area.Left + 8, area.Right - w - 8));
        int anchorY = trayAnchor.Y < area.Top + area.Height / 2 ? trayAnchor.Y + 12 : trayAnchor.Y - h - 12;
        int top = Math.Clamp(anchorY, area.Top + 8, Math.Max(area.Top + 8, area.Bottom - h - 8));
        SetWindowPos(hwnd, 0, left, top, 0, 0, 0x0015); // no resize, z-order or activation change
    }

    [StructLayout(LayoutKind.Sequential)]
    struct TrayBounds { public int Left, Top, Right, Bottom; }
    [DllImport("user32")] static extern bool GetWindowRect(nint hwnd, out TrayBounds rect);
    [DllImport("user32")] static extern bool SetWindowPos(nint hwnd, nint after, int x, int y, int w, int h, uint flags);
    [DllImport("user32")] static extern bool DestroyIcon(nint icon);

    void UpdateTray()
    {
        if (leaving) return;
        if (trayPanel?.IsVisible == true) RefreshPanel();
        if (tray == null) return;
        int count = Roster.Count;
        if (count != trayMembers || prefs.Running != trayRunning)
        {
            trayMembers = count;
            trayRunning = prefs.Running;
            trayFrame = 0;
            var fresh = TrayImage(count, trayRunning, 0);
            tray.Icon = fresh;
            foreach (var image in trayImages) image.Dispose();
            trayImages.Clear();
            trayImages.Add(fresh);
        }
        if (Ready) strip?.Set(store.Day(StudyStore.Today).Minutes, prefs.Running, count, sensors?.DesktopSuspended == true);
        bool animate = strip?.IsVisible != true && count > 0 && Motion && sensors?.DesktopSuspended != true;
        trayMotion.IsEnabled = animate;
        if (!animate && trayFrame != 0) { trayFrame = 0; tray.Icon = trayImages[0]; }
        string hint = "StudyMeter  " + Duration(store.Day(StudyStore.Today).Minutes)
            + (prefs.Running ? "" : "  측정 꺼짐") + (count > 0 ? $"  멤버 {count}명 공부 중" : "");
        if (tray.Text != hint) tray.Text = hint;
    }

    void RefreshPanel()
    {
        if (trayPanel == null) return;
        // Don't steal hover, focus or scroll position on unchanged sensor ticks.
        var todayKey = StudyStore.Today;
        var snapshot = (CurrentStatus, prefs.Running, todayKey, store.Day(todayKey).Minutes,
            DateTimeOffset.UtcNow.ToUnixTimeSeconds() / 60);
        if (traySnapshot == null || trayHeading == null || trayHeading.Tag is not bool dark || dark != Dark
            || (Roster.Rooms.Count > 0) != (trayRoomHost != null))
            trayPanel.Content = Scroll(TrayPanel(live: true));
        else
        {
            if (!snapshot.Equals(traySnapshot)) trayHeading.Child = TraySummary();
            if (trayRoomHost != null) RefreshRows(trayRoomHost, true);
        }
        traySnapshot = snapshot;
    }

    void TrayTick(object? _, EventArgs e)
    {
        if (tray == null || leaving || trayMembers == 0 || !Motion || sensors?.DesktopSuspended == true)
        {
            trayMotion.Stop();
            return;
        }
        trayFrame = (trayFrame + 1) % 10;
        int index = trayFrame;
        if (index >= trayImages.Count) trayImages.Add(TrayImage(trayMembers, trayRunning, index));
        tray.Icon = trayImages[index];
    }

    // Windows reserves one square for a tray icon. The tooltip carries the
    // time; at 16 DIP the member count gets priority over the animated pen.
    internal static Gdi.Icon TrayImage(int count, bool running, int frame)
    {
        using var bmp = new Gdi.Bitmap(32, 32, Gdi.Imaging.PixelFormat.Format32bppArgb);
        using (var g = Gdi.Graphics.FromImage(bmp))
        {
            g.SmoothingMode = Gdi.Drawing2D.SmoothingMode.AntiAlias;
            using var white = new Gdi.SolidBrush(Gdi.Color.White);
            using var fill = new Gdi.SolidBrush(count > 0 ? Gdi.Color.FromArgb(7, 109, 77) :
                running ? Gdi.Color.FromArgb(80, 78, 227) : Gdi.Color.FromArgb(94, 95, 108));
            using var pen = new Gdi.Pen(white, 2.1f)
            {
                StartCap = Gdi.Drawing2D.LineCap.Round,
                EndCap = Gdi.Drawing2D.LineCap.Round
            };
            g.FillRoundedRectangle(fill, new Gdi.Rectangle(0, 0, 32, 32), new Gdi.Size(7, 7));
            if (count == 0)
            {
                using var book = new Gdi.Drawing2D.GraphicsPath();
                book.AddBezier(5, 8, 9, 7, 13, 7, 16, 10);
                book.AddBezier(16, 10, 19, 7, 23, 7, 27, 8);
                book.AddLine(27, 8, 27, 23);
                book.AddBezier(27, 23, 23, 22, 19, 22, 16, 25);
                book.AddBezier(16, 25, 13, 22, 9, 22, 5, 23);
                book.CloseFigure();
                if (running) g.FillPath(white, book); else g.DrawPath(pen, book);
                if (running) pen.Color = fill.Color;
                g.DrawLine(pen, 16, 10, 16, 24);
            }
            else
            {
                if (count < 10)
                {
                    // The elbow stays anchored while the writer leans over
                    // the desk and the pencil lifts to return to its origin.
                    float advance = frame <= 7 ? frame / 7f : (10 - frame) / 3f;
                    float lift = frame > 7 ? 1.8f : frame % 2 * .65f;
                    float hand = 10 + advance * 2.2f;
                    g.FillEllipse(white, 4.5f + advance, 6 + advance, 6.5f, 6.5f);
                    g.FillPie(white, 2, 14, 6, 15, 180, 180);
                    g.DrawLine(pen, 5, 16, 7.5f, 20);
                    g.DrawLine(pen, 7.5f, 20, hand, 20 - lift);
                    g.DrawLine(pen, hand - 1, 22 - lift, hand + 3, 16.5f - lift);
                    g.DrawLine(pen, 3, 25, 15, 25);
                }
                else
                {
                    float x = 5 + 2 * Math.Abs(frame - 5);
                    g.DrawLine(pen, x, 28, x + 12, 28);
                }
                using var text = new Gdi.Drawing2D.GraphicsPath();
                using var font = new Gdi.FontFamily("Segoe UI");
                using var format = Gdi.StringFormat.GenericTypographic;
                text.AddString(count.ToString(System.Globalization.CultureInfo.InvariantCulture), font,
                    (int)Gdi.FontStyle.Bold, 26, Gdi.Point.Empty, format);
                var bounds = text.GetBounds();
                float scale = Math.Min((count < 10 ? 12 : 27) / bounds.Width, 20 / bounds.Height);
                using var transform = new Gdi.Drawing2D.Matrix(scale, 0, 0, scale,
                    (count < 10 ? 23 : 16) - scale * (bounds.X + bounds.Width / 2), 15 - scale * (bounds.Y + bounds.Height / 2));
                text.Transform(transform);
                g.FillPath(white, text);
            }
        }
        // GetHicon transfers ownership; FromHandle does not. Give NotifyIcon
        // a managed clone and release the temporary native handle immediately.
        nint handle = bmp.GetHicon();
        try
        {
            using var borrowed = Gdi.Icon.FromHandle(handle);
            return (Gdi.Icon)borrowed.Clone();
        }
        finally { DestroyIcon(handle); }
    }

    void Notify(RoomPeer p)
    {
        var now = DateTimeOffset.UtcNow;
        if (leaving || tray == null || !Ready || !p.Studying ||
            !Roster.CanNotify(p.Id, prefs.Alerts.Contains(p.Id), currentStudy,
                prefs.LastAlert.TryGetValue(p.Id, out var last) ? last : null, now)) return;
        try { tray.ShowBalloonTip(5000, "StudyMeter", p.Name + "님이 공부를 시작했어요.", Forms.ToolTipIcon.None); }
        catch (System.ComponentModel.Win32Exception) { return; }
        prefs.LastAlert[p.Id] = now;
        Save();
    }

    void CloseTray()
    {
        trayMotion.Stop();
        trayMotion.Tick -= TrayTick;
        strip?.Close(); strip = null;
        trayPanel?.Close();
        trayPanel = null;
        trayRoomHost = trayHeading = null;
        if (tray != null)
        {
            tray.Visible = false;
            tray.ContextMenuStrip?.Dispose();
            tray.Dispose();
            tray = null;
        }
        foreach (var frame in trayImages) frame.Dispose();
        trayImages.Clear();
    }

    FrameworkElement TraySummary()
    {
        int minutes = store.Day(StudyStore.Today).Minutes;
        int remaining = Math.Max(0, 480 - minutes);
        bool sunday = StudyStore.Today.DayOfWeek == DayOfWeek.Sunday;
        var dot = Box(null, currentStudy ? Grass : store.Current == null || !prefs.Running ? Muted :
            store.Classify(store.Current) switch
            {
                StudyKind.Distract => Paint(0xc96010, 0xffb27b),
                StudyKind.Unclear => Accent,
                _ => Muted
            }, 4);
        dot.Width = dot.Height = 7;
        var status = Pair(dot, Txt(CurrentStatus, 12.5, false, currentStudy ? Grass : Muted), 6, true);
        status.HorizontalAlignment = HorizontalAlignment.Right;
        status.ToolTip = CurrentStatus;
        var heading = Pair(Txt("오늘 공부", 15, true), status, 12, true);
        var time = Row(minutes >= 60 ? Txt((minutes / 60).ToString(), 39, true) : null,
            minutes >= 60 ? Place(Txt("시간", 17, true), 4, 6, 7) : null,
            Txt((minutes % 60).ToString(), 39, true), Place(Txt("분", 17, true), 4, 6));
        var toggle = Box(Center(Sym(prefs.Running ? "\uE769" : "\uE768", 16, prefs.Running ? Ink : Brushes.White)),
            prefs.Running ? Pick : Strong, 19);
        toggle.Width = toggle.Height = 38;
        var control = Btn(toggle, () => ToggleMeasurement(), prefs.Running ? "측정 정지" : "측정 시작", null, 40, 0);
        control.IsEnabled = Ready;
        var target = sunday ? "일요일 자유 학습" : remaining == 0 ? "8시간 목표 달성" : Duration(remaining) + " 남음";
        var now = DateTimeOffset.UtcNow.ToOffset(TimeSpan.FromHours(9));
        var end = now.AddMinutes(remaining);
        bool nextDay = end.AddHours(-5).Date != now.AddHours(-5).Date;
        string forecast = sunday || remaining == 0 ? "" : nextDay ? "새벽 5시 초기화" :
            (end.Date == now.Date ? "" : "내일 ") + end.ToString("HH:mm", Korean) + " 예상";
        return Col(heading, Place(Pair(time, control), 0, 10, 0, 10),
            sunday ? null : Place(Meter(minutes / 480d, h: 5), 0, 0, 0, 10),
            Pair(Txt(target, 12.5, false, Muted), Txt(forecast, 12.5, false, nextDay ? Muted : Accent)));
    }
    FrameworkElement TrayPanel(bool live = false)
    {
        var heading = new Border { Child = TraySummary(), Tag = Dark };
        var rooms = Roster.Rooms.Count > 0 ? new Border { Child = RoomBoard(true) } : null;
        if (live) { trayRoomHost = rooms; trayHeading = heading; }
        var open = Btn(Row(Place(Sym("\uE8A7", 14, Muted), 0, 0, 7), Txt("전체 기록", 13, true, Muted)),
            ShowFromTray, "전체 기록", null, 30, 2);
        open.HorizontalAlignment = HorizontalAlignment.Left;
        var root = Col(heading,
            rooms != null ? Col(Rule(10), rooms) : null,
            Rule(10), Pair(open, IconBtn("\uE7E8", "StudyMeter 종료", () => _ = Quit(), 16)));
        var card = Card(root, 19);
        card.Width = 320;
        return card;
    }
}
