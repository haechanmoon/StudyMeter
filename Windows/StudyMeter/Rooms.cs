using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Input;
using System.Windows.Media.Animation;
using System.Windows.Automation;
using System.Windows.Threading;
using System.Windows.Controls.Primitives;
using static StudyMeter.UI;

namespace StudyMeter;

internal sealed partial class Desk
{
    readonly Dictionary<string, int> lastRank = [];
    void SelectRoom(string? id, bool popup)
    {
        if (popup) menuRoom = id;
        else { prefs.Room = id; Save(); lastRank.Clear(); }
        DrawSide(); UpdateTray();
    }
    // Only trim preferences after a confirmed snapshot. Until the first
    // response, or while offline, an empty list is not evidence of removal.
    void ReconcileAlerts()
    {
        var r = Roster;
        if (demo || r.Me.Length == 0 || r.Error != null) return;
        var members = r.Members.Select(p => p.Id).ToHashSet();
        int removed = prefs.Alerts.RemoveWhere(id => !members.Contains(id));
        foreach (var id in prefs.LastAlert.Keys.Where(id => !members.Contains(id)).ToArray())
        {
            prefs.LastAlert.Remove(id);
            removed++;
        }
        if (removed > 0) Save();
    }

    FrameworkElement RankPeriodSwitch()
    {
        var options = new UniformGrid { Rows = 1 };
        foreach (bool weekly in new[] { false, true })
        {
            bool selected = weekRanks == weekly;
            string label = weekly ? "이번 주" : "오늘";
            var button = Btn(Txt(label, 12, selected, selected ? Ink : Muted), () =>
            {
                if (weekly == weekRanks) return;
                weekRanks = weekly;
                lastRank.Clear();
                DrawSide();
                UpdateTray();
            }, label + " 공부 순위" + (selected ? ", 선택됨" : ""),
                selected ? Paint(0xffffff, 0x404047) : null, 24, 3);
            button.ToolTip = (weekly ? "월요일 " : "") + "새벽 5시부터 합산한 순위";
            options.Children.Add(button);
        }
        return Box(options, Paint(0xe9e9ed, 0x28282e), 8, 2);
    }

    sealed record RoomTable(object Header, IReadOnlyList<RoomRank> Rows, StackPanel List);

    void RefreshRows(Border host, bool popup)
    {
        var board = RoomBoard(popup, host.Child as FrameworkElement);
        if (board != host.Child) host.Child = board;
    }

    FrameworkElement RoomBoard(bool popup, FrameworkElement? previous = null)
    {
        var r = Roster;
        var active = r.Rooms.FirstOrDefault(item => item.Id == (popup ? menuRoom : prefs.Room)) ?? (popup ? null : r.Rooms.FirstOrDefault());
        bool canInvite = active != null && (active.AllowInvites || active.Owner == r.Me);
        var header = (active?.Id, active?.Name, active?.Owner, canInvite, r.Me, r.Error, weekRanks, compact, Dark, Motion);
        IReadOnlyList<RoomRank> rows = !popup && active == null ? [] :
            r.Ranks(active?.Id, weekRanks, store.Day(today).Minutes, store.WeekMinutes(today),
                store.Complete ? store.Tier.Units : null, currentStudy, store.RunMinutes);
        // Preserve the hover timer, inline card and keyboard focus for unchanged
        // rows. A new checkpoint alone does not change a member's visible data.
        if (previous?.Tag is RoomTable table && header.Equals(table.Header)
            && rows.Select(x => x.Person.Id).SequenceEqual(table.Rows.Select(x => x.Person.Id)))
        {
            for (int i = 0; i < rows.Count; i++)
            {
                var old = table.Rows[i];
                var peer = rows[i].Person;
                var normalized = peer with { UpdatedAt = old.Person.UpdatedAt, Sparse = old.Person.Sparse };
                if (old == (rows[i] with { Person = normalized })) continue;
                // A minute ticking over may change the visible text without
                // changing membership, row order or the member's study state.
                var button = (Button)table.List.Children[i];
                if (old.Person.State == peer.State && old.Person.TierUnits.HasValue == peer.TierUnits.HasValue)
                    Member(rows[i], popup, button);
                else
                {
                    // WPF needs the previous visual disconnected before insertion.
                    var replacement = Member(rows[i], popup);
                    table.List.Children.RemoveAt(i);
                    table.List.Children.Insert(i, replacement);
                }
            }
            previous.Tag = table with { Rows = rows };
            return previous;
        }
        var layout = new DockPanel();
        var top = Col();
        if (r.Error != null) top.Children.Add(Link("다시 연결", async () =>
        {
            try { if (cloud != null) await cloud.RefreshAsync(); }
            catch (RoomException ex) { Popup("스터디방", Txt(ex.Message, 14, false, Muted, true)); }
        }, WarningInk));
        if (!popup && active == null)
        {
            top.Children.Add(Place(Txt("스터디방", compact ? 12.5 : 13, true, Muted), 9, 7, 0, 7));
            top.Children.Add(Btn(Row(Sym("\uE710", 14, Muted), Place(Txt("방 만들기", 13.5, true), 8)),
                () => RoomForm(false), "스터디방 만들기", null, 36, 8, true));
            top.Children.Add(Btn(Row(Sym("\uE72A", 14, Muted), Place(Txt("초대 코드로 참여", 13.5, true), 8)),
                () => RoomForm(true), "초대 코드로 참여", null, 36, 8, true));
            return top;
        }

        var name = active?.Name ?? "전체 멤버";
        var caption = Txt(name, compact || popup ? 12.5 : 13, true, Muted);
        var chevron = Sym("\uE70D", 10, Muted);
        chevron.RenderTransformOrigin = new Point(.5, .5);
        var selector = Btn(Pair(caption, chevron, 5),
            () => { }, "스터디방 전환, " + name, null, popup || compact ? 28 : 31, 5, true);
        selector.HorizontalAlignment = HorizontalAlignment.Left;
        selector.ToolTip = popup ? "스터디방별 순위 보기" : "방 전환, 만들기 또는 코드로 참여";
        void Highlight()
        {
            bool open = choicePopup is { IsOpen: true } menu && menu.PlacementTarget == selector;
            selector.Background = open ? Pick : Brushes.Transparent;
            caption.Foreground = chevron.Foreground = open || selector.IsMouseOver ? Ink : Muted;
            chevron.RenderTransform = open ? new RotateTransform(180) : Transform.Identity;
        }
        selector.MouseEnter += (_, _) => Highlight();
        selector.MouseLeave += (_, _) => Highlight();
        selector.Click += (_, _) =>
        {
            SwitchRoom(selector, active, popup);
            if (choicePopup is not { IsOpen: true } menu || menu.PlacementTarget != selector) return;
            Highlight();
            menu.Closed += (_, _) => Highlight();
        };
        if (popup)
        {
            var period = RankPeriodSwitch();
            period.Width = 142;
            top.Children.Add(Place(Pair(selector, period, 6), 0, 0, 0, 6));
        }
        else
        {
            top.Children.Add(canInvite
                ? Pair(selector, IconBtn("\uE8FA", "멤버 초대", () => Invite(active!.Id), 16), 4)
                : selector);
            if (rows.Count > 0) top.Children.Add(Place(RankPeriodSwitch(), 0, 3, 0, 5));
        }
        DockPanel.SetDock(top, Dock.Top);
        layout.Children.Add(top);
        var list = Col();
        foreach (var item in rows) list.Children.Add(Member(item, popup));
        if (rows.Count == 0)
        {
            list.Children.Add(!popup && canInvite
                ? Center(Link("초대 코드 보기", () => Invite(active!.Id)))
                : Center(Place(Txt("아직 다른 멤버가 없어요.", 12, false, Muted), 0, 8)));
        }
        layout.Tag = new RoomTable(header, rows, list);
        var viewer = Scroll(list, popup ? 5 * 46 : double.PositiveInfinity);
        // Each row rounds independently at fractional screen scaling.
        if (popup && rows.Count >= 5)
            list.SizeChanged += (_, _) =>
            {
                double visible = list.Children.OfType<Button>().Take(5).Sum(b => b.ActualHeight);
                if (visible > 0) viewer.MaxHeight = visible;
            };
        layout.Children.Add(viewer);
        return layout;
    }

    // Use the window's outer layer, above the list's ScrollViewer. This is the
    // expanded row itself, with no secondary window or neighbouring row reflow.
    sealed class MemberPeek : System.Windows.Documents.Adorner
    {
        readonly Button anchor;
        readonly double inset;
        readonly DispatcherTimer delay = new(DispatcherPriority.Input) { Interval = TimeSpan.FromMilliseconds(200) };
        System.Windows.Documents.AdornerLayer? layer;
        ScrollViewer? scroller;
        bool closing;
        int transition;
        internal bool IsOpen => layer != null;
        internal Border Child { get; }
        internal AnimationClock? Entrance { get; private set; }
        internal bool Animate { get; set; } = Motion;

        internal MemberPeek(Button button, Border card, double offset) : base(button)
        {
            anchor = button;
            inset = offset;
            IsHitTestVisible = false;
            Child = card;
            AddVisualChild(card);
            button.Tag = this;
            button.ToolTip = null;
            delay.Tick += (_, _) => Open();
            button.MouseEnter += (_, _) =>
            {
                if (closing) Open();
                else if (!IsOpen) delay.Start();
            };
            button.MouseLeave += (_, _) => { if (!button.IsKeyboardFocused) Close(Animate); };
            button.GotKeyboardFocus += (_, _) => { if (!button.IsMouseOver) Open(); };
            button.LostKeyboardFocus += (_, _) => Close(false);
            button.Unloaded += (_, _) => Close(false);
            button.IsVisibleChanged += (_, _) => { if (!button.IsVisible) Close(false); };
            button.Click += (_, _) => Close(false);
            button.PreviewKeyDown += (_, e) =>
            {
                if (e.Key == Key.Escape && (IsOpen || delay.IsEnabled)) { Close(false); e.Handled = true; }
            };
        }

        protected override int VisualChildrenCount => 1;
        protected override Visual GetVisualChild(int index) => index == 0 ? Child : throw new ArgumentOutOfRangeException(nameof(index));
        protected override Size MeasureOverride(Size constraint)
        {
            Child.Measure(new Size(Child.Width, Child.Height));
            return anchor.RenderSize;
        }
        protected override Size ArrangeOverride(Size size)
        {
            Child.Arrange(new Rect(inset, (anchor.ActualHeight - Child.Height) / 2, Child.Width, Child.Height));
            return size;
        }

        void Open()
        {
            delay.Stop();
            if ((IsOpen && !closing) || !anchor.IsVisible || !anchor.IsEnabled) return;
            if (Window.GetWindow(anchor)?.Content is not UIElement root ||
                System.Windows.Documents.AdornerLayer.GetAdornerLayer(root) is not { } outer) return;
            bool reverse = closing;
            closing = false;
            transition++;
            if (layer == null)
            {
                layer = outer;
                layer.Add(this);
                for (var parent = VisualTreeHelper.GetParent(anchor); parent != null; parent = VisualTreeHelper.GetParent(parent))
                {
                    if (parent is not ScrollViewer viewer) continue;
                    scroller = viewer;
                    viewer.ScrollChanged += Scrolled;
                    break;
                }
            }
            if (anchor.IsKeyboardFocused) Child.BorderBrush = Accent;
            else Child.BorderBrush = Outline;
            // The underlying control remains the only hit target. Cross-fade
            // its label so no part of a long duration shows through the card.
            if (Animate) anchor.BeginAnimation(OpacityProperty, FadeFrom(anchor.Opacity, 0));
            else anchor.Opacity = 0;
            Entrance = Reveal(Child, Animate, reverse);
        }
        void Scrolled(object sender, ScrollChangedEventArgs e)
        {
            if (e.VerticalChange != 0) Close(false);
        }
        void Close(bool animate)
        {
            delay.Stop();
            if (layer == null || (closing && animate)) return;
            int run = ++transition;
            if (animate && Child.Opacity > 0)
            {
                closing = true;
                anchor.BeginAnimation(OpacityProperty, FadeFrom(anchor.Opacity, 1));
                var exit = FadeFrom(Child.Opacity, 0);
                exit.Completed += (_, _) => { if (transition == run) Close(false); };
                Child.BeginAnimation(OpacityProperty, exit);
                var shift = (TranslateTransform)Child.RenderTransform;
                shift.BeginAnimation(TranslateTransform.XProperty, FadeFrom(shift.X, -4));
                return;
            }
            if (scroller != null) scroller.ScrollChanged -= Scrolled;
            scroller = null;
            layer.Remove(this);
            layer = null;
            closing = false;
            anchor.BeginAnimation(OpacityProperty, null);
            anchor.Opacity = 1;
            Child.ApplyAnimationClock(OpacityProperty, null);
            Child.RenderTransform = Transform.Identity;
            Entrance = null;
        }

        static DoubleAnimation FadeFrom(double from, double to) => new(from, to, TimeSpan.FromMilliseconds(170))
        {
            EasingFunction = new QuadraticEase { EasingMode = EasingMode.EaseOut }
        };
        internal static Brush Outline => Dark ? Paint(0x3b3d40) : Paint(0xefefef);

        internal static AnimationClock? Reveal(UIElement card, bool animate, bool reverse = false)
        {
            double opacity = reverse ? card.Opacity : 0;
            double start = reverse ? card.RenderTransform.Value.OffsetX : -4;
            card.ApplyAnimationClock(OpacityProperty, null);
            card.RenderTransform = Transform.Identity;
            if (!animate) return null;
            var shift = new TranslateTransform();
            card.RenderTransform = shift;
            shift.BeginAnimation(TranslateTransform.XProperty, FadeFrom(start, 0));
            var clock = (AnimationClock)FadeFrom(opacity, 1).CreateClock(true);
            card.ApplyAnimationClock(OpacityProperty, clock);
            return clock;
        }
    }

    static FrameworkElement MemberState(RoomPeer p, bool small, bool expanded)
    {
        var pen = p.Studying ? Sym("\uE70F", 11, Grass) : null;
        if (pen != null && Motion)
        {
            var t = new TranslateTransform(); pen.RenderTransform = t;
            t.BeginAnimation(TranslateTransform.XProperty, new DoubleAnimation(-1, 1.8, TimeSpan.FromMilliseconds(500))
            {
                AutoReverse = true,
                RepeatBehavior = RepeatBehavior.Forever
            });
        }
        var text = Txt(p.Studying && !expanded ? "공부 중" : p.StatusText, small ? 11.5 : 12, false, p.Studying ? Grass : Muted);
        return Row(pen, Place(text, pen != null ? 3 : 0));
    }

    void ShowMemberDetails(Button button, RoomRank item, bool popup)
    {
        var p = item.Person;
        if (p.TierUnits is not long units)
        {
            button.ToolTip = p.StatusText;
            return;
        }
        var tier = new StudyTier(units);
        bool challenger = tier.Index == 6;
        double width = challenger ? 255 : 246;
        if (p.Studying && p.RunMinutes is int minutes)
            width += Math.Max(0, minutes.ToString().Length - 2) * 7 + (challenger ? 11 : 0);
        var progress = Meter(tier.Progress, null, 2);
        progress.Width = challenger ? 93 : 76;
        progress.HorizontalAlignment = HorizontalAlignment.Left;
        var grade = Txt(tier.Name, 11.75, false, Muted);
        grade.FontWeight = FontWeights.Medium;
        var line = new Viewbox { Stretch = Stretch.Uniform, StretchDirection = StretchDirection.DownOnly,
            HorizontalAlignment = HorizontalAlignment.Left, Child = grade };
        var detail = Pair(Crest(tier, 36),
            Col(Txt(p.Name, 14, true), Place(line, 0, 1.5), Place(progress, 0, 4)), 9, true);
        var totals = Col(RankDuration(item, false), Place(MemberState(p, true, true), 0, 3));
        foreach (FrameworkElement child in totals.Children) child.HorizontalAlignment = HorizontalAlignment.Right;
        var body = Pair(detail, totals, 9);
        body.VerticalAlignment = VerticalAlignment.Center;
        var peek = button.Tag as MemberPeek;
        var card = peek?.Child ?? new Border
        {
            Background = Paint(0xffffff, 0x2e3034), CornerRadius = new(12),
            BorderThickness = new(1), BorderBrush = MemberPeek.Outline, Height = 54,
            Padding = new(9, 0, 10, 0), IsHitTestVisible = false,
            Effect = new System.Windows.Media.Effects.DropShadowEffect
            {
                Direction = 270, ShadowDepth = 4, BlurRadius = 8, Opacity = Dark ? .20 : .08
            }
        };
        card.Width = popup ? 280 : Math.Min(280, width);
        card.Child = body;
        if (peek == null) _ = new MemberPeek(button, card, popup ? 0 : compact ? 1 : -4);
    }

    static TextBlock RankDuration(RoomRank item, bool small)
    {
        bool dim = item.Person.State == "offline" || !item.Minutes.HasValue;
        var number = Txt("", small ? 13 : 14, true, item.IsMe ? Accent : dim ? Muted : Ink);
        System.Windows.Documents.Typography.SetNumeralAlignment(number, FontNumeralAlignment.Tabular);
        void Part(int value, string unit, bool pad = false)
        {
            number.Inlines.Add(value.ToString(pad ? "00" : "0"));
            number.Inlines.Add(new System.Windows.Documents.Run(unit)
            {
                FontSize = small ? 10.5 : 11.5,
                FontWeight = FontWeights.Medium,
                Foreground = item.IsMe ? Accent : Muted
            });
        }
        if (item.Minutes is int m)
        {
            if (m >= 60) Part(m / 60, m % 60 == 0 ? "시간" : "시간 ");
            if (m < 60 || m % 60 != 0) Part(m % 60, "분", m >= 60);
        }
        else number.Text = "—";
        return number;
    }

    FrameworkElement Member(RoomRank item, bool popup, Button? previous = null)
    {
        var p = item.Person;
        bool small = popup || compact;
        var rank = Txt(item.Rank?.ToString() ?? "", small ? 12 : 12.5, item.IsMe, item.IsMe ? Accent : Muted);
        rank.Width = 17;
        rank.TextAlignment = TextAlignment.Center;
        var title = Txt(p.Name, small ? 13 : 14, item.IsMe, p.State == "offline" ? Muted : Ink);
        var duration = item.Minutes is int min ? Duration(min) : "—";
        FrameworkElement name = item.IsMe && p.Name != "나" ? Pair(title, Txt("나", 11.5, true, Accent), 3) : title;
        name.HorizontalAlignment = HorizontalAlignment.Left;
        var state = MemberState(p, small, false);
        var body = Col(Pair(name, RankDuration(item, small), 4), Place(state, 0, 2));
        var outer = Pair(rank, body, small ? 9 : 12, true);
        var rankLabel = item.Rank is int n ? $"{n}위" : "순위 없음";
        var tierLabel = p.TierUnits is long points ? new StudyTier(points) : null;
        string spoken = (item.IsMe ? "내 순위, " : "") + p.Name + ", " + rankLabel + ", " +
            (weekRanks ? "이번 주 " : "오늘 ") + (item.Minutes.HasValue ? duration : "시간 미공유") + ", " + p.StatusText;
        if (tierLabel != null) spoken += $", {tierLabel.Name}, 진행률 {tierLabel.Progress:P0}";
        var b = previous ?? Btn(outer, () =>
        {
            if (popup) { HideTray(); OpenDesk(); }
            if (item.IsMe) { RoomPreferences(); return; }
            if (Roster.Members.FirstOrDefault(x => x.Id == item.Person.Id) is not { } p) return;
            var label = prefs.Alerts.Contains(p.Id) ? "공부 시작 알림 끄기" : "공부 시작 알림 켜기";
            var h = Dialog(p.Name, 336);
            h.Content = Box(Col(Txt(p.Name, 18, true), Place(Txt(p.StatusText, 13, true, p.Studying ? Grass : Muted), 0, 5),
                p.TierUnits is long u ? Place(Pair(Crest(new(u), 36), Txt(new StudyTier(u).Name, 15, true), 9, true), 0, 12) : null, Rule(),
                Pair(Txt("오늘"), Txt(p.Minutes is int m ? Duration(m) : "—", 14, true)),
                Place(Pair(Txt("이번 주"), Txt(p.WeekMinutes is int w ? Duration(w) : "—", 14, true)), 0, 9, 0, 16),
                Center(Cmd(label, () => { if (!prefs.Alerts.Add(p.Id)) prefs.Alerts.Remove(p.Id); Save(); h.Close(); }, false))), Paper, 0, 20);
            h.ShowDialog();
        }, spoken, null, small ? 46 : 52, 6, true);
        if (previous != null) { b.Content = outer; AutomationProperties.SetName(b, spoken); }
        AutomationProperties.SetHelpText(b, item.IsMe ? "닉네임과 공부 시작 알림" : "멤버 상세와 공부 시작 알림");
        ShowMemberDetails(b, item, popup);
        if (!popup && item.Rank is int now)
        {
            if (lastRank.TryGetValue(p.Id, out int prior) && prior != now && Motion)
            {
                var t = new TranslateTransform(); b.RenderTransform = t;
                t.BeginAnimation(TranslateTransform.YProperty, new DoubleAnimation(Math.Sign(prior - now) * 12, 0, TimeSpan.FromMilliseconds(320)) { EasingFunction = new CubicEase { EasingMode = EasingMode.EaseInOut } });
            }
            lastRank[p.Id] = now;
        }
        return b;
    }
    static TextBlock HelpText(string text) => Txt(text, 13, false, Muted, true);
    bool HasService()
    {
        if (cloud != null) return true;
        Popup("스터디방", HelpText(uiWarning ?? "이 빌드에는 서버가 연결되지 않았어요. 공식 Windows 테스트 버전을 사용해 주세요."));
        return false;
    }
    void RoomForm(bool join)
    {
        if (!HasService()) return;
        var host = Dialog(join ? "초대 코드로 참여" : "스터디방 만들기", 414);
        host.Content = Scroll(Box(RoomFormView(host, join), Paper, 0, 24)); host.ShowDialog();
    }
    FrameworkElement RoomFormView(Window host, bool join, Func<string, Task<RoomPreview>>? previewRoom = null)
    {
        if (previewRoom == null && cloud != null) previewRoom = cloud.PreviewAsync;
        bool needsName = string.IsNullOrWhiteSpace(Roster.Name);
        var nickname = Entry(Roster.Name, 64);
        var input = Entry("", join ? 20 : 64);
        input.Height = nickname.Height = 45;
        nickname.FontSize = 14.5;
        input.FontSize = join ? 16 : 14.5;
        if (join)
        {
            input.CharacterCasing = CharacterCasing.Upper;
            input.FontFamily = new FontFamily("Consolas");
        }
        AutomationProperties.SetName(input, join ? "초대 코드" : "방 이름");
        AutomationProperties.SetName(nickname, "내 닉네임");
        var hint = Txt("", 13, false, WarningInk, true);
        AutomationProperties.SetLiveSetting(hint, AutomationLiveSetting.Polite);
        var field = Col(Place(Txt(join ? "초대 코드" : "방 이름", 13, true), 0, 19, 0, 7), input);
        var title = Txt(join ? "초대 코드로 참여" : "스터디방 만들기", 18, true, Ink, true);
        title.MaxHeight = 2 * title.LineHeight;
        title.TextTrimming = TextTrimming.CharacterEllipsis;
        var preview = Box(null);
        var cancel = Cmd("취소", host.Close, false);
        var back = Cmd("이전", () => { }, false);
        var nameEntry = Col(Place(Txt("내 닉네임", 13, true), 0, 12, 0, 7), nickname);
        var notice = Place(Col(Txt("닉네임, 티어, 공부 상태와 오늘·이번 주 공부 시간을 멤버와 공유해요.", 12.5, false, Muted, true),
            join ? Place(Pair(Sym("\uE72E", 12, Muted), Txt("앱 이름과 대화 제목은 공유하지 않아요.", 12.5, false, Muted), 6, true), 0, 10) : null), 0, 14);
        RoomPreview? target = null;
        var submit = Box(null);
        var button = Cmd("", () => { });
        void Validate()
        {
            var value = input.Text.Trim();
            string error = "";
            if (join)
            {
                string code = string.Concat(value.Where(c => c != '-' && !char.IsWhiteSpace(c)));
                if (value != "" && (code.Length != 8 || !code.All(char.IsAsciiHexDigit)))
                    error = "숫자와 영문 A~F로 된 8자리를 확인해 주세요.";
                if (target?.Count >= 10) error = "방 정원이 다 찼어요.";
                if (target != null && Roster.Rooms.Any(r => r.Id == target.Id)) error = "이미 참여 중인 방이에요.";
            }
            else if (value.EnumerateRunes().Count() > 24 || value.Any(char.IsControl))
                error = "방 이름은 24자까지 쓸 수 있어요.";
            else if (Roster.Rooms.Any(r => r.Name.Equals(value, StringComparison.OrdinalIgnoreCase)))
                error = "참여 중인 방과 이름이 같아요. 다른 이름을 써 주세요.";
            bool joining = !join || target != null;
            var name = (needsName ? nickname.Text : Roster.Name).Trim();
            if (joining && (name.EnumerateRunes().Count() > 20 || name.Any(char.IsControl))) error = "닉네임은 20자까지 쓸 수 있어요.";
            hint.Text = error;
            button.IsEnabled = value.Length > 0 && (!joining || name.Length > 0) && error == "";
        }
        void Stage(RoomPreview? room)
        {
            target = room;
            title.Text = room?.Name ?? (join ? "초대 코드로 참여" : "스터디방 만들기");
            title.ToolTip = room?.Name;
            field.Visibility = cancel.Visibility = room == null ? Visibility.Visible : Visibility.Collapsed;
            preview.Visibility = back.Visibility = room == null ? Visibility.Collapsed : Visibility.Visible;
            preview.Child = room == null ? null : Col(Place(Txt($"방장 {room.OwnerName}    멤버 {room.Count}명", 12.5, false, Muted, true), 0, 7),
                Place(Rule(0), 0, 17), needsName ? null : Place(Txt(Roster.Name + "님으로 참여해요.", 14, false, Ink, true), 0, 17));
            nameEntry.Visibility = needsName && (!join || room != null) ? Visibility.Visible : Visibility.Collapsed;
            notice.Visibility = join && room == null ? Visibility.Collapsed : Visibility.Visible;
            button = Cmd(room != null ? "참여하기" : join ? "방 확인" : "만들기", () => _ = Submit());
            button.IsDefault = true;
            submit.Child = button;
            Validate();
        }
        async Task Submit()
        {
            if (!host.IsEnabled || !button.IsEnabled) return;
            host.IsEnabled = false;
            hint.Text = "";
            string? invite = null;
            try
            {
                if (join && target == null)
                {
                    if (previewRoom == null) return;
                    var room = await previewRoom(input.Text);
                    if (!host.IsVisible) return;
                    Stage(room);
                    host.IsEnabled = true;
                    if (!button.IsEnabled && (!needsName || room.Count >= 10)) back.Focus();
                    else if (needsName) nickname.Focus();
                    else button.Focus();
                    return;
                }
                if (cloud == null) return;
                var name = needsName ? nickname.Text : Roster.Name;
                if (target != null)
                {
                    await cloud.JoinAsync(name, input.Text, target.Id);
                    SelectRoom(target.Id, false);
                }
                else
                {
                    var room = await cloud.CreateAsync(name, input.Text);
                    invite = room.Id;
                    SelectRoom(invite, false);
                }
                if (host.IsVisible) host.Close();
                if (welcome != null) FinishWelcome(); else Publish();
            }
            catch (Exception ex) { hint.Text = ErrorText(ex); }
            finally { host.IsEnabled = true; }
            if (invite != null && !leaving) Invite(invite);
        }
        Stage(null);
        back.Click += (_, _) =>
        {
            Stage(null);
            input.Focus();
            input.SelectAll();
        };
        input.TextChanged += (_, _) => { if (target == null) Validate(); else Stage(null); };
        nickname.TextChanged += (_, _) => Validate();
        if (!demo) host.ContentRendered += (_, _) => input.Focus();
        var actions = Row(cancel, back, Place(submit, 8));
        actions.HorizontalAlignment = HorizontalAlignment.Right;
        return Col(Pair(Sym("\uE716", 17, Muted), title, 9, true), field, preview,
            nameEntry, notice, Place(hint, 0, 6), Place(actions, 0, 16));
    }
    static FrameworkElement ActiveInviteActions(bool full, Action expire, Action renew)
    {
        var revoke = Link("코드 만료", expire, Muted, 12.5);
        revoke.ToolTip = "지금 코드로 더 이상 참여할 수 없게 해요.";
        var actions = Row(revoke);
        if (!full)
        {
            var issue = Link("새 코드 받기", renew, Accent, 12.5);
            issue.ToolTip = "이전 코드를 만료시키고 새로 발급해요.";
            actions.Children.Add(issue);
        }
        return Pair(Txt(full ? "방 정원이 다 찼어요." : "30분간 여러 명이 참여해요.", 12.5, false, Muted, true), actions, 5);
    }

    void Manage(string id) => RoomActions(id, false);
    void Invite(string id) => RoomActions(id, true);
    void RoomActions(string id, bool invite)
    {
        if (!HasService()) return;
        var host = Dialog(invite ? "멤버 초대" : "스터디방 멤버", 414);
        var hint = Txt("", 13, false, WarningInk, true);
        var timer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(1) };
        TextBlock? countdown = null;
        object? displayed = null;

        async Task Run(Func<Task> action)
        {
            if (!host.IsEnabled) return;
            host.IsEnabled = false;
            try { await action(); hint.Text = ""; }
            catch (Exception e) { hint.Text = ErrorText(e); }
            finally
            {
                host.IsEnabled = true;
                if (host.IsVisible) Refresh(true);
            }
        }

        // Update only the clock each second. Rebuild controls on actual room
        // changes, never on routine study time updates or while editing.
        void Refresh(bool force = false)
        {
            var state = Roster;
            if (state.Rooms.FirstOrDefault(r => r.Id == id) is not { } room)
            {
                if (host.IsVisible) host.Close();
                return;
            }
            bool owner = state.Me == room.Owner;
            bool full = room.Ids.Count >= 10;
            var left = room.ExpiresAt is { } expiry ? expiry - DateTimeOffset.UtcNow : TimeSpan.Zero;
            bool activeCode = room.Code is { Length: 8 } && left > TimeSpan.Zero;
            var snapshot = (room.Name, room.Owner, room.AllowInvites, room.Code, room.ExpiresAt, activeCode,
                state.Name, string.Join(',', room.Ids), string.Join('\n', state.InRoom(id).Select(p => p.Name)));
            string remaining = TimeSpan.FromSeconds(Math.Max(0, Math.Ceiling(left.TotalSeconds))).ToString(@"mm\:ss") + " 남음";
            if (!force && snapshot.Equals(displayed))
            {
                if (countdown != null) countdown.Text = remaining;
                return;
            }
            if (!force) hint.Text = "";
            displayed = snapshot;
            countdown = null;
            var heading = Pair(Pair(Sym("\uE716", 19, Muted), Txt(room.Name, 19, true), 8, true),
                Txt($"{room.Ids.Count} / 10명", 12.5, true, Muted));
            var content = Col(heading);
            var actions = Row(Cmd("닫기", host.Close, false));
            actions.HorizontalAlignment = HorizontalAlignment.Right;
            if (invite)
            {
                content.Children.Add(Rule(16));
                if (!owner && !room.AllowInvites) content.Children.Add(HelpText("이 방에서는 방장만 초대할 수 있어요."));
                else if (activeCode)
                {
                    string field = room.Code!.Insert(4, "-");
                    countdown = Txt(remaining, 12.5, true, Muted);
                    content.Children.Add(Pair(Txt("초대 코드", 13, true), countdown));
                    // A server update may invalidate a visible code between timer ticks.
                    bool CurrentCode(bool needSpace)
                    {
                        var latest = Roster;
                        var current = latest.Rooms.FirstOrDefault(r => r.Id == id);
                        if (current?.Code == room.Code && current?.ExpiresAt is { } until && until > DateTimeOffset.UtcNow &&
                            (!needSpace || current.Ids.Count < 10) && (latest.Me == current.Owner || current.AllowInvites)) return true;
                        Refresh();
                        return false;
                    }
                    var copy = IconBtn("\uE8C8", "초대 코드 복사", () =>
                    {
                        if (!CurrentCode(true)) return;
                        try { Clipboard.SetText(field); hint.Text = "클립보드에 복사했어요."; hint.Foreground = Grass; }
                        catch (System.Runtime.InteropServices.ExternalException)
                        {
                            hint.Foreground = WarningInk;
                            hint.Text = "복사할 수 없어요. 코드를 직접 입력해 주세요.";
                        }
                    });
                    if (full) copy.Visibility = Visibility.Collapsed;
                    var code = Txt(field, 21, true);
                    code.FontFamily = new FontFamily("Consolas");
                    content.Children.Add(Place(Box(Pair(code, copy), Quiet, 12, 12), 0, 8, 0, 6));
                    content.Children.Add(ActiveInviteActions(full,
                        () => { if (CurrentCode(false)) _ = Run(() => cloud!.RevokeAsync(id)); },
                        () => { if (CurrentCode(true)) _ = Run(() => cloud!.InviteAsync(id)); }));
                }
                else if (full) content.Children.Add(HelpText("방 정원이 다 찼어요."));
                else
                {
                    content.Children.Add(HelpText("같은 코드로 30분 동안 여러 명이 참여할 수 있어요."));
                    var issue = Cmd("초대 코드 만들기", () => _ = Run(() => cloud!.InviteAsync(id)));
                    issue.IsDefault = true;
                    actions.Children.Add(Place(issue, 8));
                }
            }
            else
            {
                if (owner)
                {
                    var policy = Check("멤버 초대 허용", room.AllowInvites, allow => _ = Run(() => cloud!.PolicyAsync(id, allow)));
                    policy.ToolTip = "끄면 방장만 초대할 수 있고 다른 멤버가 만든 코드는 만료돼요.";
                    content.Children.Add(Place(policy, 0, 14));
                }
                content.Children.Add(Rule(10));
                var people = Col();
                foreach (string member in room.Ids.OrderByDescending(k => k == room.Owner))
                {
                    bool isMe = member == state.Me;
                    string name = isMe ? state.Name : state.Members.FirstOrDefault(p => p.Id == member)?.Name ?? "멤버";
                    FrameworkElement right = HelpText(member == room.Owner ? "방장" : "");
                    if (owner && !isMe)
                    {
                        right = Link("내보내기", () =>
                        {
                            if (MessageBox.Show(host, name + "님을 이 방에서 내보낼까요?\n이 방의 초대 코드가 모두 만료돼요. 다른 방과 개인 기록은 유지돼요.",
                                room.Name, MessageBoxButton.YesNo, MessageBoxImage.Question, MessageBoxResult.No) == MessageBoxResult.Yes)
                                _ = Run(() => cloud!.RemoveAsync(id, member));
                        }, Muted, 12.5);
                        AutomationProperties.SetName(right, name + "님을 방에서 내보내기");
                    }
                    var person = Txt(name, 14);
                    person.ToolTip = name;
                    var line = Pair(isMe ? Pair(person, Txt("나", 12, true, Accent), 6) : person, right);
                    line.Height = 39;
                    people.Children.Add(line);
                    people.Children.Add(Rule(0));
                }
                content.Children.Add(Scroll(people, 200));
                if (owner || room.AllowInvites)
                    actions.Children.Add(Place(Cmd("멤버 초대", () => { host.Close(); Invite(id); }), 8));
            }
            hint = Txt(hint.Text, 13, false, WarningInk, true);
            AutomationProperties.SetLiveSetting(hint, AutomationLiveSetting.Polite);
            FrameworkElement footer = actions;
            if (!invite && !owner)
            {
                var leave = Link("방 나가기", () =>
                {
                    if (MessageBox.Show(host, room.Name + "에서 나갈까요?\n다른 방과 개인 공부 기록은 그대로 남아요.",
                        room.Name, MessageBoxButton.YesNo, MessageBoxImage.Question, MessageBoxResult.No) == MessageBoxResult.Yes)
                        _ = Run(() => cloud!.LeaveAsync(id));
                }, Muted);
                leave.HorizontalAlignment = HorizontalAlignment.Left;
                footer = Pair(leave, actions);
            }
            host.Content = Scroll(Box(Col(content, Place(hint, 0, 8), Place(footer, 0, 12)), Paper, 0, 22));
        }
        Refresh();
        if (host.Content == null) return;
        timer.Tick += (_, _) => { if (host.IsVisible && host.IsEnabled) Refresh(); };
        timer.Start();
        try { host.ShowDialog(); }
        finally { timer.Stop(); }
    }
}
