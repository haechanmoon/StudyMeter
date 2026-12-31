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
    Window Dialog(string title, double width = 414)
    {
        var parent = Application.Current.Windows.OfType<Window>().FirstOrDefault(w => w.IsActive && w.IsVisible && w != trayPanel);
        var w = new Window
        {
            Title = title,
            Width = width,
            Background = Paper,
            Foreground = Ink,
            FontFamily = Face,
            WindowStartupLocation = WindowStartupLocation.CenterOwner,
            ResizeMode = ResizeMode.NoResize,
            ShowInTaskbar = false,
            SizeToContent = SizeToContent.Height,
            UseLayoutRounding = true,
            MaxHeight = Math.Max(360, SystemParameters.WorkArea.Height - 36)
        };
        if (parent != null) w.Owner = parent;
        else if (IsVisible) w.Owner = this;
        else w.WindowStartupLocation = WindowStartupLocation.CenterScreen;
        w.PreviewKeyDown += (_, e) => { if (e.Key == Key.Escape && !w.IsEnabled) e.Handled = true; else if (e.Key == Key.Escape) { e.Handled = true; w.Close(); } };
        return w;
    }
    void Popup(string title, FrameworkElement child, double width = 414)
    {
        var host = Dialog(title, width);
        host.Content = Scroll(Box(child, Paper, 0, 20), host.MaxHeight - 54);
        host.ShowDialog();
    }
    void RecordsChanged()
    {
        store.Flush(); Save(); Publish(); Draw(); UpdateTray();
    }
    static void Options(FrameworkElement anchor, IEnumerable<(string label, Action action)> options)
    {
        var m = new ContextMenu
        {
            PlacementTarget = anchor,
            Placement = PlacementMode.Bottom,
            MinWidth = 164,
            Padding = new(3),
            FontFamily = Face,
            Background = Paper,
            BorderBrush = Stroke
        };
        foreach (var (label, action) in options)
        {
            var mi = new MenuItem { Header = Txt(label, 13.5), Padding = new(4, 7, 13, 7) };
            mi.Click += (_, _) => action(); m.Items.Add(mi);
        }
        m.IsOpen = true;
    }
    async Task Update(bool manual)
    {
        if (demo || leaving) return;
        prefs.LastCheck = DateTimeOffset.UtcNow; Save();
        try
        {
            string note = await Updater.CheckAsync(manual, Quit);
            if (manual && !leaving && !string.IsNullOrEmpty(note)) Popup("업데이트", Txt(note, 14, false, Ink, true));
        }
        catch (Exception ex)
        {
            if (manual && !leaving) Popup("업데이트", Txt(ErrorText(ex), 14, false, WarningInk, true));
        }
    }
    FrameworkElement Profile()
    {
        var t = store.Tier;
        var name = string.IsNullOrWhiteSpace(Roster.Name) ? "나" : Roster.Name;
        var profile = Pair(Crest(t, railHidden ? 30 : 36), Col(railHidden ? null : Txt(name, 14, true),
            Place(Txt(store.Complete ? t.Name : "기록 확인 필요", 12.5, true, Muted), 0, 2),
            store.Complete ? Place(Meter(t.Progress, null, 3), 0, 5) : null), 8, true);
        if (railHidden) profile.Width = 132;
        return Btn(profile, () => Popup("내 티어", TierView(), 448), t.Goal, null, railHidden ? 40 : 60, 3, true);
    }
    FrameworkElement TierView()
    {
        var tier = store.Tier;
        var promo = Col();
        foreach (var item in store.Promotions.OrderByDescending(p => p.Index))
            promo.Children.Add(Btn(Pair(Txt(item.Name, 14, true), Txt(item.Day.ToString("yyyy. M. d."), 13, false, Muted)),
                () => Celebrate(item), "승격 다시 보기", null, 35, 0, true));
        var rules = Col();
        for (int i = 0; i < StudyTier.Names.Length; i++)
        {
            var stage = new StudyTier((long)StudyTier.Thresholds[i] * StudyTier.PerPoint);
            var mark = Pair(Row(Crest(stage, 27), Place(Txt(stage.Grade, 14, true), 10)), Txt($"{stage.Points:N0}점", 13, true, Muted));
            rules.Children.Add(Box(mark, stage.Index == tier.Index ? Quiet : Paper, 8, 6));
        }
        var earned = StudyTier.Credit(today, store.Day(today).StudyMs) / StudyTier.PerPoint;
        return Col(Center(Crest(tier, 92)), Center(Txt(tier.Name, 24, true)), Place(Meter(tier.Progress), 10, 16, 10, 8),
            Center(Txt(tier.Goal, 13.5, true, Accent)),
            Place(Split(Center(Col(Txt("오늘", 12, false, Muted), Txt($"{earned:N0}점", 18, true))),
                Center(Col(Txt("누적", 12, false, Muted), Txt($"{tier.Points:N0}점", 18, true)))), 0, 18),
            Rule(15), Txt("점수와 승급", 16, true),
            Place(Txt("월요일부터 토요일까지 6분마다 1점씩 쌓여요. 8시간을 채우면 보너스 20점을 더해 총 100점이에요. 마스터부터 24점마다 1 LP가 올라요.", 13, false, Muted, true), 0, 8, 0, 10),
            rules, Rule(13), Txt("승격 기록", 16, true), Place(promo.Children.Count > 0 ? (FrameworkElement)promo : Txt("처음 승격한 날부터 여기에 남아요.", 13, false, Muted), 0, 8));
    }
    void Celebrate(StudyPromotion item)
    {
        var art = Center(Crest(new StudyTier((long)item.Points * StudyTier.PerPoint), 138));
        if (Motion)
        {
            var scale = new ScaleTransform(1, 1);
            art.RenderTransform = scale; art.RenderTransformOrigin = new(.5, .5);
            var a = new DoubleAnimation(.54, 1, TimeSpan.FromMilliseconds(630)) { EasingFunction = new BackEase { EasingMode = EasingMode.EaseOut, Amplitude = .6 } };
            scale.BeginAnimation(ScaleTransform.ScaleXProperty, a); scale.BeginAnimation(ScaleTransform.ScaleYProperty, a); Fade(art, .38);
        }
        var host = Dialog("티어 승격", 358);
        host.Content = Box(Col(art, Center(Txt(item.Name, 25, true)), Place(Center(Txt("한 단계 더 올라왔어요!", 15, false, Muted)), 0, 9, 0, 22),
            Center(Cmd("확인", host.Close))), Paper, 0, 24);
        host.ShowDialog();
    }
    void ShowWelcome() { welcome = 0; Draw(); Fade(mainSlot); }
    void FinishWelcome()
    {
        welcome = null;
        bool first = !Ready; prefs.Onboarded = true;
        if (first) ToggleMeasurement(true); else { Save(); Draw(); }
    }
    FrameworkElement Welcome(int step)
    {
        void Next(int i) { welcome = i; Draw(); Fade(mainSlot); }
        var badge = new Image { Source = Icon, Width = 78, Height = 78, Stretch = Stretch.Uniform };
        FrameworkElement Info(string glyph, string title, string detail) => Pair(Place(Sym(glyph, 19, Accent), 0, 0, 2), Col(Txt(title, 15, true),
            Place(Txt(detail, 13, false, Muted, true), 0, 5)), 14, true);
        void SensorChange()
        {
            if (sensors != null) { sensors.CameraEnabled = prefs.Camera; sensors.OcrEnabled = prefs.Ocr; }
            Save();
        }
        var body = step switch
        {
            0 => Col(Center(badge), Place(Center(Txt("StudyMeter", 33, true)), 0, 16, 0, 9),
                Center(Txt("공부에만 집중하세요. 기록은 알아서 할게요.", 16, false, Muted)),
                Place(Center(Cmd("시작하기", () => Next(1))), 0, 30)),
            1 => Col(Center(Txt("자동 측정 준비하기", 25, true)), Place(Center(Txt("필요한 기능만 켜도 돼요.", 14, false, Muted)), 0, 7, 0, 20),
                Card(Col(Info("\uE916", "자동 시간 측정", "사용 중인 앱과 지원 브라우저의 사이트로 공부 시간을 계산해요. 대화 제목은 이 PC에만 보관해요."),
                    Rule(12), Check("카메라로 자리 확인", prefs.Camera, v => { prefs.Camera = v; SensorChange(); }),
                    Txt("입력이 멈췄을 때 자리를 확인해요. 이미지는 저장하지 않아요.", 13, false, Muted, true),
                    Rule(10), Check("미분류 앱의 화면 글자 읽기", prefs.Ocr, v => { prefs.Ocr = v; SensorChange(); }),
                    Txt("분류가 어려울 때 화면에서 공부 단서를 찾아요. 이미지와 인식한 글자는 이 PC 밖으로 보내지 않아요.", 13, false, Muted, true))),
                Place(Center(Cmd("다음", () => Next(2))), 0, 20)),
            2 => Col(Center(Txt("어떤 활동이 공부로 기록되나요?", 24, true)),
                Place(Card(Col(Info("\uE73E", "공부", "코드트리, 백준, ChatGPT, 터미널, Goodnotes, 우리경영아카데미 등"),
                    Rule(14), Info("\uE738", "제외", "YouTube, Slack, 화면 잠금, 자리 비움 등"),
                    Rule(14), Info("\uE946", "미분류", "새로운 앱과 사이트는 직접 분류할 수 있어요."))), 0, 21),
                Place(Center(Link("앱과 사이트 관리", Sites)), 0, 8, 0, 13), Center(Cmd("다음", () => Next(3)))),
            _ => Col(Center(Sym("\uE73E", 44, Grass)), Place(Center(Txt("준비가 끝났어요.", 26, true)), 0, 16, 0, 7),
                Center(Txt("공부할 앱을 열면 시간이 쌓여요.", 15, false, Muted)),
                Place(Center(Txt("창을 닫아도 작업 표시줄에서 계속 측정해요.", 14, false, Muted)), 0, 3, 0, 20),
                Center(Cmd(Ready ? "완료" : "측정 시작", FinishWelcome)),
                Place(Card(Col(Info("\uE716", "스터디방", "초대 코드로 맥과 윈도우에서 함께 공부할 수 있어요."),
                    Place(Center(Link("초대 코드로 참여하기", () => RoomForm(true))), 0, 8))), 0, 24))
        };
        body.Width = 408;
        var marks = Row(); for (int i = 0; i < 4; i++) { var dot = Box(null, i == step ? Accent : Pick, 4); dot.Width = i == step ? 17 : 6; dot.Height = 6; marks.Children.Add(Place(dot, 3, 0, 3)); }
        var pane = Col(body, Place(Center(marks), 0, 22), step > 0 ? Center(Link("이전", () => Next(step - 1), Muted)) : null);
        return Scroll(Center(Box(pane, Paper, 0, 34)));
    }
}
