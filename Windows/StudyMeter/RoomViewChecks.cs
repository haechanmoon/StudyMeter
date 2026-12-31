using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Threading;
using static StudyMeter.UI;

namespace StudyMeter;

internal sealed partial class Desk
{
    // Invoked only by --ui-check. Exercise actual WPF controls with the
    // in-memory roster. No NotifyIcon, cloud identity or banner is created.
    internal void CheckRoomMotion(string motionFolder)
    {
        if (!demo || cloud != null || tray != null || fixture == null || !Ready || welcome != null)
            throw new InvalidOperationException("Room motion checks require the isolated UI fixture.");
        static void Check(bool valid, string action)
        {
            if (!valid) throw new InvalidOperationException("Room UI: " + action);
        }
        static IEnumerable<T> All<T>(DependencyObject root) where T : DependencyObject
        {
            if (root is T item) yield return item;
            for (int i = 0; i < VisualTreeHelper.GetChildrenCount(root); ++i)
                foreach (var child in All<T>(VisualTreeHelper.GetChild(root, i))) yield return child;
        }
        static Button Find(FrameworkElement root, string prefix)
        {
            root.UpdateLayout();
            return All<Button>(root).FirstOrDefault(b => AutomationProperties.GetName(b).StartsWith(prefix, StringComparison.Ordinal))
                ?? throw new InvalidOperationException("Room UI missing " + prefix);
        }
        static void Pump(int ms)
        {
            var loop = new DispatcherFrame();
            var timer = new DispatcherTimer(DispatcherPriority.Background) { Interval = TimeSpan.FromMilliseconds(ms) };
            timer.Tick += (_, _) => { timer.Stop(); loop.Continue = false; };
            timer.Start();
            Dispatcher.PushFrame(loop);
        }
        static void Hover(Button button, bool enter) =>
            button.RaiseEvent(new MouseEventArgs(Mouse.PrimaryDevice, Environment.TickCount)
            { RoutedEvent = enter ? Mouse.MouseEnterEvent : Mouse.MouseLeaveEvent });
        static void Click(Button button) => button.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        static void CheckFade(UIElement card, AnimationClock clock)
        {
            // Seek the actual attached WPF clock instead of assuming the host
            // renders a particular frame within a wall-clock timeout.
            var controller = clock.Controller!;
            controller.SeekAlignedToLastTick(TimeSpan.FromMilliseconds(77), TimeSeekOrigin.BeginTime);
            Check(card.Opacity is > 0 and < 1, "intermediate member detail frame");
            controller.SeekAlignedToLastTick(TimeSpan.FromMilliseconds(165), TimeSeekOrigin.BeginTime);
            Check(Math.Abs(card.Opacity - 1) < .001, "member detail final opacity");
        }
        int[] Pixels(int count, bool active, int frame)
        {
            using var icon = TrayImage(count, active, frame);
            Check(icon.Handle != 0, "valid tray HICON");
            using var bitmap = icon.ToBitmap();
            if (count is 1 or 10 || count == 0)
                bitmap.Save(Path.Combine(motionFolder, $"tray-{count}-{active}-{frame}.png"), System.Drawing.Imaging.ImageFormat.Png);
            var rgb = new int[bitmap.Width * bitmap.Height];
            for (int y = 0; y < bitmap.Height; ++y)
                for (int x = 0; x < bitmap.Width; ++x)
                    rgb[y * bitmap.Width + x] = bitmap.GetPixel(x, y).ToArgb();
            Check(rgb.Distinct().Count() > 2, "nonempty tray image");
            return rgb;
        }

        var before = (prefs.Room, menuRoom, weekRanks);
        var initial = fixture;
        var first = fixture.Rooms.First();
        var peer = fixture.InRoom(first.Id).First(p => p.Studying && p.TierUnits.HasValue);
        try
        {
            weekRanks = false;
            SelectRoom(first.Id, false);
            SelectRoom(null, true);
            Draw();
            Pump(50);
            var profile = Find(sideSlot, "내 티어");
            Click(profile);
            RefreshBoard();
            Pump(55);
            Check(profile.IsLoaded && profile.Tag is System.Windows.Controls.Primitives.Popup { IsOpen: true }, "pinned across room update");
            Click(profile);
            var member = Find(sideSlot, peer.Name + ",");
            var peek = (MemberPeek)member.Tag;
            Check(AutomationProperties.GetName(member).Contains("진행률"), "accessible tier and progress");
            var pen = All<TextBlock>(member).Single(t => t.Text == "\uE70F");
            Check((pen.RenderTransform is TranslateTransform { HasAnimatedProperties: true }) == Motion, "writer motion preference");
            for (int i = 0; i < 100; i++) { Hover(member, true); Hover(member, false); }
            Pump(260);
            Check(!peek.IsOpen && peek.Entrance == null, "no late popup when crossing rows");
            Hover(member, true);
            Check(!peek.IsOpen, "delayed hover");
            for (int cycle = 1; cycle <= 3; cycle++)
            {
                fixture = initial with
                {
                    Rooms = initial.Rooms.Select(r => r with { Ids = r.Ids.ToArray() }).ToArray(),
                    Members = initial.Members.Select(p => p with { UpdatedAt = p.UpdatedAt?.AddSeconds(cycle) }).ToArray()
                };
                RefreshBoard();
            }
            Check(ReferenceEquals(member, Find(sideSlot, peer.Name + ",")), "pending hover kept across checkpoints");
            Pump(320);
            Check(peek.IsOpen && peek.Child is Border { ActualWidth: > 150 }, "visible member details");
            Check(All<TextBlock>(peek.Child).Any(t => t.Text == peer.StatusText), "study run in popup");
            if (Motion) CheckFade(peek.Child, peek.Entrance!);
            else Check(peek.Entrance == null && peek.Child.Opacity == 1, "instant member details");
            var surfaceBitmap = new System.Windows.Media.Imaging.RenderTargetBitmap(
                (int)Math.Ceiling(peek.Child.RenderSize.Width), (int)Math.Ceiling(peek.Child.RenderSize.Height), 96, 96, PixelFormats.Pbgra32);
            surfaceBitmap.Render(peek.Child);
            var png = new System.Windows.Media.Imaging.PngBitmapEncoder();
            png.Frames.Add(System.Windows.Media.Imaging.BitmapFrame.Create(surfaceBitmap));
            using (var file = File.Create(Path.Combine(motionFolder,"member.png"))) png.Save(file);
            var entrance = peek.Entrance;
            for (int i = 0; i < 10; i++) RefreshBoard();
            Pump(55);
            Check(peek.IsOpen && ReferenceEquals(entrance, peek.Entrance), "open popup never replays on same state");
            var other = initial.Members.First(p => !p.Studying);
            fixture = initial with { Members = initial.Members.Select(p => p == other ? p with { State = "study" } : p).ToArray() };
            RefreshBoard();
            Pump(50);
            Check(peek.IsOpen && ReferenceEquals(member, Find(sideSlot, peer.Name + ",")), "other member update keeps popup");
            Check(AutomationProperties.GetName(Find(sideSlot, other.Name + ",")).Contains("공부 중"), "new status visible");
            var advanced = peer with { Minutes = peer.Minutes + 1, RunMinutes = peer.RunMinutes + 1 };
            fixture = initial with { Members = initial.Members.Select(p => p == peer ? advanced : p).ToArray() };
            RefreshBoard();
            Pump(55);
            Check(peek.IsOpen && All<TextBlock>(peek.Child).Any(t => t.Text == advanced.StatusText)
                && AutomationProperties.GetName(member).Contains(Duration(advanced.Minutes!.Value)), "update elapsed without dismissal");
            Hover(member, false);
            Check(!peek.IsOpen && peek.Entrance == null, "hover exit");
            Hover(member, true);
            Pump(280);
            Check(peek.IsOpen, "reopened member");
            fixture = initial with { Members = initial.Members.Select(p => p == peer ? p with { State = "rest", RunMinutes = null } : p).ToArray() };
            RefreshBoard();
            Pump(55);
            Check(!peek.IsOpen && AutomationProperties.GetName(Find(sideSlot, peer.Name + ",")).Contains("쉬는 중"), "stale status removed");
            fixture = initial with { Rooms = initial.Rooms.Select(r => r.Id == first.Id
                ? r with { Ids = r.Ids.Where(id => id != peer.Id).ToArray() } : r).ToArray() };
            RefreshBoard();
            sideSlot.UpdateLayout();
            Check(!All<Button>(sideSlot).Any(b => AutomationProperties.GetName(b).StartsWith(peer.Name + ",")), "peer left current room");
            fixture = initial;
            RefreshBoard();
            Find(sideSlot, peer.Name + ",");
            SelectRoom(initial.Rooms.Last().Id, false);
            sideSlot.UpdateLayout();
            Check(!All<Button>(sideSlot).Any(b => AutomationProperties.GetName(b).StartsWith(peer.Name + ",")), "room switch removes old peer");
            fixture = initial with { Rooms = [], Members = [] };
            RefreshBoard();
            Find(sideSlot, "스터디방 만들기");
            Check(!All<Button>(sideSlot).Any(b => b.Tag is MemberPeek), "leaving last room removes members");
            SelectRoom(first.Id, false);
            var surface = new Border();
            Check(MemberPeek.Reveal(surface, false) == null && !surface.HasAnimatedProperties, "reduced motion");
            CheckFade(surface, MemberPeek.Reveal(surface, true)!);

            var promotion = new StudyPromotion(1, today);
            var award = PromotionArt(promotion, true);
            Check(award.RenderTransform is ScaleTransform { HasAnimatedProperties: true }, "promotion scale");
            Check(PromotionArt(promotion, false).Opacity == 1, "promotion reduced motion");
            Pump(780);
            Check(Math.Abs(((ScaleTransform)award.RenderTransform).ScaleX - 1) < .001, "promotion at rest");
            fixture = initial;
            lastRank[peer.Id] = 99;
            RefreshBoard();
            var movedRow = Find(sideSlot, peer.Name + ",");
            if (Motion) Check(movedRow.RenderTransform is TranslateTransform { HasAnimatedProperties: true }, "rank change");
            Pump(410);
            Check(Math.Abs(movedRow.RenderTransform.Value.OffsetY) < .01, "rank at rest");
            OpenTray();
            var panel = trayPanel ?? throw new InvalidOperationException("Missing tray popup");
            Check(panel.IsVisible && tray == null, "isolated tray opens");
            var trayMember = Find(panel, peer.Name + ",");
            Hover(trayMember, true);
            Pump(280);
            fixture = initial with { Members = initial.Members.ToArray() };
            UpdateTray();
            Pump(55);
            Check(ReferenceEquals(trayMember, Find(panel, peer.Name + ",")) && trayMember.Tag is MemberPeek { IsOpen: true },
                "tray hover retained across checkpoints");
            Hover(trayMember, false);
            Click(Find(panel, "이번 주 공부 순위"));
            Check(weekRanks && AutomationProperties.GetName(Find(panel, peer.Name + ",")).Contains(Duration(peer.WeekMinutes!.Value)),
                "weekly ranking in tray");
            Check(AutomationProperties.GetName(Find(sideSlot, "이번 주 공부 순위")).Contains("선택됨"), "sidebar follows tray");
            Click(Find(sideSlot, "오늘 공부 순위"));
            Check(!weekRanks && AutomationProperties.GetName(Find(panel, peer.Name + ",")).Contains(Duration(peer.Minutes!.Value)),
                "tray follows sidebar");
            SelectRoom(fixture.Rooms.Last().Id, true);
            Check(menuRoom == fixture.Rooms.Last().Id && prefs.Room == first.Id, "independent tray filter");
            OpenTray();
            Check(!panel.IsVisible, "tray closes on second click");

            Check(!Pixels(0, true, 0).SequenceEqual(Pixels(0, false, 0)), "running and stopped tray icons");
            foreach (int count in new[] { 1, 9, 10, 22 })
            {
                var start = Pixels(count, true, 0);
                bool moved = false;
                for (int frame = 1; frame < 10; frame++)
                    moved |= !start.SequenceEqual(Pixels(count, true, frame));
                Check(moved, "tray animation " + count);
            }
            Console.WriteLine("PASS room hover, motion and reduced motion, tray ranking, 42 native icon frames");
        }
        finally
        {
            fixture = initial;
            CloseTray();
            (prefs.Room, menuRoom, weekRanks) = before;
            lastRank.Clear();
            Draw();
        }
    }
}
