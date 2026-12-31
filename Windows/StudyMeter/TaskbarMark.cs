using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using static StudyMeter.UI;

namespace StudyMeter;

// Same 18-point canvas, handwriting trajectory and 3.6-second loop as StudyMenu.swift.
internal sealed class TaskbarMark : FrameworkElement
{
    public const int Frames = 72;
    static readonly Geometry[] writing = Enumerable.Range(0, Frames).Select(Pose).ToArray();
    static readonly Geometry book = Book();
    public Brush InkBrush { get; init; } = Brushes.Black;
    public bool IsBook { get; init; }
    public bool Running { get; init; }
    int frame;
    internal int PaintedFrame { get; private set; }
    public int Frame
    {
        get => frame;
        set { if (value != frame) { frame = value % Frames; InvalidateVisual(); } }
    }
    public TaskbarMark()
    {
        Width = 17; Height = 18; VerticalAlignment = VerticalAlignment.Center;
    }

    protected override void OnRender(DrawingContext c)
    {
        PaintedFrame = frame;
        if (IsBook) c.DrawGeometry(Running ? InkBrush : null, Running ? null : new Pen(InkBrush, 1.25), book);
        else c.DrawGeometry(InkBrush, null, writing[frame]);
    }

    static Geometry Book()
    {
        var g = Geometry.Parse("M1,3 C3,2 6,1.8 7.8,3.25 L7.8,15 C5.7,13.7 3,13.7 1,14.6 Z M16,3 C14,2 11,1.8 9.2,3.25 L9.2,15 C11.3,13.7 14,13.7 16,14.6 Z");
        g.Freeze(); return g;
    }
    static Geometry Pose(int index)
    {
        static double Unit(double x, double a, double b) => Math.Clamp((x - a) / (b - a), 0, 1);
        static double Ease(double x, double a, double b)
        {
            double u = Unit(x, a, b); return u*u*(3-2*u);
        }
        static double Wave(double x, double a, double b) => Math.Pow(Math.Sin(Math.PI * Unit(x, a, b)), 2);
        double t = (double)index / Frames, r = t * 2 % 1;
        double move = Ease(r,.06,.68) - Ease(r,.74,.978);
        double lift = Wave(r,.69,1), active = Ease(r,0,.10) * (1 - Ease(r,.61,.72));
        double beat = Math.Sin(6*Math.PI*r/.7) * active;
        double lean = Wave(t,.09,.52) + .66 * Wave(t,.54,.95);
        double hand = 7.71 + 1.92*move + .14*beat, wrist = 11.34 - .88*lift - .29*(beat+1)*active;
        double x = hand-.73, y = 13.53-1.04*lift-.44*(beat+1)*active;
        double tx = x+4.43+.38*beat-.48*lift, ty = y-5.54;
        var g = new GeometryGroup { FillRule = FillRule.Nonzero };
        g.Children.Add(new EllipseGeometry(new Point(6.24+.54*lean,4.19+.85*lean),2.5,2.5));
        g.Children.Add(Geometry.Parse(FormattableString.Invariant($"M.3,13.03 C.36,10.74 1.87,7.14 3.05,7.19 Q3.87,7.21 4.49,8.38 L5.65,10.55 {hand},{wrist-.98} C{hand+1.42},{wrist-1.04} {hand+1.48},{wrist+.98} {hand},{wrist+1} L5.34,12.61 Q4.78,12.63 4.35,11.91 L3.1,9.93 2.56,11.18 3.50,12.94 Q3.76,13.36 3.28,13.36 L.71,13.36 Q.3,13.36 .3,13.03 Z")));
        g.Children.Add(Geometry.Parse(FormattableString.Invariant($"M{x-.2},{y+.57} Q{x-.39},{y+.68} {x-.39},{y+.43} L{x-.12},{y-1.06} {tx-.92},{ty-.31} Q{tx},{ty-1.14} {tx+.62},{ty-.57} {tx+1.2},{ty+.06} {tx+.57},{ty+.8} L{x+1.35},{y-.02} Z")));
        g.Children.Add(new RectangleGeometry(new Rect(.20,14.88,13.84,1.44),.72,.72));
        g.Freeze(); return g;
    }

    internal static StackPanel Label(int minutes, bool running, int count, bool dark, out TaskbarMark pen)
    {
        var ink = SystemParameters.HighContrast ? SystemColors.WindowTextBrush : dark ? Brushes.White : Paint(0x101317);
        string duration = minutes < 60 ? $"{minutes}분" : minutes % 60 == 0 ? $"{minutes/60}시간" : $"{minutes/60}시간 {minutes%60}분";
        var time = Txt(duration, 13, false, ink);
        time.FontWeight = FontWeights.Medium;
        var body = Row(new TaskbarMark { IsBook = true, InkBrush = ink, Running = running }, Place(time, 5));
        pen = new TaskbarMark { InkBrush = ink };
        if (count > 0)
        {
            body.Children.Add(Place(pen, 10));
            body.Children.Add(Place(Txt(count.ToString(Korean), 13, true, ink), 2));
        }
        body.VerticalAlignment = VerticalAlignment.Center;
        return body;
    }
}
