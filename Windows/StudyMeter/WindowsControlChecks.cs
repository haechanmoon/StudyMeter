using System.Text.Json;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using static StudyMeter.UI;

namespace StudyMeter;

internal sealed partial class Desk
{
    // These checks start before the app lock. Two transparent, topmost
    // taskbar windows would otherwise draw their text over each other.
    internal const string PreviewInstance = @"Local\StudyMeter.TaskbarCheck.1";
    static bool AppIsOpen()
    {
        if (!Mutex.TryOpenExisting(Launcher.AppInstance, out var app)) return false;
        app.Dispose();
        return true;
    }

    // Explicit opt-in, temporary taskbar sample. No store, room, network,
    // camera or input collection. Export only our own control and geometry.
    internal static int CheckTaskbar(string folder)
    {
        Directory.CreateDirectory(folder);
        string path = Path.Combine(folder,"strip.json");
        int Busy(string reason)
        {
            File.WriteAllText(path, JsonSerializer.Serialize(new { ok=false, states=new[]{reason},
                visible=0, samples=0, hint="StudyMeter와 다른 필기 모션 검사를 종료한 후 다시 실행해 주세요." }));
            return 2;
        }
        using var preview = new Mutex(false, PreviewInstance, out bool first);
        if (!first) return Busy("preview already running");
        if (AppIsOpen()) return Busy("app running");
        var strip = new TaskbarStrip(() => { });
        var loop = new DispatcherFrame();
        var clock = System.Diagnostics.Stopwatch.StartNew();
        var tick = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(50) };
        var observations = new List<(long ms, int frame, TaskbarStrip.Metrics area)>();
        var states = new HashSet<string>();
        int shots = 0, expected=0, visible=0;
        bool interrupted = false;
        var captures = new List<byte[]>();
        tick.Tick += (_,_) =>
        {
            // Give the live app priority if it starts during the sample.
            if (AppIsOpen()) { interrupted=true; loop.Continue=false; return; }
            var area = strip.MeasureStrip();
            long ms = clock.ElapsedMilliseconds;
            states.Add(strip.State);
            if (ms>=2000) { expected++; if (area.OnTop) visible++; }
            if (area.OnTop && area.Width > 0)
            {
                observations.Add((ms,strip.CurrentFrame,area));
                if (shots < 3 && ms >= 2200 + 650*shots)
                {
                    var dpi = VisualTreeHelper.GetDpi(strip);
                    var image = new RenderTargetBitmap(area.Width,area.Height,dpi.PixelsPerInchX,dpi.PixelsPerInchY,PixelFormats.Pbgra32);
                    image.Render((Visual)strip.Content);
                    byte[] pixels=new byte[area.Width*area.Height*4];
                    image.CopyPixels(pixels,area.Width*4,0);
                    captures.Add(pixels);
                    var png = new PngBitmapEncoder(); png.Frames.Add(BitmapFrame.Create(image));
                    using var output = File.Create(Path.Combine(folder, $"strip-{shots++}.png"));
                    png.Save(output);
                }
            }
            if (ms >= 10500) loop.Continue=false;
        };
        try
        {
            strip.Set(318,true,2,false);
            tick.Start();
            Dispatcher.PushFrame(loop);
        }
        finally { tick.Stop(); strip.Close(); }
        if (interrupted) return Busy("app started during preview");
        var last=observations.LastOrDefault().area;
        bool inside=observations.Count>0 && observations.All(o=>o.area.X>=o.area.GapStart && o.area.X+o.area.Width<=o.area.GapEnd &&
            o.area.Y>=o.area.BarTop && o.area.Y+o.area.Height<=o.area.BarBottom);
        int poses=observations.Select(o=>o.frame).Distinct().Count();
        var gaps=observations.Zip(observations.Skip(1),(a,b)=>b.ms-a.ms).Order().ToArray();
        bool painted=captures.Count==3 && captures.All(frame=>frame.Where((_,i)=>i%4==3).Count(a=>a>100)>40);
        bool changed=painted && captures.Skip(1).Any(frame=>!frame.SequenceEqual(captures[0]));
        bool ok=inside && painted && expected>60 && visible>=expected*.95 && (!Motion || (poses>=36 && changed));
        var report = new { ok, states, motion=Motion, painted, changed, visible, expected, poses, samples=observations.Count,
            p95ms=gaps.Length>0?gaps[(int)(.95*(gaps.Length-1))]:0, inside, last };
        File.WriteAllText(path,JsonSerializer.Serialize(report));
        return ok ? 0 : 1;
    }

    void CheckWindowsControls(Action<string,FrameworkElement,int> shot)
    {
        if (!demo) throw new InvalidOperationException();
        static void Check(bool value,string stage) { if (!value) throw new InvalidOperationException(stage); }
        bool darkBefore=Dark;
        foreach (bool dark in new[]{false,true})
        {
            Dark=dark;
            var theme=dark?"dark":"light";
            var menu=RoomChoices(Roster.Rooms[0],false);
            shot(theme+"-room-menu",Card(menu,7),246);
            var rowNames=((StackPanel)menu).Children.OfType<Button>().Select(b=>AutomationProperties.GetName(b)).ToArray();
            Check(rowNames.SequenceEqual(new[]{"스터디방 만들기","초대 코드로 참여","멤버 관리"}),"room command list");
            shot(theme+"-tray-menu",Card(RoomChoices(null,true),6),223);
            shot(theme+"-activity-menu",Card(ActivityChoices(new[]{"공부한 활동","제외한 활동","미분류","전체 활동"}
                .Select(s=>(s,(Action)(()=>{})))),6),178);
            var grid = Col();
            foreach (int peers in new[]{0,1,2,12})
            {
                var label=TaskbarMark.Label(318,true,peers,dark,out var pen);
                label.Measure(new Size(500,48));
                Check(label.DesiredSize.Width is >55 and <166 && label.Children.Count==(peers==0?2:4),"strip sizing");
                pen.Frame=30;
                grid.Children.Add(Place(label,12,10,12,10));
                foreach (int dpi in new[]{96,120,144,168,192,240})
                {
                    int h=dpi/2;
                    var area=new TaskbarStrip.Area(0,1100,1660,1080-h,1080,dpi);
                    var bounds=TaskbarStrip.Layout(area,label.DesiredSize.Width);
                    Check(!bounds.IsEmpty && bounds.Left>=area.Start && bounds.Right<area.End && bounds.Top>=area.Top && bounds.Bottom<=area.Bottom,"strip gap");
                    Check(TaskbarStrip.Layout(area with {Start=area.End-40},label.DesiredSize.Width).IsEmpty,"crowded tray");
                }
            }
            shot(theme+"-taskbar",Box(grid,Paint(0xe5f0fb,0x151f32)),205);
        }
        Dark=darkBefore;
    }
}
