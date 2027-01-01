using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Input;
using System.Windows.Media.Animation;
using System.Windows.Media.Imaging;
using System.Windows.Controls.Primitives;
using static StudyMeter.UI;

namespace StudyMeter;

using System.Windows.Threading;
using System.Windows.Shell;
using System.IO;
using Forms = System.Windows.Forms;

internal sealed partial class Desk : Window
{
    readonly string folder;
    readonly Preferences prefs;
    readonly StudyStore store;
    readonly RoomClient? cloud;
    readonly bool demo;
    StudySensors? sensors;
    int visibleHour = HourIndex;
    readonly DispatcherTimer minuteTimer = new() { Interval = TimeSpan.FromSeconds(10) };
    readonly Grid shell = new();
    readonly Border sideSlot = new(), mainSlot = new();
    RoomState Roster => fixture ?? cloud?.State ?? RoomState.Empty;
    RoomState? fixture;
    double RailWidth => Math.Round(Math.Clamp(188 + (ActualWidth - 820) * .15, 188, 223));
    bool compact => ActualWidth - (railHidden ? 0 : RailWidth) < 733 || ActualHeight < (railHidden ? 716 : 676);
    bool railHidden, weekRanks, leaving, exited, backToWeek;
    int page;
    int? welcome;
    DateOnly day = StudyStore.Today, today = StudyStore.Today;
    DateOnly week = StudyStore.Monday(StudyStore.Today);
    StudyKind? filter = StudyKind.Study;
    int historyOffset;
    string? menuRoom;
    string? uiWarning;
    string? previousFrame;
    bool currentStudy => prefs.Running && store.Current is { } active && store.Classify(active) == StudyKind.Study;
    string CurrentStatus => !prefs.Running ? "측정 꺼짐" : store.Current is { } s ?
        StudyStore.DisplayName(s.App, s.Domain) + "  " + (currentStudy ? "공부 중" : KindLabel(store.Classify(s))) : "측정 대기 중";
    public bool Ready => prefs.Onboarded;
    public Desk(string folder, bool demo = false)
    {
        this.folder = folder; this.demo = demo;
        prefs = Preferences.Load(Path.Combine(folder, "settings.json"));
        if (demo) { prefs = new Preferences { Onboarded = true }; }
        if (!Ready) welcome = Math.Clamp(prefs.OnboardingStep, 0, 3);
        store = new StudyStore(Path.Combine(folder, "History"), Launcher.Protect, Launcher.Read);
        if (!demo)
        {
            try { cloud = Launcher.Connect(folder); } catch (RoomException ex) { uiWarning = ex.Message; }
            if (cloud != null)
            {
                cloud.Changed += () => Dispatcher.InvokeAsync(() => { if (!leaving) { ReconcileAlerts(); RefreshBoard(); UpdateTray(); } });
                cloud.StudyStarted += p => Dispatcher.InvokeAsync(() => Notify(p));
            }
            store.Promoted += p => Dispatcher.InvokeAsync(() => { if (!leaving && IsVisible && IsActive && welcome == null) Celebrate(p); });
        }
        Width = 1060; Height = 746; MinWidth = 820; MinHeight = 540;
        Title = "StudyMeter"; FontFamily = Face; WindowStartupLocation = WindowStartupLocation.CenterScreen;
        Icon = ApplicationIcon;
        UseLayoutRounding = true; SnapsToDevicePixels = true;
        WindowChrome.SetWindowChrome(this, new WindowChrome { CaptionHeight = 0, GlassFrameThickness = new Thickness(0), ResizeBorderThickness = new Thickness(6), UseAeroCaptionButtons = false, CornerRadius = new(0) });
        Content = shell;
        var resizing = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(110) };
        resizing.Tick += (_, _) => { resizing.Stop(); if (!leaving && IsVisible) Draw(); };
        SizeChanged += (_, _) => { if (!demo) { resizing.Stop(); resizing.Start(); } };
        StateChanged += (_, _) => { shell.Margin = new(WindowState == WindowState.Maximized ? 8 : 0); };
        Closing += (_, args) => { if (!leaving && !demo) { args.Cancel = true; Hide(); } };
        KeyDown += (_, e) =>
        {
            if (!Ready || welcome != null) return;
            if (Keyboard.Modifiers == (ModifierKeys.Control | ModifierKeys.Shift) && e.Key == Key.S)
            {
                if (!e.IsRepeat) ToggleMeasurement();
                e.Handled = true;
            }
            else if (Keyboard.Modifiers == ModifierKeys.Control)
            {
                if (e.Key is >= Key.D1 and <= Key.D3) Navigate((int)e.Key - (int)Key.D1);
                if (e.Key == Key.B) { railHidden = !railHidden; Draw(); }
                if (e.Key == Key.OemComma) Settings();
                if (e.Key is Key.OemOpenBrackets or Key.OemCloseBrackets)
                {
                    MoveDate(e.Key == Key.OemOpenBrackets ? -1 : 1);
                    e.Handled = true;
                }
            }
        };
        Draw();
    }
    public void Begin()
    {
        if (demo) return;
        SetupTray();
        sensors = new StudySensors(this)
        {
            CameraEnabled = prefs.Camera,
            CameraId = prefs.Device,
            OcrEnabled = prefs.Ocr,
            ShouldOcr = (app, id) => store.Classify(new StudySample(app, AppId: id)) == StudyKind.Unclear,
            LectureSite = store.LectureSite,
            AllowChatTitle = host => store.Classify(new StudySample("Google Chrome", host)) == StudyKind.Study
        };
        sensors.Changed += Observe;
        cloud?.Start();
        if (Ready && prefs.Running) sensors.Start();
        minuteTimer.Tick += (_, _) =>
        {
            var d = StudyStore.Today;
            if (d != today) { if (day == today) day = d; if (week == StudyStore.Monday(today)) week = StudyStore.Monday(d); today = d; ResetChartDetail(); Publish(); UpdateTray(); Draw(); }
            if (visibleHour != HourIndex) { visibleHour = HourIndex; if (IsVisible && welcome == null && day == d) DrawMain(true); }
            if (Dark != IsDark()) { Dark = IsDark(); Draw(); UpdateTray(); }
            if (prefs.AutoUpdate && Ready && DateTimeOffset.UtcNow - prefs.LastCheck > TimeSpan.FromHours(6)) _ = Update(false);
        };
        minuteTimer.Start();
        Publish(); UpdateTray(); Draw();
    }
    void Observe(StudySample? sample)
    {
        if (exited) return;
        store.Tick(sample); Publish(); UpdateTray();
        var d = store.Day(StudyStore.Today);
        string stamp = $"{d.Minutes}/{d.Unclear}/{d.Distract}/{d.Away}/{CurrentStatus}/{sensors?.Warning}/{store.Error}/{d.Activities.Count}";
        if (previousFrame != stamp)
        {
            previousFrame = stamp;
            if (IsVisible && welcome == null) RefreshMeasurements();
        }
    }
    void RefreshMeasurements()
    {
        RefreshBoard();
        DrawMain(keepHeader: true);
    }
    void Publish()
    {
        if (cloud == null) return;
        var d = StudyStore.Today;
        var stats = store.Day(d);
        if (stats.Unreadable) return;

        cloud.Publish(d.ToString("yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture), stats.Minutes,
            store.WeekMinutes(d), store.Complete ? store.Tier.Units : null,
            currentStudy, store.RunMinutes);
    }
    void Save()
    {
        if (demo) return;
        try { Launcher.Write(Path.Combine(folder, "settings.json"), System.Text.Json.JsonSerializer.SerializeToUtf8Bytes(prefs)); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { uiWarning = "설정을 저장할 수 없어요. 폴더 권한을 확인해 주세요."; }
    }
    void ToggleMeasurement(bool? start = null)
    {
        prefs.Running = start ?? !prefs.Running;
        Save();
        if (prefs.Running) sensors?.Start();
        else { sensors?.Stop(); store.Tick(null); store.Flush(); }
        Publish(); Draw(); UpdateTray();
    }
    public void OpenDesk()
    {
        if (leaving) return;
        if (!IsVisible) Show();
        if (WindowState == WindowState.Minimized) WindowState = WindowState.Normal;
        Activate(); Draw();
    }
    // Another program can still cancel a Windows sign-out. Keep the tray and
    // sensors alive until WPF actually exits.
    public void Checkpoint() { store.Flush(); Save(); }
    public void SaveExit()
    {
        if (exited) return;
        leaving = true; exited = true; minuteTimer.Stop();
        try
        {
            try { store.Tick(null); }
            finally { Checkpoint(); }
            Publish();
        }
        finally
        {
            try { sensors?.Dispose(); }
            finally { CloseTray(); }
        }
    }
    async Task Quit()
    {
        if (leaving) return;
        try
        {
            SaveExit();
            if (cloud != null)
            {
                try { await cloud.FlushAsync().WaitAsync(TimeSpan.FromSeconds(3)); } catch (Exception) { }
                try { await cloud.DisposeAsync().AsTask().WaitAsync(TimeSpan.FromSeconds(1)); } catch (Exception) { }
            }
        }
        finally
        {
            // A failing tray/sensor cleanup must not leave an invisible process
            // holding the single-instance mutex after an explicit Quit.
            await Dispatcher.InvokeAsync(() => Application.Current.Shutdown());
        }
    }
    void Navigate(int index)
    {
        ResetChartDetail();
        page = index; backToWeek = false; historyOffset = 0; day = StudyStore.Today; week = StudyStore.Monday(day); filter = StudyKind.Study;
        Draw(); Fade(mainSlot);
    }
    void Draw()
    {
        if (leaving) return;
        Background = shell.Background = Paper;
        shell.Children.Clear(); shell.ColumnDefinitions.Clear();
        bool side = !railHidden && welcome == null;
        shell.ColumnDefinitions.Add(new() { Width = new(side ? RailWidth : 0) });
        shell.ColumnDefinitions.Add(new() { Width = new(1, GridUnitType.Star) });
        if (side) { DrawSide(); shell.Children.Add(sideSlot); }
        DrawMain(); Grid.SetColumn(mainSlot, 1); shell.Children.Add(mainSlot);
    }
    void DrawMain(bool keepHeader = false)
    {
        if (keepHeader && choicePopup?.IsOpen == true) { redrawAfterChoice = true; return; }
        if (keepHeader && DeferActivityRefresh()) return;
        // The retained calendar must never keep the previous page attached.
        if (heatSlot != null) { heatSlot.Child = null; heatSlot = null; }
        if (welcome is int step)
        {
            mainSlot.Child = Welcome(step);
            return;
        }
        // When collapsed the profile popup belongs to the header. Replacing
        // that header on a sensor tick also unloads the popup anchor.
        DockPanel grid;
        if (keepHeader && mainSlot.Child is DockPanel current && current.Children.Count > 0)
        {
            grid = current;
            grid.Children.RemoveRange(1, grid.Children.Count - 1);
        }
        else
        {
            grid = new DockPanel();
            var head = TitleBar(); DockPanel.SetDock(head, Dock.Top); grid.Children.Add(head);
        }
        if ((uiWarning ?? store.Error ?? sensors?.Warning ?? Roster.Error) is string warning)
        {
            var note = Pair(Txt(warning, 12, false, Muted, true), Link("설정", Settings), 6);
            Place(note, compact ? 20 : 34, 0, 24, 3); DockPanel.SetDock(note, Dock.Top); grid.Children.Add(note);
        }
        var content = page == 0 ? TodayPage() : page == 1 ? History() : Weekly();
        grid.Children.Add(Place(content, compact ? 26 : 34, 0, compact ? 26 : 34, compact ? 18 : 30));
        if (mainSlot.Child != grid) mainSlot.Child = grid;
    }
    // Room sync should never unload the active profile button. Doing that
    // closes its popup even when the user explicitly pinned it.
    Border? roomHost, profileHost;
    (string name, long units, bool complete) profileKey;
    (string, long, bool) ProfileKey() => (ProfileName, store.Tier.Units, store.Complete);
    void RefreshBoard()
    {
        if (welcome != null || leaving || profileHost == null) return;
        var next = ProfileKey();
        if (next != profileKey && profileHost.Child is Button b && b.Tag is Popup { IsOpen: false } && !b.IsMouseOver && !b.IsKeyboardFocusWithin)
        {
            profileKey = next;
            profileHost.Child = Profile();
        }
        if (!railHidden && roomHost != null) RefreshRows(roomHost, false);
    }
    Border ProfileArea()
    {
        profileKey = ProfileKey();
        return profileHost = new Border { Child = Profile() };
    }
    void DrawSide()
    {
        if (welcome != null || leaving || railHidden) return;
        var rail = new DockPanel();
        var hide = IconBtn("\uE700", "접기 (Ctrl+B)", () => { railHidden = true; Draw(); });
        hide.HorizontalAlignment = HorizontalAlignment.Right;
        var bar = Box(hide); bar.Height = compact ? 50 : 60; DragSurface(bar);
        var menu = Col(bar);
        string[] labels = ["오늘", "일별 기록", "주간 통계"], codes = ["\uE916", "\uE787", "\uE9D2"];
        for (int i = 0; i < 3; i++)
        {
            int index = i;
            menu.Children.Add(Place(Btn(Row(Sym(codes[i], compact ? 14.5 : 15.5, page == i ? Paint(0x4b48cd, 0xb4b4ff) : Paint(0x414247, 0xcdced4)), Place(Txt(labels[i], compact ? 13.5 : 14.5, page == i, Paint(0x252529, 0xeeeeef)), 16)), () => Navigate(index), labels[i],
                page == i ? Pick : null, compact ? 34 : 38, 8, true), 0, 0, 0, 3));
        }
        DockPanel.SetDock(menu, Dock.Top); rail.Children.Add(menu);
        var bottom = Col(Rule(7), Pair(ProfileArea(), IconBtn("\uE713", "설정", Settings, 16), 4));
        DockPanel.SetDock(bottom, Dock.Bottom); rail.Children.Add(bottom);
        roomHost = new Border { Child = RoomBoard(false) };
        rail.Children.Add(Place(roomHost, 3, compact ? 9 : 15, 3));
        sideSlot.Child = Box(Place(rail, compact ? 8 : 13, 0, compact ? 8 : 13, 13), Rail, 0);
    }
    void Zoom() => WindowState = WindowState == WindowState.Maximized ? WindowState.Normal : WindowState.Maximized;
    void DragSurface(FrameworkElement bar)
    {
        Point? origin = null;
        void EndPress()
        {
            origin = null;
            if (bar.IsMouseCaptured) bar.ReleaseMouseCapture();
        }
        // ButtonBase handles its own presses before they bubble here.
        bar.MouseLeftButtonDown += (_, e) =>
        {
            if (e.Source is ButtonBase) return;
            e.Handled = true;
            EndPress();
            if (e.ClickCount == 2) { Zoom(); return; }
            if (e.LeftButton == MouseButtonState.Pressed && bar.CaptureMouse())
                origin = e.GetPosition(bar);
        };
        bar.MouseMove += (_, e) =>
        {
            if (origin is not Point start) return;
            if (!bar.IsMouseCaptured || e.LeftButton != MouseButtonState.Pressed) { EndPress(); return; }
            var delta = e.GetPosition(bar) - start;
            if (Math.Abs(delta.X) < SystemParameters.MinimumHorizontalDragDistance &&
                Math.Abs(delta.Y) < SystemParameters.MinimumVerticalDragDistance) return;
            EndPress();
            // Hand off to the native move loop only after a deliberate drag.
            if (Mouse.LeftButton == MouseButtonState.Pressed && bar.IsLoaded && IsVisible) DragMove();
        };
        bar.MouseLeftButtonUp += (_, _) => EndPress();
        bar.LostMouseCapture += (_, _) => origin = null;
        bar.Unloaded += (_, _) => EndPress();
    }
    FrameworkElement WindowButtons() => Row(IconBtn("\uE921", "최소화", () => WindowState = WindowState.Minimized, 12),
        IconBtn(WindowState == WindowState.Maximized ? "\uE923" : "\uE922", "창 크기", Zoom, 12), IconBtn("\uE8BB", "트레이로 닫기", Hide, 12));
    void MoveDate(int shift)
    {
        DateOnly min = new(2000, 1, 3);
        if (page == 2)
        {
            var now = StudyStore.Monday(today);
            var newWeek = shift == 0 ? now : week.AddDays(7 * shift);
            if (newWeek < min || newWeek > now) return;
            ResetChartDetail(); week = newWeek;
        }
        else
        {
            var newDay = shift == 0 ? today : day.AddDays(shift);
            if (newDay < min || newDay > today) return;
            ResetChartDetail(); day = newDay;
            if (page == 0 && day != today) page = 1;
            ShowHeatDate();
        }
        Draw();
    }
    FrameworkElement TitleBar()
    {
        var title = Row(railHidden ? Place(IconBtn("\uE700", "사이드바", () => { railHidden = false; Draw(); }), 0, 0, 12) : null,
            Txt(new[] { "오늘", "일별 기록", "주간 통계" }[page], compact ? 18 : 20, true),
            backToWeek ? Place(Link("‹ 주간 통계로", () => { page = 2; backToWeek = false; Draw(); }), 12) : null);
        var text = page == 2 ? SpanText(week, week.AddDays(6)) : FullDate(day);
        bool current = page == 2 ? week >= StudyStore.Monday(StudyStore.Today) : day >= StudyStore.Today;
        var next = IconBtn("\uE76C", "다음", () => MoveDate(1), 12); next.IsEnabled = !current;
        var date = Btn(Txt(text, 14, true), PickDate, "날짜 찾기");
        var dbl = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(Forms.SystemInformation.DoubleClickTime) };
        date.Unloaded += (_, _) => dbl.Stop();
        dbl.Tick += (_, _) => { dbl.Stop(); if (date.IsVisible && IsActive) PickDate(); };
        date.PreviewMouseLeftButtonDown += (_, e) => { e.Handled = true; if (e.ClickCount >= 2) { dbl.Stop(); Zoom(); } else dbl.Start(); };
        var picker = Btn(Row(Sym("\uE787", 13, Muted), Place(Txt("날짜 찾기", 13, true, Muted), 6)), PickDate, "날짜 찾기");
        UIElement controls = page == 1 ? picker : Row(!current ? Link(page == 2 ? "이번 주" : "오늘", () => MoveDate(0)) : null, IconBtn("\uE76B", "이전", () => MoveDate(-1), 12), date, next);
        var right = Row(controls,
            railHidden ? ProfileArea() : null, railHidden ? IconBtn("\uE713", "설정", Settings) : null, Place(WindowButtons(), 14));
        var bar = Box(Place(Pair(title, right), compact ? 26 : 34, 0, 10)); bar.Height = compact ? 54 : 64; DragSurface(bar); return bar;
    }
    void PickDate()
    {
        var picker = new Calendar
        {
            SelectionMode = CalendarSelectionMode.SingleDate,
            DisplayDateStart = new DateTime(2000, 1, 3),
            SelectedDate = (page == 2 ? week : day).ToDateTime(TimeOnly.MinValue),
            DisplayDateEnd = StudyStore.Today.ToDateTime(TimeOnly.MinValue)
        };
        picker.DisplayDate = picker.SelectedDate!.Value;
        var w = Dialog("날짜 찾기", 322);
        picker.SelectedDatesChanged += (_, _) =>
        {
            if (picker.SelectedDate is DateTime d && d.Year > 1)
            {
                ResetChartDetail();
                if (page == 2) week = StudyStore.Monday(DateOnly.FromDateTime(d)); else { day = DateOnly.FromDateTime(d); if (page == 0 && day != today) page = 1; ShowHeatDate(); }
                w.Close(); Draw();
            }
        };
        w.Content = Box(picker, Brushes.White, 0, 12); w.ShowDialog();
    }
}
