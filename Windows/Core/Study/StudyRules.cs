using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;

namespace StudyMeter;

public sealed partial class StudyStore
{
    private static readonly string[] StudySites = [
        "codetree.ai", "acmicpc.net", "solved.ac", "programmers.co.kr", "leetcode.com",
        "chatgpt.com", "chat.openai.com", "toss.tech", "inflearn.com", "uricpa.com", "web.goodnotes.com",
        "docs.oracle.com", "dev.java", "openjdk.org", "spring.io", "github.com",
        "woowacourse.io", "woowacourse.github.io", "techcourse.woowahan.com"
    ];
    private static readonly string[] ExcludedSites = [
        "youtube.com", "youtu.be", "youtube-nocookie.com", "slack.com", "open.kakao.com",
        "discord.com", "discord.gg", "instagram.com", "netflix.com", "tiktok.com",
        "twitch.tv", "chzzk.naver.com", "reddit.com", "facebook.com", "x.com",
        "twitter.com", "comic.naver.com", "webtoons.com", "coupang.com", "tving.com"
    ];

    private static readonly HashSet<string> StudyApps = new(StringComparer.OrdinalIgnoreCase)
    {
        "IntelliJ IDEA","IntelliJ IDEA CE","Code","Visual Studio Code","Anki","터미널","Terminal",
        "Windows Terminal","PowerShell","pwsh","cmd","Command Prompt","ChatGPT","Codex",
        "Code - Insiders","PyCharm","Visual Studio","idea64","pycharm64","devenv","windowsterminal"
    };
    private static readonly HashSet<string> ExcludedApps = new(StringComparer.OrdinalIgnoreCase)
    {
        "Slack","슬랙","YouTube","유튜브","YouTube Music","유튜브 뮤직","KakaoTalk","카카오톡",
        "Discord","디스코드","Messages","메시지","Netflix","넷플릭스","Instagram","인스타그램","TV","Steam"
    };
    private static readonly HashSet<string> Browsers = new(StringComparer.OrdinalIgnoreCase)
    {
        "Google Chrome","Chrome","Google Chrome Beta","Google Chrome Canary","Google Chrome Dev",
        "Microsoft Edge","msedge","Edge","Chromium","Brave","Firefox","Opera","Whale","Vivaldi","Arc","네이버 웨일",
        "Safari","iexplore","Internet Explorer","Waterfox","LibreWolf","Tor","Mozilla Firefox","Zen","WebView2",
        "msedgewebview2","DuckDuckGo","Opera GX","PaleMoon","Floorp","Comet"
    };

    private static readonly HashSet<string> Sensitive = new(StringComparer.OrdinalIgnoreCase)
    {
        "1Password","KeePass","KeePassXC","Bitwarden","LastPass","Mail","Outlook","olk","StudyMeter","LockApp",
        "LogonUI","CredentialUIBroker","Windows Security","WindowsInternal.ComposableShell.Experiences.TextInput.InputApp",
        "Explorer","파일 탐색기","SystemSettings","Taskmgr","Dashlane","NordPass","Thunderbird","ApplicationFrameHost",
        "Consent","mstsc","TeamViewer","AnyDesk"
    };

    private Dictionary<string,StudyKind> sites = DefaultSites();
    private Dictionary<string,StudyKind> apps = new(StringComparer.OrdinalIgnoreCase);
    public IReadOnlyDictionary<string,StudyKind> Sites => sites;
    public IReadOnlyDictionary<string,StudyKind> Apps => apps;
    private sealed record Rules(Dictionary<string,StudyKind> Sites, Dictionary<string,StudyKind> Apps);

    private static Dictionary<string,StudyKind> DefaultSites()
    {
        var sites = new Dictionary<string,StudyKind>(StringComparer.OrdinalIgnoreCase);
        foreach (var name in StudySites) sites[name] = StudyKind.Study;
        foreach (var name in ExcludedSites) sites[name] = StudyKind.Distract;
        return sites;
    }

    public static string? Host(string? raw)
    {
        if (string.IsNullOrWhiteSpace(raw) || raw.Length > 8192) return null;
        var address = raw.Trim();
        if (address.Contains('\\') || address.Any(char.IsControl)) return null;
        if (!address.StartsWith("https://", StringComparison.OrdinalIgnoreCase) &&
            !address.StartsWith("http://", StringComparison.OrdinalIgnoreCase)) address = "https://" + address;
        var authority = address[(address.IndexOf("://",StringComparison.Ordinal)+3)..].Split('/','?','#')[0];
        if (authority.Contains('@') || authority.Contains('%') || authority.EndsWith(':') ||
            !Uri.TryCreate(address, UriKind.Absolute, out var url) || url.UserInfo.Length > 0 ||
            url.HostNameType != UriHostNameType.Dns || url.Port is < 1 or > 65535) return null;
        try
        {
            var host = url.IdnHost.ToLowerInvariant();
            if (host.EndsWith('.')) host = host[..^1];
            var labels = host.Split('.');
            if (host.Length > 253 || labels.Length < 2 || !labels[^1].Any(char.IsAsciiLetter) ||
                labels.Any(s => s.Length is < 1 or > 63 || s[0] == '-' || s[^1] == '-' ||
                                s.Any(c => !char.IsAsciiLetterOrDigit(c) && c != '-'))) return null;
            return host;
        }
        catch (UriFormatException) { return null; }
    }

    private static bool Within(string host, string domain) =>
        host == domain || host.EndsWith("." + domain,StringComparison.Ordinal);

    // Keep the user's original rules editable, including ones saved by 2.2.1.
    // Match a www registration on the bare site and its player subdomains.
    // Never treat a single label, shared service or common ccTLD suffix as a site.
    static bool CanAlias(string host)
    {
        int dot = host.IndexOf('.');
        if (dot <= 0 || host.StartsWith("www.", StringComparison.Ordinal)) return false;
        if (host is "github.io" or "pages.dev" or "vercel.app" or "netlify.app" or "blogspot.com"
            or "appspot.com" or "wordpress.com" or "azurewebsites.net" or "cloudfront.net") return false;
        return !(host.Length-dot == 3 && host[..dot] is
            "co" or "go" or "gov" or "ac" or "or" or "ne" or "pe" or "com" or "net" or "org" or "edu" or "mil" or "re" or "es" or "hs" or "ms" or "sc");
    }

    static StudyKind MatchSite(Dictionary<string,StudyKind> rules, string host, out bool lectures)
    {
        lectures = false;
        var result = StudyKind.Unclear;
        while (host.Length != 0)
        {
            var direct = rules.TryGetValue(host, out var kind);
            StudyKind alias = default;
            var www = CanAlias(host) && rules.TryGetValue("www." + host, out alias);
            if (direct && kind == StudyKind.Distract || www && alias == StudyKind.Distract)
                return StudyKind.Distract;
            if (direct || www)
            {
                result = StudyKind.Study;
                // Only user study rules and the two built-in lecture services
                // may override idle. Background audio must not extend a GitHub visit.
                lectures |= www || host is "uricpa.com" or "inflearn.com" || !StudySites.Contains(host);
            }
            int dot = host.IndexOf('.');
            if (dot == -1) break;
            host = host[(dot+1)..];
        }
        return result;
    }

    private static StudyKind MatchSite(Dictionary<string,StudyKind> rules, string host) =>
        MatchSite(rules, host, out _);

    public bool LectureSite(string raw) => Host(raw) is string host &&
        MatchSite(sites, host, out var eligible) == StudyKind.Study && eligible;

    public string? BrowserReason(StudyActivity item)
    {
        if (item.Kind != StudyKind.Unclear || !IsBrowser(item.App)) return null;
        if (item.Domain.Length == 0) return "사이트 주소 미확인";
        return SiteKind(item.Domain) == StudyKind.Unclear ? "미등록 사이트" : "이전에 분류되지 않은 기록";
    }

    private static string CleanApp(string? name)
    {
        if (string.IsNullOrWhiteSpace(name) || name.Length > 255 || name.Any(char.IsControl) ||
            name.IndexOfAny(['/', '\\', ':']) >= 0) return "";
        return name.Trim();
    }

    private static string CanonicalApp(string app) => app.ToLowerInvariant() switch
    {
        "chatgpt" => "ChatGPT",
        "codex" => "Codex",
        "chrome" or "google chrome" => "Google Chrome",
        "msedge" or "microsoft edge" => "Microsoft Edge",
        "굿노트" or "굿노트 5" or "굿노트 6" or "goodnotes" or "goodnotes 5" or "goodnotes 6" or "goodnotesapp" => "Goodnotes",
        _ => app
    };

    private static bool IsBrowser(string app) =>
        Browsers.Contains(app) || app.Contains("browser", StringComparison.OrdinalIgnoreCase);

    public static bool IsChat(string app,string domain) =>
        app == "ChatGPT" || IsBrowser(app) && domain is "chatgpt.com" or "www.chatgpt.com" or "chat.openai.com" or "www.chat.openai.com";

    public static string DisplayName(string app,string domain)
    {
        if (domain.Length == 0) return app.Length == 0 ? "확인할 수 없는 앱" : app;
        if (Within(domain, "uricpa.com")) return "우리경영아카데미";
        if (Within(domain, "web.goodnotes.com")) return "Goodnotes";
        return (domain.StartsWith("www.",StringComparison.Ordinal) ? domain[4..] : domain) switch
        {
            "codetree.ai" => "코드트리", "acmicpc.net" => "백준", "programmers.co.kr" => "프로그래머스",
            "toss.tech" => "토스 테크", "leetcode.com" => "LeetCode", "inflearn.com" => "인프런",
            "youtube.com" => "YouTube", "github.com" => "GitHub", "chatgpt.com" or "chat.openai.com" => "ChatGPT",
            "slack.com" => "Slack", _ => domain
        };
    }

    public StudyKind Classify(StudySample sample)
    {
        var app = CanonicalApp(CleanApp(sample.App));
        var id = CleanApp(sample.AppId);
        bool browser = IsBrowser(app) || IsBrowser(id);
        var host = browser ? Host(sample.Domain) ?? "" : "";
        var kind = StudyKind.Unclear;
        if (browser) kind = MatchSite(sites,host);
        else if (ExcludedApps.Contains(app) || ExcludedApps.Contains(id)) kind = StudyKind.Distract;
        else if (StudyApps.Contains(app) || StudyApps.Contains(id)) kind = StudyKind.Study;
        else if (AllowedApp(app) && !Sensitive.Contains(id))
        {
            if (!apps.TryGetValue(app,out kind)) kind = app=="Goodnotes" || sample.StudyText ? StudyKind.Study : StudyKind.Unclear;
        }
        bool present = sample.Present == true || sample.IdleSeconds < (sample.Present == false ? 60 : 180);
        bool lecture = sample.Video && !sample.CameraEnabled && kind == StudyKind.Study && LectureSite(host);
        return !sample.Away && (present || lecture) ? kind : StudyKind.Away;
    }

    public StudyKind SiteKind(string host) => MatchSite(sites, Host(host) ?? "");
    private static bool AllowedApp(string app) =>
        !string.IsNullOrEmpty(app) && app == CleanApp(app) && !IsBrowser(app) &&
        !StudyApps.Contains(app) && !ExcludedApps.Contains(app) && !Sensitive.Contains(app);

    public bool CanRemember(StudyActivity item) =>
        item.Kind != StudyKind.Away && (IsBrowser(item.App)
            ? item.Kind == StudyKind.Unclear && Host(item.Domain) == item.Domain && SiteKind(item.Domain) == StudyKind.Unclear
            : AllowedApp(item.App));

    private static void CheckRule(StudyKind? kind)
    {
        if (kind is not (null or StudyKind.Study or StudyKind.Distract)) throw new ArgumentException("공부나 제외를 선택해 주세요.");
    }

    private Dictionary<string,StudyKind> EditedSites(string domain, StudyKind? kind) => EditedSites(sites,domain,kind);
    private static Dictionary<string,StudyKind> EditedSites(Dictionary<string,StudyKind> from,string domain, StudyKind? kind)
    {
        CheckRule(kind);
        string host = Host(domain) ?? throw new ArgumentException("올바른 웹 주소를 입력해 주세요.");
        var next = new Dictionary<string,StudyKind>(from,StringComparer.OrdinalIgnoreCase);
        next.Remove(host);
        if (kind == StudyKind.Study && MatchSite(next,host) == StudyKind.Distract)
            throw new ArgumentException("상위 도메인이 제외 목록에 있어요. 해당 규칙부터 삭제해 주세요.");
        if (kind.HasValue) next[host] = kind.Value;
        return next;
    }

    private Dictionary<string,StudyKind> EditedApps(string name, StudyKind? kind)
    {
        CheckRule(kind);
        var app = CanonicalApp(CleanApp(name));
        if (!AllowedApp(app)) throw new ArgumentException("이 앱은 기본 규칙을 사용해요.");
        var next = new Dictionary<string,StudyKind>(apps,StringComparer.OrdinalIgnoreCase);
        next.Remove(app);
        if (kind.HasValue) next[app] = kind.Value;
        return next;
    }

    public void SetSite(string domain, StudyKind? kind) => SaveRules(EditedSites(domain,kind),apps);
    public void SetApp(string app, StudyKind? kind) => SaveRules(sites,EditedApps(app,kind));
    public void ResetSites() => SaveRules(DefaultSites(),apps);

    // Modal edits remain private until Save. Cancel and failed writes leave
    // the current classification and on-disk settings untouched.
    public sealed class RuleDraft
    {
        private readonly StudyStore owner;
        private readonly Dictionary<string,StudyKind> initialSites, initialApps;
        private Dictionary<string,StudyKind> draftSites;
        private readonly Dictionary<string,StudyKind> draftApps;
        internal RuleDraft(StudyStore source)
        {
            owner=source;
            initialSites=source.sites;
            initialApps=source.apps;
            draftSites=new(initialSites,StringComparer.OrdinalIgnoreCase);
            draftApps=new(initialApps,StringComparer.OrdinalIgnoreCase);
        }
        public IReadOnlyDictionary<string,StudyKind> Sites => draftSites;
        public IReadOnlyDictionary<string,StudyKind> Apps => draftApps;
        public void SetSite(string address, StudyKind? kind) => draftSites=EditedSites(draftSites,address,kind);
        public void ResetSites() => draftSites=DefaultSites();
        public void ForgetApp(string app) => draftApps.Remove(app);
        public void Save()
        {
            if (!ReferenceEquals(owner.sites,initialSites) || !ReferenceEquals(owner.apps,initialApps))
                throw new ArgumentException("분류 설정이 바뀌었어요. 목록을 다시 열어 주세요.");
            owner.SaveRules(new(draftSites,StringComparer.OrdinalIgnoreCase),new(draftApps,StringComparer.OrdinalIgnoreCase));
        }
    }
    public RuleDraft EditRules() => new(this);

    private static readonly HashSet<string> EmptyTitles = new(StringComparer.OrdinalIgnoreCase)
    {
        "", "chatgpt", "codex", "openai", "chatgpt.com", "chat.openai.com", "chatgpt plus",
        "new chat", "새 채팅", "새 대화", "새로운 채팅", "temporary chat", "임시 채팅",
        "chatgpt settings", "settings", "설정", "로그인", "log in", "sign up", "chatgpt desktop"
    };

    public static string? CleanChatTitle(string? value)
    {
        if (string.IsNullOrWhiteSpace(value) || Encoding.UTF8.GetByteCount(value) > 4096) return null;
        try
        {
            var text = Regex.Replace(value.Normalize(), @"[\s\p{Cc}\u202A-\u202E\u2066-\u2069]+"," ").Trim();
            text = Regex.Replace(text, @"^\(\d+\+?\)\s*","");
            foreach (string app in new[]{"Google Chrome", "Microsoft Edge","ChatGPT","Codex"})
            foreach (string sep in new[]{" - "," – "," — "," | "," · "})
            {
                if (text.EndsWith(sep+app,StringComparison.OrdinalIgnoreCase)) text = text[..^(app.Length+sep.Length)];
                if (text.StartsWith(app+sep,StringComparison.OrdinalIgnoreCase)) text = text[(app.Length+sep.Length)..];
            }
            if (EmptyTitles.Contains(text) || text.Contains("://") || text.Contains('\\') ||
                text.Contains("chatgpt.com/",StringComparison.OrdinalIgnoreCase) ||
                text.Contains("chat.openai.com/",StringComparison.OrdinalIgnoreCase) ||
                text.StartsWith("/users/",StringComparison.OrdinalIgnoreCase) ||
                text.StartsWith("temporary chat ",StringComparison.OrdinalIgnoreCase) ||
                text.StartsWith("임시 채팅 ",StringComparison.Ordinal)) return null;
            int[] boundaries = StringInfo.ParseCombiningCharacters(text);
            return boundaries.Length > 160 ? text[..boundaries[160]] : text;
        }
        catch (ArgumentException) { return null; }
    }
}
