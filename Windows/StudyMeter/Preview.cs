using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Input;
using System.Windows.Media.Animation;
using System.Windows.Media.Imaging;
using System.Windows.Controls.Primitives;
using static StudyMeter.UI;

namespace StudyMeter;

// The Windows runner exercises real WPF views with isolated sample data.
// This path never starts acquisition, contacts a room or opens the user's history.
internal sealed partial class Desk
{
    internal static int CheckUI(string folder)
    {
        var scratch = Directory.CreateTempSubdirectory("StudyMeter-check-");
        Directory.CreateDirectory(folder);
        try
        {
            System.Windows.Media.RenderOptions.ProcessRenderMode = System.Windows.Interop.RenderMode.SoftwareOnly;
            if (!PresenceProbe.CheckUpperBodyModel())
                throw new InvalidOperationException("Upper body detection model or runtime unavailable");
            Console.WriteLine("PASS offline presence runtime, negative image and silhouette rules");
            SensorChecks.Run(); SensorChecks.CheckChatNavigation(); OfflineOcr.Verify(); Console.WriteLine("PASS local OCR, Korean + English bitmap recognition");
            var window = new Desk(scratch.FullName, true);
            window.ShowInTaskbar = false;
            window.WindowStartupLocation = WindowStartupLocation.Manual;
            window.Left = -10000;
            window.Show();
            window.Exercise(folder);
            window.Close();
            File.WriteAllText(Path.Combine(folder, "PASS.txt"), "WPF, protected local history, sensor rules, tray, navigation and room views passed.");
            return 0;
        }
        catch (Exception e)
        {
            File.WriteAllText(Path.Combine(folder, "failure.txt"), e.ToString()); return 1;
        }
        finally { scratch.Delete(true); }
    }
    void Exercise(string destination)
    {
        void Require(bool value, string check) { if (!value) throw new InvalidOperationException(check); }
        void Shot(string name, FrameworkElement? element = null, int width = 0, int height = 0)
        {
            var target = element ?? shell;
            if (element != null)
            {
                element.Measure(new Size(width, height > 0 ? height : double.PositiveInfinity));
                if (height == 0) height = (int)Math.Ceiling(element.DesiredSize.Height);
                element.Arrange(new Rect(0, 0, width, height));
            }
            target.UpdateLayout();
            int x = (int)Math.Ceiling(target.ActualWidth), y = (int)Math.Ceiling(target.ActualHeight);
            Require(x > 100 && y > 50 && x < 4000 && y < 5000, name);
            var b = new RenderTargetBitmap(x, y, 96, 96, PixelFormats.Pbgra32);
            b.Render(target);
            var png = new PngBitmapEncoder(); png.Frames.Add(BitmapFrame.Create(b));
            using var dest = File.Create(Path.Combine(destination, name + ".png")); png.Save(dest);
            Require(dest.Length > 900, "empty screen " + name);
        }
        Require(Icon is BitmapFrame { PixelWidth: >= 256 }, "high resolution icon");
        Dark = false;
        Draw(); Shot("empty");
        for (int i = 0; i < 4; i++) { welcome = i; Draw(); Shot($"intro-{i + 1}"); }
        welcome = null;
        void Click(string name)
        {
            UpdateLayout();
            Button? Find(DependencyObject d)
            {
                if (d is Button b && System.Windows.Automation.AutomationProperties.GetName(b) == name) return b;
                for (int i = 0; i < VisualTreeHelper.GetChildrenCount(d); i++)
                {
                    var hit = Find(VisualTreeHelper.GetChild(d, i));
                    if (hit != null) return hit;
                }
                return null;
            }
            var target = Find(shell) ?? throw new Exception("Missing UI " + name);
            Require(target.IsEnabled, "Inactive control " + name);
            target.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        }
        prefs.Onboarded = false; welcome = 0; Draw();
        Click("건너뛰기"); Require(welcome == 3 && !prefs.Running, "skip without starting");
        Click("이전"); Click("이전"); Click("이전"); Require(welcome == 0, "return to introduction");
        Click("시작하기"); Require(welcome == 1 && prefs.OnboardingStep == 1, "permission step");
        Click("계속하기"); Require(welcome == 2 && !prefs.Camera && !prefs.Ocr, "private by default");
        Click("계속하기"); Require(welcome == 3 && !prefs.Running, "confirmation step");
        Click("측정 시작");
        Require(Ready && prefs.Running && welcome == null, "setup");
        Click("측정 정지"); Require(!prefs.Running, "pause");
        Click("주간 통계"); Click("이전"); Click("이번 주");
        Require(week == StudyStore.Monday(today) && page == 2, "weekly rewind");
        Click("일별 기록"); Click("이전"); Click("다음"); Require(day == today && page == 1, "daily rewind"); Navigate(0);
        Click("상세 보기  ›"); Require(chartExpanded, "expand plot"); Click("접기  ⌃");
        Require(!chartExpanded && day == today, "return");
        mainSlot.BeginAnimation(UIElement.OpacityProperty, null);
        var sessions = new StudySample[]{new("ChatGPT",ChatTitle:"트랜잭션 격리 수준"),new("Google Chrome","codetree.ai"),
            new("Windows Terminal"),new("Google Chrome","uricpa.com"),new("Google Chrome","github.com"),
            new("ChatGPT", ChatTitle:"재고 캐시 업데이트")};
        for (int offset = 6; offset >= 0; offset--)
        {
            DateOnly date = today.AddDays(-offset);
            var start = new DateTimeOffset(date.ToDateTime(new TimeOnly(offset % 2 == 1 ? 8 : 10, 15)), TimeSpan.FromHours(9));
            var end = offset == 0 ? 318 : offset % 2 == 1 ? 486 : 188;
            for (int i = 0; i <= end * 4; i++)
            {
                var when = start.AddSeconds(15 * i);
                store.Tick(i == end * 4 ? null : sessions[Math.Min(sessions.Length - 1, i * sessions.Length / (end * 4))], when, when.ToUnixTimeMilliseconds());
            }
        }
        var stats = store.Day(today);
        Require(stats.Chats.Count == 2 && stats.Minutes >= 100, "Chat time by title");
        store.Flush();
        // Continue with visual checks even when this test host has no user
        // protection provider. The final status must still fail in that case.
        string? storageIssue = store.Complete ? null : "sample history could not be saved";
        try
        {
            byte[] sample = [20, 5, 12, 8];
            var sealedSample = Launcher.Protect(sample);
            if (!Launcher.Read(sealedSample).SequenceEqual(sample))
                storageIssue = "user protection round trip";
        }
        catch (Exception err) { storageIssue = $"user protection unavailable ({err.GetType().Name}, {err.HResult:X8})"; }
        using (var reopened = new StudyStore(Path.Combine(folder, "History"), Launcher.Protect, Launcher.Read))
        {
            var saved = reopened.Day(today);
            if (saved.Unreadable || saved.StudyMs != stats.StudyMs) storageIssue ??= "reopening the saved day";
            if (!saved.Chats.SequenceEqual(stats.Chats))
                storageIssue ??= store.Error != null ? "title protection on write" :
                    reopened.Error != null ? "title protection on read" : "protected title totals";
        }
        var peers = new RoomPeer[]{
            new("a","하린",376,1865,719_567_000,"study",35,DateTimeOffset.UtcNow),
            new("b","유진",254,1504,108_000_000,"rest",null,DateTimeOffset.UtcNow),
            new("c","지우",130,1222,423_000_000,"study",24,DateTimeOffset.UtcNow)};
        fixture = new RoomState("민서", "my", [new("1","아침 스터디","my",["my","a","b","c"],true),
            new("2","알고리즘","c",["my","a","c"],false),new("3","자격증","b",["my","b"],true)], peers);
        Require(Roster.Count == 2 && Roster.InRoom("3").Count == 1, "unique members");
        prefs.Running = true;
        store.Tick(sessions[0]);
        foreach (int count in new[] { 0, 1, 9, 10, 22 }) for (int i = 0; i < 3; i++)
        {
            using var icon = TrayImage(count, true, i);
            Require(icon.Handle != 0, "tray");
        }
        foreach (bool dark in new[] { false, true })
        {
            Dark = dark;
            string theme = dark ? "dark" : "light";
            foreach (var size in new[] { (1060, 746), (820, 540), (1366, 868) })
            {
                Width = size.Item1; Height = size.Item2; UpdateLayout();
                for (page = 0; page < 3; page++)
                {
                    Draw(); Shot($"{theme}-{size.Item1}-{page}");
                }
            }
            page = 0;
            chartExpanded = true; Draw(); Shot(theme + "-expanded"); chartExpanded = false;
            foreach (var r in fixture.Rooms)
            {
                SelectRoom(r.Id, true); SelectRoom(r.Id, false);
                Require(menuRoom == r.Id && prefs.Room == r.Id, "room selection");
                weekRanks = !weekRanks; Draw(); UpdateLayout();
            }
            SelectRoom(null, true); SelectRoom("1", false);
            Shot(theme + "-tray", TrayPanel(), 320);
            Shot(theme + "-tier", TierView(), 212);
            Shot(theme + "-settings", SettingsView(this), 500);
            Shot(theme + "-alerts", RoomPreferencesView(this), 448);
            Shot(theme + "-rules", Box(SitesView(this), Paper, 0, 22), 524);
            Shot(theme + "-minutes", Box(MinuteView(day), Paper, 0, 22), 766);
            Shot(theme + "-edit", ActivityEditorPreview(day, stats.Activities.First(a => !a.IsChat)), 330);
            Shot(theme + "-create", Box(RoomFormView(this, false), Paper, 0, 24), 414);
            Shot(theme + "-join", Box(RoomFormView(this, true), Paper, 0, 24), 414);
        }
        railHidden = false; weekRanks = false; page = 0; Draw(); UpdateLayout();
        var motionFolder = Directory.CreateDirectory(Path.Combine(destination, "motion")).FullName;
        var scrolling = Scroll(new Border { Height = 900 }, 140);
        scrolling.Measure(new Size(280, 140));
        scrolling.Arrange(new Rect(0, 0, 280, 140));
        scrolling.UpdateLayout();
        scrolling.ScrollToVerticalOffset(80);
        scrolling.UpdateLayout();
        var bar = scrolling.Template.FindName("PART_VerticalScrollBar", scrolling) as ScrollBar;
        Require(scrolling.VerticalOffset > 0 && bar?.Track?.Thumb != null, "scroll and drag thumb");
        CheckProfileMotion(motionFolder);
        CheckRoomMotion(motionFolder);
        CheckCharts(name => Shot(name));
        CheckWindowsControls((name, element, width) => Shot(name, element, width));
        CheckActivityUI((name, element, width) => Shot(name, element, width));
        var costs = new List<double>();
        List<double>[] pages = [[], [], []];
        for (int i = 0; i < 100; i++)
        {
            var clock = System.Diagnostics.Stopwatch.StartNew();
            railHidden = i % 2 == 0; page = i % 3; Draw(); UpdateLayout();
            costs.Add(clock.Elapsed.TotalMilliseconds);
            pages[page].Add(costs[^1]);
            Require(shell.Children.Count == (railHidden ? 1 : 2), "sidebar switch");
        }
        costs.Sort();
        string LayoutTiming(int index, string name)
        {
            var times = pages[index];
            times.Sort();
            return FormattableString.Invariant($"{name} ({times.Count} samples, ms): median {times[(times.Count-1)/2]:0.0}, p95 {times[(int)Math.Ceiling(times.Count*.95)-1]:0.0}, peak {times[^1]:0.0}");
        }

        page = 1; day = today; historyOffset = 0; railHidden = false; Draw(); UpdateLayout();
        var calendar = heatCalendars[0]!;
        var yesterday = calendar.Cells.Single(c => c.Date == today.AddDays(-1));
        var current = calendar.Cells.Single(c => c.Date == today);
        Require(current.Tile.IsTabStop && !yesterday.Tile.IsTabStop, "today selectable");
        yesterday.Tile.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        UpdateLayout();
        Require(day == yesterday.Date && heatSlot?.Child == calendar.Grid &&
            !current.Tile.IsTabStop && yesterday.Tile.IsTabStop && yesterday.Mark.BorderThickness.Left == 1 &&
            current.Mark.BorderThickness.Left == 0, "cached calendar follows selected day");
        Require(System.Windows.Automation.AutomationProperties.GetName(yesterday.Tile) ==
            FullDate(day) + "   " + Brief(store.Day(day).StudyMs), "calendar accessible label");
        historyOffset = HeatColumns; DrawMain(); UpdateLayout();
        Require(calendar.Grid.Parent == null && heatCalendars[0]!.Cells.All(c => c.Date < calendar.Key.First), "calendar rewind");
        historyOffset = 0; Dark = !Dark; DrawMain(); UpdateLayout();
        Require(heatCalendars[0]!.Key.Dark == Dark && heatCalendars[0]!.Cells.Single(c => c.Tile.IsTabStop).Date == day, "calendar theme");
        Dark = !Dark; day = today; page = 0; DrawMain();
        Require(heatSlot == null && heatCalendars.All(c => c?.Grid.Parent == null), "calendar detached");
        File.WriteAllLines(Path.Combine(destination, "checks.txt"), [
            "Menus: study filters, room and tray icons, time strip spacing at 100-250% scales.",
            "Activities: anchored corrections, source and date changes, private chat metadata, unclassified and return.",
            "Plots: category totals and instant hour hover, inline minutes, calendar and week navigation.",
            "Onboarding: skip, back, persist progress, camera and OCR off, confirm, start and stop.",
            "Tier: 200ms hover, intermediate animation, reverse, leave, pin/unpin, reduced motion.",
            "Rooms: 100 rapid passes, member hover, room switching, 42 native icon frames, ranks, dates, navigation.",
            "Promotion, pinned tier after sync, scroll track and scroll offset tested.",
            FormattableString.Invariant($"Navigation and layout (100 samples, ms): median {costs[49]:0.0}, p95 {costs[94]:0.0}, peak {costs[^1]:0.0}"),
            LayoutTiming(0, "Home"), LayoutTiming(1, "History"), LayoutTiming(2, "Weekly"),
            "Calendar: navigation, reuse, label, selection, paging, theme and detach passed.",
            storageIssue ?? "Protected title storage passed."
        ]);
        Require(storageIssue == null, storageIssue ?? "protected storage");
    }
}
