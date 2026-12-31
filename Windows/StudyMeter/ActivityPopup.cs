using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media.Effects;
using System.Windows.Threading;
using static StudyMeter.UI;

namespace StudyMeter;

internal sealed partial class Desk
{
    Popup? activityPopup;
    bool activityRefreshPending;

    // Acquisition and publishing keep running while the user edits. Only defer
    // the redraw that would detach the row and discard its draft.
    bool DeferActivityRefresh()
    {
        if (activityPopup?.IsOpen != true) return false;
        activityRefreshPending = true;
        return true;
    }

    static Border ActivityPanel(FrameworkElement child, double width)
    {
        var panel = Box(child, Paper, 14, 19, Stroke);
        panel.Width = width;
        panel.UseLayoutRounding = true;
        panel.SnapsToDevicePixels = true;
        return panel;
    }

    FrameworkElement ActivityEditorPreview(DateOnly date, StudyActivity activity) =>
        ActivityPanel(ActivityEditor(date, activity, () => { }), 330);

    void OpenActivity(Button anchor, StudyActivity row, bool weekly)
    {
        if (activityPopup is { IsOpen: true } prior) prior.IsOpen = false;
        DateOnly date = day;
        var point = anchor.IsMouseOver ? Mouse.GetPosition(anchor) : new Point(anchor.ActualWidth / 2, anchor.ActualHeight / 2);
        var frame = new Grid { Focusable = true, Margin = new Thickness(10) };
        KeyboardNavigation.SetTabNavigation(frame, KeyboardNavigationMode.Cycle);
        KeyboardNavigation.SetDirectionalNavigation(frame, KeyboardNavigationMode.Cycle);
        KeyboardNavigation.SetIsTabStop(frame, false);
        var shadow = Box(null, Paper, 14);
        shadow.Effect = new DropShadowEffect { BlurRadius = 16, ShadowDepth = 3, Opacity = Dark ? .43 : .18 };
        frame.Children.Add(shadow);
        var popup = new Popup
        {
            PlacementTarget = anchor,
            Placement = PlacementMode.Bottom,
            // A short rectangle at the click point lets WPF flip above it at
            // the work-area edge. Keyboard activation uses the row midpoint.
            PlacementRectangle = new Rect(point.X, point.Y - 3, 0, 6),
            Child = frame,
            AllowsTransparency = true,
            PopupAnimation = PopupAnimation.None,
            StaysOpen = false
        };
        void Close() => popup.IsOpen = false;
        void Detached(object? sender, EventArgs args) => Close();
        void Escape(object sender, KeyEventArgs args)
        {
            if (args.Key != Key.Escape) return;
            args.Handled = true;
            Close();
            if (anchor.IsVisible) anchor.Focus();
        }
        void ShowPanel(FrameworkElement child, double width = 330)
        {
            if (frame.Children.Count > 1) frame.Children.RemoveAt(1);
            frame.Children.Add(ActivityPanel(child, width));
            var halfWidth = width / 2 + frame.Margin.Left;
            popup.HorizontalOffset = SystemParameters.MenuDropAlignment ? halfWidth : -halfWidth;
            if (popup.IsOpen) frame.Focus();
        }

        // Never pass the grouped ChatGPT record or a weekly summary to
        // Correct. The editor operates on a dated, ungrouped source.
        var report = weekly ? store.Week(week) : null;
        DayStats[] days = report == null ? [store.Day(date)] : report.Days;
        bool Matches(StudyActivity item)
        {
            if (item.Kind != row.Kind) return false;
            if (row.IsChat) return item.IsChat;
            return weekly ? item.Name == row.Name : item.App == row.App && item.Domain == row.Domain;
        }
        var sources = days.Where(d => d.Day <= today).OrderByDescending(d => d.Day)
            .SelectMany(d => d.Sources.Where(Matches).Select(a => (Date: d.Day, Item: a))).ToList();
        bool showSource = weekly || row.IsChat ||
            days[0].Sources.Count(a => a.Kind == row.Kind && a.Name == row.Name) > 1;

        string SourceName(DateOnly selected, StudyActivity item)
        {
            var source = item.Domain.Length == 0 ? (item.IsChat ? "Windows 앱" : item.App) : item.App + " · " + item.Domain;
            return weekly ? $"{selected:M월 d일} · {source}" : source;
        }
        void Edit(DateOnly selected, StudyActivity item)
        {
            FrameworkElement? scope = null;
            string source = SourceName(selected, item);
            if (sources.Count > 1)
            {
                var choose = Btn(Pair(Txt(source, 12.5, false, SecondaryInk), Sym("\uE70D", 10, Muted)),
                    ChooseSource, "날짜 및 활동 선택", Quiet, 29, 8, true);
                choose.ToolTip = source;
                scope = Place(choose, 0, 9);
            }
            else if (showSource) scope = Place(Txt(source, 12.5, false, Muted), 0, 7);
            ShowPanel(ActivityEditor(selected, item, Close, scope));
        }
        void ChooseSource()
        {
            if (sources.Count == 1) { Edit(sources[0].Date, sources[0].Item); return; }
            var list = Col();
            foreach (var (selected, item) in sources)
            {
                string label = SourceName(selected, item);
                var line = Pair(Txt(label, 13), Txt(ActivityTime(item.Ms), 13, false, Muted));
                list.Children.Add(Btn(line, () => Edit(selected, item), label, null, 36, 3, true));
            }
            ShowPanel(Col(Pair(Txt("수정할 활동", 15, true), IconBtn("\uE8BB", "닫기", Close, 11)),
                Rule(6), Scroll(list, 252)), 364);
        }

        if (sources.Count == 0) ShowPanel(Col(Txt("분류가 바뀌었어요. 활동을 다시 선택해 주세요.", 13, false, Muted, true),
            Place(Link("닫기", Close), 0, 10)));
        else if (row.IsChat) ShowPanel(ConversationDetails(row, report?.Chats ?? days[0].Chats, ChooseSource), 364);
        else Edit(sources[0].Date, sources[0].Item);

        anchor.Tag = activityPopup = popup;
        anchor.Unloaded += Detached;
        LocationChanged += Detached;
        Deactivated += Detached;
        PreviewKeyDown += Escape;
        frame.PreviewKeyDown += Escape;
        popup.Opened += (_, _) => frame.Focus();
        popup.Closed += (_, _) =>
        {
            anchor.Unloaded -= Detached;
            LocationChanged -= Detached;
            Deactivated -= Detached;
            PreviewKeyDown -= Escape;
            popup.Child = null;
            if (anchor.Tag == popup) anchor.Tag = null;
            if (activityPopup != popup) return;
            activityPopup = null;
            if (!activityRefreshPending) return;
            activityRefreshPending = false;
            // Finish the current click first. A save or navigation already
            // repainted the page if the original anchor has gone away.
            Dispatcher.InvokeAsync(() =>
            {
                if (anchor.IsVisible && !leaving) DrawMain(keepHeader: true);
            }, DispatcherPriority.Background);
        };
        popup.IsOpen = true;
    }

    FrameworkElement ConversationDetails(StudyActivity row, List<ChatTime> chats, Action chooseSource)
    {
        var heading = Pair(Row(ActivityIcon(row), Place(Txt("대화별 공부 시간", 16, true), 8)),
            Txt(ActivityTime(chats.Sum(c => c.Ms)), 16, true, Accent));
        var list = Col();
        foreach (var chat in chats.Where(c => c.Title != "제목 미확인"))
        {
            var title = Txt(chat.Title, 14);
            title.ToolTip = chat.Title;
            var line = Pair(title, Txt(ActivityTime(chat.Ms), 14));
            line.Height = 37;
            list.Children.Add(line);
        }
        var items = Col(heading, Rule(12), Scroll(list, 37 * 7));
        if (chats.FirstOrDefault(c => c.Title == "제목 미확인") is { } unknown)
        {
            var line = Pair(Row(Sym("\uE897", 13, Muted), Place(Txt("제목 미확인", 13, false, Muted), 6)),
                Txt(ActivityTime(unknown.Ms), 13, false, Muted));
            var box = Box(line, Quiet, 8, 8);
            box.ToolTip = "제목을 읽지 못했거나 이전에 기록한 시간이에요.";
            items.Children.Add(Place(box, 0, 5));
        }
        items.Children.Add(Rule(10));
        items.Children.Add(Pair(Row(Sym("\uE72E", 13, Muted), Place(Txt("제목은 이 PC에만 저장", 12.5, false, Muted), 5)),
            Link("분류 수정", chooseSource, Accent, 12.5)));
        return items;
    }
}
