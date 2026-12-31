namespace StudyMeter;

public sealed record MinuteSlice(int Position, int OffsetMs, int Ms, string App, string Domain, StudyKind Kind)
{
    public string Name => App.Length == 0 && Domain.Length == 0
        ? Kind == StudyKind.Away ? "자리 비움" : "직접 수정"
        : StudyStore.DisplayName(App,Domain);
}

public sealed partial class StudyStore
{
    public List<MinuteSlice> Slices(DateOnly day)
    {
        var result = new List<MinuteSlice>();
        if (!history.TryGetValue(day, out var log)) return result;
        foreach (var row in log.Rows)
        {
            for (var start = row.Start; start < row.End;)
            {
                int minute = start / 60_000;
                int end = Math.Min((minute + 1) * 60_000, row.End);
                result.Add(new MinuteSlice(minute,start % 60_000,end-start,row.App,row.Domain,row.Kind));
                start = end;
            }
        }
        return result;
    }

    public void CorrectSlice(DateOnly day, MinuteSlice row, StudyKind kind)
    {
        if (row.Position is < 0 or > 1439 || row.OffsetMs is < 0 or >= 60_000 ||
            row.Ms <= 0 || row.Ms > 60_000 - row.OffsetMs) throw new ArgumentOutOfRangeException(nameof(row));
        int start = row.Position*60_000 + row.OffsetMs;
        CorrectRange(day,start,start+row.Ms,kind,row);
    }

    public void CorrectMinutes(DateOnly day,int start,int length,StudyKind kind, MinuteSlice? matching = null)
    {
        if (start is < 0 or > 1439 || length < 1 || length > 1440 - start)
            throw new ArgumentOutOfRangeException(nameof(start));
        CorrectRange(day,start*60_000,(start+length)*60_000,kind,matching);
    }

    // Split at both selection edges, preserving the app, title reference,
    // measured milliseconds and every gap in sampling. Pin edits to the
    // original activity if the user picked one row of a mixed minute.
    private void CorrectRange(DateOnly day,int from,int to,StudyKind kind,MinuteSlice? matching)
    {
        if (!Enum.IsDefined(kind)) throw new ArgumentOutOfRangeException(nameof(kind));
        if (!history.TryGetValue(day,out var log)) throw new ArgumentException("측정한 시간을 선택해 주세요.");
        var next = new Ledger
        {
            Rows = [], Titles = log.Titles, Opened = log.Opened, TitlesBroken = log.TitlesBroken,
            TitleChanged = log.TitleChanged, StudyMs = log.StudyMs
        };
        bool changed = false;
        foreach (var row in log.Rows)
        {
            int start = Math.Max(row.Start,from), end = Math.Min(row.End,to);
            if (end <= start || row.Kind == kind || matching != null &&
                (matching.App != row.App || matching.Domain != row.Domain || matching.Kind != row.Kind))
            {
                InsertUncovered(next.Rows,row);
                continue;
            }
            if (start > row.Start) InsertUncovered(next.Rows,row with { Ms=start-row.Start });
            InsertUncovered(next.Rows,row with { Start=start, Ms=end-start, Kind=kind });
            if (end < row.End) InsertUncovered(next.Rows,row with { Start=end, Ms=row.End-end });
            if (row.Kind == StudyKind.Study) next.StudyMs -= end-start;
            if (kind == StudyKind.Study) next.StudyMs += end-start;
            changed = true;
        }
        if (!changed) return;
        try { WriteDay(day,next); }
        catch (Exception ex) when (FileError(ex))
        {
            throw new IOException("기록을 저장하지 못했어요. 저장 위치와 권한을 확인해 주세요.",ex);
        }
        history[day] = next;
        pending.Remove(day);
        LimitRun(day,next);
        tierChanged = true;
        ObserveTier();
    }

    // A correction may shorten an uninterrupted live streak, never extend it.
    private void LimitRun(DateOnly day,Ledger log)
    {
        if (runningMs <= 0 || mark == null || Key(mark.Value) != day) return;
        int end = Offset(mark.Value), cursor = end;
        for (int i=log.Rows.Count-1; i>=0; i--)
        {
            var row = log.Rows[i];
            if (row.Start >= cursor) continue;
            if (row.End < cursor || row.Kind != StudyKind.Study) break;
            cursor = row.Start;
        }
        runningMs = Math.Min(runningMs,end-cursor);
    }
}
