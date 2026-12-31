using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;
using System.Windows.Threading;

namespace StudyMeter;

internal sealed partial class Desk
{
    // Exercise the actual buttons and the disposable history created by --ui-check.
    void CheckActivityUI(Action<string, FrameworkElement?, int>? capture = null)
    {
        if (!demo || !IsLoaded || cloud != null || sensors != null)
            throw new InvalidOperationException("Activity checks require the isolated preview window.");
        static void Require(bool condition, string step)
        {
            if (!condition) throw new InvalidOperationException("Activity UI: " + step);
        }
        static IEnumerable<T> All<T>(DependencyObject root) where T : DependencyObject
        {
            if (root is T value) yield return value;
            for (int i = 0; i < VisualTreeHelper.GetChildrenCount(root); i++)
                foreach (var child in All<T>(VisualTreeHelper.GetChild(root, i))) yield return child;
        }
        void Layout()
        {
            UpdateLayout();
            Dispatcher.Invoke(() => { }, DispatcherPriority.ApplicationIdle);
            activityPopup?.Child?.UpdateLayout();
            choicePopup?.Child?.UpdateLayout();
        }
        Button Find(string label)
        {
            Layout();
            var root = activityPopup is { IsOpen: true } edit ? edit.Child :
                choicePopup is { IsOpen: true } menu ? menu.Child : mainSlot;
            return All<Button>(root).FirstOrDefault(b =>
            {
                string name = AutomationProperties.GetName(b);
                return name == label || name.StartsWith(label + ",", StringComparison.Ordinal);
            }) ?? throw new InvalidOperationException("Activity UI missing " + label);
        }
        void Click(string label)
        {
            var target = Find(label);
            Require(target.IsEnabled, label);
            target.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            Layout();
        }
        Popup Open(string name)
        {
            var target = Find(name);
            Click(name);
            if (target.Tag is not Popup { IsOpen: true, Child: not null } p || p.PlacementTarget != target ||
                p.StaysOpen || p.PlacementRectangle.IsEmpty || p != activityPopup)
                throw new InvalidOperationException("Activity UI: missing anchored popup for " + name);
            return p;
        }
        void Choose(string current, string next, StudyKind? expected)
        {
            var anchor = Find(current);
            Click(current);
            if (choicePopup is not { IsOpen: true, Child: Border sheet } menu || menu.PlacementTarget != anchor)
                throw new InvalidOperationException("Activity UI: missing classification menu");
            var selected = All<Button>(sheet).Where(b => AutomationProperties.GetItemStatus(b).Contains("선택됨")).ToList();
            Require(selected.Count == 1 && AutomationProperties.GetName(selected[0]) == current, "current category");
            Click(next);
            Require(!menu.IsOpen && filter == expected, "filter " + next);
        }
        void CapturePanel(string name)
        {
            if (capture != null && activityPopup?.Child is Grid frame && frame.Children[1] is Border panel)
                capture(name, panel, (int)panel.Width);
        }
        void Toggle(string name, bool expected)
        {
            var toggle = All<CheckBox>(activityPopup!.Child).Single(b => AutomationProperties.GetName(b) == name);
            Require(toggle.IsChecked == expected, name);
            toggle.IsChecked = !expected;
            toggle.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        }
        var original = store.Day(today);
        var git = original.Activities.Single(a => a.Name == "GitHub");
        var chat = original.Activities.Single(a => a.IsChat);
        Navigate(0);
        mainSlot.BeginAnimation(OpacityProperty, null);
        var panel = Open("GitHub");
        Require(!Find("수정").IsEnabled && Find("공부").IsEnabled && Find("사이트 설정").IsEnabled, "initial selection");
        Click("제외");
        RefreshMeasurements();
        Layout();
        Require(panel.IsOpen && Find("수정").IsEnabled, "draft survives sensor redraw");
        Click("취소");
        Require(!panel.IsOpen && store.Day(today).StudyMs == original.StudyMs, "cancel");
        Open("GitHub");
        Click("확인 필요");
        Click("수정");
        Require(store.Day(today).StudyMs == original.StudyMs - git.Ms && store.SiteKind("github.com") == StudyKind.Study,
            "current date only");
        string unclear = "미분류 " + ActivityTime(git.Ms) + " 확인";
        var next = Find(unclear);
        capture?.Invoke("activity-unclear", null, 0);
        var edge = next.TranslatePoint(new Point(next.ActualWidth, next.ActualHeight / 2), mainSlot);
        Click(unclear);
        var back = Find("공부한 활동으로 돌아가기");
        capture?.Invoke("activity-back", null, 0);
        Require((back.TranslatePoint(new Point(back.ActualWidth, back.ActualHeight / 2), mainSlot) - edge).Length <= 2,
            "back control remains in header");
        Click("공부한 활동으로 돌아가기");
        Require(filter == StudyKind.Study, "return");
        Choose("공부한 활동", "제외한 활동", StudyKind.Distract);
        Choose("제외한 활동", "전체 활동", null);
        Require(Find("GitHub").IsEnabled && Find("ChatGPT").IsEnabled, "whole activity list");
        Choose("전체 활동", "미분류", StudyKind.Unclear);
        Choose("미분류", "공부한 활동", StudyKind.Study);
        Click(unclear);
        Open("GitHub");
        Click("공부");
        Click("수정");
        Require(filter == StudyKind.Study && store.Day(today).StudyMs == original.StudyMs, "return when queue clears");

        // The preview data begins at 08:15 or later. Keep these short samples
        // separate, before that interval, using the same Seoul day convention.
        var start = new DateTimeOffset(today.ToDateTime(new TimeOnly(6, 0)), TimeSpan.FromHours(9));
        store.Tick(new("Preview Notes"), start, 0);
        store.Tick(new("Microsoft Edge", "chatgpt.com", "다른 창의 대화"), start.AddSeconds(12), 12000);
        store.Tick(null, start.AddSeconds(24), 24000);
        DrawMain();
        Click("미분류 1분 미만 확인");
        Open("Preview Notes");
        CapturePanel("activity-quick");
        Toggle("앞으로도 이 앱에 적용", false);
        Click("공부로 분류");
        Require(store.Apps["Preview Notes"] == StudyKind.Study, "save rule");
        Open("Preview Notes");
        Click("확인 필요");
        Toggle("저장한 앱 분류 해제", false);
        Click("수정");
        Require(!store.Apps.ContainsKey("Preview Notes"), "restore automatic classification");

        panel = Open("ChatGPT");
        CapturePanel("activity-conversations");
        Require(All<TextBlock>(panel.Child).Any(t => t.Text == "다른 창의 대화"), "per-title durations");
        Click("분류 수정");
        Click("Microsoft Edge · chatgpt.com");
        Click("제외");
        Click("수정");
        Require(store.Day(today).Activities.Single(a => a.IsChat).Ms == chat.Ms, "edit one source only");
        store.Tick(new("Google Chrome", "once.example"), start.AddMinutes(1), 60000);
        store.Tick(new("Google Chrome", "saved.example"), start.AddSeconds(72), 72000);
        store.Tick(null, start.AddSeconds(84), 84000);
        DrawMain();
        Click("미분류 1분 미만 확인");
        Open("once.example");
        Toggle("앞으로도 이 사이트에 적용", true);
        Click("공부에서 제외");
        Require(filter == StudyKind.Unclear, "other items remain");
        Open("saved.example");
        Click("공부에서 제외");
        using (var reopened = new StudyStore(Path.Combine(folder, "History"), Launcher.Protect, Launcher.Read))
            Require(reopened.Day(today).StudyMs == original.StudyMs && !reopened.Apps.ContainsKey("Preview Notes") &&
                reopened.Day(today).Sources.Any(a => a.App == "Microsoft Edge" && a.Kind == StudyKind.Distract) &&
                reopened.SiteKind("once.example") == StudyKind.Unclear && reopened.SiteKind("sub.saved.example") == StudyKind.Distract,
                "persistent corrections and optional site rule");

        Navigate(1);
        panel = Open("GitHub");
        Require(Find("제외").IsEnabled, "daily details");
        Navigate(2);
        Layout();
        Require(!panel.IsOpen, "dismiss on navigation");
        panel = Open("GitHub");
        Require(Find("확인 필요").IsEnabled, "weekly details");
        CapturePanel("activity-weekly");
        if (today != week)
        {
            Click("날짜 및 활동 선택");
            string prior = $"{today.AddDays(-1):M월 d일} · Google Chrome · github.com";
            Click(prior);
            Require(panel == activityPopup && Equals(Find("날짜 및 활동 선택").ToolTip, prior) &&
                Find("제외").IsEnabled, "weekly source switch in place");
        }
        Click("취소");
        Navigate(0);
        Console.WriteLine("PASS WPF activity popup, correction, filters, saved rules, conversations and weekly sources");
    }
}
