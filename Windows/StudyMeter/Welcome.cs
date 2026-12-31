using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Animation;
using static StudyMeter.UI;

namespace StudyMeter;

internal sealed partial class Desk
{
    void ShowWelcome() => VisitWelcome(0);

    void VisitWelcome(int step)
    {
        if (welcome == step) return;
        welcome = step;
        if (!Ready) { prefs.OnboardingStep = step; Save(); }
        Draw();
        if (!demo) Fade(mainSlot);
    }

    void FinishWelcome()
    {
        welcome = null;
        prefs.OnboardingStep = 0;
        prefs.Onboarded = true;
        page = 0;
        day = StudyStore.Today;
        week = StudyStore.Monday(day);
        backToWeek = false;
        filter = StudyKind.Study;
        if (!prefs.Running) ToggleMeasurement(true);
        else { Save(); Draw(); }
    }

    FrameworkElement Welcome(int step)
    {
        var root = new DockPanel();
        var bar = new Grid { Height = 58, Background = Brushes.Transparent };
        DragSurface(bar);
        var markers = Center(Row());
        string[] steps = ["환영", "자동 측정 준비", "공부 시간 분류", "측정 시작"];
        for (int i = 0; i < steps.Length; i++)
        {
            int index = i;
            var mark = Box(null, step >= i ? Accent : Paint(0xdcdde4, 0x54555d), 4);
            mark.Opacity = i < step ? .55 : 1;
            mark.Width = i == step ? 22 : 7;
            mark.Height = 7;
            var move = Btn(mark, () => VisitWelcome(index), $"{i + 1}단계 {steps[i]}", null, 32, 0);
            move.Width = 28;
            if (step == i) AutomationProperties.SetItemStatus(move, "현재 단계");
            markers.Children.Add(move);
        }
        bar.Children.Add(markers);
        var tools = Row(step < 3 ? Place(Link("건너뛰기", () => VisitWelcome(3), Muted), 0, 0, 14) : null, WindowButtons());
        tools.HorizontalAlignment = HorizontalAlignment.Right;
        bar.Children.Add(Place(tools, 0, 0, 8));
        DockPanel.SetDock(bar, Dock.Top);
        root.Children.Add(bar);
        double height = shell.ActualHeight > 0 ? shell.ActualHeight : Height;
        bool small = height < 605;
        var screen = new Grid { Width = 556, MinHeight = Math.Max(0, height - 58) };
        FrameworkElement content;
        if (step == 0)
        {
            content = Place(WelcomeIntro(), 0, 0, 0, 42);
        }
        else
        {
            var previous = Btn(Row(Sym("\uE76B", 12, Muted), Place(Txt("이전", 14, false, Muted), 7)),
                () => VisitWelcome(step - 1), "이전", null, 34, 0);
            previous.HorizontalAlignment = HorizontalAlignment.Left;
            var panel = new DockPanel { MinHeight = Math.Clamp(height - 95, 426, step == 3 ? 525 : 522) };
            FrameworkElement footer = step == 3 ? previous : Pair(previous, WelcomeAction("계속하기", () => VisitWelcome(step + 1), true));
            DockPanel.SetDock(footer, Dock.Bottom);
            panel.Children.Add(footer);
            FrameworkElement pageContent = step switch
            {
                1 => WelcomePermissions(small),
                2 => WelcomeExamples(),
                _ => Center(WelcomeReady(small))
            };
            panel.Children.Add(Place(pageContent, 0, 0, 0, small ? 12 : 26));
            content = Place(panel, 0, step == 3 ? 0 : small ? 5 : 14, 0, small ? 12 : 26);
        }
        content.VerticalAlignment = VerticalAlignment.Center;
        screen.Children.Add(content);
        root.Children.Add(Scroll(screen));
        return root;
    }

    static Button WelcomeAction(string label, Action click, bool small = false, bool play = false)
    {
        var ink = Paint(0xffffff, 0x161623);
        var text = Txt(label, small ? 14 : 15, true, ink);
        var icon = Sym(play ? "\uE768" : "\uE72A", 14, ink);
        var line = play ? Row(icon, Place(text, 8)) : Row(text, Place(icon, 11));
        var fill = Box(Center(line), Accent, 12);
        fill.Width = small ? 120 : 188;
        fill.Height = small ? 42 : 47;
        var button = Btn(fill, click, label, null, fill.Height + 2, 0);
        button.IsDefault = true;
        button.HorizontalAlignment = HorizontalAlignment.Center;
        return button;
    }

    FrameworkElement WelcomeIntro()
    {
        var dial = new Grid { Width = 212, Height = 212 };
        dial.Children.Add(new Dial(327.36, true));
        dial.Children.Add(Center(AppMark(114)));
        var title = Txt("StudyMeter", 38, true);
        title.FontWeight = FontWeights.Bold;
        return Col(Center(dial), Place(Center(title), 0, 28),
            Place(Center(Txt("공부에만 집중하세요. 기록은 알아서 할게요.", 16, false, Muted)), 0, 8),
            Place(WelcomeAction("시작하기", () => VisitWelcome(1)), 0, 36));
    }

    static StackPanel WelcomeHeading(string title, string detail)
    {
        var label = Txt(title, 26, true);
        label.FontWeight = FontWeights.Bold;
        return Col(label, Place(Txt(detail, 14, false, Muted), 0, 8));
    }

    FrameworkElement WelcomePermissions(bool small)
    {
        var content = Col(Place(WelcomeHeading("자동 측정 준비하기", "필요한 기능만 켜세요. 나중에 설정에서 바꿀 수 있어요."), 0, 0, 0, small ? 11 : 21));
        void Add(string icon, string title, TextBlock note, FrameworkElement action, bool last = false)
        {
            var image = Sym(icon, 21, Muted);
            image.Width = 35;
            var caption = Col(Txt(title, 15, true), Place(note, 0, 4));
            caption.VerticalAlignment = VerticalAlignment.Center;
            var row = Pair(Pair(image, caption, 15, true), action);
            row.MinHeight = (small ? 66 : 76) - 1;
            content.Children.Add(row);
            if (!last) content.Children.Add(Rule(0));
        }
        Button Setup(string name, string label, Action click, bool on = false)
        {
            var b = Btn(Txt(label, 13, true, on ? Grass : Ink), click, name + " " + label,
                on ? null : Paint(0xeff0f4, 0x2b2c32), 34, 6);
            b.MinWidth = 74;
            return b;
        }
        Add("\uE774", "Chrome 및 Edge", Txt("공부하는 사이트를 자동으로 구분해요.", 13, false, Muted),
            Setup("Chrome 및 Edge", "사이트 관리", Sites));
        Add("\uE7F4", "화면 글자 인식", Txt("미분류 앱에서 공부와 관련된 글자를 확인해요.", 13, false, Muted),
            Setup("화면 글자 인식", prefs.Ocr ? "사용 중" : "설정하기", () => SensorSetup(false), prefs.Ocr));
        Add("\uE714", "카메라로 자리 확인", Txt("입력이 1분간 없으면 얼굴이나 상반신을 확인해요.", 13, false, Muted, true),
            Setup("카메라", prefs.Camera ? "사용 중" : "설정하기", () => SensorSetup(true), prefs.Camera));
        var note = Txt("Windows에 로그인하면 StudyMeter도 함께 열려요.", 13, false, Muted);
        Add("\uE7E8", "로그인할 때 앱 열기", note, LoginSwitch(note, false), true);
        content.Children.Add(Place(Row(Sym("\uE72E", 12, Muted),
            Place(Txt("화면과 카메라 영상은 이 PC에서만 처리하며 저장하지 않아요.", 12.5, false, Muted), 7)), 0, 12));
        return content;
    }

    FrameworkElement WelcomeExamples()
    {
        var content = Col(Place(WelcomeHeading("어떤 활동이 공부로 기록되나요?", "자주 쓰는 앱과 사이트는 이렇게 분류해요."), 0, 0, 0, 30));
        FrameworkElement Heading(string glyph, string title, Brush? color = null) =>
            Row(Sym(glyph, 16, color ?? Muted), Place(Txt(title, 14.5, true), 7));

        (string title, StudySample source)[] examples = [
            ("ChatGPT", new("ChatGPT")), ("터미널", new("Windows Terminal")), ("굿노트", new("Goodnotes")),
            ("코드트리", new("Google Chrome", "codetree.ai")), ("백준", new("Google Chrome", "acmicpc.net")),
            ("YouTube", new("Google Chrome", "youtube.com")), ("Slack", new("Slack"))
        ];
        void Section(StudyKind kind, FrameworkElement heading)
        {
            heading.MinHeight = 26;
            content.Children.Add(heading);
            var list = new WrapPanel();
            foreach (var (title, source) in examples.Where(e => store.Classify(e.source) == kind))
            {
                var activity = new StudyActivity(source.App, source.Domain, kind, 0);
                var icon = new Viewbox { Width = 20, Height = 20, Child = ActivityIcon(activity) };
                var item = Row(icon, Place(Txt(title, 13.5, true), 6));
                item.Width = 105;
                list.Children.Add(Place(item, 0, 3, 0, 3));
            }
            if (list.Children.Count > 0) content.Children.Add(Place(list, 25, 12));
            content.Children.Add(Rule(20));
        }
        var manage = Btn(Row(Txt("공부 사이트 관리", 13.5, true, Accent), Place(Sym("\uE76C", 11, Accent), 8)),
            () => { Sites(); if (welcome == 2) Draw(); }, "공부 사이트 관리", null, 27, 0);
        Section(StudyKind.Study, Pair(Heading("\uE930", "공부로 기록", Grass), manage));
        Section(StudyKind.Distract, Heading("\uE738", "공부에서 제외"));
        content.Children.Add(Heading("\uE897", "직접 분류"));
        content.Children.Add(Place(Txt("처음 보는 사이트는 ‘미분류’에 모아 둬요.\n공부 시간에 포함할지는 직접 정할 수 있어요.", 14, false, Muted, true), 26, 8));
        return content;
    }

    FrameworkElement WelcomeReady(bool small)
    {
        var badge = Center(Box(Center(Sym("\uE73E", 37, Accent)), Paint(0xe6e6fc, 0x34354d), 43));
        badge.Width = badge.Height = 86;
        if (Motion && !demo)
        {
            var scale = new ScaleTransform(1, 1);
            badge.RenderTransformOrigin = new(.5, .5);
            badge.RenderTransform = scale;
            var animation = new DoubleAnimation(.82, 1, TimeSpan.FromMilliseconds(400))
            { EasingFunction = new BackEase { EasingMode = EasingMode.EaseOut, Amplitude = .6 } };
            scale.BeginAnimation(ScaleTransform.ScaleXProperty, animation);
            scale.BeginAnimation(ScaleTransform.ScaleYProperty, animation);
        }
        var trayExample = Box(Row(Sym("\uE82D", 14, Muted), Place(Txt(Duration(store.Day(StudyStore.Today).Minutes), 13, true, Muted), 6),
            Place(Sym("\uE701", 14, Muted), 18), Place(Sym("\uE767", 14, Muted), 18),
            Place(Txt(DateTime.Now.ToString("tt h:mm", Korean), 13, false, Muted), 18)), Quiet, 12);
        trayExample.Height = 42;
        trayExample.Padding = new(20, 0, 20, 0);
        AutomationProperties.SetName(trayExample, "작업 표시줄 예시");
        var join = Btn(Row(Sym("\uE8FA", 14, Accent), Place(Txt("초대 코드로 참여하기", 13.5, true, Accent), 7),
            Place(Sym("\uE76C", 10, Accent), 7)), () => RoomForm(true), "초대 코드로 참여하기", null, 38, 1);
        AutomationProperties.SetHelpText(join, "스터디방에 참여하면 자동 측정을 시작해요.");
        return Col(badge, Place(Center(Txt("준비가 끝났어요.", 29, true)), 0, small ? 17 : 26),
            Place(Center(Txt("공부할 앱을 열면 시간이 쌓여요.", 16, false, Muted)), 0, 12),
            Place(Center(Txt("창을 닫아도 작업 표시줄에서 계속 측정해요.", 16, false, Muted)), 0, 6),
            Place(Center(trayExample), 0, small ? 17 : 30, 0, small ? 17 : 30),
            WelcomeAction(prefs.Running ? "오늘로 돌아가기" : "측정 시작", FinishWelcome, play: !prefs.Running),
            Place(Center(join), 0, 7));
    }
}
