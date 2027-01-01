using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Input;
using System.Windows.Media.Animation;
using System.Windows.Media.Imaging;
using System.Windows.Controls.Primitives;
using static StudyMeter.UI;

namespace StudyMeter;

internal sealed partial class Desk
{
    bool chartExpanded;
    double HeadSize => compact ? 14 : 16;
    static Brush SecondaryInk => Paint(0x484951, 0xc5c6ce);
    // Keep Korean units on the baseline of the full-size numerals.
    static FrameworkElement DurationView(int m, double size)
    {
        var p = Row();
        void Add(int n, string unit)
        {
            var digits = Txt(n.ToString(Korean), size, true);
            var label = Txt(unit, Math.Max(size * .41, 12), false, SecondaryInk);
            label.FontWeight = FontWeights.Medium;
            p.Children.Add(digits);
            p.Children.Add(Place(label, size * .1, size * .39, unit == "시간" ? size * .23 : 0));
        }
        if (m >= 60) Add(m / 60, "시간");
        Add(m % 60, "분");
        return p;
    }

    Plot.Frame? hourlyFrame, weeklyFrame, patternFrame;
    int? dayNumber, averageNumber, weekNumber;
    bool showMinutes;
    double? minuteOffset;
    bool ChartMotion => Motion && !demo;

    void ResetChartDetail()
    {
        chartExpanded = showMinutes = false;
        minuteOffset = null;
    }

    // Roll the old reading out as the new one moves in. Only the destination
    // participates in layout, so a change in digit count cannot move the cards.
    FrameworkElement ChartNumber(ref int? previous, int value, Func<int, FrameworkElement> display)
    {
        var old = previous;
        previous = value;
        var next = display(value);
        if (old is not int prior || prior == value || !ChartMotion) return next;
        int direction = value > prior ? 1 : -1;
        void Slide(FrameworkElement view, bool entering)
        {
            var shift = new TranslateTransform();
            view.RenderTransform = shift;
            double distance = direction * 12;
            var span = TimeSpan.FromMilliseconds(entering ? 220 : 145);
            shift.BeginAnimation(TranslateTransform.YProperty, new DoubleAnimation(entering ? distance : 0, entering ? 0 : -distance, span)
            {
                EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut }, FillBehavior = FillBehavior.Stop
            });
            view.Opacity = entering ? 1 : 0;
            view.BeginAnimation(OpacityProperty, new DoubleAnimation(entering ? 0 : 1, view.Opacity, span) { FillBehavior = FillBehavior.Stop });
        }
        var outgoing = display(prior);
        var layer = new Canvas { IsHitTestVisible = false, Children = { outgoing } };
        var result = new Grid { ClipToBounds = true, Children = { layer, next } };
        Slide(outgoing, false);
        Slide(next, true);
        return result;
    }

    FrameworkElement DayNumber(DayStats stats, double size) =>
        ChartNumber(ref dayNumber, stats.Unreadable ? -2 : stats.StudyMs is > 0 and < 60_000 ? -1 : stats.Minutes,
            value => value < 0 ? Txt(value == -2 ? "확인 불가" : "1분 미만", size * .62, true) : DurationView(value, size));

    Button ChartDisclosure()
    {
        var button = Link(chartExpanded ? "접기  ⌃" : "상세 보기  ›", () =>
        {
            if (chartExpanded) ResetChartDetail();
            else chartExpanded = true;
            DrawMain();
        }, Muted, compact ? 12 : 13);
        button.Height = page == 1 ? compact ? 18 : 21 : compact ? 24 : 28;
        button.Padding = new(2, 0, 2, 0);
        return button;
    }

    // Away is recorded by the sensors or explicitly set by an edit. Gaps in
    // acquisition (paused, sleeping or future time) stay blank.
    static Plot.Line[] HourlyLines(DayStats d) =>
        categories.Select(k => new Plot.Line(KindLabel(k), CategoryInk(k), d.ExactHourly(k))).ToArray();

    FrameworkElement ChartFooter(DayStats stats, Plot.Line[] lines)
    {
        var legend = new WrapPanel { VerticalAlignment = VerticalAlignment.Center };
        foreach (var line in lines)
        {
            var amount = stats.Unreadable ? "확인 불가" : Plot.Amount(line.Minutes.Sum());
            var swatch = Box(null, line.Color, 4); swatch.Width = swatch.Height = 8;
            legend.Children.Add(Place(Row(swatch, Place(Txt(line.Label + " " + amount, compact ? 12 : 13, false, SecondaryInk), 5)), 0, 3, compact ? 11 : 14, 3));
        }
        var toggle = Link(showMinutes ? "분 단위 접기" : "분 단위 보기", () =>
        {
            showMinutes = !showMinutes;
            minuteOffset = null;
            DrawMain();
        }, Accent, compact ? 12 : 13);
        toggle.IsEnabled = !stats.Unreadable && lines.Any(l => l.Minutes.Any(m => m > 0));
        toggle.Height = compact ? 28 : 32;
        return Place(Pair(legend, toggle, 4), 0, compact ? 4 : 7);
    }

    FrameworkElement WithMinutes(FrameworkElement pageBody)
    {
        if (!chartExpanded || !showMinutes) return pageBody;
        var minutes = Place(MinuteView(day), 0, compact ? 13 : 18);
        var content = Col(pageBody, minutes);
        content.MaxWidth = 1012;
        var viewer = Scroll(content);
        // Keep the summary and chart at their normal size. The grid extends
        // the page vertically and can be scrolled without a second window.
        pageBody.SetBinding(HeightProperty, new System.Windows.Data.Binding(nameof(ActualHeight)) { Source = viewer });
        var offset = minuteOffset;
        viewer.Loaded += (_, _) =>
        {
            if (offset == null && ChartMotion) Fade(minutes);
            viewer.ScrollToVerticalOffset(offset ?? Math.Min(viewer.ScrollableHeight, viewer.ViewportHeight * .54));
            viewer.ScrollChanged += (_, e) =>
            {
                if (e.OriginalSource == viewer && viewer.IsLoaded) minuteOffset = viewer.VerticalOffset;
            };
        };
        return viewer;
    }

    FrameworkElement TodayPage()
    {
        var d = store.Day(day); bool live = day == StudyStore.Today, goal = day.DayOfWeek != DayOfWeek.Sunday;
        var layout = new DockPanel { MaxWidth = 1012 };
        double height = ActualHeight > 0 ? ActualHeight : 746;
        var lines = HourlyLines(d);
        var graph = HourGraph(d, lines, Math.Clamp(height * .40 - (compact ? 93 : 119) - (chartExpanded ? 26 : 0), 90, 214));
        var low = Col(Place(Pair(Txt(chartExpanded ? "시간대별 활동" : "시간대별 공부", HeadSize, true),
            ChartDisclosure()), 0, 0, 0, 6), Card(graph, compact ? 11 : 16));
        if (chartExpanded) low.Children.Add(ChartFooter(d, lines));
        DockPanel.SetDock(low, Dock.Bottom); layout.Children.Add(low);
        var face = new Grid { Width = 290, Height = 290 };
        face.Children.Add(new Dial(d.StudyMs / 60000d, goal));
        var center = Center(Col());
        if (live)
        {
            var tone = currentStudy ? Grass : Muted;
            var dot = Box(null, tone, 4);
            dot.Width = dot.Height = 7;
            var status = Center(Row(dot, Place(Txt(CurrentStatus, 14, false, tone), 8)));
            status.MaxWidth = 190;
            if (status.Children[1] is TextBlock label) label.MaxWidth = 163;
            status.ToolTip = CurrentStatus;
            center.Children.Add(Place(status, 0, 0, 0, 10));
        }
        center.Children.Add(Center(DayNumber(d, 59)));
        if (goal)
        {
            var remaining = 480 - d.Minutes;
            var left = Center(Txt(remaining <= 0 ? "목표 달성" : Duration(remaining) + (live ? " 남음" : " 부족"), 16, false, remaining <= 0 ? Grass : SecondaryInk));
            if (live && remaining > 0)
            {
                var eta = DateTimeOffset.Now.AddMinutes(remaining);
                left.ToolTip = StudyStore.Key(eta) == day ? $"지금부터 계속 공부하면 {eta.ToOffset(TimeSpan.FromHours(9)):HH:mm}에 목표를 달성해요." : "새벽 5시에 새 학습일이 시작돼요.";
            }
            center.Children.Add(Place(left, 0, 2, 0, 20));
            center.Children.Add(Center(Row(Sym("\uE7C1", 13, Accent), Place(Txt("목표 8시간", 13, false, SecondaryInk), 6))));
        }
        else center.Children.Add(Center(Txt("일요일은 자유롭게 공부해요", 15, true, Muted)));
        face.Children.Add(center);
        var dial = new DockPanel();
        if (live)
        {
            var toggle = Center(Cmd(prefs.Running ? "측정 정지" : "측정 시작", () => ToggleMeasurement(), !prefs.Running, prefs.Running ? "\uE769" : "\uE768", compact ? 33 : 39));
            DockPanel.SetDock(toggle, Dock.Bottom); dial.Children.Add(Place(toggle, 0, compact ? 10 : 18));
        }
        dial.Children.Add(new Viewbox { Child = face, Stretch = Stretch.Uniform, StretchDirection = StretchDirection.DownOnly });
        dial.MaxHeight = Math.Clamp((height - 64) * .42 + 57, 260, 396); dial.VerticalAlignment = VerticalAlignment.Center;
        FrameworkElement right = Activities(d, false);
        var cols = Split(Place(dial, 0, compact ? 6 : 12, 0, compact ? 4 : 14),
            Place(right, 0, compact ? 23 : 43, 0, 8), compact ? 14 : 26, .55);
        layout.Children.Add(cols); return WithMinutes(layout);
    }

    Plot HourGraph(DayStats d, Plot.Line[] lines, double height = double.NaN) =>
        new(lines, ref hourlyFrame, ChartMotion, d.Day == StudyStore.Today ? HourIndex : -1,
            expanded: chartExpanded, unreadable: d.Unreadable) { Height = height };

    FrameworkElement ActivityIcon(StudyActivity item)
    {
        var tint = SecondaryInk;
        var size = compact ? 17 : 19;
        FrameworkElement LineIcon(string path) => new System.Windows.Shapes.Path
        {
            Data = Geometry.Parse(path), Stroke = tint, StrokeThickness = 1.35, StrokeLineJoin = PenLineJoin.Round,
            StrokeStartLineCap = PenLineCap.Round, StrokeEndLineCap = PenLineCap.Round, Stretch = Stretch.Uniform,
            Width = size, Height = size, VerticalAlignment = VerticalAlignment.Center
        };
        switch (item.Name.ToLowerInvariant())
        {
            case "chatgpt":
                var emblem = new Grid { Width = 24, Height = 24, VerticalAlignment = VerticalAlignment.Center };
                for (int n = 0; n < 6; n++)
                {
                    var arm = new System.Windows.Shapes.Path
                    {
                        Data = Geometry.Parse("M 7,12 L 7,6.6 A 5,5 0 0 1 16.5,4.4 L 12,7 L 12,10"),
                        Stroke = tint, StrokeThickness = 1.3, StrokeLineJoin = PenLineJoin.Round,
                        RenderTransform = new RotateTransform(n * 60, 12, 12)
                    };
                    emblem.Children.Add(arm);
                }
                return new Viewbox { Width = size, Height = size, Child = new Border { Width = 24, Height = 24, Child = emblem } };
            case "github" or "코드트리" or "프로그래머스" or "leetcode":
                return LineIcon("M 6,4 L 1,9 L 6,14 M 13,1 L 9,17 M 16,4 L 21,9 L 16,14");
            case "터미널" or "terminal" or "windows terminal":
                return LineIcon("M 3,1 H 19 Q 21,1 21,3 V 15 Q 21,17 19,17 H 3 Q 1,17 1,15 V 3 Q 1,1 3,1 Z M 5,5 L 8,8 5,11 M 10,11 H 15");
            case "우리경영아카데미" or "인프런":
                return LineIcon("M 1,7 L 12,2 23,7 12,12 Z M 5,9 V 14 Q 12,19 19,14 V 9 M 22,8 V 15");
        }
        string code = item.Name.ToLowerInvariant() switch
        {
            "youtube" or "유튜브" => "\uE714",
            "백준" or "intellij idea" or "visual studio code" => "\uE943",
            "굿노트" or "goodnotes" => "\uE70F",
            "슬랙" or "slack" or "카카오톡" or "kakaotalk" => "\uE8BD",
            _ => item.Domain.Length > 0 ? "\uE774" : "\uECAA"
        };
        return Sym(code, size - 3, tint);
    }

    static string ActivityTime(long ms)
    {
        var minutes = ms / 60_000;
        if (minutes == 0) return ms > 0 ? "1분 미만" : "0분";
        if (minutes < 60) return $"{minutes}분";
        return $"{minutes / 60}시간" + (minutes % 60 == 0 ? "" : $" {minutes % 60}분");
    }

    FrameworkElement ActivityDuration(StudyActivity item, bool live)
    {
        var value = Txt("", compact ? 14 : 15.5, true, live ? Grass : Ink);
        void Add(int number, string unit)
        {
            value.Inlines.Add(new System.Windows.Documents.Run(number.ToString(Korean)));
            value.Inlines.Add(new System.Windows.Documents.Run("\u2009" + unit)
            {
                FontSize = compact ? 12 : 12.5, FontWeight = FontWeights.Normal,
                Foreground = live ? Grass : SecondaryInk
            });
        }
        if (item.Minutes >= 60) Add(item.Minutes / 60, "시간");
        if (item.Minutes == 0) Add(1, "분 미만");
        else if (item.Minutes % 60 > 0)
        {
            if (item.Minutes >= 60) value.Inlines.Add(" ");
            Add(item.Minutes % 60, "분");
        }
        return live ? Row(Place(Sym("\uE70F", 12, Grass), 0, 0, 5), value) : value;
    }

    FrameworkElement ActivityCard(IEnumerable<StudyActivity> list, bool weekly = false, bool history = false)
    {
        var panel = Col();
        var current = !weekly && !history && day == today && currentStudy ? store.Current : null;
        double height = compact ? (history || weekly ? 33 : 35) : (history ? 43 : 44);
        double inset = compact ? 9 : 15;
        int count = 0;
        foreach (var a in list)
        {
            bool live = current != null && a.Kind == StudyKind.Study &&
                (a.IsChat ? StudyStore.IsChat(current.App, current.Domain) : a.App == current.App && a.Domain == current.Domain);
            var name = Txt(a.Name, compact ? 13.5 : 14.5);
            FrameworkElement label = name;
            if (a.IsChat)
            {
                label = Pair(name, Sym("\uE76C", 10, Muted), 5);
                label.HorizontalAlignment = HorizontalAlignment.Left;
            }
            var reason = store.BrowserReason(a);
            if (reason != null && filter == StudyKind.Unclear && !weekly && !history)
            {
                name.TextTrimming = TextTrimming.CharacterEllipsis;
                label = Pair(name, Txt(reason, 11, false, Muted), 7);
            }
            var icon = Box(ActivityIcon(a));
            icon.Width = 20;
            var info = Pair(icon, label, compact ? 8 : 13, true);
            FrameworkElement clock = ActivityDuration(a, live);
            if (filter == null && !history && !weekly)
            {
                var dot = Box(null, CategoryInk(a.Kind), 3);
                dot.Width = dot.Height = 6;
                clock = Row(dot, Place(Txt(KindLabel(a.Kind), compact ? 11 : 12, false, Muted), 4, 0, compact ? 8 : 12), clock);
            }
            var text = $"{a.Name}, {(live ? "공부 중" : KindLabel(a.Kind))}, {ActivityTime(a.Ms)}";
            var row = Btn(Pair(info, clock, 6), () => { }, text, null, height, inset, true);
            string source = a.Domain.Length > 0 && !weekly ? a.App + " · " + a.Domain : a.Name;
            row.ToolTip = a.IsChat ? "대화별 공부 시간 보기" : reason == null ? source + " 분류 수정" : source + " — " + reason;
            row.Click += (_, _) => OpenActivity(row, a, weekly);
            if (count++ == 0) panel.Children.Add(row);
            else
            {
                var divider = Place(Rule(0), inset + (compact ? 29 : 34), 0, inset + 1);
                divider.VerticalAlignment = VerticalAlignment.Top;
                divider.IsHitTestVisible = false;
                panel.Children.Add(new Grid { Children = { row, divider } });
            }
        }
        var rows = Scroll(panel, history ? double.PositiveInfinity : height * Math.Min(count, 6));
        var card = Box(rows, Paper, compact ? 12 : 15, 0, Stroke);
        double pad = history ? (compact ? 5 : 9) : 3;
        card.Padding = new(0, pad, 0, pad);
        if (!history) card.VerticalAlignment = VerticalAlignment.Top;
        return card;
    }

    FrameworkElement Activities(DayStats d, bool history)
    {
        var type = history ? StudyKind.Study : filter;
        var title = history ? "공부 내역" : type switch { StudyKind.Study => "공부한 활동", StudyKind.Distract => "제외한 활동", StudyKind.Unclear => "미분류", _ => "전체 활동" };
        var list = d.Activities.Where(a => type == null || a.Kind == type).ToList();
        if (!history && d.Activities.Count == 0)
        {
            bool past = day != today;
            var heading = d.Unreadable ? "기록을 읽을 수 없어요." : past ? "이날은 기록이 없어요" :
                prefs.Running ? "첫 기록을 기다리고 있어요" : "공부할 준비가 됐나요?";
            var message = prefs.Running ? "공부할 앱이나 사이트를 열면 자동으로 기록해요." : "측정을 시작하면 공부한 활동이 여기에 표시돼요.";
            var empty = Col(Center(Sym(past ? "\uE787" : "\uE916", 32, Muted)), Place(Center(Txt(heading, HeadSize, true)), 0, 14));
            if (!past && !d.Unreadable) empty.Children.Add(Place(Center(Txt(message, 13, false, Muted, true)), 0, 10));
            if (!d.Unreadable) empty.Children.Add(Place(Center(past
                ? Link("오늘로 돌아가기", () => Navigate(0), Ink)
                : Link("공부 사이트 확인", Sites, Ink)), 0, 6));
            return Center(empty);
        }
        var area = new DockPanel();
        FrameworkElement header = Txt(title, HeadSize, true);
        if (history) header.Height = compact ? 18 : 21;
        else
        {
            void Set(StudyKind? kind) { filter = kind; DrawMain(); }
            var chooser = Btn(Row(header, Place(Sym("\uE70D", 10, Muted), 6)), () => { }, title, null, 28, 0);
            chooser.HorizontalAlignment = HorizontalAlignment.Left;
            chooser.ToolTip = "보여 줄 활동 선택";
            chooser.Click += (_, _) => Options(chooser, [("공부한 활동", () => Set(StudyKind.Study)), ("제외한 활동", () => Set(StudyKind.Distract)), ("미분류", () => Set(StudyKind.Unclear)), ("전체 활동", () => Set(null))]);
            var unclear = d.Activities.Where(x => x.Kind == StudyKind.Unclear).Sum(x => x.Ms);
            double size = compact ? 12 : 13;
            header = chooser;
            if (type == StudyKind.Unclear)
            {
                var back = Btn(Row(Sym("\uE76B", 10, Accent), Place(Txt("공부한 활동", size, false, Accent), 4)),
                    () => Set(StudyKind.Study), "공부한 활동으로 돌아가기", null, 28, 3);
                header = Pair(chooser, back, 5);
            }
            else if (unclear > 0)
            {
                var caption = "미분류 " + ActivityTime(unclear);
                var next = Btn(Row(Txt(caption, size, false, SecondaryInk), Place(Sym("\uE76C", 10, Muted), 5)),
                    () => Set(StudyKind.Unclear), caption + " 확인", Paint(0xf3f3f5, 0x2a2a30), compact ? 24 : 26, 8);
                header = Pair(chooser, next, 5);
            }
        }
        DockPanel.SetDock(header, Dock.Top);
        area.Children.Add(Place(header, 0, 0, 0, history ? (compact ? 7 : 10) : (compact ? 6 : 13)));
        if (list.Count == 0)
        {
            var message = Txt(history ? "공부 기록이 없어요." : type == StudyKind.Study ? "아직 공부로 기록된 활동이 없어요." : "해당하는 활동이 없어요.", compact ? 12.5 : 14, false, Muted, true);
            var empty = Box(history ? Center(message) : message, Paper, compact ? 12 : 15, compact ? 12 : 16, Stroke);
            if (!history) empty.VerticalAlignment = VerticalAlignment.Top;
            area.Children.Add(empty);
        }
        else area.Children.Add(ActivityCard(list, history: history));
        return area;
    }

    double HeatPitch => compact ? 19 : 27;
    double HeatWidth => Math.Clamp(ActualWidth - (railHidden ? 0 : Math.Clamp(ActualWidth * .21, 188, 223))
        - (compact ? 42 : 68), 520, 1012);
    int HeatColumns => Math.Clamp((int)((HeatWidth - 22) / HeatPitch), 18, 53);
    void ShowHeatDate()
    {
        int weeks = (StudyStore.Monday(today).DayNumber - StudyStore.Monday(day).DayNumber) / 7;
        if (weeks < HeatColumns) historyOffset = 0;
        else if (weeks < historyOffset || weeks >= historyOffset + HeatColumns)
            historyOffset = Math.Max(0, weeks - HeatColumns * 2 / 5);
    }

    // The two cached matrices (sidebar open / closed) keep their real buttons
    // and keyboard focus while only the selected day's content changes.
    readonly record struct HeatKey(DateOnly First, DateOnly Today, int Columns, bool Compact, bool Dark);
    static readonly ControlTemplate HeatSkin = (ControlTemplate)System.Windows.Markup.XamlReader.Parse("""
        <ControlTemplate TargetType="Button" xmlns="http://schemas.microsoft.com/winfx/2006/xaml/presentation">
            <Border Background="Transparent">
                <ContentPresenter HorizontalAlignment="Center" VerticalAlignment="Center"/>
            </Border>
        </ControlTemplate>
        """);

    sealed class HeatCell
    {
        public readonly DateOnly Date;
        public readonly Button Tile;
        public readonly Border Mark;
        public (long StudyMs, bool Unreadable)? Value;
        readonly Border ring;
        readonly UniformGrid matrix;
        bool highlighted, selected;

        public HeatCell(DateOnly date, UniformGrid grid, double size)
        {
            Date = date; matrix = grid;
            double radius = size * .24;
            Mark = Box(null, null, radius);
            Mark.Height = Mark.Width = size;
            ring = Box(Mark, null, radius + 2, 1, Brushes.Transparent);
            Tile = new Button
            {
                Content = ring, Template = HeatSkin, Cursor = Cursors.Hand, Tag = this,
                IsTabStop = false, FocusVisualStyle = null
            };
            Tile.MouseEnter += (_, _) => Hover(true);
            Tile.MouseLeave += (_, _) => Hover(false);
            Tile.GotKeyboardFocus += (_, _) => Hover(true);
            Tile.LostKeyboardFocus += (_, _) => Hover(Tile.IsMouseOver);
        }

        public void Select(bool selected)
        {
            if (this.selected == selected && Tile.IsTabStop == selected) return;
            this.selected = Tile.IsTabStop = selected;
            Mark.BorderThickness = new(selected ? 1 : 0);
            Mark.BorderBrush = selected ? Ink : Brushes.Transparent;
            System.Windows.Automation.AutomationProperties.SetItemStatus(Tile, selected ? "선택됨" : "");
            if (highlighted) Lift();
        }

        void Lift()
        {
            if (!Motion) return;
            if (ring.RenderTransform is not TranslateTransform move)
                ring.RenderTransform = move = new TranslateTransform();
            double from = move.Y;
            move.Y = highlighted && !selected ? -1 : 0;
            move.BeginAnimation(TranslateTransform.YProperty, Ease(from, move.Y));
        }

        static DoubleAnimation Ease(double from, double to) => new(from, to, TimeSpan.FromMilliseconds(130))
        {
            EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut }, FillBehavior = FillBehavior.Stop
        };

        internal void Hover(bool show)
        {
            if (show == highlighted) return;
            highlighted = show;
            string label = System.Windows.Automation.AutomationProperties.GetName(Tile);
            if (show) matrix.Tag = label;
            else if (Equals(matrix.Tag, label)) matrix.Tag = "";
            // Animate only the outer ring. Neither the fill nor the hit
            // rectangle moves under the pointer as it crosses tile edges.
            if (ring.BorderBrush.IsFrozen)
                ring.BorderBrush = new SolidColorBrush(((SolidColorBrush)SecondaryInk).Color) { Opacity = 0 };
            var ink = ring.BorderBrush;
            double from = ink.Opacity;
            ink.Opacity = show ? 1 : 0;
            ink.BeginAnimation(Brush.OpacityProperty, Motion ? Ease(from, ink.Opacity) : null);
            Lift();
        }
    }

    sealed record HeatCalendar(HeatKey Key, UniformGrid Grid, List<HeatCell> Cells);
    readonly HeatCalendar?[] heatCalendars = new HeatCalendar?[2];
    Border? heatSlot;

    HeatCalendar BuildCalendar(HeatKey range)
    {
        var matrix = new UniformGrid { Rows = 8, Columns = range.Columns, Height = HeatPitch * 8, Tag = "" };
        KeyboardNavigation.SetDirectionalNavigation(matrix, KeyboardNavigationMode.Contained);
        var cells = new List<HeatCell>(7 * range.Columns);
        for (int y = -1; y < 7; y++)
            for (int x = 0; x < range.Columns; x++)
            {
                var key = range.First.AddDays(x * 7 + y);
                if (y < 0)
                {
                    var month = key.AddDays(x == 0 ? 8 : 1);
                    bool display = x == 0 || x >= 2 && x + 1 < range.Columns && month.Day <= 7;
                    var text = Txt(display ? $"{month.Month}월" : "", compact ? 10 : 11.5, false, Muted);
                    text.TextTrimming = TextTrimming.None;
                    matrix.Children.Add(Center(text)); continue;
                }
                if (key > range.Today || key < new DateOnly(2000, 1, 3)) { matrix.Children.Add(new Border()); continue; }
                var cell = new HeatCell(key, matrix, compact ? 15 : 22);
                cells.Add(cell);
                matrix.Children.Add(cell.Tile);
            }
        matrix.Unloaded += (_, _) =>
        {
            foreach (var cell in cells) cell.Hover(false);
        };
        matrix.PreviewKeyDown += (_, e) =>
        {
            if (e.OriginalSource is not Button { Tag: HeatCell origin }) return;
            int delta = e.Key switch { Key.Left => -7, Key.Right => 7, Key.Up => -1, Key.Down => 1, _ => 0 };
            if (delta == 0) return;
            var next = origin.Date.AddDays(delta);
            cells.FirstOrDefault(c => c.Date == next)?.Tile.Focus();
            e.Handled = true;
        };
        return new(range, matrix, cells);
    }

    HeatCalendar Calendar(HeatKey range, Brush[] shades)
    {
        int index = railHidden ? 1 : 0;
        var calendar = heatCalendars[index];
        if (calendar == null || calendar.Key != range)
            calendar = heatCalendars[index] = BuildCalendar(range);
        foreach (var cell in calendar.Cells)
        {
            var value = store.DayTotal(cell.Date);
            if (cell.Value != value)
            {
                cell.Value = value;
                var total = value.StudyMs;
                int shade = total == 0 ? 0 : (total / 60_000) switch
                {
                    < 180 => 1, < 300 => 2, < 420 => 3, < 480 => 4, _ => 5
                };
                cell.Mark.Background = value.Unreadable ? WarningInk : shades[shade];
                cell.Mark.Child = value.Unreadable ? Center(Txt("!", 10, true, Paper)) : null;
                var label = FullDate(cell.Date) + "   " + (value.Unreadable ? "확인 불가" : Brief(total));
                System.Windows.Automation.AutomationProperties.SetName(cell.Tile, label);
            }
            cell.Select(cell.Date == day);
        }
        // Paging the matrix can leave the selected day outside the range.
        if (calendar.Cells.Count > 0 && !calendar.Cells.Any(c => c.Tile.IsTabStop))
            calendar.Cells[0].Tile.IsTabStop = true;
        return calendar;
    }

    FrameworkElement History()
    {
        var layout = new DockPanel { MaxWidth = 1012 };
        int columns = HeatColumns;
        var first = StudyStore.Monday(today).AddDays(-7 * (columns - 1 + historyOffset));
        Brush[] shades = [Paint(0xededf2, 0x34353b), Paint(0xd9d9ff, 0x41415f), Paint(0xb4b3f7, 0x56568d),
            Paint(0x908fe9, 0x7271bd), Paint(0x6a69da, 0x8786e6), Accent];
        var calendar = Calendar(new(first, today, columns, compact, Dark), shades);
        var matrix = heatSlot = new Border { Child = calendar.Grid };
        var readout = Center(Txt("", compact ? 12 : 13, false, SecondaryInk));
        readout.SetBinding(TextBlock.TextProperty, new System.Windows.Data.Binding(nameof(Tag)) { Source = calendar.Grid });
        var legend = Col();
        foreach (var label in new[] { "", "월", "", "수", "", "금", "", "일" })
        {
            var l = Txt(label, 11.5, false, Muted);
            l.Height = HeatPitch; l.TextAlignment = TextAlignment.Center; legend.Children.Add(l);
        }
        var flame = new System.Windows.Shapes.Path
        {
            Data = Geometry.Parse("M 9,1 C 16,4 20,9 17,15 C 14,22 3,20 2,14 Q 1,10 5,7 L 6,11 Q 9,8 9,1 Z M 10,9 Q 10,12 8,13 C 5,18 14,19 13,14 Q 13,11 10,9 Z"),
            Fill = Accent, Width = 14, Height = 15, Stretch = Stretch.Uniform
        };
        var streak = Row(flame, Place(Txt($"{store.Streak(today)}일 연속", 13, true), 6));
        var previous = IconBtn("\uE76B", "이전 기간", () => { if (first > new DateOnly(2000, 1, 3)) historyOffset += columns; DrawMain(); }, 11);
        previous.IsEnabled = first > new DateOnly(2000, 1, 3);
        var next = IconBtn("\uE76C", "다음 기간", () => { historyOffset = Math.Max(0, historyOffset - columns); DrawMain(); }, 11);
        next.IsEnabled = historyOffset > 0;
        var scale = Row(Place(Txt("0분", 12, false, Muted), 0, 0, 4));
        foreach (var shade in shades)
        {
            var cell = Box(null, shade, 2); cell.Width = cell.Height = 10;
            scale.Children.Add(Place(cell, 0, 0, 3));
        }
        scale.Children.Add(Txt("8시간 이상", 12, false, Muted));
        scale.Children.Add(previous); scale.Children.Add(next);

        var headline = Pair(Pair(streak, readout, 6, true), scale, 6);
        var block = Col(headline, Pair(legend, matrix, 9, true), Rule(compact ? 5 : 13));
        DockPanel.SetDock(block, Dock.Top);
        layout.Children.Add(Place(block, 0, compact ? 1 : 14));
        var panel = new Border { Child = HistoryDay(false) };
        matrix.AddHandler(Button.ClickEvent, new RoutedEventHandler((_, args) =>
        {
            if (args.OriginalSource is not Button { Tag: HeatCell cell } || cell.Date == day) return;
            calendar.Cells.FirstOrDefault(c => c.Tile.IsTabStop)?.Select(false);
            cell.Select(true);
            day = cell.Date;
            bool rebuild = showMinutes;
            ResetChartDetail();
            if (rebuild) DrawMain();
            else panel.Child = HistoryDay(true);
        }));
        layout.Children.Add(panel);
        return WithMinutes(layout);
    }

    FrameworkElement HistoryDay(bool changed)
    {
        var layout = new DockPanel();
        var yesterday = IconBtn("\uE76B", "이전", () => MoveDate(-1), 12);
        var tomorrow = IconBtn("\uE76C", "다음", () => MoveDate(1), 12);
        var reset = Link("오늘로", () => MoveDate(0));
        yesterday.IsEnabled = day > new DateOnly(2000, 1, 3);
        tomorrow.IsEnabled = reset.IsEnabled = day < today;
        var dates = Pair(Row(yesterday, Btn(Txt(day.Year == today.Year ? FullDate(day) : $"{day.Year}년 {FullDate(day)}", HeadSize, true), PickDate, "선택한 날짜 변경"), tomorrow), reset);
        DockPanel.SetDock(dates, Dock.Top);
        layout.Children.Add(Place(dates, 0, 0, 0, compact ? 7 : 15));

        var d = store.Day(day);
        var lines = HourlyLines(d);
        if (chartExpanded)
        {
            var footer = ChartFooter(d, lines);
            DockPanel.SetDock(footer, Dock.Bottom);
            layout.Children.Add(footer);
        }
        var stamp = Pair(Txt("공부 시간", HeadSize, true), ChartDisclosure());
        var detail = Col(d.Start is int start ? Row(Sym("\uE823", 11, Muted), Place(Txt("첫 공부", 12, false, Muted), 5),
            Place(Txt(StudyStore.Clock(start), 12, true), 5)) : null,
            d.GoalAt is int goal ? Place(Txt($"{StudyStore.Clock(goal)} 달성", 12, false, Grass), 0, 3) : null);
        detail.VerticalAlignment = VerticalAlignment.Center;
        var time = DayNumber(d, compact ? 29 : 42);
        var info = Pair(new Viewbox { Child = time, StretchDirection = StretchDirection.DownOnly, HorizontalAlignment = HorizontalAlignment.Left }, detail, 5);
        var inner = new DockPanel();
        DockPanel.SetDock(info, Dock.Top);
        inner.Children.Add(info); inner.Children.Add(HourGraph(d, lines));
        var left = new DockPanel();
        DockPanel.SetDock(stamp, Dock.Top);
        left.Children.Add(Place(stamp, 0, 0, 0, compact ? 7 : 10));
        left.Children.Add(Card(inner, compact ? 11 : 20));
        var activities = Activities(d, true);
        if (changed && ChartMotion) Fade(activities, .16);
        layout.Children.Add(Split(left, activities, compact ? 15 : 20, .59));
        return layout;
    }

    FrameworkElement Weekly()
    {
        var w = store.Week(week);
        var layout = new DockPanel { MaxWidth = 1012 };
        bool currentWeek = week == StudyStore.Monday(today);
        var deltaText = w.Delta switch
        {
            null => "비교할 기록 없음",
            0 => currentWeek ? "지난주 같은 시각과 동일" : "직전 주와 같아요",
            int delta => (currentWeek ? "지난주 같은 시각보다 " : "직전 주보다 ") +
                         Duration(Math.Abs(delta)) + (delta > 0 ? " 증가" : " 감소")
        };
        var average = Col(Row(Txt("하루 평균", 14, true), Place(Txt("(일요일 제외)", 12, false, Muted), 7)),
            Place(ChartNumber(ref averageNumber, w.Average, n => DurationView(n, compact ? 32 : 41)), 0, 6));
        var sum = Row(Txt("주간 합계", 13, false, SecondaryInk), Place(ChartNumber(ref weekNumber, w.Minutes, n => Txt(Duration(n), compact ? 19 : 22, true)), 10));
        sum.HorizontalAlignment = HorizontalAlignment.Right;
        var deltaLabel = Txt(deltaText, 12.5, false, w.Delta > 0 ? Grass : Muted);
        deltaLabel.HorizontalAlignment = HorizontalAlignment.Right;
        var totals = Col(sum, Place(deltaLabel, 0, compact ? 4 : 8));
        totals.VerticalAlignment = VerticalAlignment.Center;
        var totalsByDay = new Plot.Line("공부", Accent, w.Days.Select(d => d.StudyMs / 60000d).ToArray());
        var graph = new Plot([totalsByDay], ref weeklyFrame, ChartMotion, today.DayNumber - week.DayNumber, week: w.Days)
        {
            Height = compact ? 111 : 155,
            SelectDay = i =>
            {
                if (w.Days[i].Day > today) return;
                ResetChartDetail();
                day = w.Days[i].Day;
                page = 1; backToWeek = true;
                ShowHeatDate();
                Draw();
            }
        };
        var top = Card(Col(Pair(average, totals), Place(graph, 0, compact ? 8 : 16)), compact ? 14 : 21);
        DockPanel.SetDock(top, Dock.Top);
        layout.Children.Add(Place(top, 0, compact ? 13 : 24, 0, compact ? 17 : 27));

        var left = new DockPanel();
        var head = Txt("공부 내역", HeadSize, true);
        DockPanel.SetDock(head, Dock.Top);
        left.Children.Add(Place(head, 0, 0, 0, compact ? 9 : 15));
        if (w.Activities.Count == 0)
        {
            var empty = Txt("이 주에 공부한 기록이 없어요.", 13, false, Muted);
            empty.VerticalAlignment = VerticalAlignment.Top; left.Children.Add(empty);
        }
        else left.Children.Add(ActivityCard(w.Activities, weekly: true));

        var period = w.TodayPreview ? "오늘" : "최근 4주   " + SpanText(w.Pattern[0].Day, w.Pattern[^1].Day);
        var pattern = Col(Pair(Txt("공부 패턴", HeadSize, true), Txt(period, compact ? 11 : 12, false, Muted)),
            Place(new Plot([new("공부 총합", Accent, w.PatternHours)], ref patternFrame, ChartMotion, pattern: true) { Height = compact ? 60 : 93 }, 0, compact ? 7 : 13, 0, compact ? 7 : 13));
        var caption = Txt("", compact ? 12 : 14, false, Ink, true);
        if (w.TodayPreview && w.Days.FirstOrDefault(d => d.Day == today)?.Start is int startTime)
            caption.Text = $"오늘은 {StudyStore.Clock(startTime)}에 공부를 시작했어요.";
        else if (w.StartDifference is int diff && diff != 0)
        {
            caption.Inlines.Add("8시간을 채운 날에는 다른 날보다\n평균 ");
            caption.Inlines.Add(new System.Windows.Documents.Run(Duration(Math.Abs(diff)) + (diff > 0 ? " 일찍" : " 늦게"))
                { Foreground = Accent, FontWeight = FontWeights.SemiBold });
            caption.Inlines.Add(" 공부를 시작했어요.");
        }
        else caption.Text = w.StartDifference == 0 ? "두 그룹의 평균 시작 시각이 같아요." : w.PendingStartMessage ?? "비교할 기록을 모으고 있어요.";
        caption.ToolTip = "8시간 이상 공부한 날과 미만인 날이 각각 이틀 이상이면 시작 시각을 비교해요.";
        pattern.Children.Add(Place(caption, 0, 0, 0, compact ? 8 : 17));
        int spacing = compact ? 4 : 8;
        var table = Col(Place(Pair(Txt("하루 공부 시간", 12, false, Muted), Txt("평균 시작 시각", 12, false, Muted)), 10, spacing, 10, spacing));
        foreach (var (name, minute) in new[] { ("8시간 이상", w.LongStart), ("8시간 미만", w.ShortStart) })
        {
            table.Children.Add(Rule(0));
            FrameworkElement start = Txt("—", 16, false, Muted);
            if (minute is int n)
            {
                var hour = (n / 60 + 5) % 24;
                start = Row(Txt(hour < 12 ? "오전" : "오후", 12, false, Muted),
                    Place(Txt($"{(hour + 11) % 12 + 1}:{n % 60:00}", compact ? 17 : 20, true, name == "8시간 이상" ? Accent : Ink), 5));
            }
            table.Children.Add(Place(Pair(Txt(name, compact ? 13 : 14, true), start), 10, spacing, 10, spacing));
        }
        pattern.Children.Add(Box(table, Paper, 11, 0, Stroke));
        layout.Children.Add(Split(left, Scroll(pattern), compact ? 26 : 45, .445));
        return layout;
    }
}
