import AppKit
import AVFoundation
import ServiceManagement
import SwiftUI

@MainActor
final class AppModel: ObservableObject {
    @Published var running = false
    @Published var status = "멈춤"
    @Published var problem: String?
    @Published var day: String
    @Published var records: [MinuteRecord] = []        // 지금 보고 있는 날
    @Published var todayStudy = 0
    @Published var cameraAllowed = false
    @Published var screenAllowed = false
    @Published var cameras: [CameraInfo] = []
    @Published var cameraResult = "아직 확인 전"
    @Published var opensAtLogin = false

    private let store: Store
    private let camera = CameraSensor()
    private var rules = Rules.standard
    private var loop: Task<Void, Never>?
    private var activity: NSObjectProtocol?
    private var lastToday = StudyDay.key(Date())

    init(store: Store = Store(folder: Store.defaultFolder())) {
        self.store = store
        self.day = StudyDay.key(Date())
        refreshPermissions()
        reload()
    }

    var today: String { StudyDay.key(Date()) }

    var currentCamera: CameraInfo? {
        CameraInfo.choose(from: cameras, preferred: UserDefaults.standard.string(forKey: "cameraID"))
    }

    func selectCamera(_ id: String) {
        UserDefaults.standard.set(id, forKey: "cameraID")
        cameraResult = "다음 측정부터 사용"
    }

    // MARK: 자동 실행

    /// 앱이 켜지면 바로 측정한다. 로그인 자동 실행은 처음 한 번만 등록해서, 나중에 끄면 다시 켜지 않는다.
    func launch() {
        let installed = Bundle.main.bundlePath.contains("/Applications/")
        if installed && !UserDefaults.standard.bool(forKey: "loginItemOffered") {
            setOpensAtLogin(true)
            UserDefaults.standard.set(true, forKey: "loginItemOffered")
        }
        opensAtLogin = SMAppService.mainApp.status == .enabled
        start()
    }

    func setOpensAtLogin(_ on: Bool) {
        do {
            if on { try SMAppService.mainApp.register() } else { try SMAppService.mainApp.unregister() }
        } catch {
            problem = "로그인 자동 실행을 바꾸지 못했어요: \(error.localizedDescription)"
        }
        opensAtLogin = SMAppService.mainApp.status == .enabled
    }

    // MARK: 시작과 정지

    func start() {
        if running { return }
        running = true
        status = "측정을 시작하는 중"
        day = today
        activity = ProcessInfo.processInfo.beginActivity(
            options: .userInitiatedAllowingIdleSystemSleep, reason: "1분마다 공부 시간 측정")
        loop = Task {
            if AVCaptureDevice.authorizationStatus(for: .video) == .notDetermined {
                _ = await AVCaptureDevice.requestAccess(for: .video)
            }
            if !CGPreflightScreenCaptureAccess() { CGRequestScreenCaptureAccess() }
            while !Task.isCancelled {
                let measuredAt = Date().timeIntervalSince1970
                await measure()
                let delay = Schedule.delay(measuredAt: measuredAt, now: Date().timeIntervalSince1970)
                try? await Task.sleep(for: .seconds(delay))
            }
        }
    }

    func stop() {
        loop?.cancel()
        loop = nil
        if let activity { ProcessInfo.processInfo.endActivity(activity) }
        activity = nil
        running = false
        status = "멈춤"
    }

    /// 날짜가 바뀌었을 때 오늘을 보고 있었다면 새 날짜로 넘긴다. 지난 날을 보던 중이면 그대로 둔다.
    func followToday() {
        let now = today
        if now == lastToday { return }
        if day == lastToday { day = now }
        lastToday = now
        reload()
    }

    // MARK: 1분에 한 번

    private func measure() async {
        refreshPermissions()
        followToday()
        let now = Date()
        let parts = Calendar.current.dateComponents([.hour, .minute], from: now)
        let time = MinuteRecord.timeText(parts.hour! * 60 + parts.minute!)
        let recordDay = StudyDay.key(now)
        do {
            rules = try store.loadRules()
        } catch {
            problem = "rules.json을 읽을 수 없어 이전 규칙을 쓰고 있어요."
        }
        let record = await judge(time: time)
        if Task.isCancelled { return }
        do {
            try store.append(record, day: recordDay)
            let name = record.title.isEmpty ? record.app : record.title
            status = name.isEmpty ? "\(time) \(record.category.label)" : "\(time) \(record.category.label) · \(name)"
        } catch {
            problem = "\(recordDay) 기록을 저장하지 못했어요: \(error.localizedDescription)"
        }
        reload()
    }

    private func judge(time: String) async -> MinuteRecord {
        func result(_ category: Category, _ reason: String, _ info: ScreenInfo? = nil) -> MinuteRecord {
            MinuteRecord(time: time, category: category, app: info?.app ?? "", title: info?.title ?? "", reason: reason)
        }
        if ScreenSensor.isLocked() { return result(.away, "화면 잠김") }

        let window = ScreenSensor.frontWindow()
        if Classifier.needsCamera(idleSeconds: ScreenSensor.idleSeconds()) {
            let presence = await camera.check(cameraID: currentCamera?.id)
            switch presence {
            case .present: cameraResult = "\(time) 사람 보임"
            case .absent: cameraResult = "\(time) 사람 안 보임"
            case .unknown: cameraResult = "\(time) 카메라를 쓸 수 없음"
            }
            if !Classifier.isAtDesk(presence: presence, idleSeconds: ScreenSensor.idleSeconds()) {
                return result(.away, presence == .unknown ? "카메라 없음, 입력 없음" : "얼굴이 안 보임")
            }
        } else {
            cameraResult = "\(time) 입력 있음, 카메라 안 켬"
        }
        guard let window else { return result(.unclear, "열린 창 없음") }
        if let (category, reason) = Classifier.classifyByTitle(window.info, rules: rules) {
            return result(category, reason, window.info)
        }
        let text = await ScreenSensor.readText(windowID: window.id)
        let (category, reason) = Classifier.classifyByScreenText(text, rules: rules)
        return result(category, reason, window.info)
    }

    // MARK: 보기와 고치기

    func reload() {
        do {
            records = try store.load(day: day)
            todayStudy = Summary(day == today ? records : try store.load(day: today)).minutes(.study)
        } catch {
            records = []
            problem = "\(day) 기록 파일이 깨져 읽을 수 없어요. 파일은 그대로 두었어요."
        }
    }

    func moveDay(_ amount: Int) {
        let key = StudyDay.move(day, by: amount)
        if key > today { return }
        problem = nil
        day = key
        reload()
    }

    /// 같은 창의 기록을 모두 고치고, 다음부터도 이렇게 판정한다.
    func correct(_ item: Activity, to category: Category) {
        edit { record in
            if record.category != .away && record.app == item.app && record.title == item.title {
                record.category = category
                record.reason = "직접 고침"
            }
        }
        do {
            rules = try store.loadRules()
            rules.corrections[Classifier.correctionKey(app: item.app, title: item.title)] = category
            try store.saveRules(rules)
        } catch {
            problem = "규칙을 저장하지 못했어요. rules.json을 확인해 주세요."
        }
    }

    /// 이어진 구간 하나만 고친다. 종이에 공부했는데 "자리 비움"이 된 경우에 쓴다.
    func correctRun(_ range: ClosedRange<Int>, to category: Category) {
        edit { record in
            if range.contains(record.position) {
                record.category = category
                record.reason = "직접 고침"
            }
        }
    }

    private func edit(_ change: (inout MinuteRecord) -> Void) {
        do {
            var latest = try store.load(day: day)
            for index in latest.indices { change(&latest[index]) }
            try store.save(latest, day: day)
        } catch {
            problem = "고친 내용을 저장하지 못했어요."
        }
        reload()
    }

    func openRules() {
        do { _ = try store.loadRules() } catch { problem = "rules.json 형식이 잘못됐어요. 열어서 고쳐 주세요." }
        let editor = URL(fileURLWithPath: "/System/Applications/TextEdit.app")
        NSWorkspace.shared.open([store.rulesURL], withApplicationAt: editor, configuration: NSWorkspace.OpenConfiguration())
    }

    func refreshPermissions() {
        cameraAllowed = AVCaptureDevice.authorizationStatus(for: .video) == .authorized
        screenAllowed = CGPreflightScreenCaptureAccess()
        cameras = CameraSensor.cameras()
    }

    func openPrivacySettings(_ section: String) {
        NSWorkspace.shared.open(URL(string: "x-apple.systempreferences:com.apple.preference.security?\(section)")!)
    }
}
