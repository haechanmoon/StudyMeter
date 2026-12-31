using System.Windows;
using System.Windows.Threading;

namespace StudyMeter;

/// All state and callbacks belong to the window dispatcher. Time is recorded
/// elsewhere. No raw OCR, screenshots, camera frames or URLs leave these probes.
public sealed class StudySensors : IDisposable
{
    readonly DispatcherTimer timer;
    readonly DesktopState desktop;
    readonly SemaphoreSlim cameraGate = new(1);
    CancellationTokenSource windowScope = new();
    CancellationTokenSource? cameraScope;
    DesktopForeground foreground;
    Task? browserProbe, browserProvider, chatProvider, ocrProbe;
    long lastSample, lastCamera, lastOcr, generation, waitingForPage;
    int browserErrors, sampleInterval = 2000;
    bool? present;
    bool running, disposed, cameraEnabled, ocrEnabled, manualCamera, recognized;
    string? cameraId, cameraWarning, ocrWarning;
    string app = "", appId = "";
    WindowProbe.Page page = WindowProbe.Page.Unknown;
    bool lecture;

    public event Action<StudySample?>? Changed;
    internal bool DesktopSuspended => desktop.Pause.Suspended;
    public Func<string, string, bool>? ShouldOcr { get; set; }
    public Func<string, bool>? AllowChatTitle { get; set; }
    public string? CameraStatus { get; private set; }
    public DateTimeOffset? CameraCheckedAt { get; private set; }
    public string? Warning => cameraWarning ?? (browserErrors >= 3 ? "브라우저의 주소 표시줄을 확인할 수 없어요." : ocrWarning);
    public bool CameraEnabled
    {
        get => cameraEnabled;
        set { if (cameraEnabled == value) return; cameraEnabled = value; ResetCamera(); }
    }
    public string? CameraId
    {
        get => cameraId;
        set { if (cameraId == value) return; cameraId = value; ResetCamera(); }
    }
    public bool OcrEnabled
    {
        get => ocrEnabled;
        set
        {
            if (ocrEnabled == value) return;
            ocrEnabled = value;
            ocrWarning = null;
            if (running) ResetWindow();
        }
    }

    public StudySensors(Window window)
    {
        desktop = new DesktopState(window, SystemChanged);
        timer = new DispatcherTimer(DispatcherPriority.Background, window.Dispatcher)
        { Interval = TimeSpan.FromMilliseconds(200) };
        timer.Tick += Tick;
    }

    public void Start()
    {
        if (running || disposed) return;
        running = true;
        timer.Start();
        Inspect();
    }

    public void Stop()
    {
        if (disposed) return;
        bool enabled = running;
        running = false;
        timer.Stop();
        ResetWindow();
        CancelCamera();
        if (enabled) Changed?.Invoke(null);
    }

    public void Dispose()
    {
        if (disposed) return;
        Stop();
        disposed = true;
        timer.Tick -= Tick;
        windowScope.Dispose();
        desktop.Dispose();
    }

    void SystemChanged()
    {
        if (disposed) return;
        if (desktop.Pause.Suspended)
        {
            ResetWindow();
            CancelCamera();
            if (running) Changed?.Invoke(null);
        }
        else if (running) Inspect();
    }

    void CancelCamera()
    {
        cameraScope?.Cancel();
        cameraScope = null;
        manualCamera = false;
        present = null;
        lastCamera = 0;
    }

    void ResetCamera()
    {
        CancelCamera();
        CameraStatus = cameraWarning = null;
        CameraCheckedAt = null;
        lastSample = 0;
    }

    public async Task<IReadOnlyList<StudyCamera>> CamerasAsync()
    {
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(5));
        try { return await PresenceProbe.ListAsync(timeout.Token); }
        catch (Exception) { return Array.Empty<StudyCamera>(); }
    }

    public Task<string> TestCameraAsync() => CameraAsync(true);
    public void CancelCameraTest() { if (manualCamera) cameraScope?.Cancel(); }

    async Task<string> CameraAsync(bool manual)
    {
        const string interrupted = "카메라 확인이 중단됐어요.";
        if (disposed || !cameraEnabled || !desktop.Accessible || (!running && !manual)) return interrupted;
        if (cameraScope != null)
        {
            if (!manual || manualCamera) return "카메라 확인 중";
            cameraScope.Cancel();
        }
        using var scope = new CancellationTokenSource();
        cameraScope = scope;
        manualCamera = manual;
        bool Allowed() => !scope.IsCancellationRequested && !disposed && cameraEnabled && desktop.Accessible &&
            (manual || running && DesktopForeground.IdleSeconds() >= 60 && DesktopForeground.Current.Pid != 0);
        try
        {
            await cameraGate.WaitAsync(scope.Token);
            PresenceProbe.Result result;
            try { result = await PresenceProbe.CheckAsync(cameraId, Allowed, scope.Token); }
            finally { cameraGate.Release(); }
            if (!Allowed() || cameraScope != scope) return interrupted;
            CameraCheckedAt = DateTimeOffset.Now;
            CameraStatus = result.Status;
            cameraWarning = result.Present is null ? result.Status : null;
            if (!manual)
            {
                present = result.Present;
                lastSample = 0;
            }
            return result.Status;
        }
        catch (OperationCanceledException) { return interrupted; }
        finally
        {
            if (cameraScope == scope) { cameraScope = null; manualCamera = false; }
        }
    }

    void ResetWindow()
    {
        generation++;
        windowScope.Cancel();
        windowScope.Dispose();
        windowScope = new CancellationTokenSource();
        foreground = default;
        lastSample = waitingForPage = 0;
        sampleInterval = 2000;
        page = WindowProbe.Page.Unknown;
        recognized = lecture = false;
        browserErrors = 0;
        app = appId = "";
    }

    void Tick(object? _, EventArgs __) => Inspect();

    // Fast path polls only the active HWND. Browser checks normally run every
    // two seconds, with one early retry on tab changes. OCR runs once a minute.
    void Inspect()
    {
        if (disposed || !running || desktop.Pause.Suspended) return;
        var now = Environment.TickCount64;
        var front = DesktopForeground.Current;
        bool switched = front != foreground;
        // A quick switch from one study app to another should neither reset
        // the current run nor publish a spurious offline/online transition.
        // Allow two short dispatcher ticks, never a whole hung browser call.
        if (!switched && waitingForPage != 0 && now - waitingForPage >= 400)
        {
            waitingForPage = 0;
            Changed?.Invoke(null);
        }
        if (!switched && lastSample != 0 && now - lastSample < sampleInterval) return;
        if (!desktop.Accessible) front = default;
        switched = front != foreground;
        if (switched)
        {
            ResetWindow();
            foreground = front;
            if (front.Pid != 0)
            {
                appId = front.AppId();
                app = WindowProbe.Name(appId);
            }
        }
        lastSample = now;
        sampleInterval = 2000;
        if (app.Length == 0 || front.Pid == 0)
        {
            if (!manualCamera && (cameraScope != null || present.HasValue)) CancelCamera();
            Changed?.Invoke(null);
            return;
        }

        double idle = DesktopForeground.IdleSeconds();
        if (idle < 60)
        {
            if (!manualCamera && (cameraScope != null || present.HasValue)) CancelCamera();
            present = null;
        }
        else if (cameraEnabled && cameraScope == null && (lastCamera == 0 || now - lastCamera >= 60000))
        {
            lastCamera = now;
            _ = CameraAsync(false);
        }

        bool away = present != true && idle >= (present == false ? 60 : 180);
        bool browser = appId is "chrome" or "msedge";
        if (away && (cameraEnabled || !browser))
        {
            recognized = lecture = false;
            page = WindowProbe.Page.Unknown;
            Publish();
            return;
        }
        if (browser || appId == "chatgpt")
        {
            if (switched) waitingForPage = now;
            var provider = browser ? browserProvider : chatProvider;
            if (browserProbe is not { IsCompleted: false } && provider is not { IsCompleted: false })
                browserProbe = ReadAsync(front, appId, generation, idle, windowScope.Token);
            else if (waitingForPage != 0)
                lastSample = 0; // Previous window is still releasing its UIA provider.
            else
            {
                page = WindowProbe.Page.NoAccess;
                lecture = false;
                if (browser) browserErrors++;
                Publish();
            }
            return;
        }
        bool scan = !away && ocrEnabled && ForegroundOcr.Eligible(appId) && ShouldOcr?.Invoke(app, appId) == true;
        if (!scan) recognized = false;
        Publish();
        if (scan && (ocrProbe == null || ocrProbe.IsCompleted) && (lastOcr == 0 || now - lastOcr >= 60000))
        {
            lastOcr = now;
            ocrProbe = ScanAsync(front, appId, generation, windowScope.Token);
        }
    }

    bool Active(long epoch, DesktopForeground front) =>
        running && !disposed && epoch == generation && !desktop.Pause.Suspended && front.IsCurrent;

    async Task ReadAsync(DesktopForeground front, string id, long epoch, double idle, CancellationToken stop)
    {
        WindowProbe.Page read;
        bool video = false;
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(stop);
        timeout.CancelAfter(1700);
        try
        {
            // Cancellation cannot interrupt an in-flight UIA COM call. Limit
            // both the wait and the number of outstanding provider threads.
            // A wedged ChatGPT provider must not disable browser detection.
            var token = timeout.Token;
            var provider = Task.Run(() =>
            {
                try
                {
                    return id == "chatgpt"
                        ? new WindowProbe.Page("", WindowProbe.ChatAppTitle(front, token))
                        : WindowProbe.ReadPage(front, token);
                }
                catch (Exception) { return WindowProbe.Page.NoAccess; }
            }, token);
            if (id == "chatgpt") chatProvider = provider;
            else browserProvider = provider;
            read = await provider.WaitAsync(token);
            token.ThrowIfCancellationRequested();
            if (id != "chatgpt" && !cameraEnabled && idle >= 180 && WindowProbe.Academy(read.Domain))
            {
                try { video = await WindowProbe.LecturePlayingAsync(id, timeout.Token); }
                catch (Exception) { video = false; }
            }
        }
        catch (Exception) { read = WindowProbe.Page.NoAccess; }
        if (!Active(epoch, front)) return;
        waitingForPage = 0;
        browserErrors = read.Failed && id != "chatgpt" ? browserErrors + 1 : 0;
        if (id is "chrome" or "msedge") sampleInterval = read.NextCheckMs(page);
        page = read;
        lecture = video;
        Publish();
    }

    async Task ScanAsync(DesktopForeground front, string id, long epoch, CancellationToken stop)
    {
        using var limit = CancellationTokenSource.CreateLinkedTokenSource(stop);
        limit.CancelAfter(TimeSpan.FromSeconds(6));
        bool found;
        try { found = await Task.Run(() => ForegroundOcr.RecognizesAsync(front, id, limit.Token), limit.Token); }
        catch (OperationCanceledException) { return; }
        catch (Exception)
        {
            if (Active(epoch, front))
            {
                recognized = false;
                ocrWarning = "Windows의 텍스트 인식 언어와 지원 여부를 확인해 주세요.";
            }
            return;
        }
        if (!Active(epoch, front) || !ocrEnabled || limit.IsCancellationRequested) return;
        ocrWarning = OfflineOcr.Available ? null : OfflineOcr.FallbackMessage;
        recognized = found && ShouldOcr?.Invoke(app, appId) == true;
        Publish();
    }

    void Publish()
    {
        if (!running || disposed || desktop.Pause.Suspended || !foreground.IsCurrent) return;
        double idle = DesktopForeground.IdleSeconds();
        bool away = present != true && idle >= (present == false ? 60 : 180);
        string? title = !away && page.Title != null && (appId == "chatgpt" || AllowChatTitle?.Invoke(page.Domain) != false)
            ? page.Title : null;
        Changed?.Invoke(new StudySample(app, page.Domain, title, idle, present, lecture && !cameraEnabled, cameraEnabled,
            !away && recognized, appId));
    }
}
