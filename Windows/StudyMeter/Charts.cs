using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Input;
using System.Windows.Media.Animation;
using System.Windows.Media.Imaging;
using System.Windows.Controls.Primitives;
using static StudyMeter.UI;

namespace StudyMeter;

using System.Globalization;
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

internal sealed class Plot(double[] data, bool weekly = false, bool pattern = false, int current = -1) : FrameworkElement
{
    static readonly Typeface Regular = new(Face, FontStyles.Normal, FontWeights.Normal, FontStretches.Normal);
    static readonly Typeface SemiBold = new(Face, FontStyles.Normal, FontWeights.SemiBold, FontStretches.Normal);
    public (string Label, Brush Color, double[] Minutes)[]? Series;
    public Action<int>? Select;
    public Func<int, string>? Hint;
    private int selected = -1;
    private double Left => weekly ? 42 : 0;
    private double Cell => Math.Max(1, (ActualWidth - Left) / data.Length);
    private int Last => current >= 0 && current < data.Length ? current : data.Length - 1;

    private int IndexAt(double x)
    {
        if (x < Left || x >= ActualWidth) return -1;
        var index = Math.Clamp((int)((x - Left) / Cell), 0, data.Length - 1);
        return index > Last && data[index] == 0 && !(Series?.Any(s => s.Minutes[index] > 0) ?? false) ? -1 : index;
    }

    private string Description(int index) => Hint?.Invoke(index) ??
        $"{StudyStore.Clock(index * 60)} – {StudyStore.Clock(index * 60 + 60)}   {Brief((long)Math.Round(data[index] * 60000))}";

    private void Highlight(int index)
    {
        if (index == selected) return;
        selected = index;
        if (index >= 0)
        {
            var description = Description(index);
            System.Windows.Automation.AutomationProperties.SetName(this, description);
            ToolTip = description;
            ToolTipService.SetInitialShowDelay(this, 80);
        }
        else ToolTip = null;
        InvalidateVisual();
    }

    protected override void OnMouseMove(MouseEventArgs e)
    {
        base.OnMouseMove(e);
        var next = IndexAt(e.GetPosition(this).X);
        Cursor = next < 0 || Select == null ? Cursors.Arrow : Cursors.Hand;
        Highlight(next);
    }
    protected override void OnMouseLeave(MouseEventArgs e) { base.OnMouseLeave(e); Highlight(-1); }
    protected override void OnMouseLeftButtonUp(MouseButtonEventArgs e)
    {
        base.OnMouseLeftButtonUp(e);
        int index = IndexAt(e.GetPosition(this).X);
        if (index >= 0) Select?.Invoke(index);
    }
    protected override void OnGotKeyboardFocus(KeyboardFocusChangedEventArgs e)
    {
        base.OnGotKeyboardFocus(e);
        if (selected < 0) Highlight(Last);
    }
    protected override void OnLostKeyboardFocus(KeyboardFocusChangedEventArgs e)
    {
        base.OnLostKeyboardFocus(e);
        Highlight(-1);
    }
    protected override void OnKeyDown(KeyEventArgs e)
    {
        if (e.Key is Key.Left or Key.Right)
        {
            Highlight(Math.Clamp(selected + (e.Key == Key.Left ? -1 : 1), 0, Last));
            e.Handled = true;
        }
        else if (selected >= 0 && e.Key is Key.Enter or Key.Space)
        {
            Select?.Invoke(selected); e.Handled = true;
        }
        else base.OnKeyDown(e);
    }

    protected override void OnRender(DrawingContext dc)
    {
        var w = ActualWidth; var h = ActualHeight;
        if (w < 50 || h < 34) return;
        double first = pattern ? 3 : weekly ? 25 : 18, baseY = h - (pattern ? 18 : 23), chartH = baseY - first;
        if (chartH <= 0) return;
        double max = data.Max();
        var bound = weekly ? Math.Max(540, max * 1.08) : pattern ? Math.Max(1, max) : 60;
        var pixelsPerDip = VisualTreeHelper.GetDpi(this).PixelsPerDip;
        void Label(string text, Brush brush, double x, double y, double size = 12, bool strong = false)
        {
            var ft = new FormattedText(text, Korean, FlowDirection.LeftToRight, strong ? SemiBold : Regular, size, brush, pixelsPerDip);
            dc.DrawText(ft, new Point(Math.Clamp(x - ft.Width / 2, 0, Math.Max(0, w - ft.Width)), y));
        }

        dc.DrawRectangle(Brushes.Transparent, null, new(0, 0, w, h));
        if (!pattern)
        {
            var guide = new Pen(Stroke, 1) { DashStyle = new DashStyle([2, 3], 0) };
            foreach (double step in weekly ? new[] { 480d / bound } : new[] { .5, 1 })
            {
                double y = baseY - step * chartH;
                dc.DrawLine(guide, new(Left, y), new(w, y));
                if (weekly) Label("8시간", Muted, 0, y - 7, 11.5);
            }
            dc.DrawLine(new Pen(Stroke, 1), new(Left, baseY), new(w, baseY));
        }
        var normal = Paint(0x7175d0, 0x8c90e7);
        var faint = Paint(0xf1f0ff, 0x343448);
        for (int i = 0; i < data.Length; i++)
        {
            double x = Left + Cell * (i + .5);
            double bw = Math.Clamp(Cell * (weekly ? .30 : pattern ? .81 : .64), 3, weekly ? 28 : 26);
            double bh = Math.Max(data[i] > 0 ? 2 : 0, Math.Min(1, data[i] / bound) * chartH);
            bool active = i == current || i == selected;
            Brush color = active || (weekly && data[i] >= 480) ? Accent : normal;
            if (i == selected || i == current && !pattern && !weekly)
            {
                double width = i == selected ? Cell * .93 : Cell * .76;
                dc.DrawRoundedRectangle(faint, null, new(x - width / 2, first, width, chartH), 3, 3);
            }
            if (i == current && !pattern && !weekly) Label("지금", Accent, x, 0, 11.5, true);
            if (Series != null)
            {
                var top = baseY;
                foreach (var line in Series)
                {
                    var part = chartH * line.Minutes[i] / 60d;
                    if (part <= 0) continue;
                    top -= part;
                    dc.DrawRoundedRectangle(line.Label == "공부" ? color : line.Color, null, new(x - bw / 2, top, bw, part), 1, 1);
                }
            }
            else if (bh > 0)
            {
                if (pattern && i != selected) dc.PushOpacity(.44 + .56 * data[i] / bound);
                dc.DrawRoundedRectangle(pattern ? Accent : color, null, new(x - bw / 2, baseY - bh, bw, bh), 3, 3);
                if (pattern && i != selected) dc.Pop();
            }
            else if (pattern) dc.DrawRoundedRectangle(Stroke, null, new(x - bw / 2, baseY - 2, bw, 2), 1, 1);

            if (weekly)
            {
                var tone = active ? Accent : i > Last ? Paint(0xafafb5, 0x888992) : Muted;
                Label("월화수목금토일"[i].ToString(), tone, x, baseY + 6, 13, active);
                if (bh > 0)
                {
                    var minutes = (int)data[i];
                    var label = minutes == 0 ? "1분 미만" : Cell >= 88 ? Duration(minutes) : $"{minutes / 60}:{minutes % 60:00}";
                    Label(label, active ? Accent : Ink, x, 0, Cell >= 88 ? 12.5 : 11.5, active);
                }
            }
        }
        if (!weekly)
        {
            int step = pattern ? 3 : 4;
            for (int i = 0; i <= 24; i += step)
            {
                string text = $"{(i + 5) % 24:00}" + (pattern ? "" : "시");
                Label(text, Muted, w * i / 24, baseY + (pattern ? 3 : 7), pattern ? 11 : 11.5);
            }
        }
    }
}
