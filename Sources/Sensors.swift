import AppKit
import AVFoundation
import ScreenCaptureKit
import Vision

enum ImageReader {
    /// 얼굴이나 상반신이 보이는지. 고개를 숙이면 얼굴이 안 잡힐 수 있어 둘 다 본다.
    static func hasPerson(_ handler: VNImageRequestHandler) throws -> Bool {
        let face = VNDetectFaceRectanglesRequest()
        let body = VNDetectHumanRectanglesRequest()
        try handler.perform([face, body])
        let faceFound = (face.results ?? []).contains { $0.confidence > 0.5 }
        let bodyFound = (body.results ?? []).contains { $0.confidence > 0.5 }
        return faceFound || bodyFound
    }

    static func text(in image: CGImage) throws -> String {
        let request = VNRecognizeTextRequest()
        request.recognitionLevel = .accurate
        request.recognitionLanguages = ["ko-KR", "en-US"]
        request.usesLanguageCorrection = false
        try VNImageRequestHandler(cgImage: image).perform([request])
        let lines = (request.results ?? []).compactMap { $0.topCandidates(1).first?.string }
        return lines.joined(separator: "\n")
    }
}

/// 카메라를 몇 초만 켜서 사람이 있는지 보고 바로 끈다. 사진은 메모리에만 있다.
final class CameraSensor: NSObject, AVCaptureVideoDataOutputSampleBufferDelegate, @unchecked Sendable {
    private let control = DispatchQueue(label: "studymeter.camera.control")
    private let frames = DispatchQueue(label: "studymeter.camera.frames")
    private var session: AVCaptureSession?
    private var continuation: CheckedContinuation<Presence, Never>?
    // frames 큐에서만 쓴다
    private var firstFrameAt: Date?
    private var lastCheckedAt = Date.distantPast
    private var checkedCount = 0

    /// 아이폰 카메라는 목록에 넣지 않는다.
    static func cameras() -> [CameraInfo] {
        AVCaptureDevice.DiscoverySession(deviceTypes: [.external, .builtInWideAngleCamera],
                                         mediaType: .video, position: .unspecified).devices
            .map { CameraInfo(id: $0.uniqueID, name: $0.localizedName, external: $0.deviceType == .external) }
    }

    func check(cameraID: String?) async -> Presence {
        if AVCaptureDevice.authorizationStatus(for: .video) != .authorized { return .unknown }
        return await withCheckedContinuation { continuation in
            control.async { self.begin(continuation, cameraID: cameraID) }
        }
    }

    private func begin(_ continuation: CheckedContinuation<Presence, Never>, cameraID: String?) {
        guard self.continuation == nil,
              let cameraID,
              let camera = AVCaptureDevice(uniqueID: cameraID),
              let input = try? AVCaptureDeviceInput(device: camera) else {
            continuation.resume(returning: .unknown)
            return
        }
        let session = AVCaptureSession()
        let output = AVCaptureVideoDataOutput()
        output.alwaysDiscardsLateVideoFrames = true
        guard session.canAddInput(input), session.canAddOutput(output) else {
            continuation.resume(returning: .unknown)
            return
        }
        session.addInput(input)
        session.addOutput(output)
        frames.sync {
            firstFrameAt = nil
            lastCheckedAt = .distantPast
            checkedCount = 0
        }
        output.setSampleBufferDelegate(self, queue: frames)
        self.session = session
        self.continuation = continuation
        session.startRunning()
        control.asyncAfter(deadline: .now() + 8) { [weak self, weak session] in
            // 다음 측정까지 끝내버리지 않도록 같은 세션일 때만 시간 초과로 처리한다.
            if let self, let session, self.session === session { self.finish(.unknown) }
        }
    }

    private func finish(_ result: Presence) {
        guard let continuation else { return }
        self.continuation = nil
        session?.stopRunning()
        session = nil
        continuation.resume(returning: result)
    }

    func captureOutput(_ output: AVCaptureOutput, didOutput buffer: CMSampleBuffer, from connection: AVCaptureConnection) {
        let now = Date()
        let first = firstFrameAt ?? now
        firstFrameAt = first
        if now.timeIntervalSince(first) < 0.8 { return }      // 카메라가 밝기를 맞출 시간
        if now.timeIntervalSince(lastCheckedAt) < 0.3 { return }
        if checkedCount >= 5 { return }
        lastCheckedAt = now
        checkedCount += 1
        let found = (try? ImageReader.hasPerson(VNImageRequestHandler(cmSampleBuffer: buffer))) ?? false
        if found {
            control.async { self.finish(.present) }
        } else if checkedCount == 5 {
            control.async { self.finish(.absent) }
        }
    }
}

enum ScreenSensor {
    struct Window {
        var id: CGWindowID
        var info: ScreenInfo
    }

    static func idleSeconds() -> Double {
        CGEventSource.secondsSinceLastEventType(.combinedSessionState, eventType: CGEventType(rawValue: ~0)!)
    }

    static func isLocked() -> Bool {
        let session = CGSessionCopyCurrentDictionary() as? [String: Any]
        return session?["CGSSessionScreenIsLocked"] as? Bool ?? false
    }

    /// 맨 앞 창. 이 앱이 맨 앞이면 바로 뒤에 있는 창을 본다.
    static func frontWindow() -> Window? {
        let options: CGWindowListOption = [.optionOnScreenOnly, .excludeDesktopElements]
        let list = CGWindowListCopyWindowInfo(options, kCGNullWindowID) as? [[String: Any]] ?? []
        let myPID = ProcessInfo.processInfo.processIdentifier
        let candidates = list.filter { window in
            let pid = window[kCGWindowOwnerPID as String] as? Int32 ?? myPID
            let layer = window[kCGWindowLayer as String] as? Int ?? -1
            let bounds = window[kCGWindowBounds as String] as? [String: CGFloat] ?? [:]
            return pid != myPID && layer == 0 && (bounds["Width"] ?? 0) > 100 && (bounds["Height"] ?? 0) > 100
        }
        let front = NSWorkspace.shared.frontmostApplication
        let frontWindow = candidates.first { $0[kCGWindowOwnerPID as String] as? Int32 == front?.processIdentifier }
        guard let window = frontWindow ?? candidates.first,
              let id = window[kCGWindowNumber as String] as? CGWindowID else { return nil }
        let app = window[kCGWindowOwnerName as String] as? String ?? ""
        let title = window[kCGWindowName as String] as? String ?? ""
        return Window(id: id, info: ScreenInfo(app: app, title: Classifier.cleanTitle(title)))
    }

    /// 창 하나를 메모리에만 캡처해서 글자를 읽는다. 파일로 저장하지 않는다.
    static func readText(windowID: CGWindowID) async -> String {
        guard CGPreflightScreenCaptureAccess() else { return "" }
        do {
            let content = try await SCShareableContent.excludingDesktopWindows(true, onScreenWindowsOnly: true)
            guard let window = content.windows.first(where: { $0.windowID == windowID }) else { return "" }
            let filter = SCContentFilter(desktopIndependentWindow: window)
            let config = SCStreamConfiguration()
            config.width = Int(window.frame.width * 1.5)
            config.height = Int(window.frame.height * 1.5)
            config.showsCursor = false
            let image = try await SCScreenshotManager.captureImage(contentFilter: filter, configuration: config)
            return try await Task.detached { try ImageReader.text(in: image) }.value
        } catch {
            return ""
        }
    }
}
