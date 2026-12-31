using System.Diagnostics;
using System.Globalization;
using System.Runtime.InteropServices;
using System.Text.Json;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;

namespace StudyMeter;

internal sealed partial class Desk
{
    // Opt-in diagnostic. No Show(), Begin(), sensor, network or real account.
    // Use the actual WPF dispatcher for both timing and the offscreen views.
    internal static int CheckSoak(string[] args)
    {
        bool keepAwakeOnAc = args is [.., "--keep-awake-on-ac"];
        if (keepAwakeOnAc) args = args[..^1];
        int minutes = 480;
        if (args.Length is < 2 or > 3 || !Path.IsPathFullyQualified(args[1]) ||
            (args.Length == 3 && !int.TryParse(args[2], NumberStyles.None, CultureInfo.InvariantCulture, out minutes)) ||
            minutes is < 1 or > 1440) return 2;

        string output;
        try
        {
            output = Path.TrimEndingDirectorySeparator(Path.GetFullPath(args[1]));
            if (Path.GetPathRoot(output) is not { Length: 3 } drive ||
                new DriveInfo(drive).DriveType != DriveType.Fixed ||
                output.StartsWith(Launcher.Root + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase) ||
                output.Equals(Launcher.Root, StringComparison.OrdinalIgnoreCase)) return 2;
            for (var parent = Directory.GetParent(output); parent != null; parent = parent.Parent)
                if (!parent.Exists || parent.Attributes.HasFlag(FileAttributes.ReparsePoint)) return 2;
            // Never append a new verdict to a previous run, or replace user files.
            if (!CreateDirectoryW(output, 0)) return 2;
        }
        catch (Exception) { return 2; }

        Soak? run = null;
        try
        {
            // Dedicated headless process only. Do not bind this exercise to a
            // display adapter that can disappear when the panel switches off.
            RenderOptions.ProcessRenderMode = System.Windows.Interop.RenderMode.SoftwareOnly;
            var scratch = Directory.CreateTempSubdirectory("StudyMeter-soak-");
            try
            {
                var desk = new Desk(scratch.FullName, true) { Content = null };
                try { run = new Soak(desk, output, minutes, keepAwakeOnAc); run.Run(); }
                finally { desk.store.Dispose(); desk.Close(); }
            }
            finally { scratch.Delete(true); }
            Verdict("PASS", FormattableString.Invariant($"PASS {minutes} awake minutes of isolated synthetic study and WPF checks."));
            return 0;
        }
        catch (Exception error)
        {
            // No source records, stack traces or full paths in the result.
            string reason = error is SoakFailure ? error.Message : error.GetType().Name;
            try
            {
                using var report = new FileStream(Path.Combine(output,"diagnostic.json"),FileMode.CreateNew,FileAccess.Write);
                JsonSerializer.Serialize(report,new { reason, failedUtc=DateTimeOffset.UtcNow, timing=run?.Diagnostics() });
            }
            catch (Exception) { } // Preserve the original failure even if the diagnostics folder vanished.
            try { Verdict("FAIL",reason); }
            catch (Exception) { }
            return 1;
        }

        void Verdict(string kind, string message)
        {
            using var stream = new FileStream(Path.Combine(output,kind+".txt"),FileMode.CreateNew,FileAccess.Write);
            using var writer = new StreamWriter(stream);
            writer.WriteLine(message);
        }
    }

    [DllImport("kernel32.dll", CharSet=CharSet.Unicode, ExactSpelling=true)]
    static extern bool CreateDirectoryW(string path, nint securityAttributes);
    [DllImport("kernel32.dll")]
    static extern bool QueryUnbiasedInterruptTime(out ulong ticks);

    sealed class SoakFailure(string reason) : Exception(reason);

    // Opt-in only. This thread owns a temporary system-idle request, never
    // a display or away-mode request. It doesn't change the power plan.
    sealed class AcRequest
    {
        const uint Continuous = 0x80000000, SystemRequired = 0x00000001;
        [StructLayout(LayoutKind.Explicit, Size=12)]
        struct PowerStatus { [FieldOffset(0)] public byte AcLineStatus; }
        [DllImport("kernel32.dll")]
        static extern bool GetSystemPowerStatus(out PowerStatus status);
        [DllImport("kernel32.dll")]
        static extern uint SetThreadExecutionState(uint flags);

        public volatile bool Active, Failed;
        public volatile int Grants;

        public void Run(Action work)
        {
            using var stop = new ManualResetEventSlim();
            var owner = new Thread(() =>
            {
                try
                {
                    do
                    {
                        bool powered = GetSystemPowerStatus(out var status) && status.AcLineStatus == 1;
                        if (powered != Active)
                        {
                            if (SetThreadExecutionState(powered ? Continuous | SystemRequired : Continuous) == 0)
                            {
                                Failed = true;
                                break;
                            }
                            Active = powered;
                            if (powered) Grants++;
                        }
                    } while (!stop.Wait(1000));
                }
                catch (Exception) { Failed = true; }
                finally
                {
                    if (Active && SetThreadExecutionState(Continuous) == 0) Failed = true;
                    Active = false;
                }
            }) { IsBackground = true, Name = "StudyMeter soak AC monitor" };
            owner.Start();
            try { work(); }
            finally { stop.Set(); owner.Join(); }
        }
    }

    sealed class Soak(Desk window, string output, int minutes, bool keepAwakeOnAc)
    {
        readonly AcRequest? power = keepAwakeOnAc ? new() : null;
        readonly Dictionary<DateOnly,long[]> expected = [];
        readonly List<long> renders = [];
        readonly List<long> cadence = [];
        readonly int[] pages = new int[3];
        readonly long target = minutes * 60_000L;
        readonly StudyStore history = window.store;
        readonly string path = Path.Combine(window.folder,"History");
        readonly Stopwatch elapsed = new();
        readonly DispatcherFrame frame = new();
        readonly RenderTargetBitmap bitmap = new(530,373,48,48,PixelFormats.Pbgra32);
        DateTimeOffset started, previous;
        StudyKind? source;
        long lastActive, credited, skipped, nextDraw, nextSave, peakPrivate, baseline, handles;
        int gaps, suspends, clockChanges, rollover, midnight, reads, resumes;
        Exception? error;

        // DispatcherTimer is scheduled *after* the previous callback returns.
        // Keep callback work, queue delay and whole-process gaps separate.
        readonly record struct Stamp(DateTimeOffset utc, long active, long mono, long gc);
        Stamp Now() => new(DateTimeOffset.UtcNow, AwakeMs(), elapsed.ElapsedMilliseconds,
            (long)GC.GetTotalPauseDuration().TotalMilliseconds);
        readonly object beatLock = new();
        Stamp lastBeat, lastTick;
        int beats, replies;
        long posted = -1, beatMax, queueMax, totalBeats, peakBeat, peakQueue;
        volatile bool monitorError;
        volatile string stage = "initializing";
        string? failedAt;
        readonly Dictionary<string,long> maxima = [];
        readonly Dictionary<string,long> work = [];
        readonly Queue<object> recent = [], gapLog = [];
        long previousCost, peakInterval, peakGc;
        int slowIntervals;

        public object Diagnostics() => new
        {
            stage = failedAt ?? stage, targetMinutes = minutes, startedUtc = started,
            activeMs = credited, excludedWallMs = skipped, gaps, suspends, clockChanges, slowIntervals,
            samples = cadence.Count, draws = pages, reads, maxAwakeWorkMs = maxima, currentWorkMs = work,
            maxTickIntervalMs = peakInterval, maxGcPausePerIntervalMs = peakGc,
            totalBeats, maxHeartbeatGapMs = peakBeat, maxDispatcherProbeMs = peakQueue,
            monitorError, recent, gapLog
        };

        void Measure(string name, Action action)
        {
            string outer = stage;
            stage = name;
            long start = AwakeMs();
            try { action(); }
            catch { failedAt ??= name; throw; }
            finally
            {
                long cost = AwakeMs()-start;
                work[name] = cost;
                maxima[name] = Math.Max(maxima.GetValueOrDefault(name), cost);
                stage = outer;
            }
        }

        static void Append(Queue<object> queue, object item, int capacity)
        {
            if (queue.Count == capacity) queue.Dequeue();
            queue.Enqueue(item);
        }

        // One outstanding callback maximum. Never block this thread on the
        // dispatcher, or timing a frozen dispatcher would itself freeze.
        void Monitor(ManualResetEventSlim stop)
        {
            try
            {
                bool reported = false;
                while (!stop.Wait(500))
                {
                    bool post;
                    Stamp now, previousTick;
                    long beatGap;
                    lock (beatLock)
                    {
                        now = Now();
                        previousTick = lastTick;
                        beatGap = now.active-lastBeat.active;
                        beatMax = Math.Max(beatMax,beatGap);
                        lastBeat = now;
                        beats++;
                        post = posted < 0;
                        if (post) posted = now.active;
                    }
                    if (post) window.Dispatcher.BeginInvoke(DispatcherPriority.Normal, (Action)Reply);
                    // A permanent hang might never return to Tick's catch block.
                    if (!reported && now.active-previousTick.active > 5000)
                    {
                        reported = true;
                        using var stream = new FileStream(Path.Combine(output,"stall.json"),FileMode.CreateNew,FileAccess.Write);
                        JsonSerializer.Serialize(stream,new { stage, now, previousTick, beatGap });
                    }
                }
            }
            catch (Exception) { monitorError = true; }
        }

        void Reply()
        {
            lock (beatLock)
            {
                queueMax = Math.Max(queueMax, AwakeMs()-posted);
                replies++;
                posted = -1;
            }
        }

        // Unbiased time excludes sleep and hibernation. Reject long dispatcher
        // outages separately, even on machines which don't signal suspension.
        static long AwakeMs() => QueryUnbiasedInterruptTime(out var ticks)
            ? (long)(ticks/10_000) : throw new SoakFailure("awake clock unavailable");
        static readonly TimeSpan Seoul = TimeSpan.FromHours(9);
        static DateOnly LocalDate(DateTimeOffset time) => DateOnly.FromDateTime(time.ToOffset(Seoul).Date);
        static DateOnly StudyDate(DateTimeOffset time) => LocalDate(time.AddHours(-5));
        static void Check(bool condition, string reason)
        {
            if (!condition) throw new SoakFailure(reason);
        }

        public void Run()
        {
            Check(window.demo && window.cloud == null && window.sensors == null && !window.IsVisible, "isolation");
            TestBoundaries();
            window.prefs.Running = true;
            window.fixture = new RoomState("Sample","me",
                [new("r","Study","me",["me","a"],true), new("s","Project","a",["me","a"],false)],
                [new("a","Peer",27,210,0,"study",7,DateTimeOffset.UtcNow)]);
            Check(window.Roster.Count == 1, "duplicate study member");
            Measure("initialDraw",DrawNext);
            elapsed.Start();
            lastBeat = lastTick = Now();
            started = previous = lastTick.utc;
            lastActive = lastTick.active;
            Measure("ledger",()=>SetSource(previous,lastActive));
            if (power == null) Pump();
            else power.Run(Pump);
            if (error != null) throw error;
            Check(credited >= target && elapsed.ElapsedMilliseconds >= target, "interrupted");
            Check(!monitorError, "heartbeat unavailable");
            Measure("finalCheck",()=>Checkpoint(true));
            Check(work["finalCheck"]<=5000, "final check over 5 s while awake");
        }

        void Pump()
        {
            using var stop = new ManualResetEventSlim();
            var watcher = new Thread(()=>Monitor(stop)) { IsBackground=true, Name="StudyMeter soak heartbeat" };
            var timer = new DispatcherTimer(DispatcherPriority.Normal) { Interval=TimeSpan.FromSeconds(1) };
            timer.Tick += Tick;
            watcher.Start();
            try
            {
                Measure("checkpoint",()=>Checkpoint(false));
                stage="dispatcher";
                timer.Start();
                Dispatcher.PushFrame(frame);
            }
            finally
            {
                timer.Stop();
                timer.Tick -= Tick;
                stop.Set();
                watcher.Join();
            }
        }

        // Exercise the rollover even when the laptop run doesn't span 05:00.
        // This fixture never contributes to credited time or real transitions.
        void TestBoundaries()
        {
            var scratch = Path.Combine(window.folder,"Boundary");
            var start = new DateTimeOffset(2026,12,31,23,59,58,Seoul);
            var before = start.AddHours(5);
            var sample = new StudySample("Windows Terminal");
            using (var test = new StudyStore(scratch))
            {
                test.Tick(sample,start,0);
                test.Tick(null,start.AddSeconds(4),4000);
                test.Tick(sample,before,18_000_000);
                test.Tick(sample,before.AddSeconds(4),18_004_000);
                test.Tick(sample,before.AddMinutes(1),18_060_000); // no credit for a gap
                test.Tick(null,before.AddSeconds(62),18_062_000);
            }
            using var verify = new StudyStore(scratch);
            Check(verify.Complete && verify.Day(new(2026,12,31)).StudyMs == 6000 &&
                verify.Day(new(2027,1,1)).StudyMs == 4000, "midnight, 05:00 and pause fixture");
        }

        const string LectureSite = "class.uricpa.com";
        long lectureMs, lectureOnDisk, lectureRun, longestLectureMs;
        bool lectureActive;
        void SetSource(DateTimeOffset when, long uptime)
        {
            // Includes idle reading, idle-away, lecture playback, stop/resume.
            (StudySample? sample, StudyKind? kind) = (credited / 1000 % 60) switch
            {
                < 12 => (new StudySample("Google Chrome","github.com"), StudyKind.Study),
                < 20 => (new StudySample("Google Chrome","youtube.com"), StudyKind.Distract),
                < 28 => (new StudySample("Microsoft Edge","example.org"), StudyKind.Unclear),
                < 36 => (new StudySample("Windows Terminal",IdleSeconds:210), StudyKind.Away),
                < 44 => (new StudySample("Google Chrome","uricpa.com",IdleSeconds:240,Video:true), StudyKind.Study),
                < 50 => ((StudySample?)null, (StudyKind?)null),
                _ => (new StudySample("Goodnotes", IdleSeconds:240,Present:true), StudyKind.Study)
            };
            // Extend the exercise after a sleep until there is an uninterrupted
            // hour of saved idle-video activity. Never fill an acquisition gap.
            lectureActive = minutes >= 180 && credited >= 70*60_000 && longestLectureMs < 3_600_000;
            if (lectureActive)
            {
                sample = new StudySample("Google Chrome",LectureSite,IdleSeconds:240+lectureRun/1000,Video:true);
                kind = StudyKind.Study;
            }
            if (sample != null) Check(history.Classify(sample) == kind, "classification");
            if (source == null && kind != null && credited > 0) resumes++;
            source = kind;
            history.Tick(sample,when,uptime);
        }

        void Tick(object? sender, EventArgs e)
        {
            try
            {
                Stamp stamp, prior;
                int heartbeats, probes;
                long beatGapMs, probeMs;
                lock (beatLock)
                {
                    stamp = Now();
                    prior = lastTick;
                    lastTick = stamp;
                    heartbeats = beats;
                    probes = replies;
                    beatGapMs = Math.Max(beatMax,stamp.active-lastBeat.active);
                    probeMs = Math.Max(queueMax,posted < 0 ? 0 : stamp.active-posted);
                    beats = replies = 0;
                    beatMax = queueMax = 0;
                }
                long wall = stamp.utc.ToUnixTimeMilliseconds()-prior.utc.ToUnixTimeMilliseconds();
                long delta = stamp.active-prior.active;
                long gcMs = stamp.gc-prior.gc;
                long stopwatchMs = stamp.mono-prior.mono;
                totalBeats += heartbeats;
                peakBeat = Math.Max(peakBeat,beatGapMs);
                peakQueue = Math.Max(peakQueue,probeMs);
                peakGc = Math.Max(peakGc,gcMs);
                peakInterval = Math.Max(peakInterval,delta);
                if (delta > 2000) slowIntervals++;

                // Never excuse an awake stall solely because both threads
                // stopped, or because a clock correction happened alongside it.
                bool gap = delta > 5000 || wall > 5000 || Math.Abs(wall-delta)>250;
                string category = delta>5000 ?
                    gcMs >= 2500 ? "gc-pause" :
                    beatGapMs >= 2000 ? "process-or-system-stall" :
                    previousCost >= 2000 ? "ui-work" :
                    probeMs >= 1500 || probes < 2 ? "dispatcher-stall" : "timer-delay" :
                    wall-delta > 250 ? (stopwatchMs-delta > 250 ? "suspend-or-time-jump" : "utc-forward") :
                    gap ? "clock-or-timer-gap" : delta>2000 ? "slow" : "ok";
                var sample = new { utc=stamp.utc, category, wallMs=wall, awakeMs=delta, stopwatchMs, gcMs,
                    heartbeats, beatGapMs, probes, probeMs, priorWorkMs=new Dictionary<string,long>(work) };
                Append(recent,sample,12);
                if (gap)
                {
                    Append(gapLog,sample,5);
                    skipped += Math.Max(0,wall);
                    gaps++;
                    if (wall-delta > 250) suspends++;
                    else if (Math.Abs(delta-wall)>250) clockChanges++;
                }
                Check(delta >= 0 && wall >= 0, "clock reversed");
                Check(delta <= 5000 && probeMs <= 5000 && beatGapMs <= 5000, "over 5 s while awake ("+category+")");
                Check(!monitorError,"heartbeat unavailable");
                work.Clear();
                Measure("tick",()=>Advance(stamp.utc,stamp.active,delta,wall,gap));
                previousCost = work["tick"];
                // A long final callback still has to clear the next interval gate.
                if (previousCost<4000 && credited>=target && elapsed.ElapsedMilliseconds>=target) frame.Continue=false;
            }
            catch (Exception ex) { error=ex; frame.Continue=false; }
        }

        void Advance(DateTimeOffset now,long active,long delta,long wall,bool gap)
        {
            Measure("stopCheck",()=>Check(!File.Exists(Path.Combine(output,"STOP")), "stopped"));
            Check(StudyDate(now) == StudyStore.Key(now), "Seoul date");
            if (gap)
            {
                lectureRun = 0;
                Measure("resetLedger",()=>history.Tick(null,previous,lastActive));
            }
            else
            {
                if (LocalDate(previous) != LocalDate(now)) midnight++;
                if (StudyDate(previous) != StudyDate(now)) rollover++;
                if (lectureActive)
                {
                    lectureMs += wall;
                    lectureRun += wall;
                    longestLectureMs = Math.Max(longestLectureMs,lectureRun);
                }
                credited += delta;
                cadence.Add(delta);
                if (source is StudyKind kind && wall > 0)
                {
                    var key = StudyDate(previous);
                    long boundary = new DateTimeOffset(key.AddDays(1).ToDateTime(new TimeOnly(5,0)),Seoul).ToUnixTimeMilliseconds();
                    long first = Math.Min(wall,boundary-previous.ToUnixTimeMilliseconds());
                    Credit(key,kind,first);
                    if (wall>first) Credit(key.AddDays(1),kind,wall-first);
                }
            }
            previous = now;
            lastActive = active;
            Measure("ledger",()=>SetSource(now,active));
            if (credited>=nextDraw) Measure("draw",DrawNext);
            if (credited>=nextSave || gap) Measure("checkpoint",()=>Checkpoint(false));
        }

        void Credit(DateOnly day, StudyKind kind, long ms)
        {
            if (!expected.TryGetValue(day,out var totals)) expected[day] = totals = new long[4];
            totals[(int)kind] += ms;
        }

        void DrawNext()
        {
            var time = Stopwatch.StartNew();
            Measure("navigate",NavigateNext);
            var shell = window.shell;
            Measure("layout",()=>
            {
                shell.Measure(new Size(1060,746));
                shell.Arrange(new Rect(0,0,1060,746));
                shell.UpdateLayout();
                Check(shell.Children.Count==2 && window.mainSlot.ActualWidth>300 && !window.IsVisible, "hidden layout");
            });
            Measure("render",()=>
            {
                bitmap.Clear();
                bitmap.Render(shell);
                var pixel = new byte[4];
                bitmap.CopyPixels(new Int32Rect(1,1,1,1),pixel,4,0);
                Check(pixel[3]>0, "empty offscreen render");
            });
            pages[window.page]++;
            renders.Add(time.ElapsedMilliseconds);
            nextDraw = credited+10_000;
        }

        void NavigateNext()
        {
            int index = renders.Count;
            window.today = StudyStore.Today;
            window.weekRanks = index%2 == 1;
            window.SelectRoom(index%2 == 0 ? "r" : "s", false);
            window.Navigate(index%3);
            if (index%3 != 2)
            {
                if (index%3 == 1 && index%2 == 1) window.MoveDate(-1);
                if (index%2 == 0)
                {
                    window.ChartDisclosure().RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                    Check(window.chartExpanded,"chart expansion");
                }
            }
            window.mainSlot.BeginAnimation(OpacityProperty,null);
        }

        static long P95(List<long> values)
        {
            if (values.Count==0) return 0;
            var sorted = values.ToArray(); Array.Sort(sorted);
            return sorted[(int)Math.Ceiling(sorted.Length*.95)-1];
        }

        void Reopen()
        {
            using (var reopened = new StudyStore(path))
            {
                Check(history.Complete && reopened.Complete, "persistence");
                foreach (var pair in expected)
                foreach (var kind in Enum.GetValues<StudyKind>())
                {
                    long ms = (long)Math.Round(reopened.Day(pair.Key).ExactHourly(kind).Sum()*60_000);
                    Check(ms == pair.Value[(int)kind], "reopened duration mismatch");
                }
                lectureOnDisk = expected.Keys.SelectMany(day=>reopened.Day(day).Sources)
                    .Where(a=>a.Domain==LectureSite && a.Kind==StudyKind.Study).Sum(a=>a.Ms);
                Check(lectureOnDisk==lectureMs,"saved lecture time mismatch");
                reads++;
            }
        }

        void Checkpoint(bool done)
        {
            Measure("flush",history.Flush);
            Measure("reopen",Reopen);
            long bytes = 0, cpuMs = 0;
            int handleCount = 0;
            Measure("resources",()=>
            {
                using var process = Process.GetCurrentProcess();
                bytes = process.PrivateMemorySize64;
                handleCount = process.HandleCount;
                cpuMs = (long)process.TotalProcessorTime.TotalMilliseconds;
            });
            peakPrivate = Math.Max(bytes,peakPrivate);
            if (baseline==0 || credited<5*60_000) { baseline=bytes; handles=handleCount; }
            long ui95 = P95(renders), tick95 = P95(cadence);
            var totals = Enumerable.Range(0,4).Select(i=>expected.Values.Sum(a=>a[i])).ToArray();
            var status = new
            {
                version=typeof(Desk).Assembly.GetName().Version?.ToString(),
                startedUtc=started, updatedUtc=DateTimeOffset.UtcNow, targetMinutes=minutes,
                keepAwakeOnAc=power != null, keepAwakeActive=power?.Active ?? false,
                keepAwakeGrants=power?.Grants ?? 0, keepAwakeFailed=power?.Failed ?? false,
                wallMs=previous.ToUnixTimeMilliseconds()-started.ToUnixTimeMilliseconds(),
                monotonicMs=elapsed.ElapsedMilliseconds, awakeMs=credited, excludedWallMs=skipped,
                gaps, sleepOrForwardClockGaps=suspends, clockChanges, realMidnights=midnight, realStudyDaysChanged=rollover,
                syntheticBoundariesPassed=true, samples=cadence.Count, tickP95Ms=tick95,
                draws=pages, layoutAndRenderP95Ms=ui95, resumes, reopenChecks=reads,
                syntheticStudyMs=totals[0], syntheticExcludedMs=totals[1], syntheticUnclassifiedMs=totals[2], syntheticAwayMs=totals[3],
                privateBytes=bytes, peakPrivateBytes=peakPrivate, privateGrowthBytes=bytes-baseline, handles=handleCount,
                syntheticLectureMs=lectureOnDisk, longestLectureMs, lectureActive, cpuMs, timing=Diagnostics()
            };
            Measure("progressWrite",()=>SaveReport(status));
            Check(power?.Failed != true, "temporary AC request failed");
            Check(bytes < 1024L*1024*1024 && bytes-baseline < 256L*1024*1024 && handleCount-handles<1024,
                "resource limit");
            if (done)
            {
                Check(totals.All(ms=>ms>0) && pages.All(n=>n>0) && resumes>0, "insufficient coverage");
                Check(minutes<180 || longestLectureMs>=3_600_000, "continuous lecture coverage");
                Check(ui95<=1500 && tick95<=2000, "UI timing");
            }
            nextSave = credited+30_000;
        }

        void SaveReport(object status)
        {
            string file = Path.Combine(output,"progress.json");
            string pending = Path.Combine(output, Path.GetRandomFileName());
            using (var stream = new FileStream(pending,FileMode.CreateNew,FileAccess.Write))
                JsonSerializer.Serialize(stream,status);
            // A live PowerShell progress read may briefly deny replacement.
            for (int attempt=0; ; attempt++)
            {
                try { File.Move(pending,file,true); break; }
                catch (IOException) when (attempt < 5) { Thread.Sleep(50); }
            }
        }
    }
}
