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

    FrameworkElement ActivityEditor(DateOnly date, StudyActivity activity, Action dismiss, FrameworkElement? scope = null)
    {
        bool site = activity.Domain.Length > 0;
        bool eligible = store.CanRemember(activity);
        StudyKind? saved = store.Apps.TryGetValue(activity.App, out var existing) ? existing : null;
        bool quick = activity.Kind == StudyKind.Unclear && eligible && (site || saved == null);
        // Register an unfamiliar site by default. An application rule is always opt-in.
        bool remember = quick && site;
        var selection = activity.Kind;
        var duration = ActivityTime(activity.Ms);
        var heading = Txt(quick && site ? activity.Domain : activity.Name, 14, true, null, true);
        heading.MaxHeight = heading.LineHeight * 2;
        heading.TextTrimming = TextTrimming.CharacterEllipsis;
        heading.ToolTip = activity.Domain.Length > 0 ? activity.Domain : activity.Name;
        var message = Txt("", 12.5, false, WarningInk, true);
        message.Visibility = Visibility.Collapsed;
        var explanation = Txt("", 13, false, Muted, true);
        var reason = store.BrowserReason(activity);
        var note = reason == null ? null : Place(Txt(reason + (site ? "" :
            "  주소 표시줄이 보이는 일반 창에서 다시 확인해 주세요."), 12, false, Muted, true), 0, 5);
        void ClearError() => message.Visibility = Visibility.Collapsed;
        void Apply(StudyKind kind)
        {
            bool ok = TryEdit(message, () =>
            {
                // Correct intentionally ignores same-category edits. A user can
                // still choose to save or clear just the future application rule.
                if (kind == activity.Kind && remember && eligible && !site)
                    store.SetApp(activity.App, kind == StudyKind.Unclear ? null : kind);
                else store.Correct(date, activity, kind, remember);
            });
            if (!ok) { message.Visibility = Visibility.Visible; return; }
            dismiss();
            if (page == 0 && filter == StudyKind.Unclear && !store.Day(date).Activities.Any(a => a.Kind == StudyKind.Unclear))
                filter = StudyKind.Study;
            RecordsChanged();
        }
        if (quick)
        {
            void Hint(bool value)
            {
                remember = value;
                ClearError();
                explanation.Text = !remember ? "선택한 날의 미분류 시간만 바꿔요." :
                    site ? "다음부터 하위 도메인도 자동으로 분류해요." : "다음부터 이 앱을 자동으로 분류해요.";
            }
            Hint(remember);
            var toggle = Check(site ? "앞으로도 이 사이트에 적용" : "앞으로도 이 앱에 적용", remember, Hint);
            var actions = Split(Btn(Txt("공부로 분류", 13, true, Brushes.White), () => Apply(StudyKind.Study), "공부로 분류", Strong),
                Btn(Txt("공부에서 제외", 13, true), () => Apply(StudyKind.Distract), "공부에서 제외", Quiet), 8);
            var name = Pair(Sym(site ? "\uE774" : "\uECAA", 15, Accent), heading, 7, true);
            return Col(Pair(name, Txt(duration, 13, false, Muted)), note, Place(toggle, 0, 10), explanation,
                Place(message, 0, 9), Place(actions, 0, 15));
        }

        var apply = Btn(Txt("수정", 13, false, Brushes.White), () => Apply(selection), "수정", Strong, 27, 12);
        apply.IsDefault = true;
        var cancel = Btn(Txt("취소", 13), dismiss, "취소", Quiet, 27, 12);
        var options = Box(null);
        var segments = new UniformGrid { Rows = 1 };
        void DrawChoice()
        {
            for (int i = 0; i < segments.Children.Count; i++)
            {
                var button = (Button)segments.Children[i];
                bool selected = selection == categories[i];
                button.Background = selected ? Paint(0xcdcdd0, 0x626268) : Brushes.Transparent;
                AutomationProperties.SetItemStatus(button, selected ? "선택됨" : "");
            }
            bool allow = eligible && !site && selection != saved && (selection != StudyKind.Unclear || saved != null);
            void Update(bool value)
            {
                remember = value;
                ClearError();
                apply.IsEnabled = selection != activity.Kind || remember && allow;
                apply.Background = apply.IsEnabled ? Strong : Quiet;
                ((TextBlock)apply.Content).Foreground = apply.IsEnabled ? Brushes.White : Muted;
                explanation.Text = !remember ? $"선택한 날짜의 이 활동 {duration}만 수정해요." :
                    selection == StudyKind.Unclear ? "다음부터 앱을 다시 자동으로 판별해요." : "선택한 날과 앞으로의 기록에 적용해요.";
            }
            Update(false);
            options.Child = allow ? Place(Check(selection == StudyKind.Unclear ? "저장한 앱 분류 해제" : "앞으로도 이 앱에 적용", false, Update), 0, 8) : null;
        }
        foreach (var kind in categories.Take(3))
        {
            var label = kind == StudyKind.Unclear ? "확인 필요" : KindLabel(kind);
            segments.Children.Add(Btn(Txt(label, 12.5), () =>
            {
                if (selection == kind) return;
                selection = kind;
                DrawChoice();
            }, label, null, 25, 3));
        }
        DrawChoice();
        var chooser = Box(segments, Paint(0xebebed, 0x38383c), 7);
        chooser.Width = 210;
        chooser.HorizontalAlignment = HorizontalAlignment.Left;
        FrameworkElement link = site ? Btn(Txt("사이트 설정", 13, false, Accent), () =>
        {
            dismiss();
            OpenSites(activity.Domain);
        }, "사이트 설정", null, 27, 0) : Txt("");
        link.HorizontalAlignment = HorizontalAlignment.Left;
        return Col(heading, scope, note, Place(explanation, 0, 11), Place(chooser, 0, 12), options,
            Place(message, 0, 8), Place(Pair(link, Row(cancel, Place(apply, 7))), 0, 13));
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
                "www와 하위 주소도 포함해요. 제외한 사이트가 우선해요.";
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

    FrameworkElement MinuteView(DateOnly date)
    {
        var slices = store.Slices(date);
        if (slices.Count == 0)
            return Center(Txt(store.Day(date).Unreadable ? "기록을 읽을 수 없어요." : "이날의 활동 기록이 없어요.", 13, false, Muted));
        var grid = Col(Place(Txt("한 칸은 1분이에요. 칸을 눌러 1분 또는 이어진 구간을 수정하세요.", 13, false, Muted, true), 0, 0, 0, 7));
        var minutes = slices.ToLookup(s => s.Position);
        foreach (int hour in slices.Select(s => s.Position / 60).Distinct().Order())
        {
            var cells = new UniformGrid { Columns = 60, Rows = 1 };
            for (int m = 0; m < 60; m++)
            {
                int position = hour * 60 + m;
                var values = minutes[position].GroupBy(s => (s.App, s.Domain, s.Kind))
                    .Select(group => group.First() with { Ms = group.Sum(s => s.Ms) })
                    .OrderByDescending(s => s.Ms).ToArray();
                FrameworkElement cell;
                if (values.Length == 0) cell = Box(null, Quiet, 2);
                else
                {
                    string label = StudyStore.Clock(position) + "\n" + string.Join("\n",
                        values.Select(s => $"{s.Name}   {KindLabel(s.Kind)}   {SliceDuration(s.Ms)}"));
                    var button = Btn(Box(null, CategoryInk(values[0].Kind), 2), () => { }, label, null, 17, 0, true);
                    button.VerticalContentAlignment = VerticalAlignment.Stretch;
                    ((Border)button.Content).Height = 15;
                    button.Click += (_, _) => EditMinute(button, date, values, slices);
                    ToolTipService.SetInitialShowDelay(button, 60);
                    ToolTipService.SetBetweenShowDelay(button, 500);
                    cell = button;
                }
                cells.Children.Add(Place(cell, 0, 0, 1));
            }
            var labelHour = Txt($"{(hour + 5) % 24}시", 12, false, Muted);
            labelHour.Width = 34;
            grid.Children.Add(Place(Pair(labelHour, cells, 1, true), 0, 5));
        }
        return grid;
    }

    void EditMinute(FrameworkElement anchor, DateOnly date, MinuteSlice[] values, List<MinuteSlice> daySlices)
    {
        var contents = Box(null);
        void Close() { if (choicePopup != null) choicePopup.IsOpen = false; }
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
                Close();
                RecordsChanged();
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
            var buttons = Row(Cmd("취소", Close, false), Place(save, 6));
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
        ShowChoice(anchor, contents, 342, 18);
    }
}
