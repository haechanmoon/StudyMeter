using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using static StudyMeter.UI;

namespace StudyMeter;

internal sealed partial class Desk
{
    static readonly StudyKind[] categories = [StudyKind.Study, StudyKind.Distract, StudyKind.Unclear, StudyKind.Away];

    static Brush CategoryInk(StudyKind kind) => kind switch
    {
        StudyKind.Study => Accent,
        StudyKind.Distract => Paint(0x92939d, 0x999ba8),
        StudyKind.Unclear => Paint(0xd6973c, 0xe5ab58),
        _ => Paint(0xd6d8df, 0x53555f)
    };

    static bool TryEdit(TextBlock message, Action edit)
    {
        message.Text = "";
        try { edit(); return true; }
        catch (ArgumentException ex) { message.Text = ex.Message; }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { message.Text = ErrorText(ex); }
        return false;
    }

    void EditActivity(DateOnly date, StudyActivity activity)
    {
        if (activity.IsChat) EditNamedActivity(date, activity.Name);
        else EditSource(date, activity);
    }

    // Weekly rows and the ChatGPT disclosure can represent several sources.
    // Avoid changing the first one silently or editing the entire group.
    void EditNamedActivity(DateOnly date, string name)
    {
        var entries = store.Day(date).Sources.Where(s => s.Kind == StudyKind.Study && s.Name == name).ToList();
        if (entries.Count == 1) { EditSource(date, entries[0]); return; }
        var host = Dialog("수정할 활동");
        var options = Col(Txt(name, 16, true, null, true), Place(Txt(FullDate(date), 13, false, Muted), 0, 5), Rule());
        foreach (var entry in entries)
        {
            string source = entry.Domain.Length == 0 ? entry.App : entry.App + "   " + entry.Domain;
            var row = Pair(Txt(source, 13.5, true), Txt(Brief(entry.Ms), 13, false, Muted));
            options.Children.Add(Btn(row, () => { host.Close(); EditSource(date, entry); }, source, null, 40, 5, true));
        }
        if (entries.Count == 0) options.Children.Add(Txt("분류가 바뀌었어요. 목록을 다시 열어 주세요.", 13, false, Muted, true));
        host.Content = Scroll(Box(options, Paper, 0, 20));
        host.ShowDialog();
    }

    void EditSource(DateOnly date, StudyActivity activity)
    {
        var host = Dialog("분류 수정");
        host.Content = Scroll(Box(EditView(host, date, activity), Paper, 0, 22));
        host.ShowDialog();
    }

    FrameworkElement EditView(Window host, DateOnly date, StudyActivity activity)
    {
        var info = Pair(ActivityIcon(activity), Col(Txt(activity.Name, 16, true, null, true),
            activity.Domain == "" ? null : Place(Txt(activity.Domain, 12, false, Muted, true), 0, 3),
            Place(Txt(FullDate(date), 12, false, Muted), 0, 4)), 10, true);
        var heading = Pair(info, Txt(Brief(activity.Ms), 14, true, Muted));
        bool eligible = store.CanRemember(activity);
        bool site = activity.Domain.Length > 0;
        bool quick = activity.Kind == StudyKind.Unclear && eligible;
        StudyKind selection = activity.Kind;
        StudyKind? saved = store.Apps.TryGetValue(activity.App, out var existing) ? existing : null;
        bool remember = quick;
        var message = Txt("", 13, false, WarningInk, true);
        var explanation = Txt("", 13, false, Muted, true);
        var chooser = Box(null);
        var options = Box(null);
        void Apply(StudyKind kind)
        {
            bool ok = TryEdit(message, () =>
            {
                if (kind == activity.Kind && remember && eligible && !site)
                    store.SetApp(activity.App, kind == StudyKind.Unclear ? null : kind);
                else store.Correct(date, activity, kind, remember);
            });
            if (!ok) return;
            host.Close();
            RecordsChanged();
        }
        if (quick)
        {
            void Hint(bool value)
            {
                remember = value;
                message.Text = "";
                explanation.Text = !remember ? "선택한 날의 미분류 시간만 바꿔요." :
                    site ? "다음부터 하위 도메인도 자동으로 분류해요." : "다음부터 이 앱을 자동으로 분류해요.";
            }
            Hint(true);
            var toggle = Check(site ? "앞으로도 이 사이트에 적용" : "앞으로도 이 앱에 적용", true, Hint);
            var actions = Split(Cmd("공부로 분류", () => Apply(StudyKind.Study), true, "\uE73E"),
                Cmd("공부에서 제외", () => Apply(StudyKind.Distract), false, "\uE738"), 8);
            return Col(heading, Rule(14), toggle, Place(explanation, 22, 1), message, Place(actions, 0, 16));
        }

        var apply = Cmd("수정", () => Apply(selection));
        apply.IsDefault = true;
        var cancel = Cmd("취소", host.Close, false);
        void DrawChoice()
        {
            chooser.Child = Segment(categories.Take(3).Select(KindLabel).ToArray(), (int)selection, i =>
            {
                selection = categories[i]; remember = false;
                message.Text = ""; DrawChoice();
            });
            bool allow = eligible && !site && selection != saved && (selection != StudyKind.Unclear || saved != null);
            void Update(bool value)
            {
                remember = value;
                apply.IsEnabled = selection != activity.Kind || remember && allow;
                explanation.Text = !remember ? "선택한 날의 이 활동만 수정해요." :
                    selection == StudyKind.Unclear ? "다음부터 앱을 다시 자동으로 판별해요." : "선택한 날과 앞으로의 기록에 적용해요.";
            }
            Update(remember && allow);
            options.Child = allow ? Check(selection == StudyKind.Unclear ? "저장한 앱 분류 해제" : "앞으로도 이 앱에 적용", remember, Update) : null;
        }
        DrawChoice();
        FrameworkElement link = site ? Link("사이트 설정", () => { host.Close(); OpenSites(activity.Domain); }) : Txt("");
        link.HorizontalAlignment = HorizontalAlignment.Left;
        return Col(heading, Rule(14), explanation, Place(chooser, 0, 12, 0, 5), options, message,
            Place(Pair(link, Row(cancel, Place(apply, 6))), 0, 12));
    }

    void Sites() => OpenSites("");

    void OpenSites(string address)
    {
        var host = Dialog("사이트 및 앱 관리", 524);
        host.Content = Scroll(Box(SitesView(host, address), Paper, 0, 22));
        host.ShowDialog();
    }

    FrameworkElement SitesView(Window host, string suggested = "")
    {
        var draft = store.EditRules();
        int tab = suggested != "" && store.SiteKind(suggested) == StudyKind.Distract ? 1 : 0;
        var message = Txt("", 13, false, WarningInk, true);
        var help = Txt("", 13, false, Muted, true);
        var input = Entry(suggested, 2048);
        AutomationProperties.SetName(input, "사이트 주소");
        input.ToolTip = "예) docs.example.com";
        var selector = Box(null);
        var items = Col();
        var list = Scroll(items, Math.Max(130, Math.Min(270, SystemParameters.WorkArea.Height - 356)));
        list.Height = list.MaxHeight;
        var add = Cmd("추가", () => { }, true, "\uE710");
        var field = Pair(input, add, 9);
        var restore = Link("기본 목록 복원", () => { }, Muted);
        add.Click += (_, _) => { if (Add()) Refresh(); };
        input.TextChanged += (_, _) => { add.IsEnabled = !string.IsNullOrWhiteSpace(input.Text); message.Text = ""; };
        input.KeyDown += (_, e) => { if (e.Key == Key.Enter) { e.Handled = true; if (Add()) Refresh(); } };
        restore.Click += (_, _) =>
        {
            if (MessageBox.Show(host, "직접 추가한 사이트를 지우고 기본 목록으로 되돌릴까요?", "기본 목록 복원",
                   MessageBoxButton.YesNo, MessageBoxImage.Question, MessageBoxResult.No) != MessageBoxResult.Yes) return;
            draft.ResetSites(); input.Clear(); Refresh();
        };
        restore.HorizontalAlignment = HorizontalAlignment.Left;
        bool Add()
        {
            if (tab == 2 || string.IsNullOrWhiteSpace(input.Text)) return true;
            if (!TryEdit(message, () => draft.SetSite(input.Text, categories[tab]))) return false;
            input.Clear();
            return true;
        }
        void Refresh(bool reset = true)
        {
            message.Text = "";
            string Caption(StudyKind kind) => $"{KindLabel(kind)}  {draft.Sites.Count(p => p.Value == kind)}";
            selector.Child = Segment([Caption(StudyKind.Study), Caption(StudyKind.Distract), $"저장한 앱  {draft.Apps.Count}"], tab, i =>
            {
                if (tab == i) return;
                if (i == 2 && !string.IsNullOrWhiteSpace(input.Text))
                {
                    message.Text = "입력한 주소를 추가하거나 지운 다음 앱 목록을 열어 주세요.";
                    return;
                }
                tab = i; Refresh();
            });
            bool app = tab == 2;
            help.Text = app ? "활동에서 저장한 앱 분류예요. 삭제하면 다음부터 자동으로 판별해요." :
                "하위 도메인에도 적용해요. 공부와 제외가 겹치면 제외가 우선해요.";
            restore.Visibility = field.Visibility = app ? Visibility.Collapsed : Visibility.Visible;
            add.IsEnabled = !string.IsNullOrWhiteSpace(input.Text);
            items.Children.Clear();
            var rules = app ? draft.Apps : draft.Sites;
            foreach (var entry in rules.Where(p => app || p.Value == categories[tab]).OrderBy(p => p.Key, StringComparer.OrdinalIgnoreCase))
            {
                string name = entry.Key;
                var icon = Sym(app ? "\uECAA" : entry.Value == StudyKind.Study ? "\uE73E" : "\uE738", 13, entry.Value == StudyKind.Study ? Accent : Muted);
                var label = Txt(name, 13.5); label.ToolTip = name;
                var trash = IconBtn("\uE74D", name + " 삭제", () =>
                {
                    if (app) draft.ForgetApp(name);
                    else
                    {
                        draft.SetSite(name, null);
                        if (StudyStore.Host(input.Text) == name) input.Clear();
                    }
                    Refresh(false);
                }, 13);
                var right = Row(app ? Place(Txt(KindLabel(entry.Value), 12, true, Muted), 0, 0, 8) : null, trash);
                items.Children.Add(Place(Pair(Pair(icon, label, 9, true), right), 8, 2, 4, 2));
            }
            if (items.Children.Count == 0)
                items.Children.Add(Center(Place(Txt(app ? "저장한 앱이 없어요." : "등록한 사이트가 없어요.", 13, false, Muted), 0, 36)));
            if (reset) list.ScrollToTop();
        }
        void SaveDraft()
        {
            if (!Add() || !TryEdit(message, draft.Save)) return;
            host.Close(); RecordsChanged();
        }
        Refresh();
        var footer = Pair(restore, Row(Cmd("취소", host.Close, false), Place(Cmd("저장", SaveDraft), 6)));
        return Col(Txt("사이트 및 앱 관리", 18, true), Place(help, 0, 7, 0, 14), selector,
            Place(field, 0, 12), message, Place(Card(list, 5), 0, 12), Place(footer, 0, 14));
    }

    static string SliceDuration(int ms) => ms switch
    {
        < 1000 => "1초 미만",
        < 60000 => $"{ms / 1000}초",
        _ => Brief(ms)
    };

    void MinuteDetails(DateOnly date, int? hour = null)
    {
        var host = Dialog("시간대별 활동", Math.Min(794, SystemParameters.WorkArea.Width - 24));
        host.Content = Scroll(Box(MinuteView(date, hour), Paper, 0, 22));
        host.ShowDialog();
    }

    FrameworkElement MinuteView(DateOnly date, int? hour = null)
    {
        var container = Box(null);
        var viewport = Scroll(Col(), Math.Clamp(SystemParameters.WorkArea.Height - 430, 125, 310));
        int selected = hour ?? -1;

        void Refresh()
        {
            var slices = store.Slices(date);
            var byPosition = slices.ToLookup(s => s.Position);
            var byHour = slices.ToLookup(s => s.Position / 60);
            var legend = Row();
            foreach (var kind in categories)
            {
                int ms = slices.Where(s => s.Kind == kind).Sum(s => s.Ms);
                if (ms == 0) continue;
                var marker = Box(null, CategoryInk(kind), 4); marker.Height = marker.Width = 8;
                legend.Children.Add(Place(Row(marker, Place(Txt(KindLabel(kind) + " " + SliceDuration(ms), 12, false, Muted), 6)), 0, 0, 16));
            }
            var bars = new UniformGrid { Columns = 24, Rows = 1 };
            var matrix = Col();
            var hourRows = new Dictionary<int, FrameworkElement>();
            var hourLabels = new Dictionary<int, TextBlock>();
            void Jump(int h)
            {
                selected = h;
                if (!hourRows.TryGetValue(h, out var row)) return;
                foreach (var (index, label) in hourLabels)
                {
                    label.Foreground = index == selected ? Accent : Muted;
                    label.FontWeight = index == selected ? FontWeights.SemiBold : FontWeights.Normal;
                }
                viewport.UpdateLayout();
                viewport.ScrollToVerticalOffset(row.TranslatePoint(new Point(), (UIElement)viewport.Content).Y);
                if (Motion) Fade(row, .28);
            }
            for (int h = 0; h < 24; h++)
            {
                int captured = h;
                bool active = h == selected;
                string label = $"{(h + 5) % 24:00}시";
                var stacks = Col(); stacks.VerticalAlignment = VerticalAlignment.Bottom;
                var tip = new List<string> { StudyStore.Clock(h * 60) + " – " + StudyStore.Clock((h + 1) * 60) };
                foreach (var kind in categories.Reverse())
                {
                    int ms = byHour[h].Where(s => s.Kind == kind).Sum(s => s.Ms);
                    if (ms == 0) continue;
                    tip.Add($"{KindLabel(kind)}  {SliceDuration(ms)}");
                    var bar = Box(null, CategoryInk(kind), 1.5);
                    bar.Height = Math.Max(1, 100d * ms / 3_600_000);
                    stacks.Children.Add(bar);
                }
                var stack = Box(stacks, Quiet, 3); stack.Height = 102;
                var tick = Center(Txt(h % 3 == 0 ? label[..2] : "", 11.5, false, Muted));
                var barButton = Btn(Col(Place(stack, 4, 0, 4), Place(tick, 0, 5)), () => Jump(captured),
                    string.Join("\n", tip), null, 129, 0, true);
                barButton.IsEnabled = byHour.Contains(h);
                bars.Children.Add(barButton);
                if (!byHour.Contains(h)) continue;

                var cells = new UniformGrid { Columns = 60, Rows = 1 };
                for (int m = 0; m < 60; m++)
                {
                    int position = h * 60 + m;
                    var values = byPosition[position].GroupBy(s => (s.App, s.Domain, s.Kind))
                        .Select(group => group.First() with { Ms = group.Sum(s => s.Ms) })
                        .OrderByDescending(s => s.Ms).ToArray();
                    FrameworkElement cell;
                    if (values.Length == 0) cell = Box(null, Quiet, 2);
                    else
                    {
                        string details = string.Join("\n", values.Select(s => $"{s.Name}   {KindLabel(s.Kind)}   {SliceDuration(s.Ms)}"));
                        var fill = Box(null, CategoryInk(values[0].Kind), 2); fill.Height = 19;
                        cell = Btn(fill, () =>
                        {
                            var owner = Window.GetWindow(container) ?? this;
                            EditMinute(owner, date, values, slices, Refresh);
                        }, StudyStore.Clock(position) + "\n" + details, null, 21, 0, true);
                        ToolTipService.SetInitialShowDelay(cell, 100);
                    }
                    cells.Children.Add(Place(cell, m > 0 && m % 10 == 0 ? 1.5 : 0, 0, .5));
                }
                var hourLabel = Txt(label, 12, active, active ? Accent : Muted); hourLabel.Width = 30;
                var row = Place(Pair(hourLabel, cells, 4, true), 0, 2, 6, 2);
                hourLabels[h] = hourLabel;
                hourRows[h] = row;
                matrix.Children.Add(row);
            }

            if (slices.Count == 0)
            {
                var empty = store.Day(date).Unreadable ? "기록을 읽을 수 없어요." : "이날의 활동 기록이 없어요.";
                matrix.Children.Add(Place(Center(Txt(empty, 13, false, Muted)), 0, 22));
            }
            double scroll = viewport.VerticalOffset;
            if (viewport.Parent is Panel previous) previous.Children.Remove(viewport);
            viewport.Content = matrix;
            var title = Pair(Txt("시간대별 활동", 18, true), Txt(FullDate(date), 13, false, Muted));
            var help = Txt("한 칸은 1분이에요. 칸을 눌러 1분 또는 이어진 구간을 수정하세요.", 13, false, Muted, true);
            container.Child = Col(title, Place(Card(Col(bars, Place(legend, 5, 8)), 12), 0, 15),
                Place(Txt("분 단위 기록", 15, true), 0, 19), slices.Count > 0 ? Place(help, 0, 6) : null, Place(viewport, 0, 12));
            if (scroll > 0) viewport.ScrollToVerticalOffset(scroll);
        }
        Refresh();
        if (selected >= 0)
        {
            void InitialScroll(object sender, RoutedEventArgs args)
            {
                viewport.Loaded -= InitialScroll;
                int count = store.Slices(date).Select(s => s.Position / 60).Distinct().Count(h => h < selected);
                viewport.ScrollToVerticalOffset(25 * count);
            }
            viewport.Loaded += InitialScroll;
        }
        return container;
    }

    void EditMinute(Window owner, DateOnly date, MinuteSlice[] values, List<MinuteSlice> daySlices, Action refresh)
    {
        var host = Dialog("분 단위 수정", 404);
        host.Owner = owner;
        var contents = Box(null);
        void Choose(MinuteSlice item)
        {
            var rows = daySlices.Where(s => s.App == item.App && s.Domain == item.Domain && s.Kind == item.Kind).ToArray();
            var measured = rows.Select(s => s.Position).ToHashSet();
            int start = item.Position, end = item.Position;
            while (measured.Contains(start - 1)) start--;
            while (measured.Contains(end + 1)) end++;
            bool whole = false;
            var selected = item.Kind;
            var choice = Box(null);
            var message = Txt("", 13, false, WarningInk, true);
            void SaveRange()
            {
                if (!TryEdit(message, () => store.CorrectMinutes(date, whole ? start : item.Position, whole ? end - start + 1 : 1, selected, item))) return;
                host.Close();
                RecordsChanged();
                refresh();
            }
            var save = Cmd("수정", SaveRange);
            save.IsDefault = true;
            void Pick(int kind)
            {
                selected = categories[kind];
                save.IsEnabled = item.Kind != selected;
                choice.Child = Segment(categories.Select(KindLabel).ToArray(), kind, Pick);
            }
            Pick((int)selected);
            var header = Pair(Txt(item.Name, 16, true, null, true), Txt(StudyStore.Clock(item.Position) + "   " + SliceDuration(item.Ms), 13, false, Muted));
            var span = rows.Where(s => s.Position >= start && s.Position <= end).Sum(s => s.Ms);
            var extend = Check($"{StudyStore.Clock(start)}–{StudyStore.Clock(end)} 전체 구간  ({SliceDuration(span)})", false, x => whole = x);
            var buttons = Row(Cmd("취소", host.Close, false), Place(save, 6));
            buttons.HorizontalAlignment = HorizontalAlignment.Right;
            contents.Child = Col(header, Rule(12), choice,
                start != end ? Place(extend, 0, 9) : null, message, Place(buttons, 0, 16));
        }
        if (values.Length == 1) Choose(values[0]);
        else
        {
            var list = Col(Txt(StudyStore.Clock(values[0].Position) + "  수정할 활동", 16, true), Rule());
            foreach (var item in values)
            {
                var line = Pair(Txt(item.Name, 14, true), Txt(KindLabel(item.Kind) + "   " + SliceDuration(item.Ms), 13, false, Muted));
                list.Children.Add(Btn(line, () => Choose(item), item.Name + " " + KindLabel(item.Kind), null, 42, 6, true));
            }
            contents.Child = list;
        }
        host.Content = Scroll(Box(contents, Paper, 0, 22));
        host.ShowDialog();
    }
}
