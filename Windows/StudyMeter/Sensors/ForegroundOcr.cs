using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Windows.Automation;
using Windows.Globalization;
using Windows.Graphics.Imaging;
using Windows.Media.Ocr;
using Windows.Storage.Streams;

namespace StudyMeter;

// Optional, local-only OCR. The caller must have confirmed the ordinary rules
// returned Unclear. Never capture the desktop, a browser or a password field.
internal static class ForegroundOcr
{
    static readonly string[] Protected = [
        "browser","chrome","msedge","firefox","brave","opera","vivaldi","torbrowser","arc","whale","waterfox","librewolf",
        "webview","iexplore","1password","password","bitwarden","keypass","keepass","lastpass","dashlane","nordpass",
        "credential","security","authenticator","vault","passkey","wallet","consent","keychain","bank","sechealth",
        "outlook","mail","thunderbird","telegram","kakaotalk","discord","slack","message","teams","whatsapp","signal",
        "terminal","cmd","powershell","pwsh","chatgpt","goodnotes","codex","explorer","settings","taskmgr","studymeter",
        "logon","lockapp","systemsettings","shellexperience","remotedesktop","mstsc","anydesk","teamviewer","parsec","vmware"
    ];

    internal static bool Eligible(string id) => id.Length > 0 && id is not ("olk" or "applicationframehost" or "rundll32") &&
        !Protected.Any(s => id.Contains(s, StringComparison.OrdinalIgnoreCase));

    internal static (int Width, int Height)? Size(int width, int height)
    {
        if (width < 160 || height < 160 || width > 5120 || height > 5120 || (long)width * height > 12_000_000) return null;
        double factor = Math.Min(1d, 1280d / Math.Max(width, height));
        return ((int)(width * factor), (int)(height * factor));
    }

    static bool Safe(DesktopForeground front, CancellationToken cancel)
    {
        if (cancel.IsCancellationRequested || !front.IsCurrent) return false;
        if (GetWindowDisplayAffinity(front.Window, out uint protection) && protection != 0) return false;
        var control = AutomationElement.FocusedElement;
        if (control is null || control.Current.ProcessId != front.Pid || control.Current.IsPassword ||
            control.Current.ControlType == ControlType.Edit) return false;
        var root = AutomationElement.FromHandle(front.Window);
        if (root is null || root.Current.ProcessId != front.Pid || WindowProbe.PrivateCaption(root.Current.Name)) return false;
        var input = new OrCondition(new PropertyCondition(AutomationElement.IsPasswordProperty, true),
            new PropertyCondition(AutomationElement.ControlTypeProperty, ControlType.Edit));
        if (root.FindFirst(TreeScope.Descendants, input) != null)
            return false;
        return !cancel.IsCancellationRequested && front.IsCurrent;
    }

    public static async Task<bool> RecognizesAsync(DesktopForeground front, string id, CancellationToken cancel)
    {
        if (!Eligible(id) || !Safe(front, cancel)) return false;
        // Microsoft supports Windows.Media.Ocr only with package identity.
        // Standalone builds use the two embedded Tesseract models instead.
        uint length = 0;
        const int InsufficientBuffer = 122;
        bool packaged = GetCurrentPackageFullName(ref length, 0) == InsufficientBuffer;
        if (!packaged && !OfflineOcr.Available) return VisibleDocument(front, cancel);
        if (!GetClientRect(front.Window, out var rect) || Size(rect.Right, rect.Bottom) is not { } size) return false;
        byte[]? pixels = Grab(front, rect.Right, rect.Bottom, size.Width, size.Height, cancel);
        if (pixels == null) return VisibleDocument(front, cancel);
        try
        {
            if (!front.IsCurrent || cancel.IsCancellationRequested) return false;
            if (packaged)
            {
                try { return await FromImageAsync(front, pixels, size.Width, size.Height, cancel); }
                catch (OperationCanceledException) { throw; }
                catch (Exception) { if (!Safe(front, cancel)) return false; }
            }
            if (OfflineOcr.Available)
                return OfflineOcr.IsStudy(pixels, size.Width, size.Height, () => front.IsCurrent, cancel);
            return VisibleDocument(front, cancel);
        }
        finally { CryptographicOperations.ZeroMemory(pixels); }
    }

    internal static int ReadingLimit(int consumed, bool visible, bool readOnly, bool hidden)
        => visible && readOnly && !hidden && consumed is >= 0 and < 4096 ? 4096 - consumed : 0;

    static bool VisibleDocument(DesktopForeground front, CancellationToken cancel)
    {
        // Never request DocumentRange, text selections, edit values or a
        // background document. Inspect only the focused document's viewport.
        var cursor = AutomationElement.FocusedElement;
        for (int depth = 0; cursor != null && depth < 10; depth++)
        {
            if (cancel.IsCancellationRequested || !front.IsCurrent) return false;
            var info = cursor.Current;
            if (info.ProcessId != front.Pid || info.IsOffscreen || info.IsPassword ||
                info.ControlType == ControlType.Edit || info.FrameworkId == "Chrome" ||
                info.ClassName.Contains("WebView", StringComparison.OrdinalIgnoreCase)) return false;
            if (info.ControlType == ControlType.Document &&
                cursor.TryGetCurrentPattern(TextPattern.Pattern, out var pattern) && pattern is TextPattern text)
            {
                int used = 0;
                var words = new List<string>();
                foreach (var range in text.GetVisibleRanges().Take(12))
                {
                    var visible = range.GetBoundingRectangles().Any(r => r.Width > 0 && r.Height > 0 && r.IntersectsWith(info.BoundingRectangle));
                    int limit = ReadingLimit(used, visible,
                        range.GetAttributeValue(TextPattern.IsReadOnlyAttribute) is true,
                        range.GetAttributeValue(TextPattern.IsHiddenAttribute) is not false);
                    if (limit == 0 || cancel.IsCancellationRequested || !front.IsCurrent) return false;
                    string part = range.GetText(limit);
                    if (part.Length > limit) return false;
                    words.Add(part);
                    used += part.Length + 1;
                    if (used >= 4096) break;
                }
                return !cancel.IsCancellationRequested && front.IsCurrent && StudyStore.IsStudyText(string.Join(" ", words));
            }
            if (info.NativeWindowHandle == front.Window) return false;
            cursor = TreeWalker.ControlViewWalker.GetParent(cursor);
        }
        return false;
    }

    static async Task<bool> FromImageAsync(DesktopForeground front, byte[] pixels, int width, int height, CancellationToken cancel)
    {
        using var writer = new DataWriter();
        writer.WriteBytes(pixels);
        using var image = SoftwareBitmap.CreateCopyFromBuffer(writer.DetachBuffer(), BitmapPixelFormat.Bgra8,
            width, height, BitmapAlphaMode.Ignore);
        // Use the machine's installed language packs only. Return no OCR data
        // to the application, including when recognition or a provider fails.
        var engines = new List<OcrEngine>();
        foreach (var code in new[] { "ko-KR", "en-US" })
        {
            var language = new Language(code);
            if (OcrEngine.IsLanguageSupported(language) && OcrEngine.TryCreateFromLanguage(language) is { } engine)
                engines.Add(engine);
        }
        if (engines.Count == 0 && OcrEngine.TryCreateFromUserProfileLanguages() is { } fallback) engines.Add(fallback);
        if (engines.Count == 0) throw new NotSupportedException();
        foreach (var engine in engines)
        {
            cancel.ThrowIfCancellationRequested();
            if (!front.IsCurrent) return false;
            var result = await engine.RecognizeAsync(image).AsTask(cancel);
            if (StudyStore.IsStudyText(result.Text)) return front.IsCurrent;
        }
        return false;
    }

    static byte[]? Grab(DesktopForeground front, int width, int height, int outputWidth, int outputHeight, CancellationToken cancel)
    {
        using var window = new Bitmap(width, height, PixelFormat.Format32bppRgb);
        if (cancel.IsCancellationRequested || !front.IsCurrent) return null;
        using (var graphics = Graphics.FromImage(window))
        {
            nint dc = graphics.GetHdc();
            try
            {
                const uint ClientOnly = 1;
                if (!PrintWindow(front.Window, dc, ClientOnly)) return null;
            }
            finally { graphics.ReleaseHdc(dc); }
        }
        if (cancel.IsCancellationRequested || !front.IsCurrent) return null;
        using var scaled = new Bitmap(outputWidth, outputHeight, PixelFormat.Format32bppArgb);
        using (var target = Graphics.FromImage(scaled))
        {
            target.InterpolationMode = InterpolationMode.HighQualityBilinear;
            target.DrawImage(window, 0, 0, outputWidth, outputHeight);
        }
        var bytes = new byte[outputWidth * outputHeight * 4];
        try
        {
            var data = scaled.LockBits(new Rectangle(0, 0, outputWidth, outputHeight), ImageLockMode.ReadOnly, PixelFormat.Format32bppArgb);
            try
            {
                for (int i = 0; i < outputHeight; i++)
                    Marshal.Copy(data.Scan0 + i * data.Stride, bytes, outputWidth * 4 * i, outputWidth * 4);
            }
            finally { scaled.UnlockBits(data); }
            return bytes;
        }
        catch { CryptographicOperations.ZeroMemory(bytes); throw; }
    }

    [StructLayout(LayoutKind.Sequential)] struct Rect { public int Left, Top, Right, Bottom; }
    [DllImport("kernel32", ExactSpelling = true)] static extern int GetCurrentPackageFullName(ref uint length, nint name);
    [DllImport("user32")] static extern bool GetClientRect(nint hwnd, out Rect rectangle);
    [DllImport("user32")] static extern bool GetWindowDisplayAffinity(nint hwnd, out uint affinity);
    [DllImport("user32")] static extern bool PrintWindow(nint hwnd, nint dc, uint flags);
}
