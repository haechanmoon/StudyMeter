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

    internal static (int Width,int Height)? Size(int width,int height)
    {
        if (width < 160 || height < 160 || width > 5120 || height > 5120 || (long)width*height > 12_000_000) return null;
        double factor = Math.Min(1d,1280d / Math.Max(width,height));
        return ((int)(width*factor),(int)(height*factor));
    }

    static bool Safe(DesktopForeground front, CancellationToken cancel)
    {
        if (cancel.IsCancellationRequested || !front.IsCurrent) return false;
        if (GetWindowDisplayAffinity(front.Window, out uint protection) && protection != 0) return false;
        var control = AutomationElement.FocusedElement;
        if (control is null || control.Current.ProcessId != front.Pid || control.Current.IsPassword) return false;
        var root = AutomationElement.FromHandle(front.Window);
        if (root is null || root.Current.ProcessId != front.Pid || WindowProbe.PrivateCaption(root.Current.Name)) return false;
        if (root.FindFirst(TreeScope.Descendants, new PropertyCondition(AutomationElement.IsPasswordProperty, true)) != null)
            return false;
        return !cancel.IsCancellationRequested && front.IsCurrent;
    }

    public static async Task<bool> RecognizesAsync(DesktopForeground front, string id, CancellationToken cancel)
    {
        if (!Eligible(id) || !Safe(front,cancel)) return false;
        if (!GetClientRect(front.Window, out var rect) || Size(rect.Right,rect.Bottom) is not { } size) return false;
        using var image = Grab(front,rect.Right,rect.Bottom,size.Width,size.Height,cancel);
        if (image is null || !front.IsCurrent) return false;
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

    static SoftwareBitmap? Grab(DesktopForeground front,int width,int height,int outputWidth,int outputHeight,CancellationToken cancel)
    {
        using var window = new Bitmap(width,height,PixelFormat.Format32bppRgb);
        if (cancel.IsCancellationRequested || !front.IsCurrent) return null;
        using (var graphics = Graphics.FromImage(window))
        {
            nint dc = graphics.GetHdc();
            try
            {
                const uint ClientOnly = 1;
                if (!PrintWindow(front.Window,dc,ClientOnly)) return null;
            }
            finally { graphics.ReleaseHdc(dc); }
        }
        if (cancel.IsCancellationRequested || !front.IsCurrent) return null;
        using var scaled = new Bitmap(outputWidth,outputHeight,PixelFormat.Format32bppArgb);
        using (var target = Graphics.FromImage(scaled))
        {
            target.InterpolationMode = InterpolationMode.HighQualityBilinear;
            target.DrawImage(window,0,0,outputWidth,outputHeight);
        }
        var bytes = new byte[outputWidth*outputHeight*4];
        try
        {
            var data = scaled.LockBits(new Rectangle(0,0,outputWidth,outputHeight),ImageLockMode.ReadOnly,PixelFormat.Format32bppArgb);
            try
            {
                for (int i=0;i<outputHeight;i++)
                    Marshal.Copy(data.Scan0+i*data.Stride,bytes,outputWidth*4*i,outputWidth*4);
            }
            finally { scaled.UnlockBits(data); }
            using var writer = new DataWriter();
            writer.WriteBytes(bytes);
            return SoftwareBitmap.CreateCopyFromBuffer(writer.DetachBuffer(), BitmapPixelFormat.Bgra8,
                outputWidth,outputHeight,BitmapAlphaMode.Ignore);
        }
        finally { CryptographicOperations.ZeroMemory(bytes); }
    }

    [StructLayout(LayoutKind.Sequential)] struct Rect { public int Left,Top,Right,Bottom; }
    [DllImport("user32")] static extern bool GetClientRect(nint hwnd, out Rect rectangle);
    [DllImport("user32")] static extern bool GetWindowDisplayAffinity(nint hwnd, out uint affinity);
    [DllImport("user32")] static extern bool PrintWindow(nint hwnd,nint dc,uint flags);
}
