using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace StudyMeter;

// No CLI, temp image, model download or system install. Trained data is
// embedded in the executable and passed directly to the LSTM engine.
internal static class OfflineOcr
{
    const string Library = "tesseract55.dll";
    const DllImportSearchPath Search = DllImportSearchPath.AssemblyDirectory | DllImportSearchPath.System32 |
        DllImportSearchPath.UseDllDirectoryForDependencies;
    static readonly Lazy<bool> installed = new(() =>
    {
        try { return TessVersion() != 0; }
        catch (Exception e) when (e is DllNotFoundException or EntryPointNotFoundException or BadImageFormatException)
        { return false; }
    });
    internal static bool Available => installed.Value;
    internal const string FallbackMessage = "Windows OCR 구성 요소를 사용할 수 없어 읽기 전용 문서만 확인해요. Visual C++ 런타임이 필요할 수 있어요.";

    internal static bool IsStudy(byte[] bgra, int width, int height, Func<bool> active, CancellationToken cancel)
    {
        foreach (string language in new[] { "kor", "eng" })
        {
            cancel.ThrowIfCancellationRequested();
            if (!active()) return false;
            string recognized = Read(bgra, width, height, language, false, cancel);
            if (StudyStore.IsStudyText(recognized)) return !cancel.IsCancellationRequested && active();
        }
        return false;
    }

    static string Read(byte[] bgra, int width, int height, string language, bool test, CancellationToken cancel)
    {
        if (width < 1 || height < 1 || bgra.Length != checked(width * height * 4)) throw new ArgumentException();
        using var stream = typeof(OfflineOcr).Assembly.GetManifestResourceStream("StudyMeter.Ocr." + language)
            ?? throw new InvalidDataException("Missing offline OCR model");
        var model = new byte[checked((int)stream.Length)];
        stream.ReadExactly(model);
        var gray = new byte[checked(width * height)];
        nint api = 0, text = 0, monitor = 0;
        try
        {
            for (int i = 0, p = 0; i < gray.Length; i++, p += 4)
                gray[i] = (byte)((bgra[p] * 29 + bgra[p + 1] * 150 + bgra[p + 2] * 77) >> 8);
            cancel.ThrowIfCancellationRequested();
            api = TessBaseAPICreate();
            // OEM_LSTM_ONLY. No paths are passed to the native API.
            if (api == 0 || TessBaseAPIInit5(api, model, model.Length, language, 1, 0, 0, 0, 0, 0, 0) != 0)
                throw new InvalidDataException("Cannot initialize offline OCR");
            cancel.ThrowIfCancellationRequested();
            TessBaseAPISetPageSegMode(api, test ? 7 : 11);
            TessBaseAPISetImage(api, gray, width, height, 1, width);
            TessBaseAPISetSourceResolution(api, 140);
            monitor = TessMonitorCreate();
            if (monitor == 0) throw new InvalidOperationException();
            TessMonitorSetDeadlineMSecs(monitor, test ? 10000 : 2200);
            int status = TessBaseAPIRecognize(api, monitor);
            if (status != 0) return "";
            cancel.ThrowIfCancellationRequested();
            text = TessBaseAPIGetUTF8Text(api);
            return text == 0 ? "" : Marshal.PtrToStringUTF8(text) ?? "";
        }
        finally
        {
            if (text != 0) TessDeleteText(text);
            if (monitor != 0) TessMonitorDelete(monitor);
            if (api != 0) TessBaseAPIDelete(api);
            CryptographicOperations.ZeroMemory(gray);
        }
    }

    // CI runs this from the single-file executable, with the bundled
    // Pretendard font. The test never queries an actual window or camera.
    internal static void Verify()
    {
        if (!Available) throw new InvalidOperationException("Offline OCR native runtime unavailable.");
        foreach (var (language, phrase, expected) in new[] { ("eng", "DATABASE NETWORK", "DATABASE"), ("kor", "데이터베이스 네트워크", "데이터베이스") })
        {
            var text = new FormattedText(phrase, UI.Korean, FlowDirection.LeftToRight,
                new Typeface(UI.Face, FontStyles.Normal, FontWeights.Normal, FontStretches.Normal), 52, Brushes.Black, 1);
            int w = (int)Math.Ceiling(text.Width) + 64, h = (int)Math.Ceiling(text.Height) + 52;
            var visual = new DrawingVisual();
            using (var dc = visual.RenderOpen())
            {
                dc.DrawRectangle(Brushes.White, null, new Rect(0, 0, w, h));
                dc.DrawText(text, new Point(32, 26));
            }
            var bitmap = new RenderTargetBitmap(w, h, 96, 96, PixelFormats.Pbgra32);
            bitmap.Render(visual);
            var pixels = new byte[w * h * 4];
            bitmap.CopyPixels(pixels, w * 4, 0);
            string output = Read(pixels, w, h, language, true, CancellationToken.None);
            if (!string.Concat(output.Where(c => !char.IsWhiteSpace(c))).Contains(expected, StringComparison.OrdinalIgnoreCase))
                throw new InvalidOperationException("Synthetic OCR test failed: " + language + " / " + output);
        }
    }

    [DefaultDllImportSearchPaths(Search), DllImport(Library)] static extern nint TessVersion();
    [DefaultDllImportSearchPaths(Search), DllImport(Library)] static extern nint TessBaseAPICreate();
    [DefaultDllImportSearchPaths(Search), DllImport(Library)]
    static extern int TessBaseAPIInit5(nint api, byte[] data, int length,
        [MarshalAs(UnmanagedType.LPUTF8Str)] string language, int mode, nint configs, int configCount, nint names, nint values, nuint size, int debug);
    [DefaultDllImportSearchPaths(Search), DllImport(Library)] static extern void TessBaseAPISetPageSegMode(nint api, int mode);
    [DefaultDllImportSearchPaths(Search), DllImport(Library)] static extern void TessBaseAPISetImage(nint api, byte[] pixels, int width, int height, int channels, int stride);
    [DefaultDllImportSearchPaths(Search), DllImport(Library)] static extern void TessBaseAPISetSourceResolution(nint api, int dpi);
    [DefaultDllImportSearchPaths(Search), DllImport(Library)] static extern nint TessMonitorCreate();
    [DefaultDllImportSearchPaths(Search), DllImport(Library)] static extern void TessMonitorSetDeadlineMSecs(nint monitor, int millis);
    [DefaultDllImportSearchPaths(Search), DllImport(Library)] static extern int TessBaseAPIRecognize(nint api, nint monitor);
    [DefaultDllImportSearchPaths(Search), DllImport(Library)] static extern nint TessBaseAPIGetUTF8Text(nint api);
    [DefaultDllImportSearchPaths(Search), DllImport(Library)] static extern void TessDeleteText(nint text);
    [DefaultDllImportSearchPaths(Search), DllImport(Library)] static extern void TessMonitorDelete(nint monitor);
    [DefaultDllImportSearchPaths(Search), DllImport(Library)] static extern void TessBaseAPIDelete(nint api);
}
