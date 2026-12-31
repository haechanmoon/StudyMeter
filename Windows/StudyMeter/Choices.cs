using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Effects;
using static StudyMeter.UI;

namespace StudyMeter;

internal sealed partial class Desk
{
    Popup? choicePopup;
    bool redrawAfterChoice;

    // A PopUp has no stock MenuItem glyph gutter. Keep the sheet attached
    // to its original button, even on a monitor with a different scale.
    void ShowChoice(FrameworkElement anchor, FrameworkElement content, double width, double inset = 7)
    {
        if (choicePopup is { IsOpen:true } current)
        {
            current.IsOpen=false;
            if (current.PlacementTarget==anchor) return;
        }
        var owner = Window.GetWindow(anchor);
        var sheet = Card(content, inset);
        sheet.Width = width;
        sheet.CornerRadius = new(14);
        sheet.Margin = new(10, 7, 10, 13);
        sheet.Effect = new DropShadowEffect { ShadowDepth = 3, BlurRadius = 12, Opacity = Dark ? .34 : .15 };
        var p = new Popup {
            Child = sheet, AllowsTransparency = true, StaysOpen = false,
            PlacementTarget = anchor, Placement = PlacementMode.Bottom,
            HorizontalOffset = -10, VerticalOffset = -3, UseLayoutRounding = true,
            PopupAnimation = Motion ? PopupAnimation.Fade : PopupAnimation.None
        };
        choicePopup = p;
        void Dismiss(object? sender, EventArgs args) => p.IsOpen = false;
        void Detached(object sender, RoutedEventArgs args) => p.IsOpen = false;
        anchor.Unloaded += Detached;
        if (owner != null) { owner.LocationChanged += Dismiss; owner.Deactivated += Dismiss; }
        p.Closed += (_, _) =>
        {
            anchor.Unloaded -= Detached;
            if (owner != null) { owner.LocationChanged -= Dismiss; owner.Deactivated -= Dismiss; }
            if (choicePopup != p) return;
            choicePopup = null;
            if (redrawAfterChoice)
            {
                redrawAfterChoice = false;
                Dispatcher.InvokeAsync(() => { if (!leaving && IsVisible) DrawMain(true); });
            }
        };
        KeyboardNavigation.SetTabNavigation(sheet, KeyboardNavigationMode.Cycle);
        KeyboardNavigation.SetDirectionalNavigation(sheet, KeyboardNavigationMode.Cycle);
        sheet.PreviewKeyDown += (_, e) =>
        {
            if (e.Key == Key.Escape) { e.Handled = true; p.IsOpen = false; anchor.Focus(); }
            else if (e.Key is Key.Up or Key.Down && e.OriginalSource is Button b)
            {
                e.Handled = true;
                b.MoveFocus(new TraversalRequest(e.Key == Key.Up ? FocusNavigationDirection.Previous : FocusNavigationDirection.Next));
            }
        };
        // Outside clicks release capture on mouse-down. Ignore the matching
        // click on the same trigger so it doesn't immediately reopen.
        p.AddHandler(Mouse.PreviewMouseDownOutsideCapturedElementEvent, new MouseButtonEventHandler((_, e) =>
        {
            if (e.ChangedButton!=MouseButton.Left || !anchor.IsLoaded) return;
            if (!new Rect(anchor.RenderSize).Contains(e.GetPosition(anchor))) return;
            e.Handled = true;
            p.IsOpen = false;
            anchor.Focus();
        }), true);
        p.Opened += (_, _) => {
            if (p.IsOpen) sheet.MoveFocus(new TraversalRequest(FocusNavigationDirection.First));
        };
        p.IsOpen = true;
    }

    static FrameworkElement MenuSymbol(string name, Brush color)
    {
        string path = name switch
        {
            "add" => "M12,4 V20 M4,12 H20",
            "join" => "M12 2.5 A9.5 9.5 0 1 1 11.99 2.5 M7 12 H17 M13 8 L17 12 13 16",
            "check" => "M4 12 L10 18 20 6",
            "manage" => "M9 3 A3.5 3.5 0 1 1 8.99 3 M2 20 Q2 13 9 13 L10 13 M17 14 A3 3 0 1 1 16.99 14 M17 11 V13 M17 21 V23 M11 17 H13 M21 17 H23 M13 13 L14.3 14.3 M19.7 19.7 L21 21 M13 21 L14.3 19.7 M19.7 14.3 L21 13",
            "all" => "M12 4 A3 3 0 1 1 11.99 4 M6 20 Q6 13 12 13 Q18 13 18 20 Z M6 6 C2 6 2 11 6 11 M5 14 Q1 14 1 19 H3 M18 6 C22 6 22 11 18 11 M19 14 Q23 14 23 19 H21",
            _ => "M9 3 A3.5 3.5 0 1 1 8.99 3 M2 20 Q2 13 9 13 Q16 13 16 20 Z M15 4 C20 4 20 10 16 10 M17 13 Q22 14 22 20 H19"
        };
        var canvas = new Canvas { Width = 24, Height = 24 };
        canvas.Children.Add(new System.Windows.Shapes.Path
        {
            Data = Geometry.Parse(path), Stroke = color, StrokeThickness = name == "check" ? 2.5 : 1.75,
            StrokeLineJoin = PenLineJoin.Round, StrokeStartLineCap = PenLineCap.Round, StrokeEndLineCap = PenLineCap.Round
        });
        double size = name == "check" ? 14 : 17;
        return new Viewbox { Width = size, Height = size, Child = canvas, VerticalAlignment = VerticalAlignment.Center };
    }

    Button ChoiceRow(string label, Action action, bool picked = false, string? symbol = null, string? count = null, bool small = false)
    {
        var text = Txt(label, small ? 13 : 13.5, picked);
        FrameworkElement body = symbol == null ? text : Pair(MenuSymbol(symbol, picked ? Accent : Muted), text, small ? 7 : 10, true);
        var check = MenuSymbol("check", Accent);
        check.Opacity = picked ? 1 : 0;
        if (count != null || symbol == null)
            body = Pair(body, Row(count == null ? null : Place(Txt(count, small ? 11.5 : 12, false, Muted), 0, 0, 5), check), 5);
        var row = Btn(body, () =>
        {
            if (choicePopup != null) choicePopup.IsOpen = false;
            action();
        }, label, picked ? Quiet : null, small || count == null ? 33 : 37, small ? 8 : 10, true);
        AutomationProperties.SetItemStatus(row, (picked ? "선택됨 " : "") + (count ?? ""));
        row.ToolTip = null;
        if (count != null && label.Length > 10) row.ToolTip = label;
        row.Margin = new(0, 0, 0, 1);
        return row;
    }

    FrameworkElement ActivityChoices(IEnumerable<(string label, Action action)> options)
    {
        var items = Col();
        int selected = filter switch { StudyKind.Study => 0, StudyKind.Distract => 1, StudyKind.Unclear => 2, _ => 3 };
        int i = 0;
        foreach (var (label, action) in options)
            items.Children.Add(ChoiceRow(label, action, i++ == selected));
        return items;
    }

    void Options(FrameworkElement anchor, IEnumerable<(string label, Action action)> options) =>
        ShowChoice(anchor, ActivityChoices(options), 178, 6);

    void SwitchRoom(Button anchor, StudyRoom? selected, bool popup) =>
        ShowChoice(anchor, RoomChoices(selected, popup), popup ? 223 : 246, popup ? 6 : 7);

    FrameworkElement RoomChoices(StudyRoom? selected, bool popup)
    {
        var r = Roster;
        var menu = Col();
        void Divider() => menu.Children.Add(Place(Rule(4), 7, 0, 7));
        if (popup)
        {
            menu.Children.Add(ChoiceRow("전체 멤버", () => SelectRoom(null, true), selected == null, "all", $"{r.Count}명 공부 중", true));
            Divider();
        }
        else menu.Children.Add(Place(Txt("스터디방", 12, false, Muted), 11, 4, 0, 4));
        var rooms = Col();
        foreach (var room in r.Rooms)
        {
            var count = popup ? $"{r.InRoom(room.Id).Count(p => p.Studying)}명 공부 중" : $"{room.Ids.Count}명";
            var row = ChoiceRow(room.Name, () => SelectRoom(room.Id, popup), selected?.Id == room.Id, "room", count, popup);
            if (selected?.Id == room.Id) row.Loaded += (_, _) => row.BringIntoView();
            rooms.Children.Add(row);
        }
        menu.Children.Add(Scroll(rooms, 5 * (popup ? 34 : 38)));
        if (!popup)
        {
            if (r.Rooms.Count > 0) Divider();
            menu.Children.Add(ChoiceRow("스터디방 만들기", () => RoomForm(false), symbol:"add"));
            menu.Children.Add(ChoiceRow("초대 코드로 참여", () => RoomForm(true), symbol:"join"));
            if (selected != null)
            {
                Divider();
                menu.Children.Add(ChoiceRow(selected.Owner == r.Me ? "멤버 관리" : "멤버 보기", () => Manage(selected.Id), symbol:"manage"));
            }
        }
        return menu;
    }
}
