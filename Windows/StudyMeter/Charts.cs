using System.Windows;
using System.Windows.Automation;
using System.Windows.Automation.Peers;
using System.Windows.Media;
using System.Windows.Input;
using System.Windows.Media.Animation;
using static StudyMeter.UI;

namespace StudyMeter;

// All drawing coordinates are device-independent. Values are measured minutes.
internal sealed class Dial(double minutes, bool target) : FrameworkElement
{
    protected override void OnRender(DrawingContext dc)
    {
        double d = Math.Min(ActualWidth, ActualHeight), r = d / 2 - 5;
        var c = new Point(ActualWidth / 2, ActualHeight / 2);
        if (r < 30) return;
        Point At(double fraction, double radius)
        {
            var theta = 2 * Math.PI * fraction;
            return new(c.X + Math.Sin(theta) * radius, c.Y - Math.Cos(theta) * radius);
        }
        static Pen StrokePen(Brush tint, double width)
        {
            var pen = new Pen(tint, width);
            pen.Freeze();
            return pen;
        }
        void Arc(double a, double b, Pen pen)
        {
            if (b <= a) return;
            var geo = new StreamGeometry();
            using (var ctx = geo.Open())
            {
                ctx.BeginFigure(At(a, r), false, false);
                ctx.ArcTo(At(b, r), new(r, r), 0, false, SweepDirection.Clockwise, true, false);
            }
            geo.Freeze(); dc.DrawGeometry(null, pen, geo);
        }
        var progress = Math.Min(1, minutes / 480d);
        var dim = StrokePen(Paint(0xededf2, 0x3a3b42), 9);
        var filled = StrokePen(Accent, 9);
        for (int i = 0; i < 8; i++)
        {
            double a = i / 8d + .002, b = (i + 1) / 8d - .002;
            Arc(a, b, dim);
            Arc(a, Math.Min(b, progress), filled);
        }
        var major = StrokePen(Muted, 1.05);
        var minor = StrokePen(Stroke, 0.85);
        for (int i = 0; i < 48; i++)
        {
            bool big = i % 6 == 0; var f = i / 48d;
            dc.DrawLine(big ? major : minor, At(f, r - 12), At(f, r - (big ? 19 : 15)));
        }
        if (progress > 0)
        {
            dc.DrawEllipse(Accent, new Pen(Paper, 2), At(progress, r), 8, 8);
            dc.DrawEllipse(Paper, null, At(progress, r), 3.1, 3.1);
        }
        if (!target) dc.DrawEllipse(null, new Pen(Paper, 1), c, r - 5, r - 5);
    }
}

// Keep a numeric snapshot only. The previous page, listeners and activity
// lists can be released immediately, including during rapid date changes.
internal sealed class Plot : FrameworkElement
{
    internal readonly record struct Line(string Label, Brush Color, double[] Minutes);
    internal sealed class Frame(int series, int count)
    {
        internal readonly double[,] Heights = new double[series, count];
        internal double Goal;
    }

    static readonly Typeface Regular = new(Face, FontStyles.Normal, FontWeights.Normal, FontStretches.Normal);
    static readonly Typeface SemiBold = new(Face, FontStyles.Normal, FontWeights.SemiBold, FontStretches.Normal);
    static readonly DependencyProperty ProgressProperty = DependencyProperty.Register(
        nameof(Progress), typeof(double), typeof(Plot), new FrameworkPropertyMetadata(1d, FrameworkPropertyMetadataOptions.AffectsRender));
    internal double Progress => (double)GetValue(ProgressProperty);
    internal AnimationClock? Transition { get; }

    readonly Line[] lines;
    readonly Frame? from;
    readonly Frame frame, target;
    readonly int current;
    readonly DayStats[]? week;
    readonly bool pattern, expanded, unreadable;
    readonly record struct TickLabel(FormattedText Text, Brush Ink, double Size, bool Strong);
    readonly TickLabel[] labels;
    readonly string name;
    int selected = -1, pressed = -1;
    public Action<int>? SelectDay { get; init; }
    bool Weekly => week != null;
    int Count => lines[0].Minutes.Length;
    double Left => Weekly ? 42 : 0;
    double Cell => Math.Max(1, (ActualWidth - Left) / Count);
    int Last => current < 0 || current >= Count ? Count - 1 : current;
    bool Unreadable(int index) => unreadable || week?[index].Unreadable == true;
    bool Available(int index) => index >= 0 && index < Count &&
        (index <= Last || (!Weekly && lines.Any(line => line.Minutes[index] > 0)));

    internal Plot(Line[] lines, ref Frame? previous, bool animate, int current = -1, bool expanded = false,
        bool unreadable = false, DayStats[]? week = null, bool pattern = false)
    {
        this.lines = lines;
        this.current = current;
        this.expanded = expanded;
        this.unreadable = unreadable;
        this.week = week;
        this.pattern = pattern;
        Focusable = true;
        name = Weekly ? "요일별 공부 시간" : pattern ? "시간대별 공부 패턴" : expanded ? "시간대별 활동" : "시간대별 공부";
        AutomationProperties.SetName(this, name);
        AutomationProperties.SetHelpText(this, Weekly ? "좌우 방향키로 날짜를 확인하고 Enter로 일별 기록을 열어요." : "좌우 방향키로 시간대를 확인해요.");
        AutomationProperties.SetLiveSetting(this, AutomationLiveSetting.Polite);
        labels = new TickLabel[Count * 2 + 1];
        var max = lines[0].Minutes.Max();
        var bound = Weekly ? Math.Max(600, max + 30) : pattern ? Math.Max(1, max) : 60;
        target = new(lines.Length, Count) { Goal = Weekly ? 480 / bound : 0 };
        bool changed = false;
        for (int row = 0; row < lines.Length; row++)
            for (int i = 0; i < Count; i++)
            {
                var value = (expanded || row == 0) && !Unreadable(i) && Available(i) ? lines[row].Minutes[i] / bound : 0;
                target.Heights[row, i] = value;
                changed |= Math.Abs(value - (previous?.Heights[row, i] ?? 0)) > .00001;
            }

        if (animate && changed)
        {
            from = previous ?? new(lines.Length, Count) { Goal = target.Goal };
            frame = new(lines.Length, Count);
            Interpolate(0);
            var timeline = new DoubleAnimation(0, 1, TimeSpan.FromMilliseconds(previous == null ? 310 : 245))
            {
                EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut },
                FillBehavior = FillBehavior.Stop
            };
            Transition = (AnimationClock)timeline.CreateClock(true);
            ApplyAnimationClock(ProgressProperty, Transition);
        }
        else frame = target;
        previous = frame;
    }

    void Interpolate(double t)
    {
        if (from == null) return;
        frame.Goal = from.Goal + (target.Goal - from.Goal) * t;
        for (int row = 0; row < lines.Length; row++)
            for (int i = 0; i < Count; i++)
                frame.Heights[row, i] = from.Heights[row, i] + (target.Heights[row, i] - from.Heights[row, i]) * t;
    }

    internal static string Amount(double minutes, bool hourly = false)
    {
        var ms = (long)Math.Round(minutes * 60_000);
        return ms switch
        {
            <= 0 => "0분",
            < 1000 => "1초 미만",
            < 60_000 => $"{ms / 1000}초",
            _ when hourly => $"{ms / 60_000}분",
            _ => Brief(ms)
        };
    }

    string Title(int index) => Weekly ? FullDate(week![index].Day) :
        $"{StudyStore.Clock(index * 60)} – {StudyStore.Clock(index * 60 + 60)}";

    internal string Description(int index)
    {
        var title = Title(index);
        if (Unreadable(index)) return title + "\n확인 불가";
        return title + "\n" + string.Join("\n", lines.Take(expanded ? lines.Length : 1)
            .Select(line => line.Label + " " + Amount(line.Minutes[index], !Weekly && !pattern)));
    }

    protected override AutomationPeer OnCreateAutomationPeer() => new FrameworkElementAutomationPeer(this);

    internal void Highlight(int index)
    {
        if (!Available(index)) index = -1;
        if (index == selected) return;
        selected = index;
        AutomationProperties.SetName(this, index >= 0 ? Description(index) : name);
        if (index >= 0 && IsKeyboardFocused)
            UIElementAutomationPeer.FromElement(this)?.RaiseAutomationEvent(AutomationEvents.LiveRegionChanged);
        InvalidateVisual();
    }

    int IndexAt(MouseEventArgs e)
    {
        var pos = e.GetPosition(this);
        int i = (int)Math.Floor((pos.X - Left) / Cell);
        return pos.X < ActualWidth && pos.Y >= 0 && pos.Y < ActualHeight && Available(i) ? i : -1;
    }
    protected override void OnMouseEnter(MouseEventArgs e)
    {
        base.OnMouseEnter(e);
        Highlight(IndexAt(e));
    }
    protected override void OnMouseMove(MouseEventArgs e)
    {
        base.OnMouseMove(e);
        var next = IndexAt(e);
        Cursor = next < 0 || SelectDay == null ? Cursors.Arrow : Cursors.Hand;
        Highlight(next);
    }
    protected override void OnMouseLeave(MouseEventArgs e)
    {
        base.OnMouseLeave(e);
        pressed = -1;
        Highlight(-1);
    }
    protected override void OnMouseLeftButtonDown(MouseButtonEventArgs e)
    {
        base.OnMouseLeftButtonDown(e);
        pressed = IndexAt(e);
        if (pressed < 0) return;
        Highlight(pressed);
        Focus();
        e.Handled = true;
    }
    protected override void OnMouseLeftButtonUp(MouseButtonEventArgs e)
    {
        base.OnMouseLeftButtonUp(e);
        int index = IndexAt(e);
        bool activate = index >= 0 && pressed == index;
        pressed = -1;
        if (activate) SelectDay?.Invoke(index);
    }
    protected override void OnGotKeyboardFocus(KeyboardFocusChangedEventArgs e)
    {
        base.OnGotKeyboardFocus(e);
        if (selected < 0) Highlight(Last);
    }
    protected override void OnLostKeyboardFocus(KeyboardFocusChangedEventArgs e)
    {
        base.OnLostKeyboardFocus(e);
        if (!IsMouseOver) Highlight(-1);
    }
    protected override void OnKeyDown(KeyEventArgs e)
    {
        switch (e.Key)
        {
            case Key.Left:
            case Key.Right:
                int step = e.Key == Key.Left ? -1 : 1;
                int i = selected < 0 ? Last : selected + step;
                while (i >= 0 && i < Count && !Available(i)) i += step;
                if (Available(i)) Highlight(i);
                break;
            case Key.Home: Highlight(0); break;
            case Key.End: Highlight(Last); break;
            case Key.Escape: Highlight(-1); break;
            case Key.Enter:
            case Key.Space:
                if (selected >= 0) SelectDay?.Invoke(selected);
                break;
            default: base.OnKeyDown(e); return;
        }
        e.Handled = true;
    }

    FormattedText Text(string text, Brush ink, double size, bool strong = false) =>
        new(text, Korean, FlowDirection.LeftToRight, strong ? SemiBold : Regular, size, ink, VisualTreeHelper.GetDpi(this).PixelsPerDip);

    // This is part of the plot's drawing, not a ToolTip popup. It follows
    // both the pointer and keyboard in the same frame, without stealing input.
    void DrawHint(DrawingContext dc, int index, double x)
    {
        bool missing = Unreadable(index);
        int rows = !missing && expanded ? lines.Length : 1;
        bool compact = rows > 1 && ActualHeight < 103 && ActualWidth > 462;
        double width = Math.Min(ActualWidth, compact ? 236 : Weekly ? 153 : 140);
        double height = 30 + (compact ? 2 : rows) * 17;
        double gap = Math.Min(24, Cell / 2 + 5);
        double left = Math.Clamp(x + (x + gap + width <= ActualWidth ? gap : -gap - width), 0, ActualWidth - width);
        double top = Math.Min(4, ActualHeight - height);
        var box = new Rect(left, top, width, height);
        dc.DrawRoundedRectangle(Ink, null, box, 9, 9);
        var title = Text(Title(index), Paper, 12, true);
        dc.DrawText(title, new(left + (width - title.Width) / 2, top + 6));
        for (int row = 0; row < rows; row++)
        {
            var line = lines[row];
            double col = compact ? width / 2 : width;
            double x0 = left + (compact ? row % 2 * col : 0);
            double y = top + 24 + (compact ? row / 2 : row) * 17;
            if (!missing)
            {
                dc.DrawEllipse(line.Color, new Pen(Paper, .65), new(x0 + 13, y + 7), 3.5, 3.5);
                dc.DrawText(Text(line.Label, Paper, 11.5), new(x0 + 22, y));
            }
            var amount = Text(missing ? "확인 불가" : Amount(line.Minutes[index], !Weekly && !pattern), Paper, 12, true);
            dc.DrawText(amount, new(missing ? left + (width - amount.Width) / 2 : x0 + col - amount.Width - 10, y));
        }
    }

    protected override void OnRender(DrawingContext dc)
    {
        double w = ActualWidth, h = ActualHeight;
        if (w < 50 || h < 34) return;
        double first = pattern ? 3 : Weekly ? 25 : 18, baseY = h - (pattern ? 18 : 23), chartH = baseY - first;
        if (chartH <= 0) return;
        Interpolate(Progress);

        void Label(int key, string text, Brush brush, double x, double y, double size = 12, bool strong = false)
        {
            ref var cached = ref labels[key];
            if (cached.Text == null || cached.Text.Text != text || cached.Size != size || cached.Ink != brush ||
                cached.Strong != strong || cached.Text.PixelsPerDip != VisualTreeHelper.GetDpi(this).PixelsPerDip)
                cached = new(Text(text, brush, size, strong), brush, size, strong);
            var ft = cached.Text;
            dc.DrawText(ft, new Point(Math.Clamp(x - ft.Width / 2, 0, Math.Max(0, w - ft.Width)), y));
        }

        dc.DrawRectangle(Brushes.Transparent, null, new(0, 0, w, h));
        if (!pattern)
        {
            var guide = new Pen(Stroke, 1) { DashStyle = new DashStyle([2, 3], 0) };
            foreach (double step in Weekly ? new[] { frame.Goal } : new[] { .5, 1 })
            {
                double y = baseY - step * chartH;
                dc.DrawLine(guide, new(Left, y), new(Weekly ? w - Cell : w, y));
                if (Weekly) Label(Count * 2, "8시간", Muted, 0, y - 7, 11.5);
            }
            dc.DrawLine(new Pen(Stroke, 1), new(Left, baseY), new(w, baseY));
        }
        var normal = Paint(0x7175d0, 0x8c90e7);
        var faint = Paint(0xf1f0ff, 0x343448);
        for (int i = 0; i < Count; i++)
        {
            double x = Left + Cell * (i + .5);
            double bw = Math.Clamp(Cell * (Weekly ? .30 : pattern ? .81 : .64), 3, Weekly ? 28 : 26);
            bool active = i == current || i == selected;
            double minutes = lines[0].Minutes[i];
            Brush color = active || (Weekly && i < 6 && minutes >= 480) ? Accent : normal;
            if (i == selected || i == current && !pattern && !Weekly)
            {
                double width = i == selected ? Cell * .93 : Cell * .76;
                dc.DrawRoundedRectangle(faint, null, new(x - width / 2, first, width, chartH), 3, 3);
            }
            if (i == current && !pattern && !Weekly) Label(Count * 2, "지금", Accent, x, 0, 11.5, true);
            double top = baseY;
            for (int row = 0; row < lines.Length; row++)
            {
                double fraction = frame.Heights[row, i];
                if (fraction <= 0) continue;
                double part = Math.Min(top - first, Math.Max(1, chartH * fraction));
                if (part <= 0) break;
                top -= part;
                if (pattern && !active) dc.PushOpacity(.38 + .62 * Math.Min(1, fraction));
                double radius = row == 0 ? 3 : 1;
                dc.DrawRoundedRectangle(pattern ? Accent : row == 0 ? color : lines[row].Color, null,
                    new(x - bw / 2, top, bw, part), radius, radius);
                if (pattern && !active) dc.Pop();
            }
            if (pattern && top == baseY) dc.DrawRoundedRectangle(Stroke, null, new(x - bw / 2, baseY - 2, bw, 2), 1, 1);
            if (!Weekly) continue;
            var tone = active ? Accent : i > Last ? Paint(0xafafb5, 0x888992) : Muted;
            Label(i, "월화수목금토일"[i].ToString(), tone, x, baseY + 6, 13, active);
            if (i > Last) continue;
            var label = Unreadable(i) ? "확인 불가" : minutes == 0 ? "—" : minutes < 1 || Cell >= 88 ?
                Amount(minutes) : $"{(int)minutes / 60}:{(int)minutes % 60:00}";
            if (Progress < 1) dc.PushOpacity(.35 + .65 * Progress);
            Label(Count + i, label, active ? Accent : Ink, x, 0, Cell >= 88 ? 12.5 : 11.5, active);
            if (Progress < 1) dc.Pop();
        }
        if (!Weekly)
        {
            int[] ticks = pattern ? [0, 4, 7, 10, 13, 16, 19, 24] : [0, 4, 8, 12, 16, 20, 24];
            foreach (int i in ticks)
            {
                string text = $"{(i + 5) % 24:00}" + (pattern ? "" : "시");
                Label(i, text, Muted, w * i / 24, baseY + (pattern ? 3 : 7), pattern ? 11 : 11.5);
            }
        }
        if (selected >= 0) DrawHint(dc, selected, Left + Cell * (selected + .5));
    }
}
