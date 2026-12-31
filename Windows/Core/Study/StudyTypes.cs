namespace StudyMeter;

public enum StudyKind { Study, Distract, Unclear, Away }

// Do not serialize a foreground observation. Chat titles are stripped out of
// the activity stream and never passed to the room protocol.
public sealed record StudySample(string App, string Domain = "", string? ChatTitle = null,
    double IdleSeconds = 0, bool? Present = null, bool Video = false, bool CameraEnabled = false,
    bool StudyText = false, string AppId = "", bool Away = false)
{
    public override string ToString() => App;
}

public sealed record ChatTime(string Title, long Ms)
{
    public int Minutes => (int)(Ms / 60_000);
    public override string ToString() => $"{Minutes}분";
}

public sealed record StudyActivity(string App, string Domain, StudyKind Kind, long Ms)
{
    public int Minutes => (int)(Ms / 60_000);
    public string Name => StudyStore.DisplayName(App, Domain);
    internal bool Grouped { get; init; }
    public bool IsChat => Kind == StudyKind.Study && StudyStore.IsChat(App, Domain);
}

public sealed record StudyPromotion(int Index, DateOnly Day)
{
    public string Name => StudyTier.Names[Index];
    public int Points => StudyTier.Thresholds[Index];
}

public sealed record StudyTier
{
    public static readonly string[] Names = ["Bronze","Silver","Gold","Platinum","Diamond","Master","Challenger"];
    public static readonly int[] Thresholds = [0,600,2400,6000,13200,22800,25200];
    public static readonly int[] Steps = [120,360,900,1440,1920,2400,24];
    private static readonly string[] Divisions = ["V","IV","III","II","I"];
    public const int PerPoint = 360_000;
    public long Units { get; }
    public int Index { get; }
    public StudyTier(long units)
    {
        Units = Math.Clamp(units, 0, 3_600_000_000_000L);
        Index = Array.FindLastIndex(Thresholds, threshold => threshold <= Points);
    }

    public int Points => (int)(Units / PerPoint);
    private int Step => Steps[Index];
    private int Base => Thresholds[Index];
    private long InStep => (Units - (long)Base * PerPoint) % ((long)Step * PerPoint);
    public string Grade => Names[Index];
    public string Name => Index >= 5 ? $"{Grade} {(Points - Thresholds[5]) / 24} LP"
                                    : $"{Grade} {Divisions[(Points - Base) / Step]}";
    public double Progress => InStep / (double)(Step * PerPoint);
    public int Percent => Math.Min(99, (int)Math.Round(Progress * 100, MidpointRounding.AwayFromZero));
    public int Remaining => Step - (int)(InStep / PerPoint);
    public string NextName
    {
        get
        {
            if (Index == 6) return "다음 LP";
            var next = new StudyTier(((long)Points + Remaining) * PerPoint);
            return next.Index >= 5 ? next.Grade : next.Name;
        }
    }
    public string Goal => $"{NextName}까지 {Remaining:N0}점";

    public static long Credit(DateOnly day, long ms) => day.DayOfWeek == DayOfWeek.Sunday || ms <= 0 ? 0 :
        ms >= 480 * 60_000 ? 100 * PerPoint : ms;
}

// Positions are always relative to 05:00 in Seoul, including after midnight.
public sealed class DayStats
{
    public DateOnly Day { get; }
    public bool Unreadable { get; }
    public long StudyMs => totals[(int)StudyKind.Study];
    public int Minutes => (int)(StudyMs / 60_000);
    public int Distract => totals[(int)StudyKind.Distract] / 60_000;
    public int Unclear => totals[(int)StudyKind.Unclear] / 60_000;
    public int Away => totals[(int)StudyKind.Away] / 60_000;
    public int? Start { get; }
    public int? GoalAt { get; }
    public int[] Hours => Hourly(StudyKind.Study);
    public int[] Hourly(StudyKind kind) => hourMs[(int)kind].Select(v => v / 60_000).ToArray();
    public double[] ExactHours => ExactHourly(StudyKind.Study);
    public double[] ExactHourly(StudyKind kind) => hourMs[(int)kind].Select(ms => ms / 60000d).ToArray();
    public List<StudyActivity> Activities { get; }
    public List<StudyActivity> Sources { get; }
    public List<ChatTime> Chats => chatTimes.Value;

    private readonly Lazy<List<ChatTime>> chatTimes;
    private readonly int[] totals = new int[4];
    private readonly int[][] hourMs = [new int[24],new int[24],new int[24],new int[24]];
    internal DayStats(DateOnly day, IReadOnlyList<StudySpan> spans, Func<IReadOnlyDictionary<int,string>>? titles,
                      bool unreadable = false)
    {
        Day = day;
        Unreadable = unreadable;
        var groups = new Dictionary<(string app, string domain, StudyKind kind),int>();
        var chatIds = new Dictionary<int,int>();
        int? first = null;
        foreach (var row in spans)
        {
            var index = (int)row.Kind;
            if (row.Kind == StudyKind.Study)
            {
                first ??= row.Start / 60_000;
                const int target = 480 * 60_000;
                if (day.DayOfWeek != DayOfWeek.Sunday && GoalAt == null && totals[index] + row.Ms >= target)
                    GoalAt = (row.Start + target - totals[index]) / 60_000;
                if (StudyStore.IsChat(row.App, row.Domain))
                {
                    chatIds[row.TitleId] = chatIds.GetValueOrDefault(row.TitleId) + row.Ms;
                }
            }
            totals[index] += row.Ms;
            for (int start = row.Start; start < row.End;)
            {
                int hour = start / 3_600_000;
                int end = Math.Min((hour + 1) * 3_600_000, row.End);
                hourMs[index][hour] += end - start;
                start = end;
            }
            if (row.Kind == StudyKind.Away) continue;
            var key = (row.App, row.Domain, row.Kind);
            groups[key] = groups.GetValueOrDefault(key) + row.Ms;
        }
        Start = Minutes >= 1 ? first : null;
        Sources = groups.Select(p => new StudyActivity(p.Key.app,p.Key.domain,p.Key.kind,p.Value))
            .OrderByDescending(a => a.Ms).ThenBy(a => a.Name).ToList();
        Activities = Sources.Where(a => !a.IsChat).ToList();
        long chatMs = Sources.Where(a => a.IsChat).Sum(a => a.Ms);
        if (chatMs > 0)
        {
            Activities.Add(new("ChatGPT","",StudyKind.Study,chatMs) { Grouped=true });
            Activities = Activities.OrderByDescending(a => a.Ms).ThenBy(a => a.Name).ToList();
        }
        // A heatmap, minute chart or room count never needs decrypted titles.
        chatTimes = new(() =>
        {
            if (chatIds.Count == 0 || titles == null) return [];
            var names = titles();
            return chatIds.GroupBy(entry=>names.GetValueOrDefault(entry.Key,"제목 미확인"))
                .Select(group=>new ChatTime(group.Key,group.Sum(entry=>entry.Value)))
                .OrderByDescending(c=>c.Ms).ThenBy(c=>c.Title).ToList();
        });
    }
}

public sealed class WeekStats
{
    public DateOnly Monday { get; }
    public DayStats[] Days { get; }
    public int Minutes { get; }
    public int AverageDays { get; }
    public int Average { get; }
    public int? Delta { get; }
    public List<StudyActivity> Activities { get; }
    public List<ChatTime> Chats { get; }
    public DayStats[] Pattern { get; }
    public int? LongStart { get; }
    public int? ShortStart { get; }
    public int LongDays { get; }
    public int ShortDays { get; }
    public int? StartDifference => LongDays >= 2 && ShortDays >= 2 ? ShortStart - LongStart : null;
    public bool TodayPreview { get; }
    public string? PendingStartMessage => (LongDays,ShortDays) switch
    {
        _ when TodayPreview || StartDifference.HasValue => null,
        (1, >=2) => "8시간 이상 공부한 날이 하루 더 필요해요.",
        (0, >=2) => "8시간 이상 공부한 날이 이틀 필요해요.",
        (>=2, 0) => $"공부한 {LongDays}일 모두 8시간을 채웠어요.",
        (>=2, 1) => "8시간 미만으로 공부한 날은 하루예요.",
        _ => "공부 기록이 더 쌓이면 비교할 수 있어요."
    };
    public double[] PatternHours { get; }
    internal WeekStats(StudyStore store, DateOnly day, DateTimeOffset now)
    {
        var today = StudyStore.Key(now);
        Monday = StudyStore.Monday(day);
        Days = Enumerable.Range(0,7).Select(i => store.Day(Monday.AddDays(i))).ToArray();
        var elapsed = Days.Where(d => d.Day <= today).ToArray();
        Minutes = (int)(elapsed.Sum(d => d.StudyMs) / 60_000);
        var eligible = elapsed.Where(d => !d.Unreadable && d.Day.DayOfWeek != DayOfWeek.Sunday).ToArray();
        AverageDays = eligible.Length;
        Average = AverageDays == 0 ? 0 : (int)((eligible.Sum(d => d.StudyMs) + 30_000L * AverageDays) / (60_000L * AverageDays));
        var previous = elapsed.Select(d => store.Day(d.Day.AddDays(-7))).ToArray();
        if (!elapsed.Concat(previous).Any(d => d.Unreadable) && previous.Any(d => d.StudyMs > 0))
        {
            var cutoff = StudyStore.Offset(now) / 1000 * 1000;
            var prevMs = previous.Sum(d => d.Day == today.AddDays(-7) ? store.Before(d.Day,cutoff) : d.StudyMs);
            Delta = Minutes - (int)(prevMs / 60_000);
        }
        Activities = elapsed.SelectMany(d => d.Activities).Where(a => a.Kind == StudyKind.Study)
            .GroupBy(a => a.Name).Select(g => g.First() with { Ms = g.Sum(a => a.Ms) })
            .OrderByDescending(a => a.Ms).ThenBy(a => a.Name).ToList();
        Chats = elapsed.SelectMany(d => d.Chats).GroupBy(c => c.Title)
            .Select(g => new ChatTime(g.Key,g.Sum(c => c.Ms)))
            .OrderByDescending(c => c.Ms).ThenBy(c => c.Title).ToList();
        var end = Monday.AddDays(6) < today ? Monday.AddDays(6) : today.AddDays(-1);
        Pattern = Enumerable.Range(-27,28).Select(i => store.Day(end.AddDays(i))).ToArray();
        var studied = Pattern.Where(d => d.Start.HasValue && !d.Unreadable).ToArray();
        var reached = studied.Where(d => d.Minutes >= 480).ToArray();
        var shorter = studied.Where(d => d.Minutes < 480).ToArray();
        LongDays = reached.Length;
        ShortDays = shorter.Length;
        LongStart = MeanStart(reached);
        ShortStart = MeanStart(shorter);
        TodayPreview = studied.Length == 0 && elapsed.LastOrDefault() is { Start:not null } last && last.Day == today;
        var plotted = TodayPreview ? [store.Day(today)] : studied;
        PatternHours = new double[24];
        foreach (var d in plotted)
        {
            var hours = d.ExactHours;
            for (int h = 0; h < 24; h++) PatternHours[h] += hours[h];
        }
    }
    private static int? MeanStart(DayStats[] days) => days.Length == 0 ? null :
        (days.Sum(d => d.Start!.Value) + days.Length / 2) / days.Length;
}
