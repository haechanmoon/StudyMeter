using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace StudyMeter;

internal sealed partial class Desk
{
    // The window uses its logical size to select a layout. Detach its page tree
    // before giving that tree a simulated monitor's DPI. No desktop changes.
    static void CheckWorkAreas(string root)
    {
        var output = Path.Combine(Directory.GetCurrentDirectory(), "taskbar-samples");
        var issues = new List<string>();
        foreach (var (width, height, percent) in new[] {
            (1920,1080,100), (1920,1080,125), (1920,1080,150), (1920,1080,175),
            (2560,1440,200), (3840,2160,200) })
        {
            double scale = percent / 100.0;
            // Reserve 48 logical units for the taskbar and account for the
            // nonclient margins of a maximized WPF window.
            var work = new Size(Math.Floor(width / scale), Math.Floor(height / scale) - 48);
            var w = new Desk(Path.Combine(root,"scale-" + width + "-" + percent),true) {
                ShowInTaskbar = false, ShowActivated = false, WindowStartupLocation = WindowStartupLocation.Manual,
                Left = -10000, Width = work.Width + 16, Height = work.Height + 16
            };
            try
            {
                w.Show(); w.UpdateLayout();
                w.Content = null;
                var tree = new Border { UseLayoutRounding = true, Child = w.shell };
                VisualTreeHelper.SetRootDpi(tree, new DpiScale(scale,scale));
                var start = new DateTimeOffset(w.today.ToDateTime(new TimeOnly(6,0)),TimeSpan.FromHours(9));
                for (int n = 0; n <= 720; ++n)
                {
                    var t = start.AddSeconds(10*n);
                    w.store.Tick(n < 360 ? new StudySample("Windows Terminal") :
                        n < 720 ? new StudySample("Google Chrome","github.com") : null, t,t.ToUnixTimeMilliseconds());
                }
                foreach (bool dark in new[] {false,true})
                for (int i = 0; i < 3; ++i)
                {
                    UI.Dark = dark; w.page = i; w.Draw();
                    tree.Measure(work); tree.Arrange(new Rect(work)); tree.UpdateLayout();
                    var id = $"dpi-{width}-{percent}-{i}-{dark}";
                    var nodes = Descendants(tree).OfType<FrameworkElement>().ToArray();
                    Rect Bounds(FrameworkElement el) => el.TransformToAncestor(tree).TransformBounds(new Rect(el.RenderSize));
                    void Assert(bool ok, string detail)
                    {
                        if (!ok) { issues.Add(id + " " + detail); Console.WriteLine("CHECK " + issues[^1]); }
                    }
                    bool Fits(Rect r) => r.Left >= -1 && r.Top >= -1 && r.Right <= work.Width+1 && r.Bottom <= work.Height+1;
                    var plot = nodes.OfType<Plot>().FirstOrDefault();
                    Assert(plot != null && plot.ActualWidth > 100 && plot.ActualHeight > 20 && Fits(Bounds(plot)),
                        "primary plot " + (plot == null ? "missing" : Bounds(plot).ToString()));
                    Assert(plot != null && Math.Abs(VisualTreeHelper.GetDpi(plot).PixelsPerDip-scale)<.001, "DPI");
                    var targets = new List<string>{"오늘","일별 기록","주간 통계","설정","최소화","창 크기","트레이로 닫기"};
                    if (i == 0) targets.Add("측정 시작");
                    foreach (string name in targets)
                    {
                        var button = nodes.OfType<Button>().FirstOrDefault(b=>AutomationProperties.GetName(b)==name);
                        if (button==null) { Assert(false,"missing "+name); continue; }
                        var r = Bounds(button);
                        var hit = tree.InputHitTest(new Point(r.X+r.Width/2,r.Y+r.Height/2));
                        Assert(Fits(r) && r.Width>0 && r.Height>0 && (hit==button || hit is Visual v && button.IsAncestorOf(v)),
                            "button "+name+" "+r);
                    }
                    var image = new RenderTargetBitmap((int)Math.Round(work.Width*scale),(int)Math.Round(work.Height*scale),
                        96*scale,96*scale,PixelFormats.Pbgra32);
                    image.Render(tree);
                    var png = new PngBitmapEncoder(); png.Frames.Add(BitmapFrame.Create(image));
                    using var dest = File.Create(Path.Combine(output,id+".png"));
                    png.Save(dest);
                    Assert(dest.Length>5000,"empty render");
                    Console.WriteLine($"Layout {id} work={work} plots={nodes.OfType<Plot>().Count()} buttons={targets.Count}");
                }
            }
            finally { w.store.Dispose(); w.Close(); }
        }
        if (issues.Count!=0) throw new InvalidOperationException(string.Join(", ",issues));
        Console.WriteLine("PASS 36 DPI layouts, primary plots and navigation hit tests");

        static IEnumerable<DependencyObject> Descendants(DependencyObject node)
        {
            for(int i=0;i<VisualTreeHelper.GetChildrenCount(node);i++)
            {
                var child = VisualTreeHelper.GetChild(node,i);
                yield return child;
                foreach(var item in Descendants(child)) yield return item;
            }
        }
    }
}
