import AppKit
import AVFoundation
import SwiftUI

struct WelcomePermissions: View {
    @ObservedObject var model: AppModel
    let compact: Bool
    @State private var chromeAllowed = false
    @State private var showingChrome = false
    @State private var showingCamera = false
    @State private var showingScreen = false
    @State private var loginFailed = false

    var body: some View {
        VStack(alignment: .leading, spacing: 0) {
            Text("자동 측정 준비하기").font(.system(size: 26, weight: .bold))
                .accessibilityAddTraits(.isHeader)
            Text("필요한 기능만 켜세요. 나중에 설정에서 바꿀 수 있어요.")
                .font(.system(size: 14)).foregroundStyle(Color.subtleInk)
                .padding(.top, 8).padding(.bottom, compact ? 11 : 21)

            row("globe", "Chrome 연결", "공부하는 사이트를 자동으로 구분해요.") {
                action("Chrome 연결", "연결하기", chromeAllowed ? "연결됨" : nil) { showingChrome = true }
            }
            row("display", "화면 기록", "ChatGPT 대화 제목과 미분류 앱의 글자를 확인해요.") {
                action("화면 기록", "설정하기", model.screenAllowed ? "허용됨" : nil) {
                    if model.screenAllowed { model.openPrivacySettings("Privacy_ScreenCapture") }
                    else { showingScreen = true }
                }
            }
            row("video", "카메라로 자리 확인", "입력이 1분간 없을 때만 잠깐 켜져요.") {
                let connected = model.useCamera && model.cameraAllowed
                let status = model.cameraResult?.successful == true ? "테스트 완료" : "허용됨"
                action("카메라", "설정하기", connected ? status : nil) { showingCamera = true }
            }
            row("power", "로그인할 때 앱 열기", loginFailed ? "시스템 설정에서 로그인 항목을 확인해 주세요." : "Mac에 로그인하면 StudyMeter도 함께 열려요.", last: true) {
                Toggle("로그인할 때 앱 열기", isOn: Binding(get: { model.opensAtLogin }, set: { on in
                    model.setOpensAtLogin(on)
                    loginFailed = model.opensAtLogin != on
                }))
                .labelsHidden().toggleStyle(.switch).tint(Color.studyAccent)
            }
            Label("화면과 카메라 영상은 Mac에서만 처리하며 저장하지 않아요.", systemImage: "lock")
                .font(.system(size: 12.5)).foregroundStyle(Color.subtleInk).padding(.top, 13)
        }
        .foregroundStyle(Color.ink)
        #if PREVIEW
        .allowsHitTesting(false)
        #else
        .onAppear { refresh() }
        .onReceive(NotificationCenter.default.publisher(for: NSApplication.didBecomeActiveNotification)) { _ in refresh() }
        .sheet(isPresented: $showingChrome) { WelcomeChrome(allowed: $chromeAllowed, model: model) }
        .sheet(isPresented: $showingScreen) { ScreenAccessGuide(model: model) }
        .sheet(isPresented: $showingCamera) { WelcomeCamera(model: model) }
        #endif
    }

    private func refresh() {
        model.refreshPermissions()
        model.checkScreenAccess()
        guard !showingChrome, let app = WelcomeChrome.running else { return }
        Task {
            let result = await WelcomeChrome.permission(app.processIdentifier, ask: false)
            if !showingChrome { chromeAllowed = result == noErr }
        }
    }

    private func row<Control: View>(_ symbol: String, _ title: String, _ description: String,
                                    last: Bool = false, @ViewBuilder control: () -> Control) -> some View {
        HStack(spacing: 15) {
            Group {
                if symbol == "globe", let url = NSWorkspace.shared.urlForApplication(withBundleIdentifier: WelcomeChrome.bundleID) {
                    Image(nsImage: NSWorkspace.shared.icon(forFile: url.path)).resizable()
                } else {
                    Image(systemName: symbol).font(.system(size: 20, weight: .regular)).foregroundStyle(Color.secondaryInk)
                }
            }.frame(width: 35, height: 35).accessibilityHidden(true)
            VStack(alignment: .leading, spacing: 4) {
                Text(title).font(.system(size: 15, weight: .semibold))
                Text(description).font(.system(size: 13)).foregroundStyle(Color.subtleInk)
            }
            Spacer(minLength: 0)
            control()
        }
        .frame(minHeight: compact ? 66 : 76)
        .overlay(alignment: .bottom) { if !last { Color.rule.frame(height: 1) } }
    }

    private func action(_ label: String, _ title: String, _ status: String?, perform: @escaping () -> Void) -> some View {
        Button(action: perform) {
            if let status {
                Label(status, systemImage: "checkmark.circle").foregroundStyle(Color.live)
                    .frame(minWidth: 74, minHeight: 34).contentShape(Rectangle())
            } else {
                Text(title).frame(width: 74, height: 34)
                    .background(Color.meter(0xeff0f4, 0x2b2c32), in: RoundedRectangle(cornerRadius: 8))
            }
        }
        .font(.system(size: 13, weight: .semibold)).buttonStyle(.plain)
        .accessibilityLabel(label + " " + (status ?? title))
    }
}

private struct WelcomeChrome: View {
    @Binding var allowed: Bool
    @ObservedObject var model: AppModel
    @Environment(\.dismiss) private var dismiss
    @State private var requesting = false
    @State private var denied = false
    @State private var failed = false
    static let bundleID = "com.google.Chrome"
    static var running: NSRunningApplication? {
        NSRunningApplication.runningApplications(withBundleIdentifier: bundleID).first
    }

    // Check only the specific Apple Event used by ChromeSensor. This does not read any tab.
    static func permission(_ pid: pid_t, ask: Bool) async -> OSStatus {
        await Task.detached(priority: .userInitiated) {
            let target = NSAppleEventDescriptor(processIdentifier: pid)
            return AEDeterminePermissionToAutomateTarget(target.aeDesc, AEEventClass(kAECoreSuite), AEEventID(kAEGetData), ask)
        }.value
    }

    var body: some View {
        VStack(alignment: .leading, spacing: 14) {
            Label("Chrome 연결", systemImage: "globe").font(.title2.bold())
            Text("맨 앞에 열린 탭의 주소로 공부 시간을 분류해요. 시크릿 창의 주소는 읽지 않아요.")
            if allowed {
                Label("Chrome 연결됨", systemImage: "checkmark.circle").foregroundStyle(Color.live)
            } else if denied {
                Text("시스템 설정의 자동화에서 StudyMeter 아래 Google Chrome을 켜세요.")
            } else if failed {
                Text("Chrome을 실행한 뒤 다시 시도해 주세요.")
            } else {
                Text("Chrome이 닫혀 있으면 함께 열려요. 지금 또는 처음 측정할 때 자동화 권한을 요청하면 ‘허용’을 누르세요.")
                    .foregroundStyle(Color.subtleInk)
            }
            HStack {
                if requesting { ProgressView().controlSize(.small) }
                Spacer()
                Button(allowed ? "완료" : "나중에") { dismiss() }.keyboardShortcut(.cancelAction)
                if allowed || denied {
                    Button("자동화 설정 열기") { model.openPrivacySettings("Privacy_Automation"); dismiss() }
                        .buttonStyle(.borderedProminent)
                } else {
                    Button("연결하기") { connect() }.buttonStyle(.borderedProminent)
                }
            }.controlSize(.large).disabled(requesting)
        }
        .fixedSize(horizontal: false, vertical: true).padding(24).frame(width: 420)
        .interactiveDismissDisabled(requesting)
    }

    private func connect() {
        requesting = true
        Task {
            defer { requesting = false }
            let app: NSRunningApplication
            if let chrome = Self.running {
                app = chrome
            } else {
                let config = NSWorkspace.OpenConfiguration()
                config.activates = false
                guard let url = NSWorkspace.shared.urlForApplication(withBundleIdentifier: Self.bundleID),
                      let chrome = try? await NSWorkspace.shared.openApplication(at: url, configuration: config)
                else { failed = true; return }
                app = chrome
            }
            let result = await Self.permission(app.processIdentifier, ask: true)
            allowed = result == noErr
            denied = result == errAEEventNotPermitted
            failed = !allowed && !denied
            if allowed { dismiss() }
        }
    }
}

private struct WelcomeCamera: View {
    @ObservedObject var model: AppModel
    @Environment(\.dismiss) private var dismiss
    @State private var requesting = false
    @State private var blocked = false

    var body: some View {
        VStack(alignment: .leading, spacing: 16) {
            Label("카메라로 자리 확인", systemImage: "video").font(.title2.bold())
            if model.useCamera && model.cameraAllowed {
                Text("사용할 카메라를 선택하고 사람이 보이는지 확인해 보세요.")
                Picker("카메라", selection: Binding(get: { model.currentCamera?.id ?? "" }, set: model.selectCamera)) {
                    if model.cameras.isEmpty { Text("카메라 없음").tag("") }
                    ForEach(model.cameras) { Text($0.name).tag($0.id) }
                }
                .disabled(model.cameras.isEmpty || model.testingCamera)
                if model.testingCamera {
                    HStack {
                        ProgressView().controlSize(.small)
                        Text(model.reconnectingCamera ? "다시 연결하고 있어요…" : "영상을 확인하고 있어요…")
                    }
                } else if let result = model.cameraResult {
                    Label(result.message, systemImage: result.successful ? "checkmark.circle" : "exclamationmark.triangle")
                        .foregroundStyle(result.successful ? Color.live : Color.secondaryInk)
                }
            } else {
                Text("입력이 1분간 없으면 얼굴이나 상반신이 보이는지 잠깐 확인해요. 카메라를 끄면 3분간 입력이 없을 때 자리 비움으로 기록해요.")
                if blocked { Text("시스템 설정에서 StudyMeter의 카메라 사용을 허용해 주세요.").foregroundStyle(Color.subtleInk) }
            }
            HStack {
                if model.useCamera {
                    Button("카메라 끄기") { model.setCamera(false); dismiss() }.buttonStyle(.plain)
                }
                Spacer()
                Button(model.useCamera ? "완료" : "나중에") { dismiss() }.keyboardShortcut(.cancelAction)
                if model.useCamera && model.cameraAllowed {
                    if model.testingCamera {
                        Button("테스트 취소", action: model.cancelCameraTest)
                    } else {
                        Button("연결 테스트", action: model.testCamera).buttonStyle(.borderedProminent)
                            .disabled(model.cameras.isEmpty)
                    }
                } else if blocked {
                    Button("카메라 설정 열기") { model.openPrivacySettings("Privacy_Camera") }
                        .buttonStyle(.borderedProminent)
                } else {
                    Button("허용하고 계속") {
                        requesting = true
                        Task {
                            let granted = await AVCaptureDevice.requestAccess(for: .video)
                            requesting = false
                            blocked = !granted
                            if granted { model.setCamera(true) }
                        }
                    }.buttonStyle(.borderedProminent)
                }
            }.controlSize(.large).disabled(requesting)
        }
        .padding(24).frame(width: 444).fixedSize(horizontal: false, vertical: true)
        .onAppear { refresh() }
        .onReceive(NotificationCenter.default.publisher(for: NSApplication.didBecomeActiveNotification)) { _ in refresh() }
        .onDisappear { model.cancelCameraTest() }
        .interactiveDismissDisabled(requesting)
    }

    private func refresh() {
        model.refreshPermissions()
        let status = AVCaptureDevice.authorizationStatus(for: .video)
        blocked = status == .denied || status == .restricted
    }
}
