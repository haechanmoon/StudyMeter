using System.Text.RegularExpressions;

namespace StudyMeter;

// These inputs are transient UI labels. Only the cleaned conversation title
// may reach a StudySample, never a URL, profile name or document contents.
public static class ConversationTitle
{
    static readonly string[] PrivateLabels = [
        "시크릿", "incognito", "inprivate", "비공개 창", "게스트", "guest mode", "guest profile", "guest window",
        "シークレット", "ゲスト", "隐身", "无痕", "無痕", "隱私", "隱身", "瀏覽私密",
        "privée", "privado", "privada", "privata", "anônima", "anonima", "инкогнито",
        "inkognito", "incógnito", "in incognito", "gizli", "ẩn danh", "private browsing", "private mode"
    ];

    public static bool PrivateCaption(string? label) =>
        label != null && PrivateLabels.Any(marker => label.Contains(marker, StringComparison.OrdinalIgnoreCase));

    // A generic application label can coexist with a useful UIA title.
    // A login, settings, temporary chat or URL label cannot be overridden.
    static bool Generic(string label) => Regex.IsMatch(label,
        @"^(?:\(\d+\+?\)\s*)?(?:ChatGPT(?: Plus| Desktop)?|OpenAI|(?:www\.)?(?:chatgpt\.com|chat\.openai\.com))$",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);

    static string Label(string? text) => (text ?? "").Replace("\u200b", "").Trim();

    public static string? Desktop(string caption, string windowName, string? documentName,
        Func<string?>? readSelectedConversation = null)
    {
        string? title = null;
        bool shell = false;
        foreach (var name in new[] {caption, windowName, documentName})
        {
            var label = Label(name);
            if (label.Length == 0) continue;
            if (Generic(label)) { shell = true; continue; }
            var clean = StudyStore.CleanChatTitle(label);
            // Conflicting window/document names can occur during navigation.
            if (PrivateCaption(label) || clean == null || title != null && clean != title) return null;
            title = clean;
        }
        if (title != null || !shell || readSelectedConversation == null) return title;
        var selected = Label(readSelectedConversation());
        return PrivateCaption(selected) || Generic(selected) ? null : StudyStore.CleanChatTitle(selected);
    }

    public static bool IsConversation(string address)
    {
        var domain = StudyStore.Host(address);
        if (domain is not ("chatgpt.com" or "www.chatgpt.com" or "chat.openai.com" or "www.chat.openai.com"))
            return false;
        var candidate = address.Trim();
        if (candidate.StartsWith("http://", StringComparison.OrdinalIgnoreCase)) return false;
        if (!candidate.StartsWith("https://", StringComparison.OrdinalIgnoreCase)) candidate = "https://" + candidate;
        // Use the unmodified encoded path. Uri normalizes "..", escaped route
        // letters and some Unicode hosts, which cannot establish a chat route.
        int slash = candidate.IndexOf('/', "https://".Length);
        if (slash == -1) return false;
        string authority = candidate["https://".Length..slash];
        if (!authority.Equals(domain, StringComparison.OrdinalIgnoreCase) &&
            !authority.Equals(domain + ":443", StringComparison.OrdinalIgnoreCase)) return false;
        string route = candidate[slash..].Split('?', '#')[0];
        return Regex.IsMatch(route, "^/(?:g/g-[A-Za-z0-9][A-Za-z0-9_-]*/)?c/[A-Za-z0-9][A-Za-z0-9_-]*/?$");
    }

    public static string? Browser(string address, string caption, Func<string?>? readDocumentName = null)
    {
        if (!IsConversation(address)) return null;
        string window = Label(caption);
        if (window.Length == 0 || PrivateCaption(window)) return null;
        // Edge may include the profile name after an em dash.
        string label = Regex.Replace(window,
            @"\s+[-–—]\s+(?:[^–—-]{1,80}\s+[–—]\s+)?(?:Microsoft Edge|Google Chrome)(?:\s+\(.*\))?$", "").Trim();
        if (label.Length == 0 || label == address) return null;
        // Query the document name only for an actual conversation whose
        // foreground caption did not identify it. No page inspection otherwise.
        return Desktop(label, "", Generic(label) ? readDocumentName?.Invoke() : null);
    }
}
