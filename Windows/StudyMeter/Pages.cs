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
    double HeadSize => compact ? 14.5 : 16.5;
    FrameworkElement DurationView(int m, double size)
    {
        var p = Row();
        void Add(int n, string unit, bool pad = false)
        {
            var t = Txt(n.ToString(pad ? "00" : "0"), size, true); t.FontWeight = FontWeights.Bold;
            p.Children.Add(t); p.Children.Add(Place(Txt(unit, Math.Max(size * .36, 13), true, Muted), 4, size * .24, 8));
        }
        if (m >= 60) Add(m / 60, "시간");
        Add(m % 60, "분", m >= 60); return p;
    }
    FrameworkElement TodayPage()
    {
        var d = store.Day(day); bool live = day == StudyStore.Today, goal = day.DayOfWeek != DayOfWeek.Sunday;
        var layout = new DockPanel();
        double height = ActualHeight > 0 ? ActualHeight : 746;
        var graph = HourGraph(d, Math.Clamp(height * .216, 104, 177) - (chartExpanded ? 20 : 0), chartExpanded);
        var low = Col(Place(Pair(Txt(chartExpanded ? "시간대별 활동" : "시간대별 공부", HeadSize, true),
            Link(chartExpanded ? "접기  ⌃" : "상세 보기  ›", () => { chartExpanded = !chartExpanded; DrawMain(); }, Muted)), 0, 0, 0, 6), Card(graph, compact ? 11 : 16));
        if (chartExpanded)
        {
            var legend = new WrapPanel { VerticalAlignment = VerticalAlignment.Center };
            foreach (var (k, n) in new[] { (StudyKind.Study, d.Minutes), (StudyKind.Distract, d.Distract), (StudyKind.Unclear, d.Unclear), (StudyKind.Away, d.Away) })
            {
                if (n == 0) continue;
                var swatch = Box(null, CategoryInk(k), 4); swatch.Width = swatch.Height = 8;
                legend.Children.Add(Place(Row(swatch, Place(Txt(KindLabel(k) + " " + Duration(n), 12, false, Muted), 5)), 0, 3, 13, 3));
            }
            low.Children.Add(Pair(legend, Link("분 단위 보기", () => MinuteDetails(day)), 4));
        }
        DockPanel.SetDock(low, Dock.Bottom); layout.Children.Add(low);
        var face = new Grid { Width = 290, Height = 290, Margin = new Thickness(0, 0, 0, 9) };
        face.Children.Add(new Dial(d.Minutes, goal));
        var center = Center(Col());
        if (live)
        {
            var status = Center(Row(Sym("\uE915", 9, currentStudy ? Grass : Muted), Place(Txt(CurrentStatus, 13.5, true, currentStudy ? Grass : Muted), 5)));
            status.MaxWidth = 190;
            if (status.Children[1] is TextBlock label) label.MaxWidth = 163;
            status.ToolTip = CurrentStatus;
            center.Children.Add(Place(status, 0, 0, 0, 10));
        }
        center.Children.Add(Center(Brief(d.StudyMs) == "1분 미만" ? Txt("1분 미만", 34, true) : DurationView(d.Minutes, 56)));
        if (goal)
        {
            var remaining = 480 - d.Minutes;
            var left = Center(Txt(remaining <= 0 ? "목표 달성" : Duration(remaining) + (live ? " 남음" : " 부족"), 16, true, remaining <= 0 ? Grass : Muted));
            if (live && remaining > 0)
            {
                var eta = DateTimeOffset.Now.AddMinutes(remaining);
                left.ToolTip = StudyStore.Key(eta) == day ? $"지금부터 계속 공부하면 {eta.ToOffset(TimeSpan.FromHours(9)):HH:mm}에 목표를 달성해요." : "새벽 5시에 새 학습일이 시작돼요.";
            }
            center.Children.Add(Place(left, 0, 2, 0, 20));
            center.Children.Add(Center(Row(Sym("\uE7C1", 13, Accent), Place(Txt("목표 8시간", 13, true, Muted), 6))));
        }
        else center.Children.Add(Center(Txt("일요일은 자유롭게 공부해요", 15, true, Muted)));
        face.Children.Add(center);
        var dial = new DockPanel();
        if (live)
        {
            var toggle = Center(Cmd(prefs.Running ? "측정 정지" : "측정 시작", () => ToggleMeasurement(), true, prefs.Running ? "\uE71A" : "\uE768", 39));
            DockPanel.SetDock(toggle, Dock.Bottom); dial.Children.Add(toggle);
        }
        dial.Children.Add(new Viewbox { Child = face, Stretch = Stretch.Uniform, StretchDirection = StretchDirection.DownOnly });
        dial.MaxHeight = 344; dial.VerticalAlignment = VerticalAlignment.Center;
        FrameworkElement right = Activities(d, false);
        var cols = Split(Place(dial, 0, 8, 0, 8), Place(right, 0, Math.Clamp((height - 600) * .17, 12, 40), 0, 8), compact ? 12 : 24, .50);
        layout.Children.Add(cols); return layout;
    }
    FrameworkElement HourGraph(DayStats d, double height = 125, bool expanded = false)
    {
        var series = expanded ? Enum.GetValues<StudyKind>().Select(k => (Label: KindLabel(k), Color: CategoryInk(k), Minutes: d.Hourly(k))).ToArray() : null;
        return new Plot(d.ExactHours, current: d.Day == StudyStore.Today ? HourIndex : -1)
        {
            Series = series,
            Height = height,
            Cursor = Cursors.Hand,
            Select = h => MinuteDetails(d.Day, h),
            Hint = h => $"{StudyStore.Clock(60 * h)} – {StudyStore.Clock(60 * (h + 1) % 1440)}   " + (series == null ? Duration(d.Hours[h]) : string.Join("\n", series.Select(line => line.Label + " " + Duration(line.Minutes[h]))))
        };
    }
    FrameworkElement ActivityIcon(StudyActivity item)
    {
        var (icon, color) = item.Name.ToLowerInvariant() switch
        {
            "chatgpt" => ("\uE8BD", Ink),
            "터미널" or "terminal" or "windows terminal" => ("\uE756", Ink),
            "youtube" or "유튜브" => ("\uE714", WarningInk),
            "백준" => ("\uE943", Paint(0x0074bb)),
            "코드트리" or "codetree" => ("\uE943", Grass),
            "github" => ("\uE950", Ink),
            "굿노트" or "goodnotes" => ("\uE70F", Accent),
            _ => (item.Domain.Length > 0 ? "\uE774" : "\uECAA", Muted)
        };
        return Box(Sym(icon, 16, color), Quiet, 7, 4);
    }
    FrameworkElement ActivityRows(IEnumerable<StudyActivity> values, List<ChatTime> chats, bool weekly = false)
    {
        var panel = Col(); int i = 0;
        foreach (var a in values)
        {
            if (i++ > 0) panel.Children.Add(Place(Rule(0), 43));
            var name = Txt(a.Name, compact ? 13.5 : 14.5, true);
            var info = Pair(ActivityIcon(a), filter == null && page == 0 ? Col(name, Txt(KindLabel(a.Kind), 11, false, Muted)) : name, 10, true);
            var row = Pair(info, Row(Txt(Brief(a.Ms), compact ? 13 : 14, true, Muted),
                a.IsChat ? Place(Sym("\uE76C", 10, Muted), 6) : null));
            panel.Children.Add(Btn(row, () =>
            {
                if (a.IsChat) Conversations(chats, weekly ? null : a);
                else if (!weekly) EditActivity(day, a);
                else ActivityDays(a);
            }, a.Name + "  " + Brief(a.Ms), null, compact ? 35 : 44, 8, true));
        }
        return panel;
    }
    FrameworkElement Activities(DayStats d, bool history)
    {
        var type = history ? StudyKind.Study : filter;
        var title = history ? "공부 내역" : type switch { StudyKind.Study => "공부한 활동", StudyKind.Distract => "제외한 활동", StudyKind.Unclear => "미분류", _ => "전체 활동" };
        var list = d.Activities.Where(a => type == null || a.Kind == type).ToList();
        if (!history && d.Activities.Count == 0)
        {
            return Center(Col(Center(Sym("\uE916", 32, Muted)), Place(Center(Txt(d.Unreadable ? "기록을 읽을 수 없어요." : "공부할 준비가 됐나요?", HeadSize, true)), 0, 15),
                Place(Center(Txt(day == today ? "측정을 시작하면 공부한 활동이 여기에 표시돼요." : "이날의 활동 기록이 없어요.", 13, false, Muted, true)), 0, 10), Place(Center(Link("공부 사이트 확인", Sites, Ink)), 0, 6)));
        }
        var area = new DockPanel { LastChildFill = true };
        FrameworkElement header = Txt(title, HeadSize, true);
        if (!history)
        {
            var chooser = Btn(Row(header, Place(Sym("\uE70D", 11, Muted), 7)), () => { }, title, null, 31, 0);
            chooser.Click += (_, _) => Options(chooser, [("공부한 활동", () => Set(StudyKind.Study)), ("제외한 활동", () => Set(StudyKind.Distract)), ("미분류", () => Set(StudyKind.Unclear)), ("전체 활동", () => Set(null))]);
            void Set(StudyKind? kind) { filter = kind; DrawMain(); }
            header = Pair(chooser, d.Activities.Any(x => x.Kind == StudyKind.Unclear) && type != StudyKind.Unclear ?
                Link(d.Unclear > 0 ? $"미분류 {d.Unclear}분 확인" : "미분류 확인", () => Set(StudyKind.Unclear), Accent, 12) : Txt(""));
        }
        DockPanel.SetDock(header, Dock.Top); area.Children.Add(Place(header, 0, 0, 0, 10));
        if (list.Count == 0) area.Children.Add(Txt("이 분류에 기록된 활동이 없어요.", 13, false, Muted));
        else
        {
            var rows = Scroll(ActivityRows(list, d.Chats), history ? double.PositiveInfinity : compact ? 215 : 269);
            var body = history ? Box(rows) : Box(rows, Paper, 13, 3, Stroke);
            body.VerticalAlignment = VerticalAlignment.Top; area.Children.Add(body);
        }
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
    int HeatColumns => Math.Clamp((int)((ActualWidth - (railHidden ? 0 : sideSlot.ActualWidth) - 140) / 19), 19, 53);
    void ShowHeatDate() => historyOffset = Math.Max(0, (StudyStore.Monday(StudyStore.Today).DayNumber - StudyStore.Monday(day).DayNumber) / 7 - HeatColumns + 1);
    FrameworkElement History()
    {
        var layout = new DockPanel();
        int columns = HeatColumns;
        var first = StudyStore.Monday(today).AddDays(-7 * (columns - 1 + historyOffset));
        var matrix = new UniformGrid { Rows = 8, Columns = columns };
        double size = compact ? 12.5 : 15.5;
        for (int y = -1; y < 7; y++)
            for (int x = 0; x < columns; x++)
            {
                var key = first.AddDays(x * 7 + y);
                if (y < 0)
                {
                    var month = key.AddDays(1);
                    var text = Txt(month.Day <= 7 ? $"{month.Month}" : "", 11.5, true, Muted);
                    matrix.Children.Add(Center(text)); continue;
                }
                if (key > today || key < new DateOnly(2000, 1, 3)) { matrix.Children.Add(new Border()); continue; }
                var value = store.Day(key);
                var fill = value.Unreadable ? WarningInk : value.StudyMs == 0 ? Pick : value.Minutes switch
                {
                    < 120 => Paint(0xd9d9ff, 0x383858),
                    < 240 => Paint(0xb4b3f7, 0x545490),
                    < 360 => Paint(0x908fe9, 0x7271bd),
                    < 480 => Paint(0x6a69da, 0x8786e6),
                    _ => Accent
                };
                var mark = Box(null, fill, 3, 0, key == day ? Ink : null); mark.Height = mark.Width = size;
                var tile = Btn(mark, () => { day = key; DrawMain(); }, FullDate(key) + "   " + Brief(value.StudyMs), null, size + 3, 0);
                tile.IsTabStop = key == day; matrix.Children.Add(tile);
            }
        var legend = Col(); foreach (var label in new[] { "", "월", "", "수", "", "금", "", "일" })
        {
            var l = Txt(label, 11.5, false, Muted); l.Height = size + 3; l.TextAlignment = TextAlignment.Center; legend.Children.Add(l);
        }
        var streak = Row(Sym("\uE945", 15, Paint(0xec7b35)), Place(Txt($"{store.Streak(today)}일 연속", 13, true), 6));
        var previous = IconBtn("\uE76B", "이전 기간", () => { if (first > new DateOnly(2000, 1, 3)) historyOffset += columns; DrawMain(); }, 12);
        var next = IconBtn("\uE76C", "다음 기간", () => { historyOffset = Math.Max(0, historyOffset - columns); DrawMain(); }, 12); next.IsEnabled = historyOffset > 0;
        var block = Col(Pair(streak, Row(Txt("0분", 12, false, Muted), Place(new Border { Child = Meter(1), Width = 36 }, 7, 0, 7), Txt("8시간 이상", 12, false, Muted), previous, next)),
            Pair(legend, matrix, 8, true));
        DockPanel.SetDock(block, Dock.Top); layout.Children.Add(Place(block, 0, 0, 0, compact ? 12 : 20));
        var d = store.Day(day);
        var stamp = Pair(Txt("공부 시간", HeadSize, true), Link("상세 보기  ›", () => MinuteDetails(day), Muted));
        var detail = Row(d.Start is int start ? Txt($"{StudyStore.Clock(start)} 시작", 13, false, Muted) : null,
            d.GoalAt is int goal ? Place(Txt($"{StudyStore.Clock(goal)} 달성", 12, false, Grass), 10) : null);
        var time = Txt(Brief(d.StudyMs), compact ? 22 : 28, true);
        var info = compact ? Col(time, Place(detail, 0, 4)) : Row(time, Place(detail, 14));
        var left = new DockPanel();
        var group = Col(stamp, Place(info, 0, 7, 0, 4)); DockPanel.SetDock(group, Dock.Top); left.Children.Add(group);
        left.Children.Add(HourGraph(d, double.NaN));
        layout.Children.Add(Split(Card(left, compact ? 12 : 19), Card(Activities(d, true), compact ? 12 : 19), 14, .56));
        return layout;
    }
    FrameworkElement Weekly()
    {
        var w = store.Week(week);
        var layout = new DockPanel();
        var total = Col(Row(Txt("하루 평균", 14, true), Place(Txt("(일요일 제외)", 12, false, Muted), 6)),
            Place(DurationView(w.Average, compact ? 32 : 40), 0, 6, 0, 9), Txt("주간 합계   " + Duration(w.Minutes), 13, true, Muted),
            Place(Txt(w.Delta is int delta ? (week == StudyStore.Monday(today) ? "지난주 같은 시각보다 " : "직전 주보다 ") + (delta == 0 ? "같아요" : Duration(Math.Abs(delta)) + (delta > 0 ? " 더" : " 덜")) : "비교할 기록 없음",
                      12.5, false, w.Delta > 0 ? Grass : Muted, true), 0, 9));
        total.VerticalAlignment = VerticalAlignment.Center;
        var graph = new Plot(w.Days.Select(d => (double)d.Minutes).ToArray(), true, current: today.DayNumber - week.DayNumber)
        {
            Cursor = Cursors.Hand,
            Height = compact ? 130 : 172,
            Hint = i => FullDate(w.Days[i].Day) + "  " + Brief(w.Days[i].StudyMs),
            Select = i => { if (w.Days[i].Day > today) return; day = w.Days[i].Day; page = 1; backToWeek = true; ShowHeatDate(); Draw(); }
        };
        var top = Card(Split(total, graph, 14, .36), compact ? 14 : 22); DockPanel.SetDock(top, Dock.Top); layout.Children.Add(Place(top, 0, 5, 0, compact ? 13 : 18));
        var left = new DockPanel(); var head = Txt("공부 내역", HeadSize, true); DockPanel.SetDock(head, Dock.Top); left.Children.Add(Place(head, 0, 0, 0, 12));
        left.Children.Add(w.Activities.Count == 0 ? Txt("이 주에 공부한 기록이 없어요.", 13, false, Muted) : Scroll(ActivityRows(w.Activities, w.Chats, true)));
        var pattern = Col(Pair(Txt("공부 패턴", HeadSize, true), Txt(w.TodayPreview ? "오늘" : SpanText(w.Pattern[0].Day, w.Pattern[^1].Day), 12, false, Muted)),
            Place(new Plot(w.PatternHours, pattern: true) { Height = compact ? 73 : 106 }, 0, 12, 0, 6));
        var table = Col(Pair(Txt("하루 공부 시간", 12, true, Muted), Txt("평균 시작 시각", 12, true, Muted)), Rule(7));
        foreach (var row in new[] { ("8시간 이상", w.LongStart), ("8시간 미만", w.ShortStart) })
            table.Children.Add(Place(Pair(Txt(row.Item1, 14, true), Txt(row.Item2 is int n ? StudyStore.Clock(n) : "—", 16, true)), 0, 3, 0, 3));
        var hint = w.StartDifference is int diff ? diff == 0 ? "두 그룹의 평균 시작 시각이 같아요." :
            $"8시간을 채운 날에는 평균 {Duration(Math.Abs(diff))} {(diff > 0 ? "일찍" : "늦게")} 시작했어요." : w.PendingStartMessage ?? "비교할 기록을 모으고 있어요.";
        var caption = Txt(hint, 13, true, Muted, true); caption.ToolTip = "8시간 이상 공부한 날과 미만인 날이 각각 이틀 이상이면 시작 시각을 비교해요.";
        pattern.Children.Add(Box(table, Paper, 11, 12, Stroke)); pattern.Children.Add(Place(caption, 0, 12));
        layout.Children.Add(Split(Card(left, compact ? 13 : 19), Card(Scroll(pattern), compact ? 13 : 19), 14, .49)); return layout;
    }
}
