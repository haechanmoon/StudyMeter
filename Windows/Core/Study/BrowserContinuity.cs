namespace StudyMeter;

// One short-lived ticket per foreground window. Caption fingerprints stay in
// memory only. A missing bar alone never proves the identity of an active tab.
public sealed class BrowserContinuity
{
    string host = "";
    long caption;
    long last;

    public void Clear() => (host, caption, last) = ("", 0, 0);

    public void Visible(string domain, long stamp, long now, bool eligible)
    {
        if (domain.Length == 0 || stamp == 0 || !eligible) { Clear(); return; }
        (host, caption, last) = (domain, stamp, now);
    }

    public string Candidate(long stamp, long now)
    {
        if (stamp == 0 || stamp != caption || now - last is < 0 or > 6500) Clear();
        return host;
    }

    public string Confirm(long stamp, long now, bool playing)
    {
        // A brief gap in the media provider earns no time, but can recover
        // on the next check within the original (non-renewed) deadline.
        if (Candidate(stamp, now).Length == 0 || !playing) return "";
        last = now;
        return host;
    }

    public static int Cadence(int misses) => misses switch { 1 => 400, 2 => 900, _ => 2000 };
}
