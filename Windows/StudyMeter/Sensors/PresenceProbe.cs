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
    internal readonly record struct Result(bool? Present, string Status);

    public static async Task<IReadOnlyList<StudyCamera>> ListAsync(CancellationToken cancel)
    {
        var devices = await DeviceInformation.FindAllAsync(DeviceClass.VideoCapture).AsTask(cancel);
        return devices.Where(d => d.IsEnabled).Select(d => new StudyCamera(d.Id, d.Name)).ToArray();
    }

    // Start MediaCapture on the UI thread to allow the system privacy prompt.
    // Never open the microphone. A manual connection check never supplies a
    // measurement or updates the automatic last-seen time.
    internal static async Task<Result> CheckAsync(string? deviceId, Func<bool> allowed, CancellationToken stop)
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
                if (!FaceDetector.IsSupported) return new(null, "이 PC에서 얼굴 감지를 지원하지 않아요.");
                var available = await ListAsync(cancel);
                // Don't silently switch to another camera when a chosen USB device is gone.
                var device = string.IsNullOrEmpty(deviceId) ? available.FirstOrDefault() :
                    available.FirstOrDefault(d => d.Id == deviceId);
                if (device == null) return new(null, "카메라 연결과 선택한 장치를 확인해 주세요.");
                if (!allowed()) throw new OperationCanceledException();
                bool present = await ProbeAsync(device.Id, allowed, attempt != 0, cancel);
                return new(present, attempt == 0 ? "연결 정상" : "재연결 성공");
            }
            catch (UnauthorizedAccessException) { return new(null, "Windows 설정에서 데스크톱 앱의 카메라 사용을 허용해 주세요."); }
            catch (OperationCanceledException) when (stop.IsCancellationRequested || !allowed()) { throw; }
            catch (Exception) when (attempt == 0) { await Task.Delay(500, stop); }
            catch (Exception) { return new(null, "카메라 연결을 확인하고 다시 테스트해 주세요."); }
        }
        return new(null, "카메라 연결을 확인해 주세요.");
    }

    static async Task<bool> ProbeAsync(string deviceId, Func<bool> allowed, bool retry, CancellationToken cancel)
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
        var detector = await FaceDetector.CreateAsync().AsTask(cancel);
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
            // reliable absence signal. Return only the yes/no result.
            for (int n = 0; n < 3; n++)
            {
                await Task.Delay(n == 0 ? 300 : 100, cancel);
                if (!allowed()) throw new OperationCanceledException();
                using var grey = await NextFrameAsync(reader, cancel);
                if (!allowed()) throw new OperationCanceledException();
                var faces = await detector.DetectFacesAsync(grey).AsTask(cancel);
                if (faces.Count != 0) return true;
            }
            return false;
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
                var grey = SoftwareBitmap.Convert(bitmap, BitmapPixelFormat.Gray8);
                if (!received.TrySetResult(grey)) grey.Dispose();
            }
            catch (Exception error) { received.TrySetException(error); }
        }
        reader.FrameArrived += Arrived;
        try { return await received.Task; }
        finally { reader.FrameArrived -= Arrived; }
    }
}
