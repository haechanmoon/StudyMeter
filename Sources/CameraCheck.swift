import AVFoundation
import Vision

/// A successful stream can show an empty chair. Only a full Vision check
/// may produce .empty; a broken feed must never count as an empty chair.
enum CameraOutcome: Equatable, Sendable {
    case person, empty, permission, missing, startup, noVideo, stalled, analysis, cancelled

    var presence: Presence {
        switch self {
        case .person: return .present
        case .empty: return .absent
        default: return .unknown
        }
    }

    var retryable: Bool {
        switch self {
        case .noVideo, .stalled, .startup, .analysis: return true
        default: return false
        }
    }
}

struct CameraCheck: Equatable, Sendable {
    let outcome: CameraOutcome
    let retried: Bool

    var successful: Bool { outcome == .person || outcome == .empty }
    var message: String {
        let connection = retried ? "재연결 성공" : "연결 정상"
        switch outcome {
        case .person: return "\(connection) · 사람이 보여요."
        case .empty: return "\(connection) · 사람이 보이지 않아요."
        case .permission: return "시스템 설정에서 카메라를 허용해 주세요."
        case .missing: return "선택한 카메라를 찾을 수 없어요. 연결을 확인해 주세요."
        case .startup: return "카메라를 열지 못했어요. 사용 중인 다른 앱을 닫아 보세요."
        case .noVideo: return "영상이 들어오지 않아요. 카메라를 다시 연결하거나 다른 카메라를 선택해 보세요."
        case .stalled: return "영상이 끊겼어요. 카메라 연결을 확인해 주세요."
        case .analysis: return "영상은 들어오지만 사람을 확인할 수 없어요. 다시 테스트해 주세요."
        case .cancelled: return "확인을 중단했어요."
        }
    }

    /// Retry once with a fresh capture session on the same device. No images,
    /// device identifiers or results are sent to the friend service.
    static func run(attempt: (_ retry: Bool) async -> CameraOutcome,
                    beforeRetry: () async -> Void) async -> CameraCheck {
        let cancelled = CameraCheck(outcome: .cancelled, retried: false)
        guard !Task.isCancelled else { return cancelled }
        let first = await attempt(false)
        guard !Task.isCancelled else { return cancelled }
        guard first.retryable else { return CameraCheck(outcome: first, retried: false) }
        await beforeRetry()
        guard !Task.isCancelled else { return cancelled }
        let second = await attempt(true)
        return Task.isCancelled ? cancelled : CameraCheck(outcome: second, retried: true)
    }
}

final class CameraSensor: @unchecked Sendable {
    // Serialize start/stop, including teardown of a cancelled or timed-out check.
    private let control = DispatchQueue(label: "studymeter.camera.control", qos: .userInitiated)

    static func cameras() -> [CameraInfo] {
        AVCaptureDevice.DiscoverySession(deviceTypes: [.external, .builtInWideAngleCamera],
                                         mediaType: .video, position: .unspecified).devices
            .map { CameraInfo(id: $0.uniqueID, name: $0.localizedName.trimmingCharacters(in: .whitespaces), external: $0.deviceType == .external) }
    }

    func check(cameraID: String?, reconnecting: @escaping @MainActor @Sendable () -> Void) async -> CameraCheck {
        await CameraCheck.run(attempt: { retry in
            guard !Task.isCancelled, !InputActivity.isLocked() else { return .cancelled }
            guard AVCaptureDevice.authorizationStatus(for: .video) == .authorized else { return .permission }
            guard let cameraID else { return .missing }
            return await CameraAttempt(control: control).run(cameraID: cameraID, retry: retry)
        }, beforeRetry: {
            await reconnecting()
            try? await Task.sleep(for: .milliseconds(500))
        })
    }
}

/// Each attempt owns its delegate, continuation, deadlines and session. A
/// callback from an old camera can never finish the next attempt.
private final class CameraAttempt: NSObject, AVCaptureVideoDataOutputSampleBufferDelegate, @unchecked Sendable {
    private let control: DispatchQueue
    private var session: AVCaptureSession?  // control only
    private let frames = DispatchQueue(label: "studymeter.camera.frames", qos: .userInitiated)
    private var firstFrameAt: TimeInterval? // frames only
    private var lastCheckedAt = -Double.infinity
    private var checkedCount = 0
    private let lock = NSLock()
    private var continuation: CheckedContinuation<CameraOutcome, Never>?
    private var receivedFrame = false
    private var active: Bool { lock.withLock { continuation != nil } }

    init(control: DispatchQueue) { self.control = control }

    func run(cameraID: String, retry: Bool) async -> CameraOutcome {
        await withTaskCancellationHandler {
            await withCheckedContinuation { next in
                lock.withLock { continuation = next }
                guard !Task.isCancelled else { finish(.cancelled); return }
                // startRunning() can block on a disconnected USB device.
                // Deadlines must not depend on that queue or the Vision queue.
                let timer = DispatchQueue.global(qos: .userInitiated)
                timer.asyncAfter(deadline: .now() + 4) { [weak self] in
                    self?.finish(.noVideo, onlyIfNoFrame: true)
                }
                timer.asyncAfter(deadline: .now() + 8) { [weak self] in
                    self?.finish(.stalled)
                }
                control.async { self.start(cameraID: cameraID, retry: retry) }
            }
        } onCancel: { self.finish(.cancelled) }
    }

    private func start(cameraID: String, retry: Bool) {
        guard active else { return }
        guard let device = AVCaptureDevice(uniqueID: cameraID), device.isConnected else {
            finish(.missing); return
        }
        guard let input = try? AVCaptureDeviceInput(device: device) else { finish(.startup); return }
        let session = AVCaptureSession()
        let output = AVCaptureVideoDataOutput()
        output.alwaysDiscardsLateVideoFrames = true
        guard session.canAddInput(input) else { finish(.startup); return }
        session.addInput(input)
        // Presence doesn't need HD. Request less USB bandwidth, even on the
        // first attempt. Unsupported presets fall back to the device default.
        let presets: [AVCaptureSession.Preset] = retry
            ? [.qvga320x240, .low, .vga640x480, .medium]
            : [.vga640x480, .medium]
        if let preset = presets.first(where: session.canSetSessionPreset) {
            session.sessionPreset = preset
        }
        guard session.canAddOutput(output) else { finish(.startup); return }
        session.addOutput(output)
        output.setSampleBufferDelegate(self, queue: frames)
        self.session = session
        guard active, !InputActivity.isLocked() else { finish(.cancelled); return }
        session.startRunning()
        if !session.isRunning { finish(.startup) }
    }

    private func finish(_ result: CameraOutcome, onlyIfNoFrame: Bool = false) {
        let next = lock.withLock { () -> CheckedContinuation<CameraOutcome, Never>? in
            guard !onlyIfNoFrame || !receivedFrame else { return nil }
            defer { continuation = nil }
            return continuation
        }
        guard let next else { return }
        control.async {
            self.session?.outputs.compactMap { $0 as? AVCaptureVideoDataOutput }.forEach {
                $0.setSampleBufferDelegate(nil, queue: nil)
            }
            self.session?.stopRunning()
            self.session = nil
        }
        next.resume(returning: result)
    }

    func captureOutput(_ output: AVCaptureOutput, didOutput buffer: CMSampleBuffer, from connection: AVCaptureConnection) {
        guard CMSampleBufferDataIsReady(buffer), CMSampleBufferGetImageBuffer(buffer) != nil,
              lock.withLock({ receivedFrame = true; return continuation != nil }) else { return }
        let now = ProcessInfo.processInfo.systemUptime
        guard let firstFrameAt else { firstFrameAt = now; return }
        guard now - firstFrameAt >= 0.8, now - lastCheckedAt >= 0.3, checkedCount < 5 else { return }
        lastCheckedAt = now
        checkedCount += 1
        guard let found = try? ImageReader.hasPerson(VNImageRequestHandler(cmSampleBuffer: buffer)) else {
            finish(.analysis); return
        }
        if found { finish(.person) }
        else if checkedCount == 5 { finish(.empty) }
    }
}
