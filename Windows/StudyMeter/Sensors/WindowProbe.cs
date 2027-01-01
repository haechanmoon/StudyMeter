using System.Runtime.InteropServices;
using System.Text;
using System.Windows.Automation;
using Windows.Media;
using Windows.Media.Control;

namespace StudyMeter;

internal enum BrowserIssue { None, Changed, Privacy, Missing, Limit, Editing, Value, Format, Access, Timeout, FullScreen, CaptionUnavailable, AmbiguousCaption, ToolbarPrivacy }

internal static class WindowProbe
{
    internal readonly record struct Page(string Domain, string? Title = null, bool Failed = false)
    {
        internal BrowserIssue Issue { get; init; }
        internal static Page NoAccess => new("", Failed: true) { Issue = BrowserIssue.Access };
        internal static Page Blocked => new("") { Issue = BrowserIssue.Privacy };
        internal static Page Unknown => new("") { Issue = BrowserIssue.Changed };
        internal long Stamp { get; init; }
        internal bool FullScreenGap { get; init; }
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

    internal static bool PrivateCaption(string? label) => ConversationTitle.PrivateCaption(label);

    internal static bool AddressBar(string id, string role, string name, bool toolbar, bool location)
    {
        if (id is "addressEditBox" or "OmniboxViewViews" || role == "OmniboxViewViews") return true;
        if (!toolbar) return false;
        if (location && id is "view_1012" or "view_1017") return true;
        return name.Trim() is "주소창 및 검색창" or "주소 표시줄 및 검색 창" or "주소 표시줄 및 검색창"
            or "주소 및 검색창" or "주소 및 검색 표시줄" or "주소 및 검색 창" or "주소 및 검색창, 검색주소창"
            or "Address and search bar" or "Address and search field" or "Address bar and search"
            or "Address bar" or "주소 표시줄" or "검색주소창" or "주소 및 검색" or "アドレス検索バー";
    }

    [StructLayout(LayoutKind.Sequential)] struct Bounds { public int Left, Top, Right, Bottom; }
    [StructLayout(LayoutKind.Sequential)] struct MonitorInfo { public int Size; public Bounds Screen, Work; public uint Flags; }
    [DllImport("user32")] static extern bool GetWindowRect(nint window, out Bounds frame);
    [DllImport("user32")] static extern nint MonitorFromWindow(nint window, uint flags);
    [DllImport("user32")] static extern bool GetMonitorInfoW(nint monitor, ref MonitorInfo info);

    static bool FullScreen(nint window)
    {
        var monitor = new MonitorInfo { Size = Marshal.SizeOf<MonitorInfo>() };
        if (!GetWindowRect(window, out var frame) || !GetMonitorInfoW(MonitorFromWindow(window, 0), ref monitor))
            return false;
        var r = monitor.Screen;
        return frame.Left <= r.Left && frame.Top <= r.Top && frame.Right >= r.Right && frame.Bottom >= r.Bottom;
    }

    static long Stamp(string text) => text.Length == 0 ? 0 :
        ((long)text.Length << 32) | (uint)StringComparer.Ordinal.GetHashCode(text);

    internal static bool StillSame(DesktopForeground front, Page page) =>
        front.IsCurrent && page.Stamp != 0 && page.Stamp == Stamp(Caption(front.Window)) &&
        (!page.FullScreenGap || FullScreen(front.Window));

    static string Caption(nint window)
    {
        var value = new StringBuilder(8192);
        int size = GetWindowTextW(window, value, value.Capacity);
        return size == 0 || size >= value.Capacity - 1 ? "" : value.ToString();
    }

    // WebView2/Chromium can expose the focused element from a renderer
    // process. Prove window ownership by following parents to the *same*
    // foreground root. Never request a field name/value, selected text or
    // document body. Only the outer web document can supply
    // a title, never an iframe, a prompt or a nested dialog.
    static bool TryFocusedDocument(DesktopForeground front, AutomationElement root, AutomationElement? item,
        CancellationToken cancel, out string? name)
    {
        name = null;
        if (cancel.IsCancellationRequested || !front.IsCurrent) return false;
        AutomationElement? document = null;
        for (int depth = 0; item != null && depth < 48; depth++)
        {
            if (cancel.IsCancellationRequested || front != DesktopForeground.Current) return false;
            var info = item.Current;
            if (info.IsPassword || depth == 0 && info.IsOffscreen) return false;
            if (Automation.Compare(item, root))
            {
                if (document == null) return true;
                var page = document.Current;
                if (page.IsOffscreen) return false;
                if (page.FrameworkId is not ("Chrome" or "Edge" or "MicrosoftEdge")) return true;
                name = page.Name;
                return !cancel.IsCancellationRequested && front.IsCurrent && document.Current.Name == name;
            }
            if (info.ControlType == ControlType.Window) return false;
            if (info.ControlType == ControlType.Document) document = item;
            item = TreeWalker.RawViewWalker.GetParent(item);
        }
        return false;
    }

    static Condition Matches(AutomationProperty property, params object[] values) =>
        new OrCondition(values.Select(value => new PropertyCondition(property, value)).ToArray());

    // UIA_AriaPropertiesPropertyId. Some managed UIA versions expose no
    // property for it. In that case rely on an explicit current-page status.
    static Condition CurrentLink()
    {
        const int AriaProperties = 30102;
        Condition current = Matches(AutomationElement.ItemStatusProperty, "Current page", "현재 페이지");
        try
        {
            if (AutomationProperty.LookupById(AriaProperties) is { } aria)
                current = new OrCondition(current, Matches(aria, "current=page", "current=true"));
        }
        catch (Exception ex) when (ex is ArgumentException or NotSupportedException)
        {
            // Older clients can reject an unknown property during lookup.
        }
        return new AndCondition(new PropertyCondition(AutomationElement.ControlTypeProperty, ControlType.Hyperlink), current);
    }

    // Some app versions expose a constant window/document name but mark a
    // conversation as selected in the history navigation. Restrict the query
    // to a specific history container. No text elements, general headings,
    // arbitrary links, focused edits or unselected conversation names.
    internal static string? SelectedConversation(AutomationElement root, Func<bool> active)
    {
        if (!active()) return null;
        var history = root.FindFirst(TreeScope.Descendants, new AndCondition(
            Matches(AutomationElement.ControlTypeProperty, ControlType.List, ControlType.Tree, ControlType.Group, ControlType.Pane),
            new OrCondition(
                Matches(AutomationElement.AutomationIdProperty, "history", "chat-history", "ChatHistory", "ConversationList"),
                Matches(AutomationElement.NameProperty, "Chat history", "Conversation history", "Your chats",
                    "채팅 기록", "대화 기록", "내 채팅")),
            new PropertyCondition(AutomationElement.IsOffscreenProperty, false)));
        if (history == null || !active()) return null;

        var marked = new OrCondition(new PropertyCondition(SelectionItemPattern.IsSelectedProperty, true), CurrentLink());
        var selection = new AndCondition(
            Matches(AutomationElement.ControlTypeProperty, ControlType.ListItem, ControlType.TreeItem,
                ControlType.TabItem, ControlType.Hyperlink),
            marked, new PropertyCondition(AutomationElement.IsOffscreenProperty, false));
        var selected = history.FindAll(TreeScope.Descendants, selection);
        if (selected.Count != 1 || !active()) return null;
        var current = selected[0];
        if (current.Current.IsPassword || current.Current.IsOffscreen) return null;
        if (current.Current.ControlType == ControlType.Hyperlink)
        {
            // The destination of the one selected history link is used only
            // to validate the route. Never query values of other controls.
            if (!current.TryGetCurrentPattern(ValuePattern.Pattern, out var raw) ||
                raw is not ValuePattern link || !ConversationTitle.IsConversation(link.Current.Value)) return null;
        }
        if (!active()) return null;
        string name = current.Current.Name;
        return active() && current.FindFirst(TreeScope.Element, selection) != null &&
            !current.Current.IsOffscreen && current.Current.Name == name ? name : null;
    }

    public static string? ChatAppTitle(DesktopForeground front, CancellationToken cancel)
    {
        if (cancel.IsCancellationRequested || !front.IsCurrent) return null;
        string caption = Caption(front.Window);
        if (PrivateCaption(caption)) return null;
        var root = AutomationElement.FromHandle(front.Window);
        if (root == null || root.Current.ProcessId != front.Pid || root.Current.IsOffscreen ||
            root.Current.ClassName == "#32770") return null; // Windows common dialog
        string window = root.Current.Name;
        if (PrivateCaption(window) || cancel.IsCancellationRequested || !front.IsCurrent) return null;
        var focus = AutomationElement.FocusedElement;
        string? document = null;
        // A provider may temporarily expose the window but no focused element.
        // Keep a verified window title, without inspecting child controls.
        if (focus != null && !TryFocusedDocument(front, root, focus, cancel, out document)) return null;
        var title = ConversationTitle.Desktop(caption, window, document,
            focus == null ? null : () => SelectedConversation(root, () => !cancel.IsCancellationRequested && front.IsCurrent));
        return !cancel.IsCancellationRequested && front.IsCurrent && Caption(front.Window) == caption &&
            root.Current.Name == window ? title : null;
    }

    [DllImport("user32", CharSet = CharSet.Unicode, ExactSpelling = true)]
    static extern int GetWindowTextW(nint window, StringBuilder result, int length);

    // Scan browser chrome only. Stop after the *whole* navigation toolbar, not
    // at the omnibox: Chrome may signal a private window only on its avatar.
    static (AutomationElement? Address, bool Hidden, bool Exhausted, bool NormalAvatar, bool OtherSignal) FindBar(
        AutomationElement root, DesktopForeground front, TreeWalker walker, int remaining, CancellationToken cancel)
    {
        AutomationElement? address = null;
        bool hidden = false, complete = false, profile = false, otherSignal = false;
        void Inspect(AutomationElement parent, int depth, bool insideBar, bool location)
        {
            if (depth >= 16) return;
            for (var item = walker.GetFirstChild(parent); item != null; item = walker.GetNextSibling(item))
            {
                if (hidden || complete || --remaining < 0 || cancel.IsCancellationRequested || front != DesktopForeground.Current) return;
                var info = item.Current;
                var type = info.ControlType;
                if (type == ControlType.Document || type == ControlType.List || type == ControlType.Menu ||
                    type == ControlType.MenuBar || type == ControlType.TabItem || type == ControlType.Tab ||
                    type == ControlType.Tree || type == ControlType.Hyperlink) continue;
                var role = info.ClassName;
                if (SkipBranch(role)) continue;
                if (type == ControlType.Text)
                {
                    if (insideBar && PrivateCaption(info.Name)) hidden = true;
                    continue;
                }
                bool toolbar = type == ControlType.ToolBar || role is "ToolbarView" or "EdgeToolbarView";
                if (type == ControlType.Edit || type == ControlType.ComboBox)
                {
                    if (info.IsPassword || info.IsOffscreen) continue;
                    if ((insideBar || info.AutomationId == "addressEditBox" || role == "OmniboxViewViews") &&
                        AddressBar(info.AutomationId, role, info.Name, insideBar, location)) address = item;
                    // Some providers expose a container plus the actual edit child.
                    if (type == ControlType.ComboBox)
                        Inspect(item, depth + 1, insideBar, location || role == "LocationBarView");
                    continue;
                }
                if (type == ControlType.Button || type == ControlType.SplitButton || toolbar)
                {
                    var label = info.Name;
                    // Only the browser's own profile control can resolve conflicting
                    // labels. Action names are not themselves a browsing mode.
                    bool signal = PrivateCaption(label) || ProfileHidden(label);
                    if (role is "AvatarToolbarButton" or "EdgeAvatarToolbarButton")
                    {
                        if (signal) { hidden = true; return; }
                        if (insideBar && !info.IsOffscreen && !string.IsNullOrWhiteSpace(label)) profile = true;
                    }
                    else if (signal)
                    {
                        if (toolbar || role.Contains("Private", StringComparison.OrdinalIgnoreCase) ||
                            role.Contains("Incognito", StringComparison.OrdinalIgnoreCase) ||
                            role.Contains("Guest", StringComparison.OrdinalIgnoreCase)) { hidden = true; return; }
                        otherSignal = true;
                    }
                    if (!toolbar) continue;
                }
                Inspect(item, depth + 1, insideBar || toolbar, location || role == "LocationBarView");
                if (hidden || remaining < 0 || cancel.IsCancellationRequested || complete) return;
                if (toolbar && profile && address != null && role is "ToolbarView" or "EdgeToolbarView")
                {
                    complete = true;
                    return;
                }
            }
        }
        Inspect(root, 0, false, false);
        return (address, hidden, remaining < 0, complete && profile, otherSignal);
    }

    internal static bool SkipBranch(string role) => role is
        "BookmarkBarView" or "BookmarkButton" or "BookmarkFolderButton" or "SavedTabGroupBar" or
        "ExtensionsToolbarContainer" or "ExtensionsToolbarButton" or "ExtensionActionView" or
        "Chrome_RenderWidgetHostHWND" or "Chrome_RenderWidgetHostViewAura" or "RenderWidgetHostViewAura" or
        "WebView" or "BrowserViewContent" or "MultiContentsView" or "SidebarContentsSplitView";

    internal static bool ProfileHidden(string name) =>
        name.Equals("Guest",StringComparison.OrdinalIgnoreCase) || name.StartsWith("Guest (",StringComparison.OrdinalIgnoreCase);

    // Read only a positively identified, visible, unfocused omnibox. Never use
    // the clipboard or the text of a document or the page's input controls.
    static Func<string>? Reader(AutomationElement address, bool rawView)
    {
        if (address.TryGetCurrentPattern(ValuePattern.Pattern, out var raw) && raw is ValuePattern value)
        {
            if (!rawView || !string.IsNullOrWhiteSpace(value.Current.Value))
                return () => value.Current.Value;
        }
        if (address.Current.ControlType == ControlType.Edit &&
            address.TryGetCurrentPattern(TextPattern.Pattern, out var alternate) && alternate is TextPattern text)
            return () => text.DocumentRange.GetText(8193);
        return null;
    }

    static bool Editing(AutomationElement address) =>
        address.Current.IsPassword || address.Current.HasKeyboardFocus || address.Current.IsOffscreen;

    // A lesson title can contain "incognito". Only discount that word in
    // the page portion of a standard caption, with a visible browser avatar.
    // Explicit mode suffixes, unrecognised decorations and missing evidence
    // remain private. Never use the title as a substitute for an address.
    internal static bool AmbiguousMode(string caption, string rootName, bool normalAvatar)
    {
        if (!PrivateCaption(caption) && !PrivateCaption(rootName)) return false;
        if (!normalAvatar) return true;
        static string NormalizeLabel(string label) =>
            new(label.Where(ch => char.GetUnicodeCategory(ch) != System.Globalization.UnicodeCategory.Format)
                .Select(ch => char.IsWhiteSpace(ch) ? ' ' : ch is '–' or '—' or '−' ? '-' : ch).ToArray());
        caption = NormalizeLabel(caption);
        rootName = NormalizeLabel(rootName);
        string[] suffixes = [" - Google Chrome", " - Chrome", " - Microsoft Edge"];
        foreach (string suffix in suffixes)
        {
            if (!caption.EndsWith(suffix, StringComparison.Ordinal)) continue;
            string page = caption[..^suffix.Length];
            if (PrivateCaption(rootName) && rootName != caption && rootName != page) return true;
            foreach (string divider in new[] { " - ", " | ", " (", " [" })
            {
                int split = page.LastIndexOf(divider, StringComparison.Ordinal);
                if (split >= 0 && PrivateCaption(page[(split + divider.Length)..])) return true;
            }
            return false;
        }
        return true;
    }

    static Page ReadBar(DesktopForeground front, AutomationElement root, string caption, CancellationToken cancel, bool raw)
    {
        var found = FindBar(root, front, raw ? TreeWalker.RawViewWalker : TreeWalker.ControlViewWalker, raw ? 540 : 360, cancel);
        if (found.Hidden) return Page.Blocked;
        if (cancel.IsCancellationRequested || !front.IsCurrent) return Page.Unknown;
        if (found.Exhausted) return Page.NoAccess with { Issue = BrowserIssue.Limit };
        if (found.OtherSignal && !found.NormalAvatar)
            return Page.Blocked with { Issue = BrowserIssue.ToolbarPrivacy };
        string rootName = root.Current.Name;
        if (AmbiguousMode(caption, rootName, found.NormalAvatar))
            return Page.Blocked with { Issue = BrowserIssue.AmbiguousCaption };
        if (found.Address is not { } address) return Page.NoAccess with { Issue = BrowserIssue.Missing };
        if (Editing(address)) return Page.Unknown with { Issue = BrowserIssue.Editing };
        var read = Reader(address, raw);
        if (read == null) return Page.NoAccess with { Issue = BrowserIssue.Value };
        var original = read();
        if (string.IsNullOrWhiteSpace(original)) return Page.NoAccess with { Issue = BrowserIssue.Value };
        // On conflicting page text keep only the verified host, never a chat title.
        var result = PrivateCaption(caption) || PrivateCaption(rootName)
            ? new Page(StudyStore.Host(original) ?? "")
            : Parse(original, caption, () =>
            TryFocusedDocument(front, root, AutomationElement.FocusedElement, cancel, out var document) ? document : null);
        if (cancel.IsCancellationRequested || !front.IsCurrent || Editing(address) ||
            read() != original || Caption(front.Window) != caption || root.Current.Name != rootName) return Page.Unknown;
        return result.Domain.Length == 0 ? Page.Unknown with { Issue = BrowserIssue.Format } : result with { Stamp = Stamp(caption) };
    }

    public static Page ReadPage(DesktopForeground front, CancellationToken cancel, bool rawOnly = false)
    {
        if (!front.IsCurrent || cancel.IsCancellationRequested) return Page.Unknown;
        string caption = Caption(front.Window);
        if (caption.Length == 0) return Page.Blocked with { Issue = BrowserIssue.CaptionUnavailable };
        var root = AutomationElement.FromHandle(front.Window);
        if (root == null || root.Current.ProcessId != front.Pid) return Page.NoAccess;
        bool missing = true;
        if (!rawOnly)
        {
            try
            {
                var first = ReadBar(front, root, caption, cancel, false);
                if (!first.Failed) return first;
                missing = first.Issue == BrowserIssue.Missing;
            }
            catch (Exception ex) when (ex is ElementNotAvailableException or InvalidOperationException or COMException)
            {
                // A changing toolbar can invalidate a control-view element.
                missing = false;
            }
        }
        if (cancel.IsCancellationRequested || !front.IsCurrent || Caption(front.Window) != caption) return Page.Unknown;
        root = AutomationElement.FromHandle(front.Window);
        if (root == null || root.Current.ProcessId != front.Pid) return Page.NoAccess;
        var second = ReadBar(front, root, caption, cancel, true);
        return missing && second.Issue == BrowserIssue.Missing && front.IsCurrent && FullScreen(front.Window) && Caption(front.Window) == caption
            ? second with { Stamp = Stamp(caption), FullScreenGap = true, Issue = BrowserIssue.FullScreen }
            : second;
    }

    // Full URLs and the browser caption never enter the study ledger.
    internal static Page Parse(string address, string windowTitle, Func<string?>? readDocumentName = null)
    {
        if (PrivateCaption(windowTitle) || StudyStore.Host(address) is not { } domain)
            return Page.Unknown;
        return new(domain, ConversationTitle.Browser(address, windowTitle, readDocumentName));
    }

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

    // Chrome and Edge both report real video with an audio track as Music
    // on Windows. The caller separately verifies the registered foreground
    // host, current window and caption. A paused browser never qualifies.
    internal static bool Playing(GlobalSystemMediaTransportControlsSessionPlaybackStatus status, MediaPlaybackType? type) =>
        status == GlobalSystemMediaTransportControlsSessionPlaybackStatus.Playing && type != MediaPlaybackType.Image;

    // Only status and source are relevant. Never read playback title or audio.
    public static async Task<bool> LecturePlayingAsync(string id, CancellationToken cancel)
    {
        var manager = await GlobalSystemMediaTransportControlsSessionManager.RequestAsync().AsTask(cancel);
        foreach (var session in manager.GetSessions())
        {
            if (!BrowserSession(session.SourceAppUserModelId, id)) continue;
            var status = session.GetPlaybackInfo();
            if (Playing(status.PlaybackStatus, status.PlaybackType)) return true;
        }
        return false;
    }
}
