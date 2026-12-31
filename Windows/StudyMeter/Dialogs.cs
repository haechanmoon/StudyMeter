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
    string ProfileName => string.IsNullOrWhiteSpace(Roster.Name) ? "나" : Roster.Name;

    FrameworkElement Profile() => MakeProfile(Motion, null);

    Button MakeProfile(bool animate, Action<System.Windows.Controls.Primitives.Popup, Func<bool>>? inspect)
    {
        var tier = store.Tier;
        var profile = Pair(Crest(tier, railHidden ? 32 : 38), Col(railHidden ? null : Txt(ProfileName, 14, true),
            Place(Txt(store.Complete ? tier.Name : "기록 확인 필요", 12.25, false, Muted), 0, 3),
            store.Complete ? Place(Meter(tier.Progress, null, 3), 0, 5) : null), 8, true);
        if (railHidden) profile.Width = 132;
        var anchor = Btn(profile, () => { }, "내 티어", null, railHidden ? 38 : 62, 4, true);
        anchor.ToolTip = null;
        var popup = new System.Windows.Controls.Primitives.Popup
        {
            PlacementTarget = anchor,
            Placement = railHidden ? PlacementMode.Bottom : PlacementMode.Top,
            AllowsTransparency = true,
            PopupAnimation = PopupAnimation.None,
            StaysOpen = true
        };
        anchor.Tag = popup;
        var delay = new System.Windows.Threading.DispatcherTimer();
        bool pinned = false, hovering = false, closing = false;
        int transition = 0;
        inspect?.Invoke(popup, () => pinned);

        void ClosePanel()
        {
            transition++;
            delay.Stop();
            pinned = hovering = closing = false;
            popup.IsOpen = false;
            popup.Child = null;
            Deactivated -= OutsideWindow;
            PreviewKeyDown -= Escape;
            PreviewMouseDown -= OutsideClick;
        }
        void OutsideWindow(object? sender, EventArgs args) => ClosePanel();
        void OutsideClick(object sender, MouseButtonEventArgs args) { if (!anchor.IsMouseOver) ClosePanel(); }
        void Escape(object sender, KeyEventArgs args)
        {
            if (args.Key == Key.Escape) { args.Handled = true; ClosePanel(); }
        }
        void Transition(bool show)
        {
            if (popup.Child is not FrameworkElement card) return;
            closing = !show;
            int run = ++transition;
            if (!animate)
            {
                if (!show) ClosePanel();
                return;
            }
            // Reverse from the current presentation value, even midway through a fade.
            var scale = (ScaleTransform)card.RenderTransform;
            double end = show ? 1 : 0, target = show ? 1 : .965;
            var time = TimeSpan.FromMilliseconds(150);
            DoubleAnimation Tween(double from, double to) => new(from, to, time)
            {
                EasingFunction = new QuadraticEase { EasingMode = EasingMode.EaseOut }
            };
            var fade = Tween(card.Opacity, end);
            if (!show) fade.Completed += (_, _) => { if (run == transition && closing) ClosePanel(); };
            scale.BeginAnimation(ScaleTransform.ScaleXProperty, Tween(scale.ScaleX, target));
            scale.BeginAnimation(ScaleTransform.ScaleYProperty, Tween(scale.ScaleY, target));
            card.BeginAnimation(OpacityProperty, fade);
        }
        void ShowPanel()
        {
            delay.Stop();
            if (!anchor.IsLoaded) return;
            if (popup.IsOpen) { if (closing) Transition(true); return; }
            var card = TierView(ClosePanel, () => { pinned = true; delay.Stop(); });
            card.MouseEnter += (_, _) => Hover(true);
            card.MouseLeave += (_, _) => Hover(false);
            if (animate)
            {
                card.RenderTransformOrigin = railHidden ? new(1, 0) : new(0, 1);
                card.RenderTransform = new ScaleTransform(.965, .965);
                card.Opacity = 0;
            }
            popup.Child = card;
            Deactivated += OutsideWindow;
            PreviewKeyDown += Escape;
            PreviewMouseDown += OutsideClick;
            popup.IsOpen = true;
            Transition(true);
        }
        void Hover(bool inside)
        {
            hovering = inside;
            delay.Stop();
            if (pinned) return;
            if (inside && popup.IsOpen) { if (closing) Transition(true); return; }
            if (!inside && !popup.IsOpen) return;
            delay.Interval = TimeSpan.FromMilliseconds(inside ? 200 : 155);
            delay.Start();
        }
        delay.Tick += (_, _) =>
        {
            delay.Stop();
            if (hovering) ShowPanel();
            else if (!pinned) Transition(false);
        };
        anchor.MouseEnter += (_, _) => Hover(true);
        anchor.MouseLeave += (_, _) => Hover(false);
        anchor.Unloaded += (_, _) => ClosePanel();
        popup.PreviewKeyDown += Escape;
        anchor.Click += (_, _) =>
        {
            if (pinned) { ClosePanel(); return; }
            pinned = true;
            ShowPanel();
            if (anchor.IsKeyboardFocused) popup.Child?.MoveFocus(new TraversalRequest(FocusNavigationDirection.First));
        };
        return anchor;
    }

    FrameworkElement TierView(Action? dismiss = null, Action? pin = null)
    {
        var tier = store.Tier;
        var card = Box(null, Paint(0xffffff, 0x2d2e32), 15, 13, Stroke);
        void ClosePanel() => dismiss?.Invoke();
        Button CloseButton() => Btn(Sym("\uE8BB", 11, Muted), ClosePanel, "닫기", null, 22, 3);
        void History()
        {
            pin?.Invoke();
            card.Width = 247;
            var back = Btn(Row(Sym("\uE76B", 12), Place(Txt("승격 기록", 14, true), 8)), Detail, "내 티어로 돌아가기", null, 27, 0);
            back.HorizontalAlignment = HorizontalAlignment.Left;
            var list = Col(Pair(back, CloseButton()), Rule(10));
            if (store.Promotions.Count == 0)
                list.Children.Add(Place(Txt("Silver로 승격하면 첫 기록이 남아요.", 12.5, false, Muted, true), 0, 7, 0, 7));
            foreach (var item in store.Promotions.OrderByDescending(p => p.Index))
            {
                var label = Pair(Crest(new StudyTier((long)item.Points * StudyTier.PerPoint), 34),
                    Col(Txt(item.Name, 13, true), Place(Txt(item.Day.ToString("yyyy. MM. dd"), 11.5, false, Muted), 0, 3)), 9, true);
                list.Children.Add(Btn(Pair(label, Sym("\uE768", 14, Muted)), () => { ClosePanel(); Celebrate(item); },
                    "승격 다시 보기", null, 46, 0, true));
            }
            card.Child = list;
        }
        void Detail()
        {
            card.Width = 212;
            if (!store.Complete)
            {
                card.Child = Pair(Txt("공부 기록을 모두 읽지 못했어요.", 13, false, Muted, true), CloseButton());
                return;
            }
            var title = Pair(Crest(tier, 42),
                Col(Txt(ProfileName, 12, false, Muted), Place(Txt(tier.Name, 14, true), 0, 5)), 7, true);
            var open = CloseButton();
            open.VerticalAlignment = VerticalAlignment.Top;
            var goal = Col(Pair(Txt(tier.Goal, 12, true), Txt($"{tier.Percent}%", 12, false, Muted)),
                Place(Meter(tier.Progress, null, 5), 0, 8));
            var points = Btn(goal, () => { ClosePanel(); Popup("점수와 승급", TierRules(), 448); }, "점수와 승급 기준", null, 36, 0, true);
            Button Line(string icon, string title, UIElement right, Action click) => Btn(
                Pair(Row(Sym(icon, 14, Muted), Place(Txt(title, 13), 7)), right), click, title, null, 30, 0, true);
            var streak = Line("\uE945", "연속 학습", Txt($"{store.Streak(today)}일", 13, true), () => { ClosePanel(); Navigate(1); });
            card.Child = Col(Pair(title, open, 2), Place(points, 0, 11), Place(Rule(0), 0, 13, 0, 6),
                streak, Line("\uE734", "승격 기록", Sym("\uE76C", 11, Muted), History));
        }
        Detail();
        return card;
    }

    FrameworkElement TierRules()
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
    FrameworkElement PromotionArt(StudyPromotion item, bool animate)
    {
        var art = Center(Crest(new StudyTier((long)item.Points * StudyTier.PerPoint), 138));
        if (animate)
        {
            var scale = new ScaleTransform(1, 1);
            art.RenderTransform = scale; art.RenderTransformOrigin = new(.5, .5);
            var a = new DoubleAnimation(.54, 1, TimeSpan.FromMilliseconds(630)) { EasingFunction = new BackEase { EasingMode = EasingMode.EaseOut, Amplitude = .6 } };
            scale.BeginAnimation(ScaleTransform.ScaleXProperty, a); scale.BeginAnimation(ScaleTransform.ScaleYProperty, a); Fade(art, .38);
        }
        return art;
    }
    void Celebrate(StudyPromotion item)
    {
        var art = PromotionArt(item, Motion);
        var host = Dialog("티어 승격", 358);
        host.Content = Box(Col(art, Center(Txt(item.Name, 25, true)), Place(Center(Txt("한 단계 더 올라왔어요!", 15, false, Muted)), 0, 9, 0, 22),
            Center(Cmd("확인", host.Close))), Paper, 0, 24);
        host.ShowDialog();
    }
}
