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
internal sealed class Dial(int minutes, bool target) : FrameworkElement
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
        void Arc(double a, double b, Brush tint, double width)
        {
            if (b <= a) return;
            var geo = new StreamGeometry();
            using (var ctx = geo.Open())
            {
                ctx.BeginFigure(At(a, r), false, false);
                ctx.ArcTo(At(b, r), new(r, r), 0, false, SweepDirection.Clockwise, true, false);
            }
            geo.Freeze(); dc.DrawGeometry(null, new Pen(tint, width), geo);
        }
        var progress = Math.Min(1, minutes / 480d);
        var dim = Paint(0xededf2, 0x3a3b42);
        for (int i = 0; i < 8; i++)
        {
            double a = i / 8d + .002, b = (i + 1) / 8d - .002;
            Arc(a, b, dim, 9);
            Arc(a, Math.Min(b, progress), Accent, 9);
        }
        for (int i = 0; i < 48; i++)
        {
            bool big = i % 6 == 0; var f = i / 48d;
            dc.DrawLine(new Pen(big ? Muted : Stroke, big ? 1.05 : 0.85), At(f, r - 12), At(f, r - (big ? 19 : 15)));
        }
        if (progress > 0) dc.DrawEllipse(Accent, new Pen(Paper, 2), At(progress, r), 5, 5);
        if (!target) dc.DrawEllipse(null, new Pen(Paper, 1), c, r - 5, r - 5);
    }
}

internal sealed class Plot(double[] data, bool weekly = false, bool pattern = false, int current = -1) : FrameworkElement
{
    public (string Label, Brush Color, int[] Minutes)[]? Series;
    public Action<int>? Select;
    public Func<int, string>? Hint;
    private int selected = -1;
    private double pad => weekly ? 18 : 9;
    private double Cell => Math.Max(1, (ActualWidth - pad * 2) / data.Length);
    protected override void OnMouseMove(MouseEventArgs e)
    {
        base.OnMouseMove(e);
        int index = Math.Clamp((int)((e.GetPosition(this).X - pad) / Cell), 0, data.Length - 1);
        if (index == selected) return;
        selected = index;
        ToolTip = Hint?.Invoke(index) ?? $"{StudyStore.Clock(index * 60)} – {StudyStore.Clock(index * 60 + 60)}   {Duration((int)data[index])}";
        InvalidateVisual();
    }
    protected override void OnMouseLeave(MouseEventArgs e) { base.OnMouseLeave(e); selected = -1; InvalidateVisual(); }
    protected override void OnMouseLeftButtonUp(MouseButtonEventArgs e)
    {
        if (Select != null) Select(Math.Clamp((int)((e.GetPosition(this).X - pad) / Cell), 0, data.Length - 1));
    }
    protected override void OnRender(DrawingContext dc)
    {
        var w = ActualWidth; var h = ActualHeight;
        if (w < 50 || h < 34) return;
        double first = pattern ? 4 : 20, baseY = h - 24, chartH = baseY - first;
        if (chartH <= 0) return;
        var bound = weekly ? Math.Max(540, data.Max() * 1.08) : pattern ? Math.Max(1, data.Max()) : 60;
        void Label(string text, Brush brush, double x, double y, double size = 12)
        {
            var ft = new FormattedText(text, Korean, FlowDirection.LeftToRight, new Typeface(Face, FontStyles.Normal,
                brush == Accent ? FontWeights.SemiBold : FontWeights.Normal, FontStretches.Normal), size, brush,
                VisualTreeHelper.GetDpi(this).PixelsPerDip);
            dc.DrawText(ft, new Point(Math.Clamp(x - ft.Width / 2, 0, Math.Max(0, w - ft.Width)), y));
        }
        dc.DrawRectangle(Brushes.Transparent, null, new(0, 0, w, h));
        var dots = new Pen(Stroke, 1) { DashStyle = DashStyles.Dot };
        foreach (double step in weekly ? new[] { 480d / bound } : new[] { .5, 1 })
        {
            double y = baseY - step * chartH;
            dc.DrawLine(dots, new(0, y), new(w, y));
            if (weekly && Cell >= 40) Label("8h", Muted, 0, y - 7, 10);
        }
        dc.DrawLine(new Pen(Stroke, 1), new(0, baseY), new(w, baseY));
        for (int i = 0; i < data.Length; i++)
        {
            double x = pad + Cell * (i + .5), bw = Math.Clamp(Cell * (weekly ? .56 : .69), 3, weekly ? 37 : 28);
            double bh = Math.Max(data[i] > 0 ? 2 : 0, Math.Min(1, data[i] / bound) * chartH);
            var color = i == current || i == selected ? Accent : Paint(0x7175d0, 0x8c90e7);
            if (i == current && !pattern && !weekly)
            {
                dc.DrawRectangle(Paint(0xf1f0ff, 0x343448), null, new(x - bw / 2, first, bw, chartH));
                Label("지금", Accent, x, 1, 11.5);
            }
            if (Series != null)
            {
                var top = baseY;
                foreach (var line in Series)
                {
                    var part = chartH * line.Minutes[i] / 60d;
                    if (part <= 0) continue;
                    top -= part; dc.DrawRoundedRectangle(line.Color, null, new(x - bw / 2, top, bw, part), 1, 1);
                }
            }
            else if (bh > 0) dc.DrawRoundedRectangle(color, null, new(x - bw / 2, baseY - bh, bw, bh), 3, 3);
            if (weekly)
            {
                Label("월화수목금토일"[i].ToString(), i == current ? Accent : Muted, x, baseY + 7, 13);
                if (bh > 0 && Cell >= 48) Label($"{(int)data[i] / 60}:{(int)data[i] % 60:00}", Ink, x, baseY - bh - 16, 11.5);
            }
            else if (i % 4 == 0) Label($"{(i + 5) % 24:00}시", Muted, x, baseY + 8, 11.5);
        }
        if (!weekly) Label("05시", Muted, w, baseY + 8, 11.5);
    }
}
