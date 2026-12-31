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

    FrameworkElement TodayPage()
    {
        var d = store.Day(day); bool live = day == StudyStore.Today, goal = day.DayOfWeek != DayOfWeek.Sunday;
        var layout = new DockPanel { MaxWidth = 1012 };
        double height = ActualHeight > 0 ? ActualHeight : 746;
        var graph = HourGraph(d, Math.Clamp(height * .40 - (compact ? 93 : 119), 79, 214) - (chartExpanded ? 26 : 0), chartExpanded);
        var low = Col(Place(Pair(Txt(chartExpanded ? "시간대별 활동" : "시간대별 공부", HeadSize, true),
            Link(chartExpanded ? "접기  ⌃" : "상세 보기  ›", () => { chartExpanded = !chartExpanded; DrawMain(); }, Muted)), 0, 0, 0, 6), Card(graph, compact ? 11 : 16));
        if (chartExpanded)
        {
            var legend = new WrapPanel { VerticalAlignment = VerticalAlignment.Center };
            foreach (var k in categories)
            {
                var n = (int)Math.Round(d.ExactHourly(k).Sum() * 60000);
                if (n == 0) continue;
                var swatch = Box(null, CategoryInk(k), 4); swatch.Width = swatch.Height = 8;
                legend.Children.Add(Place(Row(swatch, Place(Txt(KindLabel(k) + " " + SliceDuration(n), 12, false, Muted), 5)), 0, 3, 13, 3));
            }
            low.Children.Add(Pair(legend, Link("분 단위 보기", () => MinuteDetails(day)), 4));
        }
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
        center.Children.Add(Center(Brief(d.StudyMs) == "1분 미만" ? Txt("1분 미만", 34, true) : DurationView(d.Minutes, 59)));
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
        layout.Children.Add(cols); return layout;
    }
    FrameworkElement HourGraph(DayStats d, double height = 125, bool expanded = false)
    {
        var series = expanded ? categories.Select(k => (Label: KindLabel(k), Color: CategoryInk(k), Minutes: d.ExactHourly(k))).ToArray() : null;
        var hours = d.ExactHours;
        var now = d.Day == StudyStore.Today ? HourIndex : -1;
        static string Time(double minutes) => minutes <= 0 ? "0분" : SliceDuration((int)Math.Round(minutes * 60000));
        return new Plot(hours, current: now)
        {
            Series = series,
            Height = height,
            Focusable = true,
            Cursor = Cursors.Hand,
            Select = h => MinuteDetails(d.Day, h),
            Hint = h =>
            {
                var range = $"{StudyStore.Clock(60 * h)} – {StudyStore.Clock(60 * (h + 1))}";
                var labels = series?.Where(line => line.Minutes[h] > 0)
                    .Select(line => line.Label + " " + Time(line.Minutes[h])).ToArray();
                return range + "\n" + (labels is { Length: > 0 } ? string.Join("\n", labels) : "공부 " + Time(hours[h]));
            }
        };
    }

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

    FrameworkElement ActivityRows(IEnumerable<StudyActivity> values, List<ChatTime> chats, bool weekly = false)
    {
        var panel = Col();
        int i = 0;
        string? active = page == 0 && day == today && prefs.Running && store.Current is { } sample
            ? StudyStore.DisplayName(sample.App, sample.Domain) : null;
        foreach (var a in values)
        {
            if (i++ > 0) panel.Children.Add(Place(Rule(0), compact ? 32 : 42));
            bool running = active == a.Name && store.Current is { } current && store.Classify(current) == a.Kind;
            var name = Txt(a.Name, compact ? 13 : 14.5);
            name.FontWeight = FontWeights.Medium;
            FrameworkElement label = name;
            if (a.IsChat)
            {
                label = Pair(name, Sym("\uE76C", 10, Muted), 5);
                label.HorizontalAlignment = HorizontalAlignment.Left;
            }
            if (filter == null && page == 0) label = Col(label, Txt(KindLabel(a.Kind), 11, false, Muted));
            var info = Pair(ActivityIcon(a), label, compact ? 6 : 9, true);
            var clock = Txt(Brief(a.Ms), compact ? 12.5 : 14, true, running ? Grass : Ink);
            var trailing = Row(running ? Place(Sym("\uE70F", 12, Grass), 0, 0, 5) : null, clock);
            var row = Pair(info, trailing, 6);
            panel.Children.Add(Btn(row, () =>
            {
                if (a.IsChat) Conversations(chats, weekly ? null : a);
                else if (!weekly) EditActivity(day, a);
                else ActivityDays(a);
            }, a.Name + "  " + Brief(a.Ms), null, compact ? 32 : 43, compact ? 7 : 12, true));
        }
        return panel;
    }

    FrameworkElement ActivityCard(IEnumerable<StudyActivity> list, List<ChatTime> chats, bool weekly = false)
    {
        var rows = Scroll(ActivityRows(list, chats, weekly));
        var card = Box(rows, Paper, compact ? 12 : 15, 1, Stroke);
        card.VerticalAlignment = VerticalAlignment.Top;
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
        if (!history)
        {
            var chooser = Btn(Row(header, Place(Sym("\uE70D", 11, Muted), 7)), () => { }, title, null, 31, 0);
            chooser.HorizontalAlignment = HorizontalAlignment.Left;
            chooser.Click += (_, _) => Options(chooser, [("공부한 활동", () => Set(StudyKind.Study)), ("제외한 활동", () => Set(StudyKind.Distract)), ("미분류", () => Set(StudyKind.Unclear)), ("전체 활동", () => Set(null))]);
            void Set(StudyKind? kind) { filter = kind; DrawMain(); }
            header = Pair(chooser, d.Activities.Any(x => x.Kind == StudyKind.Unclear) && type != StudyKind.Unclear ?
                Link(d.Unclear > 0 ? $"미분류 {d.Unclear}분 확인" : "미분류 확인", () => Set(StudyKind.Unclear), Accent, 12) : Txt(""));
        }
        DockPanel.SetDock(header, Dock.Top);
        area.Children.Add(Place(header, 0, 0, 0, compact ? 7 : 10));
        if (list.Count == 0)
        {
            var message = Txt(history ? "이날은 공부 기록이 없어요." : "이 분류에 기록된 활동이 없어요.", 13, false, Muted, true);
            message.VerticalAlignment = VerticalAlignment.Top;
            area.Children.Add(message);
        }
        else area.Children.Add(ActivityCard(list, d.Chats));
        return area;
    }

    void Conversations(List<ChatTime> chats, StudyActivity? activity)
    {
        var items = Col();
        foreach (var chat in chats) items.Children.Add(Place(Pair(Txt(chat.Title, 14, true, null, true), Txt(Brief(chat.Ms), 13, false, Muted)), 0, 7, 0, 7));
        var body = Col(Txt(activity == null ? SpanText(week, week.AddDays(6)) : FullDate(day), 13, false, Muted), Rule(), Scroll(items, 310),
            activity == null ? null : Place(Link("분류 수정", () => EditActivity(day, activity)), 0, 12));
        Popup("ChatGPT", body, 488);
    }
    void ActivityDays(StudyActivity a)
    {
        var list = Col();
        foreach (var d in store.Week(week).Days)
        {
            var value = d.Activities.Where(x => x.Kind == StudyKind.Study && x.Name == a.Name).Sum(x => x.Ms);
            if (value > 0) list.Children.Add(Btn(Pair(Txt(FullDate(d.Day)), Txt(Brief(value), 14, true)), () => EditNamedActivity(d.Day, a.Name), FullDate(d.Day), null, 40, 7, true));
        }
        Popup(a.Name, list);
    }
    double HeatPitch => compact ? 19 : 27;
    double HeatWidth => Math.Clamp(ActualWidth - (railHidden ? 0 : Math.Clamp(ActualWidth * .21, 188, 223))
        - (compact ? 42 : 68), 520, 1012);
    int HeatColumns => Math.Clamp((int)((HeatWidth - 22) / HeatPitch), 18, 53);
    void ShowHeatDate() => historyOffset = Math.Max(0, (StudyStore.Monday(StudyStore.Today).DayNumber - StudyStore.Monday(day).DayNumber) / 7 - HeatColumns + 1);

    // Keep only the two most recent layouts (sidebar open / closed).
    // Each date remains a real, labelled button with normal keyboard navigation.
    readonly record struct HeatKey(DateOnly First, DateOnly Today, int Columns, bool Compact, bool Dark);
    sealed class HeatCell(DateOnly date, Button button, Border mark)
    {
        public readonly DateOnly Date = date;
        public readonly Button Tile = button;
        public readonly Border Mark = mark;
        public (long StudyMs, bool Unreadable)? Value;
    }
    sealed record HeatCalendar(HeatKey Key, UniformGrid Grid, List<HeatCell> Cells);
    readonly HeatCalendar?[] heatCalendars = new HeatCalendar?[2];
    Border? heatSlot;

    HeatCalendar BuildCalendar(HeatKey range)
    {
        var matrix = new UniformGrid { Rows = 8, Columns = range.Columns, Height = HeatPitch * 8 };
        double size = compact ? 15 : 22;
        var cells = new List<HeatCell>(7 * range.Columns);
        for (int y = -1; y < 7; y++)
            for (int x = 0; x < range.Columns; x++)
            {
                var key = range.First.AddDays(x * 7 + y);
                if (y < 0)
                {
                    var month = key.AddDays(1);
                    var text = Txt(month.Day <= 7 ? $"{month.Month}월" : "", compact ? 10 : 11.5, false, Muted);
                    text.TextTrimming = TextTrimming.None;
                    matrix.Children.Add(Center(text)); continue;
                }
                if (key > range.Today || key < new DateOnly(2000, 1, 3)) { matrix.Children.Add(new Border()); continue; }
                var mark = Box(null, null, compact ? 3 : 5);
                mark.Height = mark.Width = size;
                var tile = Btn(mark, () => { day = key; DrawMain(); }, height: HeatPitch, pad: 0);
                tile.IsTabStop = false;
                cells.Add(new(key, tile, mark));
                matrix.Children.Add(tile);
            }
        return new(range, matrix, cells);
    }

    Border Calendar(HeatKey range, Brush[] shades)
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
                cell.Mark.Background = value.Unreadable ? WarningInk : shades[total == 0 ? 0 : (int)Math.Min(5, 1 + total / 7_200_000)];
                var label = FullDate(cell.Date) + "   " + Brief(total);
                cell.Tile.ToolTip = label;
                System.Windows.Automation.AutomationProperties.SetName(cell.Tile, label);
            }
            bool selected = cell.Date == day;
            if (cell.Tile.IsTabStop == selected) continue;
            cell.Tile.IsTabStop = selected;
            cell.Mark.BorderThickness = new(selected ? 1 : 0);
            cell.Mark.BorderBrush = selected ? Ink : Brushes.Transparent;
        }
        return heatSlot = new Border { Child = calendar.Grid };
    }

    FrameworkElement History()
    {
        var layout = new DockPanel { MaxWidth = 1012 };
        int columns = HeatColumns;
        var first = StudyStore.Monday(today).AddDays(-7 * (columns - 1 + historyOffset));
        Brush[] shades = [Paint(0xededf2, 0x34353b), Paint(0xd9d9ff, 0x41415f), Paint(0xb4b3f7, 0x56568d),
            Paint(0x908fe9, 0x7271bd), Paint(0x6a69da, 0x8786e6), Accent];
        var matrix = Calendar(new(first, today, columns, compact, Dark), shades);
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

        var yesterday = IconBtn("\uE76B", "이전", () => MoveDate(-1), 12);
        var tomorrow = IconBtn("\uE76C", "다음", () => MoveDate(1), 12);
        var reset = Link("오늘로", () => MoveDate(0));
        yesterday.IsEnabled = day > new DateOnly(2000, 1, 3);
        tomorrow.IsEnabled = reset.IsEnabled = day < today;
        var dates = Pair(Row(yesterday, Btn(Txt(day.Year == today.Year ? FullDate(day) : $"{day.Year}년 {FullDate(day)}", HeadSize, true), PickDate, "선택한 날짜 변경"), tomorrow), reset);
        var block = Col(Pair(streak, scale), Pair(legend, matrix, 9, true), Rule(compact ? 5 : 13), dates);
        DockPanel.SetDock(block, Dock.Top);
        layout.Children.Add(Place(block, 0, compact ? 1 : 14, 0, compact ? 7 : 15));

        var d = store.Day(day);
        var stamp = Btn(Row(Txt("공부 시간", HeadSize, true), Place(Sym("\uE76C", 11, Muted), 6)), () => MinuteDetails(day), "시간대별 활동", null, compact ? 18 : 21, 0);
        stamp.HorizontalAlignment = HorizontalAlignment.Left;
        var detail = Col(d.Start is int start ? Row(Sym("\uE823", 11, Muted), Place(Txt("첫 공부", 12, false, Muted), 5),
            Place(Txt(StudyStore.Clock(start), 12, true), 5)) : null,
            d.GoalAt is int goal ? Place(Txt($"{StudyStore.Clock(goal)} 달성", 12, false, Grass), 0, 3) : null);
        detail.VerticalAlignment = VerticalAlignment.Center;
        FrameworkElement time = d.StudyMs is > 0 and < 60000 ? Txt("1분 미만", 21, true) : DurationView(d.Minutes, compact ? 29 : 42);
        var info = Pair(new Viewbox { Child = time, StretchDirection = StretchDirection.DownOnly, HorizontalAlignment = HorizontalAlignment.Left }, detail, 5);
        var inner = new DockPanel();
        DockPanel.SetDock(info, Dock.Top);
        inner.Children.Add(info); inner.Children.Add(HourGraph(d, double.NaN));
        var left = new DockPanel();
        DockPanel.SetDock(stamp, Dock.Top);
        left.Children.Add(Place(stamp, 0, 0, 0, compact ? 7 : 10));
        left.Children.Add(Card(inner, compact ? 11 : 20));
        layout.Children.Add(Split(left, Activities(d, true), compact ? 15 : 20, .59));
        return layout;
    }

    FrameworkElement Weekly()
    {
        var w = store.Week(week);
        var layout = new DockPanel { MaxWidth = 1012 };
        var deltaText = w.Delta is int delta ? (week == StudyStore.Monday(today) ? "지난주 같은 시각보다 " : "직전 주보다 ") +
            (delta == 0 ? "같아요" : Duration(Math.Abs(delta)) + (delta > 0 ? " 더" : " 덜")) : "비교할 기록 없음";
        var average = Col(Row(Txt("하루 평균", 14, true), Place(Txt("(일요일 제외)", 12, false, Muted), 7)),
            Place(DurationView(w.Average, compact ? 32 : 41), 0, 6));
        var sum = Row(Txt("주간 합계", 13, false, SecondaryInk), Place(Txt(Duration(w.Minutes), compact ? 19 : 22, true), 10));
        sum.HorizontalAlignment = HorizontalAlignment.Right;
        var deltaLabel = Txt(deltaText, 12.5, false, w.Delta > 0 ? Grass : Muted);
        deltaLabel.HorizontalAlignment = HorizontalAlignment.Right;
        var totals = Col(sum, Place(deltaLabel, 0, compact ? 4 : 8));
        totals.VerticalAlignment = VerticalAlignment.Center;
        var graph = new Plot(w.Days.Select(d => d.StudyMs / 60000d).ToArray(), true, current: today.DayNumber - week.DayNumber)
        {
            Cursor = Cursors.Hand, Focusable = true, Height = compact ? 111 : 155,
            Hint = i => FullDate(w.Days[i].Day) + "  " + Brief(w.Days[i].StudyMs),
            Select = i => { if (w.Days[i].Day > today) return; day = w.Days[i].Day; page = 1; backToWeek = true; ShowHeatDate(); Draw(); }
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
        else left.Children.Add(ActivityCard(w.Activities, w.Chats, true));

        var period = w.TodayPreview ? "오늘" : "최근 4주   " + SpanText(w.Pattern[0].Day, w.Pattern[^1].Day);
        var pattern = Col(Pair(Txt("공부 패턴", HeadSize, true), Txt(period, compact ? 11 : 12, false, Muted)),
            Place(new Plot(w.PatternHours, pattern: true) { Height = compact ? 60 : 93 }, 0, compact ? 7 : 13, 0, compact ? 7 : 13));
        var caption = Txt("", compact ? 12 : 14, false, Ink, true);
        if (w.StartDifference is int diff && diff != 0)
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
