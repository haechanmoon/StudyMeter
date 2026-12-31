using System.Globalization;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace StudyMeter;

// The time ledger never contains plaintext conversation titles. Only the
// separately protected dictionary maps a local opaque integer to a title.
internal sealed record StudySpan(int Start, int Ms, StudyKind Kind, string App, string Domain, int TitleId)
{
    [JsonIgnore] public int End => Start + Ms;
    public bool SameSource(StudySpan other) =>
        Kind == other.Kind && App == other.App && Domain == other.Domain && TitleId == other.TitleId;
}

public sealed partial class StudyStore : IDisposable
{
    private const int DayMs = 86_400_000;
    private static readonly TimeSpan Seoul = TimeSpan.FromHours(9);
    public static DateOnly Key(DateTimeOffset now) => DateOnly.FromDateTime(now.ToOffset(Seoul).AddHours(-5).DateTime);
    public static DateOnly Today => Key(DateTimeOffset.UtcNow);
    public static DateOnly Monday(DateOnly day) => day.AddDays(-(((int)day.DayOfWeek+6)%7));
    internal static int Offset(DateTimeOffset now) => (int)(now.ToOffset(Seoul).AddHours(-5).TimeOfDay.Ticks / TimeSpan.TicksPerMillisecond);
    public static string Clock(int minute)
    {
        int time = (minute % 1440 + 1740) % 1440;
        return FormattableString.Invariant($"{time/60:00}:{time%60:00}");
    }

    private sealed class Ledger
    {
        public required List<StudySpan> Rows { get; init; }
        public byte[]? Titles { get; set; }
        [JsonIgnore] public Dictionary<int,string>? Opened;
        [JsonIgnore] public bool TitleChanged;
        [JsonIgnore] public bool TitlesBroken;
        [JsonIgnore] public long StudyMs;
        [JsonIgnore] public DayStats? Cached;
    }

    private readonly string folder;
    private readonly Func<byte[],byte[]>? protect;
    private readonly Func<byte[],byte[]>? unprotect;
    private readonly SortedDictionary<DateOnly, Ledger> history = [];
    private readonly HashSet<DateOnly> unreadable = [];
    private readonly HashSet<DateOnly> pending = [];
    // A durable time ledger can outlive a transient Windows account protection failure.
    // Retry only affected dates. Never copy plaintext into the ledger or a sidecar.
    private readonly HashSet<DateOnly> titleWrites = [];
    private readonly HashSet<DateOnly> titleReads = [];
    private bool invalidRules, unavailable, failedSave;
    private long? lastFlush;
    private DateTimeOffset? mark;
    private long markUptime;
    private StudyKind currentKind;
    private long runningMs;
    private int highest;
    private DateOnly tierThrough;
    private bool tierChanged = true;
    private StudyTier tier = new(0);
    private readonly List<StudyPromotion> promotions = [];
    public event Action<StudyPromotion>? Promoted;
    public StudySample? Current { get; private set; }
    public int RunMinutes => (int)(runningMs / 60_000);
    public bool Complete => !unavailable && unreadable.Count == 0 && !failedSave;
    public string? Error => unavailable ? "기록 폴더를 열 수 없어요. 저장 위치와 권한을 확인해 주세요."
        : failedSave ? "기록을 저장하지 못했어요. 저장 공간과 권한을 확인해 주세요."
        : unreadable.Count > 0 ? "열 수 없는 날짜가 있어요. 원본을 보존하고 해당 날짜의 기록을 중지했어요."
        : invalidRules ? "분류 설정을 읽을 수 없어 기본 규칙을 사용해요."
        : titleWrites.Count != 0 ? "공부 시간은 저장했어요. Windows에서 대화 제목을 암호화하지 못해 다음 저장 때 다시 시도해요."
        : titleReads.Count != 0 ? "이 Windows 계정에서 대화 제목을 열지 못했어요. 기존 제목은 보존하고 공부 시간은 계속 기록해요."
        : null;

    public StudyStore(string folder, Func<byte[],byte[]>? protect = null, Func<byte[],byte[]>? unprotect = null)
    {
        this.folder = Path.GetFullPath(folder);
        this.protect = protect;
        this.unprotect = unprotect;
        try
        {
            Directory.CreateDirectory(DaysFolder);
            if (IsLink(DaysFolder) || IsLink(this.folder)) throw new IOException();
            LoadRules();
            foreach (var path in Directory.EnumerateFiles(DaysFolder,"*.json"))
            {
                if (!DateOnly.TryParseExact(Path.GetFileNameWithoutExtension(path),"yyyy-MM-dd",
                        CultureInfo.InvariantCulture,DateTimeStyles.None,out var day)) continue;
                try
                {
                    var log = Read<Ledger>(path);
                    Validate(log);
                    history.Add(day,log);
                }
                catch (Exception ex) when (FileError(ex)) { unreadable.Add(day); }
            }
        }
        catch (Exception ex) when (FileError(ex)) { unavailable = true; }
        highest = Tier.Index;
    }

    private string DaysFolder => Path.Combine(folder,"Days");
    private string RulesPath => Path.Combine(folder,"classification.json");
    private string PathFor(DateOnly day) => Path.Combine(DaysFolder,day.ToString("yyyy-MM-dd",CultureInfo.InvariantCulture)+".json");
    private static bool IsLink(string path) => File.GetAttributes(path).HasFlag(FileAttributes.ReparsePoint);
    private static bool FileError(Exception ex) =>
        ex is IOException or UnauthorizedAccessException or JsonException or ArgumentException or NotSupportedException;
    private static readonly JsonSerializerOptions Format = new() { RespectRequiredConstructorParameters = true };

    private static T Read<T>(string path) where T:class
    {
        if (IsLink(path) || new FileInfo(path).Length > 32L*1024*1024) throw new IOException();
        return JsonSerializer.Deserialize<T>(File.ReadAllBytes(path),Format) ?? throw new JsonException();
    }

    private static void Validate(Ledger log)
    {
        if (log.Rows == null) throw new JsonException();
        int end = 0;
        foreach (var row in log.Rows)
        {
            if (row == null || row.Start < end || row.Start >= DayMs || row.Ms <= 0 || row.Ms > DayMs-row.Start ||
                !Enum.IsDefined(row.Kind) || row.TitleId < 0 || row.App == null || row.Domain == null ||
                CleanApp(row.App) != row.App || (row.Domain != "" && (!IsBrowser(row.App) || Host(row.Domain) != row.Domain)) ||
                (row.TitleId > 0 && !IsChat(row.App,row.Domain))) throw new JsonException();
            end = row.End;
            if (row.Kind == StudyKind.Study) log.StudyMs += row.Ms;
        }
    }

    // Write the complete day to a sibling file, flush it, then replace. A crash
    // never exposes partially written JSON, or requires replaying an append.
    private static void Atomic<T>(string path, T data)
    {
        string temp = path + "." + Guid.NewGuid().ToString("N") + ".tmp";
        if (IsLink(Path.GetDirectoryName(path)!) || (File.Exists(path) && IsLink(path))) throw new IOException();
        try
        {
            using (var stream = new FileStream(temp,FileMode.CreateNew,FileAccess.Write,FileShare.None))
            {
                JsonSerializer.Serialize(stream,data,Format);
                stream.Flush(true);
            }
            File.Move(temp,path,true);
        }
        finally
        {
            try { if (File.Exists(temp)) File.Delete(temp); } catch (Exception ex) when (FileError(ex)) { }
        }
    }

    private void LoadRules()
    {
        if (!File.Exists(RulesPath)) return;
        try
        {
            var rules = Read<Rules>(RulesPath);
            if (rules.Sites == null || rules.Apps == null || rules.Sites.Any(x => Host(x.Key) != x.Key) ||
                rules.Apps.Any(x => !AllowedApp(x.Key)) ||
                rules.Sites.Values.Concat(rules.Apps.Values).Any(k => k is not (StudyKind.Study or StudyKind.Distract)))
                throw new JsonException();
            var newSites = new Dictionary<string,StudyKind>(rules.Sites,StringComparer.OrdinalIgnoreCase);
            var newApps = new Dictionary<string,StudyKind>(rules.Apps,StringComparer.OrdinalIgnoreCase);
            sites = newSites;
            apps = newApps;
        }
        catch (Exception ex) when (FileError(ex)) { invalidRules = true; }
    }

    private void SaveRules(Dictionary<string,StudyKind> newSites,Dictionary<string,StudyKind> newApps)
    {
        if (invalidRules || unavailable) throw new IOException("기존 분류 설정을 확인해 주세요.");
        try { Atomic(RulesPath,new Rules(newSites,newApps)); }
        catch (Exception ex) when (FileError(ex)) { throw new IOException("분류 설정을 저장하지 못했어요.",ex); }
        sites = newSites;
        apps = newApps;
    }

    private Dictionary<int,string> OpenTitles(DateOnly day,Ledger log)
    {
        if (log.Opened != null && !log.TitlesBroken) return log.Opened;
        if (log.Titles != null)
        {
            try
            {
                if (unprotect == null) throw new IOException();
                byte[] bytes = unprotect(log.Titles);
                var titles = JsonSerializer.Deserialize<Dictionary<int,string>>(bytes);
                if (titles == null || titles.Any(x => x.Key <= 0 || CleanChatTitle(x.Value) == null)) throw new JsonException();
                if (log.TitlesBroken) log.Cached = null;
                log.TitlesBroken = false;
                titleReads.Remove(day);
                return log.Opened = titles;
            }
            catch (Exception)
            {
                // A different Windows user cannot decode this private map.
                // Keep the original ciphertext intact when new time is saved.
                titleReads.Add(day);
                log.TitlesBroken = true;
            }
        }
        return log.Opened = [];
    }

    private int TitleId(DateOnly day,Ledger log,string? title)
    {
        if (title == null) return 0;
        var titles = log.Opened ?? OpenTitles(day,log);
        if (log.TitlesBroken) return 0;
        foreach (var pair in titles) if (pair.Value == title) return pair.Key;
        // A failed title write can leave an unknown id in the durable study
        // log. Never associate it with a later conversation.
        int last = Math.Max(log.Rows.Count == 0 ? 0 : log.Rows.Max(r => r.TitleId),
                            titles.Count == 0 ? 0 : titles.Keys.Max());
        if (last == int.MaxValue) return 0;
        int id = last + 1;
        titles[id] = title;
        log.TitleChanged = true;
        return id;
    }

    private void WriteDay(DateOnly day,Ledger log,bool titlesOnly = false)
    {
        if (unavailable || unreadable.Contains(day)) throw new IOException();
        byte[]? ciphertext = null;
        if (log.TitleChanged)
        {
            try
            {
                if (protect == null || unprotect == null || log.Opened == null || log.TitlesBroken)
                    throw new IOException();
                var encoded = JsonSerializer.SerializeToUtf8Bytes(log.Opened);
                try
                {
                    var result = protect(encoded);
                    if (result is not { Length: > 0 }) throw new IOException();
                    ciphertext = result;
                }
                finally { System.Security.Cryptography.CryptographicOperations.ZeroMemory(encoded); }
            }
            catch (Exception)
            {
                // The previous protected index stays intact. If the time data is
                // already durable, don't rewrite the same file on every retry.
                if (titlesOnly) return;
            }
        }
        // Commit the new protected index only after the entire file is durable.
        Atomic(PathFor(day),new Ledger { Rows = log.Rows, Titles = ciphertext ?? log.Titles });
        if (ciphertext != null)
        {
            log.Titles = ciphertext;
            log.TitleChanged = false;
        }
        if (log.TitleChanged) titleWrites.Add(day);
        else titleWrites.Remove(day);
    }

    public void Flush()
    {
        foreach (var day in titleReads.ToArray()) OpenTitles(day,history[day]);
        foreach (var day in pending.Union(titleWrites).ToArray())
        {
            try
            {
                WriteDay(day,history[day],titlesOnly:!pending.Contains(day));
                pending.Remove(day);
            }
            catch (Exception ex) when (FileError(ex)) { pending.Add(day); }
        }
        failedSave = pending.Count != 0;
    }

    public void Dispose() => Flush();

    private StudySample? Sanitize(StudySample? source)
    {
        if (source == null) return null;
        string app = CanonicalApp(CleanApp(source.App));
        string id = CleanApp(source.AppId);
        if (app.Equals("StudyMeter",StringComparison.OrdinalIgnoreCase) ||
            id.Equals("StudyMeter",StringComparison.OrdinalIgnoreCase)) return null;
        if (IsBrowser(id) && !IsBrowser(app)) app = CanonicalApp(id);
        string host = IsBrowser(app) ? Host(source.Domain) ?? "" : "";
        return source with { App=app, Domain=host, AppId=id,
            ChatTitle=IsChat(app,host) ? CleanChatTitle(source.ChatTitle) : null };
    }

    public void Tick(StudySample? sample, DateTimeOffset? now = null, long? uptimeMs = null)
    {
        DateTimeOffset end = now ?? DateTimeOffset.UtcNow;
        long uptime = uptimeMs ?? Environment.TickCount64;
        var next = Sanitize(sample);
        var kind = next == null ? StudyKind.Away : Classify(next);
        if (next != null && kind != StudyKind.Study) next = next with { ChatTitle = null };
        bool switched = currentKind != kind || Current?.App != next?.App || Current?.Domain != next?.Domain ||
                        Current?.ChatTitle != next?.ChatTitle;
        if (mark is { } start && Current != null)
        {
            long wall = end.ToUnixTimeMilliseconds() - start.ToUnixTimeMilliseconds();
            long active = uptime - markUptime;
            if (wall is >= 0 and <= 15_000 && active >= 0 && Math.Abs(active-wall) <= 250)
            {
                var day = Key(start);
                int from = Offset(start);
                int length = (int)wall;
                int first = Math.Min(length,DayMs-from);
                if (first > 0) Add(day,from,first,Current,currentKind);
                if (Key(end) != day)
                {
                    runningMs = 0;
                    switched = true;
                    if (length > first) Add(Key(end),0,length-first,Current,currentKind);
                }
            }
            else { runningMs = 0; switched = true; }
        }
        if (kind != StudyKind.Study || currentKind != StudyKind.Study || Current == null) runningMs = 0;
        Current = next;
        currentKind = kind;
        mark = end;
        markUptime = uptime;
        if (switched || next == null || !lastFlush.HasValue || uptime-lastFlush >= 20_000 || uptime < lastFlush)
        {
            Flush();
            lastFlush = uptime;
        }
        ObserveTier();
    }

    private void Add(DateOnly day,int start,int length,StudySample source,StudyKind kind)
    {
        if (unavailable || unreadable.Contains(day)) { runningMs = 0; return; }
        if (!history.TryGetValue(day,out var log)) history[day] = log = new Ledger { Rows = [] };
        var next = new StudySpan(start,length,kind,kind == StudyKind.Away ? "" : source.App,
            kind == StudyKind.Away ? "" : source.Domain,kind == StudyKind.Study ? TitleId(day,log,source.ChatTitle) : 0);
        int added = InsertUncovered(log.Rows,next);
        if (added != length) runningMs = 0;
        if (added == 0) return;
        if (kind == StudyKind.Study)
        {
            runningMs += added;
            log.StudyMs += added;
            tierChanged = true;
        }
        log.Cached = null;
        pending.Add(day);
    }

    // Deduplicate elapsed intervals on clock rollback or an in-minute restart.
    // Normal readings append or extend the last slice in constant time.
    private static int InsertUncovered(List<StudySpan> rows,StudySpan next)
    {
        if (rows.Count == 0 || rows[^1].End <= next.Start)
        {
            if (rows.Count > 0 && rows[^1].End == next.Start && rows[^1].SameSource(next))
                rows[^1] = rows[^1] with { Ms = rows[^1].Ms + next.Ms };
            else rows.Add(next);
            return next.Ms;
        }
        int cursor = next.Start, count = 0;
        int index = rows.FindIndex(x => x.End > cursor);
        while (cursor < next.End)
        {
            if (index < rows.Count && rows[index].Start <= cursor)
            {
                cursor = rows[index++].End;
                continue;
            }
            int end = index < rows.Count ? Math.Min(next.End,rows[index].Start) : next.End;
            rows.Insert(index++,next with { Start = cursor, Ms = end-cursor });
            count += end-cursor;
            cursor = end;
        }
        return count;
    }

    // A calendar tile only needs the aggregate maintained on load, tick and edit.
    public (long StudyMs, bool Unreadable) DayTotal(DateOnly day) =>
        history.TryGetValue(day, out var log)
            ? (log.StudyMs, false)
            : (0, unavailable || unreadable.Contains(day));

    public DayStats Day(DateOnly day)
    {
        if (!history.TryGetValue(day,out var log))
            return new DayStats(day,[],null,unavailable || unreadable.Contains(day));
        return log.Cached ??= new DayStats(day,log.Rows,()=>OpenTitles(day,log));
    }

    // Presence needs only aggregate durations. Never load conversation titles,
    // activity details, or the 28-day chart to produce a room payload.
    public int? WeekMinutes(DateOnly through)
    {
        if (unavailable) return null;
        long total = 0;
        for (var day = Monday(through); ; day = day.AddDays(1))
        {
            if (unreadable.Contains(day)) return null;
            if (history.TryGetValue(day,out var log)) total += log.StudyMs;
            if (day == through) return (int)(total / 60_000);
        }
    }

    public WeekStats Week(DateOnly day, DateTimeOffset? now = null) => new(this,day,now ?? DateTimeOffset.UtcNow);
    internal long Before(DateOnly day,int cutoff) => !history.TryGetValue(day,out var log) ? 0 :
        log.Rows.Where(r => r.Kind == StudyKind.Study).Sum(r => (long)Math.Clamp(cutoff-r.Start,0,r.Ms));

    public int Streak(DateOnly through)
    {
        int count = 0;
        for (var cursor = through; ; cursor = cursor.AddDays(-1))
        {
            if (history.TryGetValue(cursor,out var log) && log.StudyMs >= 60_000) count++;
            else if (cursor != through && cursor.DayOfWeek != DayOfWeek.Sunday) break;
            if (cursor == DateOnly.MinValue) break;
        }
        return count;
    }

    public StudyTier Tier { get { UpdateTier(); return tier; } }
    public List<StudyPromotion> Promotions { get { UpdateTier(); return [..promotions]; } }

    private void UpdateTier()
    {
        var through = Today;
        if (!tierChanged && tierThrough == through) return;
        promotions.Clear();
        long units = 0;
        int level = 0;
        foreach (var (day,log) in history)
        {
            if (day > through) break;
            units += StudyTier.Credit(day,log.StudyMs);
            if (level+1 < StudyTier.Thresholds.Length && units >= (long)StudyTier.Thresholds[level+1]*StudyTier.PerPoint)
                promotions.Add(new(++level,day));
        }
        tier = new(units);
        tierThrough = through;
        tierChanged = false;
    }

    private void ObserveTier()
    {
        if (!Complete) return;
        var index = Tier.Index;
        if (index <= highest) return;
        highest = index;
        if (promotions.Count > 0) Promoted?.Invoke(promotions[^1]);
    }

    public void Correct(DateOnly day, StudyActivity item, StudyKind kind, bool remember = true)
    {
        if (item.Kind == StudyKind.Away || kind == StudyKind.Away || !Enum.IsDefined(kind) ||
            !history.TryGetValue(day,out var log)) throw new ArgumentException("수정할 활동을 선택해 주세요.");
        if (kind == item.Kind) return;
        var newSites = sites;
        var newApps = apps;
        if (remember && CanRemember(item))
        {
            if (item.Domain != "")
            {
                if (kind == StudyKind.Distract && sites.Any(kv => kv.Value == StudyKind.Study &&
                    kv.Key.EndsWith("."+item.Domain,StringComparison.Ordinal)))
                    throw new ArgumentException("하위 사이트가 공부로 등록돼 있어요. 이 날짜에만 적용하려면 체크를 풀어 주세요.");
                newSites = EditedSites(item.Domain,kind);
            }
            else newApps = EditedApps(item.App,kind == StudyKind.Unclear ? null : kind);
        }
        var oldRows = log.Rows.ToArray();
        bool grouped = item.IsChat && item.Grouped;
        int delta = 0;
        for (int i=0; i<log.Rows.Count; i++)
        {
            var row = log.Rows[i];
            if (row.Kind != item.Kind || !(grouped ? IsChat(row.App,row.Domain) : row.App == item.App && row.Domain == item.Domain))
                continue;
            log.Rows[i] = row with { Kind = kind };
            delta += row.Ms;
        }
        if (delta == 0) throw new ArgumentException("분류가 바뀌었어요. 활동을 다시 선택해 주세요.");
        bool replaced = false;
        try
        {
            WriteDay(day,log);
            replaced = true;
            if (!ReferenceEquals(sites,newSites) || !ReferenceEquals(apps,newApps)) SaveRules(newSites,newApps);
        }
        catch (Exception ex) when (FileError(ex))
        {
            log.Rows.Clear();
            log.Rows.AddRange(oldRows);
            if (replaced) { pending.Add(day); Flush(); }
            throw new IOException("활동을 수정하지 못했어요. 기록 폴더를 확인해 주세요.",ex);
        }
        pending.Remove(day);
        if (item.Kind == StudyKind.Study) log.StudyMs -= delta;
        if (kind == StudyKind.Study) log.StudyMs += delta;
        if (item.Kind == StudyKind.Study) LimitRun(day,log);
        log.Cached = null;
        tierChanged = true;
        ObserveTier();
    }
}
