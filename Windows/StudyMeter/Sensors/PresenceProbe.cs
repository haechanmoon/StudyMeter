using System.Runtime.InteropServices.WindowsRuntime;
using Windows.Devices.Enumeration;
using Windows.Graphics.Imaging;
using Windows.Media.Capture;
using Windows.Media.Capture.Frames;
using Windows.Media.FaceAnalysis;
using Windows.Media.MediaProperties;

namespace StudyMeter;

public sealed record StudyCamera(string Id, string Name);

internal static class PresenceProbe
{
    internal readonly record struct Result(bool? Present, string Status, string? Source = null);
    internal static bool CheckUpperBodyModel() => UpperBodyDetector.Check();

    public static async Task<IReadOnlyList<StudyCamera>> ListAsync(CancellationToken cancel)
    {
        var devices = await DeviceInformation.FindAllAsync(DeviceClass.VideoCapture).AsTask(cancel);
        return devices.Where(d => d.IsEnabled).Select(d => new StudyCamera(d.Id, d.Name)).ToArray();
    }

    // Start MediaCapture on the UI thread to allow the system privacy prompt.
    // Never open the microphone. A manual connection check never supplies a
    // measurement or updates the automatic last-seen time.
    internal static async Task<Result> CheckAsync(string? deviceId, Func<bool> allowed, CancellationToken stop,
        bool requireTorsoTest = false)
    {
        for (int attempt = 0; attempt < 2; attempt++)
        {
            stop.ThrowIfCancellationRequested();
            if (!allowed()) throw new OperationCanceledException();
            try
            {
                using var limit = CancellationTokenSource.CreateLinkedTokenSource(stop);
                limit.CancelAfter(TimeSpan.FromSeconds(6));
                var cancel = limit.Token;
                var available = await ListAsync(cancel);
                // Don't silently switch to another camera when a chosen USB device is gone.
                var device = string.IsNullOrEmpty(deviceId) ? available.FirstOrDefault() :
                    available.FirstOrDefault(d => d.Id == deviceId);
                if (device == null) return new(null, "카메라 연결과 선택한 장치를 확인해 주세요.");
                if (!allowed()) throw new OperationCanceledException();
                return await ProbeAsync(device.Id, allowed, attempt != 0, cancel, requireTorsoTest);
            }
            catch (UnauthorizedAccessException) { return new(null, "Windows 설정에서 데스크톱 앱의 카메라 사용을 허용해 주세요."); }
            catch (OperationCanceledException) when (stop.IsCancellationRequested || !allowed()) { throw; }
            catch (Exception) when (attempt == 0) { await Task.Delay(500, stop); }
            catch (Exception) { return new(null, "카메라 연결을 확인하고 다시 테스트해 주세요."); }
        }
        return new(null, "카메라 연결을 확인해 주세요.");
    }

    // No model input is needed when Windows already found a face.
    readonly record struct Sample(bool FaceChecked, float[]? BodyInput);

    static async Task<Result> ProbeAsync(string deviceId, Func<bool> allowed, bool retry, CancellationToken cancel, bool requireTorsoTest)
    {
        var sample = await CaptureAsync(deviceId, allowed, retry, cancel, requireTorsoTest);
        // The reader and camera are both closed before starting inference.
        try
        {
            cancel.ThrowIfCancellationRequested();
            if (!allowed()) throw new OperationCanceledException();
            if (sample.BodyInput == null) return new(true, "얼굴을 확인했어요.", "face");
            bool present;
            try
            {
                present = await Task.Run(() => UpperBodyDetector.Detect(sample.BodyInput, cancel), cancel);
            }
            catch (Exception) when (!cancel.IsCancellationRequested)
            {
                // If the native runtime is unavailable, retain the old face-only behavior.
                return sample.FaceChecked
                    ? new(false, "얼굴 감지만 작동해요. 상반신 감지를 위해 Visual C++ 런타임을 확인해 주세요.")
                    : new(null, "이 PC에서 얼굴과 상반신 감지를 시작하지 못했어요.");
            }
            cancel.ThrowIfCancellationRequested();
            if (!allowed()) throw new OperationCanceledException();
            if (present) return new(true, "상반신을 확인했어요.", "torso");
            return sample.FaceChecked ? new(false, "카메라에 사람이 보이지 않아요.", "empty")
                : new(false, "상반신 감지만 작동해요. 상반신이 보이지 않아요.");
        }
        finally
        {
            if (sample.BodyInput != null) Array.Clear(sample.BodyInput);
        }
    }

    static async Task<Sample> CaptureAsync(string deviceId, Func<bool> allowed, bool retry, CancellationToken cancel, bool requireTorsoTest)
    {
        cancel.ThrowIfCancellationRequested();
        using var capture = new MediaCapture();
        await capture.InitializeAsync(new MediaCaptureInitializationSettings
        {
            VideoDeviceId = deviceId,
            StreamingCaptureMode = StreamingCaptureMode.Video,
            SharingMode = MediaCaptureSharingMode.SharedReadOnly,
            MemoryPreference = MediaCaptureMemoryPreference.Cpu
        }).AsTask(cancel);
        cancel.ThrowIfCancellationRequested();
        if (!allowed()) throw new OperationCanceledException();
        var color = capture.FrameSources.Values.Where(f => f.Info.SourceKind == MediaFrameSourceKind.Color)
            .OrderByDescending(f => f.Info.MediaStreamType == MediaStreamType.VideoPreview).FirstOrDefault();
        if (color == null) throw new InvalidOperationException();
        FaceDetector? detector = null;
        try
        {
            if (FaceDetector.IsSupported) detector = await FaceDetector.CreateAsync().AsTask(cancel);
        }
        catch (Exception) when (!cancel.IsCancellationRequested) { /* Body detection can run independently. */ }
        using var reader = retry
            ? await capture.CreateFrameReaderAsync(color, MediaEncodingSubtypes.Argb32, new BitmapSize { Width = 480, Height = 360 }).AsTask(cancel)
            : await capture.CreateFrameReaderAsync(color, MediaEncodingSubtypes.Argb32).AsTask(cancel);
        reader.AcquisitionMode = MediaFrameReaderAcquisitionMode.Realtime;
        if (!allowed()) throw new OperationCanceledException();
        if (await reader.StartAsync().AsTask(cancel) != MediaFrameReaderStartStatus.Success)
            throw new InvalidOperationException();
        try
        {
            // Give auto exposure a moment. A dark first frame alone is not a
            // reliable absence signal. Only the final frame of a face miss
            // needs an RGB sample for the second detector.
            for (int n = 0; n < 3; n++)
            {
                await Task.Delay(n == 0 ? 300 : 100, cancel);
                if (!allowed()) throw new OperationCanceledException();
                using var bitmap = await NextFrameAsync(reader, cancel);
                if (!allowed()) throw new OperationCanceledException();
                if (detector != null)
                {
                    try
                    {
                        using var grey = SoftwareBitmap.Convert(bitmap, BitmapPixelFormat.Gray8);
                        var faces = await detector.DetectFacesAsync(grey).AsTask(cancel);
                        // The guided torso check must exercise the second detector
                        // even if the learner's face stays in the frame.
                        if (!requireTorsoTest && faces.Count != 0) return new(true, null);
                    }
                    catch (Exception) when (!cancel.IsCancellationRequested) { detector = null; }
                }
                if (n < 2) continue;
                cancel.ThrowIfCancellationRequested();
                if (!allowed()) throw new OperationCanceledException();
                int width = bitmap.PixelWidth, height = bitmap.PixelHeight;
                // Retry using the bounded 480x360 reader on oversized inputs.
                if (width > 4096 || height > 4096 || width * height > 4096 * 2160)
                    throw new InvalidOperationException();
                var pixels = new byte[checked(width * height * 4)];
                try
                {
                    bitmap.CopyToBuffer(pixels.AsBuffer());
                    return new(detector != null, UpperBodyDetector.Prepare(pixels, width, height));
                }
                finally { Array.Clear(pixels); }
            }
            throw new InvalidOperationException();
        }
        finally
        {
            // Close promptly on cancellation and unplug. Teardown must not
            // keep a second capture device alive indefinitely.
            try { await reader.StopAsync().AsTask().WaitAsync(TimeSpan.FromMilliseconds(750)); }
            catch (Exception) { /* Dispose also closes the reader. */ }
        }
    }

    // Read a fresh frame inside FrameArrived. A pending callback may race
    // cancellation or another frame, so only the winner transfers ownership.
    static async Task<SoftwareBitmap> NextFrameAsync(MediaFrameReader reader, CancellationToken cancel)
    {
        var received = new TaskCompletionSource<SoftwareBitmap>(TaskCreationOptions.RunContinuationsAsynchronously);
        using var cancelled = cancel.Register(() => received.TrySetCanceled(cancel));
        void Arrived(MediaFrameReader source, MediaFrameArrivedEventArgs _)
        {
            if (received.Task.IsCompleted) return;
            try
            {
                using var frame = source.TryAcquireLatestFrame();
                using var bitmap = frame?.VideoMediaFrame?.SoftwareBitmap;
                if (bitmap == null || received.Task.IsCompleted) return;
                var copy = bitmap.BitmapPixelFormat == BitmapPixelFormat.Bgra8
                    ? SoftwareBitmap.Copy(bitmap) : SoftwareBitmap.Convert(bitmap, BitmapPixelFormat.Bgra8);
                if (!received.TrySetResult(copy)) copy.Dispose();
            }
            catch (Exception error) { received.TrySetException(error); }
        }
        reader.FrameArrived += Arrived;
        try { return await received.Task; }
        finally { reader.FrameArrived -= Arrived; }
    }
}
