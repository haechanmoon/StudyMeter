using System.Runtime.InteropServices;
using System.Text;
using System.Text.RegularExpressions;
using System.Windows.Automation;
using Windows.Media;
using Windows.Media.Control;

namespace StudyMeter;

internal static class WindowProbe
{
    internal readonly record struct Page(string Domain, string? Title = null, bool Failed = false)
    {
        internal static Page NoAccess => new("", Failed: true);
        internal static Page Unknown => new("");
        // Only a transition away from a known domain can request one early
        // recheck. This never changes how the unknown interval is classified.
        internal int NextCheckMs(Page previous) =>
            previous.Domain.Length != 0 && Domain.Length == 0 ? 400 : 2000;
        public override string ToString() => Domain;
    }

    internal static string Name(string id) => id switch
    {
        "chrome" => "Google Chrome",
        "msedge" => "Microsoft Edge",
        "idea" or "idea64" => "IntelliJ IDEA",
        "pycharm" or "pycharm64" => "PyCharm",
        "code" or "code - insiders" => "Visual Studio Code",
        "devenv" => "Visual Studio",
        "windowsterminal" or "windowsterminalpreview" or "openconsole" or "conhost" => "Windows Terminal",
        "powershell" or "pwsh" or "powershell_ise" => "PowerShell",
        "cmd" => "Command Prompt",
        "goodnotes" or "goodnotesapp" => "Goodnotes",
        "anki" => "Anki",
        "chatgpt" => "ChatGPT",
        "codex" => "Codex",
        "slack" => "Slack",
        "kakaotalk" => "KakaoTalk",
        "discord" => "Discord",
        "msedgewebview2" => "WebView2",
        "explorer" => "파일 탐색기",
        "1password" or "keepass" or "keepassxc" or "bitwarden" or "lastpass" or "dashlane" or "nordpass" or
        "authenticator" or "credentialmanager" or "windowssecurity" or "sechealthui" or "outlook" or "olk" or
        "thunderbird" or "mail" or "hxoutlook" => "",
        "lockapp" or "logonui" or "consent" or "credentialuibroker" or "studymeter"
         or "shellexperiencehost" or "startmenuexperiencehost" or "searchhost" => "",
        _ => id
    };

    static readonly string[] PrivateLabels = [
        "시크릿", "incognito", "inprivate", "비공개 창", "게스트", "guest mode", "guest profile", "guest window",
        "シークレット", "ゲスト", "隐身", "无痕", "無痕", "隱私", "隱身", "瀏覽私密",
        "privée", "privado", "privada", "privata", "anônima", "anonima", "инкогнито",
        "inkognito", "incógnito", "in incognito", "gizli", "ẩn danh", "private browsing", "private mode"
    ];

    internal static bool PrivateCaption(string? label)
        => label != null && PrivateLabels.Any(marker => label.Contains(marker, StringComparison.OrdinalIgnoreCase));

    static bool AddressBar(string id, string role, string name)
        => id is "addressEditBox" or "OmniboxViewViews" || role is "OmniboxViewViews" ||
           name is "주소 및 검색창" or "주소 및 검색 표시줄" or "주소 및 검색 창" or "주소 및 검색창, 검색주소창"
             or "Address and search bar" or "Address and search field" or "Address bar and search"
             or "Address bar" or "주소 표시줄" or "검색주소창" or "주소 및 검색" or "アドレス検索バー";

    static string Caption(nint window)
    {
        var value = new StringBuilder(1024);
        int size = GetWindowTextW(window, value, value.Capacity);
        return size == 0 || size >= value.Capacity - 1 ? "" : value.ToString();
    }

    public static string? ChatAppTitle(DesktopForeground front)
    {
        if (!front.IsCurrent) return null;
        var focused = AutomationElement.FocusedElement;
        if (focused != null && (focused.Current.ProcessId != front.Pid || focused.Current.IsPassword)) return null;
        string title = Caption(front.Window);
        return front.IsCurrent && !PrivateCaption(title) ? title : null;
    }

    [DllImport("user32", CharSet = CharSet.Unicode, ExactSpelling = true)]
    static extern int GetWindowTextW(nint window, StringBuilder result, int length);

    // Inspect only browser chrome. Do not walk the web document, collect field
    // values from the page, read focused text, or inspect a background window.
    // Always call from a worker thread so unresponsive UI providers cannot block WPF.
    public static Page ReadPage(DesktopForeground front, CancellationToken cancel)
    {
        if (!front.IsCurrent || cancel.IsCancellationRequested) return Page.Unknown;
        string caption = Caption(front.Window);
        // An absent/truncated caption cannot be checked for private mode.
        if (caption.Length == 0 || PrivateCaption(caption)) return Page.Unknown;
        var root = AutomationElement.FromHandle(front.Window);
        if (root == null || root.Current.ProcessId != front.Pid) return Page.NoAccess;
        if (PrivateCaption(root.Current.Name)) return Page.Unknown;
        var walker = TreeWalker.ControlViewWalker;
        AutomationElement? address = null;
        int remaining = 220;
        bool hidden = false;
        void Inspect(AutomationElement parent, int depth, bool insideBar)
        {
            if (depth >= 12) return;
            for (var item = walker.GetFirstChild(parent); item != null; item = walker.GetNextSibling(item))
            {
                if (hidden || --remaining < 0 || cancel.IsCancellationRequested || front != DesktopForeground.Current) return;
                var info = item.Current;
                var type = info.ControlType;
                if (type == ControlType.Text && insideBar && PrivateCaption(info.Name))
                {
                    hidden = true;
                    return;
                }
                if (type == ControlType.Document || type == ControlType.List || type == ControlType.Menu ||
                    type == ControlType.MenuBar || type == ControlType.TabItem || type == ControlType.Tab ||
                    type == ControlType.Tree || type == ControlType.Text) continue;
                if (type == ControlType.Edit)
                {
                    if (info.IsPassword || info.IsOffscreen) continue;
                    if ((insideBar || info.AutomationId == "addressEditBox" || info.ClassName == "OmniboxViewViews") &&
                        AddressBar(info.AutomationId, info.ClassName, info.Name)) address = item;
                    continue;
                }
                if (info.ClassName is "Chrome_RenderWidgetHostHWND" or "Chrome_RenderWidgetHostViewAura"
                    or "RenderWidgetHostViewAura" or "WebView" or "BrowserViewContent") continue;
                if (type == ControlType.Button || type == ControlType.ToolBar || type == ControlType.SplitButton)
                    hidden = PrivateCaption(info.Name);
                if (type == ControlType.Button || type == ControlType.SplitButton) continue;
                Inspect(item, depth + 1, insideBar || type == ControlType.ToolBar);
            }
        }

        Inspect(root, 0, false);
        if (hidden || cancel.IsCancellationRequested || !front.IsCurrent) return Page.Unknown;
        if (remaining < 0 || address is null) return Page.NoAccess;
        if (address.Current.HasKeyboardFocus || address.Current.IsPassword) return Page.Unknown;
        if (!address.TryGetCurrentPattern(ValuePattern.Pattern, out var raw) || raw is not ValuePattern value)
            return Page.NoAccess;
        var original = value.Current.Value;
        var result = Parse(original, caption);
        if (cancel.IsCancellationRequested || !front.IsCurrent || address.Current.HasKeyboardFocus ||
            value.Current.Value != original || Caption(front.Window) != caption) return Page.Unknown;
        return result;
    }

    // Full URLs and the browser caption never enter the study ledger.
    internal static Page Parse(string address, string windowTitle)
    {
        if (string.IsNullOrWhiteSpace(address) || address.Length > 16384 || PrivateCaption(windowTitle))
            return Page.Unknown;
        var candidate = address.Trim();
        var domain = StudyStore.Host(candidate);
        if (domain is null) return Page.Unknown;
        if (!candidate.Contains("://", StringComparison.Ordinal)) candidate = "https://" + candidate;
        if (!Uri.TryCreate(candidate, UriKind.Absolute, out var url) ||
            url.Scheme is not ("http" or "https") || !string.IsNullOrEmpty(url.UserInfo) ||
            url.HostNameType != UriHostNameType.Dns || !url.Host.Contains('.')) return Page.Unknown;
        if (domain is not ("chatgpt.com" or "www.chatgpt.com" or "chat.openai.com" or "www.chat.openai.com") ||
            url.Scheme != "https" || !url.IsDefaultPort) return new(domain);
        // Use the original encoded path. Uri normalizes "..", escaped route
        // letters and some Unicode hosts, which cannot establish a chat route.
        int slash = candidate.IndexOf('/', "https://".Length);
        if (slash == -1) return new(domain);
        string authority = candidate["https://".Length..slash];
        if (!authority.Equals(domain, StringComparison.OrdinalIgnoreCase) &&
            !authority.Equals(domain + ":443", StringComparison.OrdinalIgnoreCase)) return new(domain);
        string route = candidate[slash..].Split('?', '#')[0];
        if (!Regex.IsMatch(route, "^/(?:g/g-[A-Za-z0-9][A-Za-z0-9_-]*/)?c/[A-Za-z0-9][A-Za-z0-9_-]*/?$"))
            return new(domain);
        // The window title can include a profile label. Strip it and the
        // browser suffix before the shared conversation-title sanitizer.
        var clean = Regex.Replace(windowTitle.Replace("\u200b", ""),
            @"\s+[-–—]\s+(?:[^–—-]{1,80}\s+[–—]\s+)?(?:Microsoft Edge|Google Chrome)(?:\s+\(.*\))?$", "").Trim();
        if (clean.Length == 0 || clean == address || clean.Contains("://") ||
            clean.Contains("chatgpt.com/", StringComparison.OrdinalIgnoreCase) ||
            clean.Contains("chat.openai.com/", StringComparison.OrdinalIgnoreCase)) return new(domain);
        return new(domain, clean);
    }

    internal static bool Academy(string domain) => domain == "uricpa.com" || domain.EndsWith(".uricpa.com", StringComparison.Ordinal);

    internal static bool BrowserSession(string session, string id)
    {
        session = session.ToLowerInvariant();
        return id switch
        {
            "chrome" => session is "chrome" or "google.chrome" || session.StartsWith("chrome.", StringComparison.Ordinal)
                || session.StartsWith("google.chrome.", StringComparison.Ordinal),
            "msedge" => session is "msedge" or "microsoft.microsoftedge" || session.StartsWith("msedge.", StringComparison.Ordinal)
                || session.StartsWith("microsoft.microsoftedge_", StringComparison.Ordinal)
                || session.StartsWith("microsoft.microsoftedge.", StringComparison.Ordinal),
            _ => false
        };
    }

    // Only status and source are relevant. Never read playback title or audio.
    public static async Task<bool> LecturePlayingAsync(string id, CancellationToken cancel)
    {
        var manager = await GlobalSystemMediaTransportControlsSessionManager.RequestAsync().AsTask(cancel);
        foreach (var session in manager.GetSessions())
        {
            if (!BrowserSession(session.SourceAppUserModelId, id)) continue;
            var status = session.GetPlaybackInfo();
            if (status.PlaybackStatus == GlobalSystemMediaTransportControlsSessionPlaybackStatus.Playing &&
                status.PlaybackType != MediaPlaybackType.Music && status.PlaybackType != MediaPlaybackType.Image)
                return true;
        }
        return false;
    }
}
