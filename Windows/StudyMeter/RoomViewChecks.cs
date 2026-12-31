using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Media.Imaging;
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
            controller.SeekAlignedToLastTick(TimeSpan.FromMilliseconds(180), TimeSeekOrigin.BeginTime);
            Check(Math.Abs(card.Opacity - 1) < .001, "member detail final opacity");
        }
        var samples = new List<string> { "surface,elapsed_ms,opacity,offset_x" };
        void SaveFrame(BitmapSource image, string name)
        {
            var png = new PngBitmapEncoder();
            png.Frames.Add(BitmapFrame.Create(image));
            using var file = File.Create(Path.Combine(motionFolder, name + ".png"));
            png.Save(file);
        }
        void CheckInviteControls()
        {
            static void Layout(FrameworkElement view)
            {
                view.Measure(new Size(414, double.PositiveInfinity));
                view.Arrange(new Rect(0, 0, 414, view.DesiredSize.Height));
                view.UpdateLayout();
            }
            // Use the real confirmation step with a local response. No room
            // request, clipboard access or invite is needed for this check.
            var join = Box(RoomFormView(this, true, code =>
                Task.FromResult(new RoomPreview("preview", "저녁 스터디", "수현", code == "ABCD-1234" ? 4 : 10))), Paper, 0, 24);
            Layout(join);
            var code = All<TextBox>(join).Single(t => AutomationProperties.GetName(t) == "초대 코드");
            code.Text = "ABCD-1234";
            Click(Find(join, "방 확인"));
            Layout(join);
            Check(Find(join, "참여하기").IsEnabled && Find(join, "이전").Visibility == Visibility.Visible &&
                All<TextBlock>(join).Any(t => t.Text == Roster.Name + "님으로 참여해요.") &&
                All<TextBlock>(join).Any(t => t.Text.Contains("앱 이름과 대화 제목은 공유하지 않아요.")), "join identity and sharing");
            var confirmation = new RenderTargetBitmap(414, (int)Math.Ceiling(join.ActualHeight), 96, 96, PixelFormats.Pbgra32);
            confirmation.Render(join);
            SaveFrame(confirmation, "room-confirmation");
            Click(Find(join, "이전"));
            Layout(join);
            Check(code.Text == "ABCD-1234" && Find(join, "방 확인").IsEnabled &&
                !All<TextBlock>(join).Any(t => t.Text.Contains("방장 수현")), "back preserves invite and discards preview");
            code.Text = "1234-ABCD";
            Click(Find(join, "방 확인"));
            Layout(join);
            Check(!Find(join, "참여하기").IsEnabled, "full room blocks join");

            int renewed = 0, expired = 0;
            var actions = ActiveInviteActions(false, () => expired++, () => renewed++);
            Click(Find(actions, "새 코드 받기"));
            Check(renewed == 1 && expired == 0, "renew without separate revocation");
            var full = ActiveInviteActions(true, () => expired++, () => renewed++);
            Click(Find(full, "코드 만료"));
            Check(renewed == 1 && expired == 1 && !All<Button>(full).Any(b =>
                AutomationProperties.GetName(b) == "새 코드 받기"), "full room permits only revocation");
        }
        void CheckInline(Window owner, Button row, string name, Action checkpoint)
        {
            var peek = (MemberPeek)row.Tag;
            owner.UpdateLayout();
            // CI may have animations disabled. Exercise both paths on the
            // fixture independently of Windows accessibility preferences.
            peek.Animate = false;
            Hover(row, true);
            Pump(310);
            Check(peek.IsOpen && peek.Entrance == null && peek.Child.Opacity == 1 && row.Opacity == 0,
                name + " motion disabled");
            Hover(row, false);
            Check(!peek.IsOpen && row.Opacity == 1, name + " motion disabled close");
            peek.Animate = true;
            var origin = row.TranslatePoint(new Point(), owner);
            var watch = System.Diagnostics.Stopwatch.StartNew();
            bool Settled() => peek.IsOpen && (peek.Entrance?.CurrentState == ClockState.Filling && row.Opacity == 0) &&
                peek.Child.Opacity == 1 && Math.Abs(peek.Child.RenderTransform.Value.OffsetX) < .01;
            void Sample(object? sender, EventArgs e)
            {
                if (!peek.IsOpen) return;
                var card = peek.Child;
                samples.Add(FormattableString.Invariant($"{name},{watch.Elapsed.TotalMilliseconds:0.00},{card.Opacity:0.0000},{card.RenderTransform.Value.OffsetX:0.0000}"));
            }
            // Sample the real animation before seeking any test clocks. Slow hosts
            // may skip intermediate frames, so only require the resting position.
            CompositionTarget.Rendering += Sample;
            try
            {
                Hover(row, true);
                Check(!peek.IsOpen, name + " delayed hover");
                checkpoint();
                while (!Settled() && watch.ElapsedMilliseconds < 2000) Pump(20);
                Check(Settled(), name + " member details at rest");
            }
            finally { CompositionTarget.Rendering -= Sample; }
            owner.UpdateLayout();
            var card = peek.Child;
            Check(card.IsVisible && owner.IsAncestorOf(card), name + " inline in the same window");
            Check((row.TranslatePoint(new Point(), owner) - origin).Length < 1, name + " row stayed in place");
            var at = card.TranslatePoint(new Point(), owner);
            Check(Math.Abs(at.X - origin.X) <= 10 && Math.Abs(at.Y - origin.Y) <= 10,
                $"{name} row at {origin}, member details at {at}");
            Check(at.X + card.ActualWidth >= origin.X + row.ActualWidth - 1, name + " duration covered");
            Check(card.ActualWidth is >= 245 and <= 281 && Math.Abs(card.ActualHeight - 54) <= 1,
                $"{name} member details size {card.RenderSize}");
            Check(at.X >= 0 && at.Y >= 0 && at.X + card.ActualWidth <= owner.ActualWidth + 1 &&
                at.Y + card.ActualHeight <= owner.ActualHeight + 1, name + " member details within window");
            var point = row.TranslatePoint(new Point(22, row.ActualHeight / 2), owner);
            Check(!card.IsHitTestVisible && owner.InputHitTest(point) is Visual hit && (hit == row || row.IsAncestorOf(hit)),
                name + " member details pass clicks to the row");

            // The adorner sits outside the content tree. Capture its window,
            // then crop the same frame for the existing standalone card image.
            var frame = new RenderTargetBitmap((int)Math.Ceiling(owner.ActualWidth), (int)Math.Ceiling(owner.ActualHeight),
                96, 96, PixelFormats.Pbgra32);
            frame.Render(owner);
            SaveFrame(frame, "member-" + name);
            if (owner == this) SaveFrame(new CroppedBitmap(frame, new Int32Rect((int)at.X, (int)at.Y,
                (int)card.ActualWidth, (int)card.ActualHeight)), "member");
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
            CheckInviteControls();
            weekRanks = false;
            SelectRoom(first.Id, false);
            SelectRoom(null, true);
            Draw();
            Pump(50);
            var selector = Find(sideSlot, "스터디방 전환, " + first.Name);
            var arrow = All<TextBlock>(selector).Single(t => t.Text == "\uE70D");
            Click(selector);
            Check(choicePopup is { IsOpen: true } && selector.Background == Pick &&
                arrow.RenderTransform is RotateTransform { Angle: 180 }, "room selector expanded");
            Click(selector);
            Pump(250);
            Check(choicePopup?.IsOpen != true && arrow.RenderTransform.Value.IsIdentity, "room selector collapsed");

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
            CheckInline(this, member, "sidebar", () =>
            {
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
            });
            Check(All<TextBlock>(peek.Child).Any(t => t.Text == peer.StatusText), "study run in member details");
            CheckFade(peek.Child, peek.Entrance!);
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
            Pump(240);
            Check(!peek.IsOpen && peek.Entrance == null && member.Opacity == 1, "hover exit");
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
            Check(MemberPeek.Reveal(surface, false) == null && !surface.HasAnimatedProperties &&
                surface.Opacity == 1 && surface.RenderTransform.Value.IsIdentity, "reduced motion");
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
            CheckInline(panel, trayMember, "tray", () =>
            {
                Pump(280);
                fixture = initial with { Members = initial.Members.ToArray() };
                UpdateTray();
                Pump(55);
            });
            Check(ReferenceEquals(trayMember, Find(panel, peer.Name + ",")) && trayMember.Tag is MemberPeek { IsOpen: true },
                "tray hover retained across checkpoints");
            Hover(trayMember, false);
            Pump(240);
            Check(!((MemberPeek)trayMember.Tag).IsOpen, "tray hover exit");
            File.WriteAllLines(Path.Combine(motionFolder, "member.csv"), samples);
            Click(Find(panel, "이번 주 공부 순위"));
            Check(weekRanks && AutomationProperties.GetName(Find(panel, peer.Name + ",")).Contains(Duration(peer.WeekMinutes!.Value)),
                "weekly ranking in tray");
            Check(AutomationProperties.GetName(Find(sideSlot, "이번 주 공부 순위")).Contains("선택됨"), "sidebar follows tray");
            Click(Find(sideSlot, "오늘 공부 순위"));
            Check(!weekRanks && AutomationProperties.GetName(Find(panel, peer.Name + ",")).Contains(Duration(peer.Minutes!.Value)),
                "tray follows sidebar");
            fixture = initial with { Members = [.. initial.Members, peer with { Id = "fourth", Name = "수현" }] };
            UpdateTray();
            panel.UpdateLayout();
            Check(trayRoomHost?.Child is FrameworkElement { Tag: RoomTable table } board &&
                table.List.Children.Count == 5 && All<ScrollViewer>(board).Single().ScrollableHeight < 1, "five full tray rows");
            fixture = initial;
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
