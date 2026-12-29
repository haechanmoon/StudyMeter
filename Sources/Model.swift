import AppKit
import AVFoundation
import ServiceManagement
import SwiftUI

@MainActor
final class AppModel: NSObject, ObservableObject {
    @Published var running = false
    @Published var lastSample: Date?
    @Published var lastCategory: Category?
    // The clock tracks the current foreground source. Saved rows can still belong
    // to the previous app until the next flush, so don't infer this from records.last.
    var liveStudy: Activity? {
        guard running, lastCategory == .study else { return nil }
        #if PREVIEW
        if clock.current == nil {
            return Summary.activities(records).first { $0.category == .study && status.hasSuffix("  " + $0.displayName) }
        }
        #endif
        guard let row = clock.current?.row, row.category == .study else { return nil }
        return Activity(app: row.app, title: row.title, category: .study, minutes: 0)
    }
    @Published var status = "멈춤"
    @Published var problem: String?
    @Published var day: String
    @Published var records: [MinuteRecord] = []        // 지금 보고 있는 날
    @Published var todayStudy = 0
    @Published private(set) var history = StudyHistory()
    @Published private(set) var historyReady = false
    @Published private(set) var streak = 0
    @Published private(set) var tierLedger = TierLedger()
    @Published var celebration: TierPromotion?
    private var promotionTracker = PromotionTracker()
    private var tierTransfer: TierTransfer?
    private var transferInvalid = false
    var studyTier: StudyTier { tierLedger.tier }
    private var tierToShare: Int? { tierLedger.complete ? studyTier.units : nil }

    private func updateTier() {
        guard historyReady else { return }
        guard !transferInvalid else { return }
        let updated = TierLedger(history, through: today, transfer: tierTransfer)
        guard updated != tierLedger else { return }
        tierLedger = updated
        if let event = promotionTracker.observe(updated) {
            celebration = event
        } else if let shown = celebration, !updated.promotions.contains(shown) {
            celebration = nil
        }
    }
    private var run = LiveStudyRun()
    @Published var cameraAllowed = false
    @Published var cameras: [CameraInfo] = []
    @Published private(set) var cameraResult: CameraCheck?
    @Published private(set) var cameraCheckedAt: Date?
    @Published private(set) var testingCamera = false
    @Published private(set) var reconnectingCamera = false
    @Published var opensAtLogin = false

    @Published private(set) var sites = SiteRules.standard
    @Published private(set) var appChoices = AppChoices()
    @Published private(set) var health = MeasurementHealth()
    @Published private(set) var screenAllowed = false
    @Published private(set) var showScreenGuide = false
    @Published private(set) var screenSettingsOpened: Bool?
    var screenSettingsHint: String? {
        guard let opened = screenSettingsOpened else { return nil }
        return opened
            ? "StudyMeter를 켜고 ‘종료 후 다시 열기’가 보이면 선택해 주세요."
            : "시스템 설정 → 개인정보 보호 및 보안 → 화면 및 시스템 오디오 녹음에서 StudyMeter를 켜세요."
    }
    private var permissionCheck: Task<Void, Never>?
    @Published var useCamera = UserDefaults.standard.bool(forKey: "cameraEnabled") {
        didSet { UserDefaults.standard.set(useCamera, forKey: "cameraEnabled") }
    }
    let friends: Friends
    @Published var rankPeriod: RankPeriod = .today
    private(set) var sharedRun: Int?

    var rankingSelf: FriendStatus {
        let key = today
        let studying = running && lastCategory == .study
        return FriendStatus(id:"local", name:friends.nickname, minutes:history.days[key]?.study,
                            state:studying ? "study" : "rest", updatedAt:nil,
                            runMinutes:studying ? sharedRun : nil,
                            weekMinutes:historyReady ? history.weekTotal(through:key) : nil, tierUnits:tierToShare)
    }
    private var studyingUntil: Date?
    private let store: Store
    private let chatTitles: ChatTitleStore?
    @Published private(set) var chatWriteError = false

    func conversations(in range: ChatRange) async -> ConversationReport {
        let source = store, index = chatTitles
        return await Task.detached(priority: .userInitiated) {
            ConversationReport(range: range, store: source, titles: index)
        }.value
    }

    func breakdown(for keys: [String]) async -> WeekBreakdown {
        let source = store
        return await Task.detached(priority: .userInitiated) {
            WeekBreakdown(keys: keys) { try source.load(day: $0) }
        }.value
    }

    func previousStudyIntervals(day: String) async -> PreviousStudyIntervals? {
        let source = store
        return await Task.detached(priority: .userInitiated) {
            try? PreviousStudyIntervals(day: day, records: source.load(day: day))
        }.value
    }

    private let camera = CameraSensor()
    private var rules = Rules.standard
    private var loop: Task<Void, Never>?
    private var activity: NSObjectProtocol?
    private var lastToday = StudyDay.key(Date())

    init(store: Store = Store(folder: Store.defaultFolder()), friends: Friends? = nil) {
        self.friends = friends ?? Friends()
        self.store = store
        #if PREVIEW
        self.chatTitles = ChatTitleStore(root: store.folder)
        #else
        self.chatTitles = ChatTitleStore.local(for: store)
        #endif
        self.day = StudyDay.key(Date())
        super.init()
        do { tierTransfer = try TierTransfer.load(from: store) }
        catch { transferInvalid = true; problem = "이전 티어 정보를 읽을 수 없어 점수 계산을 보류했어요." }
        do { sites = try store.loadSites(); appChoices = try store.loadAppChoices() }
        catch { problem = "사이트 목록을 읽을 수 없어 기본 목록을 사용해요." }
        if FileManager.default.fileExists(atPath: store.rulesURL.path),
           let saved = try? store.loadRules() { rules = saved }
        refreshPermissions()
        reload()
        // Load older days once off the main thread. Prefer edits and new
        // samples made in this process while the scan was in progress.
        Task { [weak self, store] in
            var cached = await Task.detached(priority: .utility) { StudyHistory.load(from: store) }.value
            guard let self else { return }
            cached.days.merge(self.history.days, uniquingKeysWith: { _, local in local })
            cached.unreadable.subtract(self.history.days.keys)
            for key in self.history.unreadable {
                cached.days.removeValue(forKey: key)
                cached.unreadable.insert(key)
            }
            self.history = cached
            self.streak = cached.streak(through:self.today)
            self.historyReady = true
            self.updateTier()
            self.shareLatest()
        }
    }

    var today: String { StudyDay.key(Date()) }

    var currentCamera: CameraInfo? {
        CameraInfo.choose(from: cameras, preferred: UserDefaults.standard.string(forKey: "cameraID"))
    }

    func selectCamera(_ id: String) {
        UserDefaults.standard.set(id, forKey: "cameraID")
        resetCamera()
    }

    // MARK: 자동 실행

    @Published private(set) var welcomeStep: WelcomeStep?
    private var firstSetup = false

    func visitWelcome(_ step: WelcomeStep) {
        if firstSetup { step.save(in: .standard) }
        welcomeStep = step
    }

    func closeWelcome(startMeasuring: Bool) {
        if firstSetup {
            WelcomeStep.finish(in: .standard)
            firstSetup = false
        }
        welcomeStep = nil
        if startMeasuring && !running { start() }
    }

    func launch() {
        watchLifecycle()
        opensAtLogin = SMAppService.mainApp.status == .enabled
        friends.alerts.canInterrupt = { [weak self] in
            guard let self, self.suspended.isEmpty, !InputActivity.isLocked() else { return false }
            return !self.running || self.lastCategory != .study
        }
        friends.resume()
        Task { [weak self] in
            while !Task.isCancelled {
                let cal = StudyDay.seoul
                guard let start = cal.nextDate(after: Date(), matching: DateComponents(hour: StudyDay.startHour, minute: 0), matchingPolicy: .nextTime) else { break }
                try? await Task.sleep(for: .seconds(max(1, start.timeIntervalSinceNow)))
                guard let self else { break }
                self.followToday()
            }
        }
        #if !PREVIEW
        screenAllowed = CGPreflightScreenCaptureAccess()
        let build = Bundle.main.object(forInfoDictionaryKey: "CFBundleVersion") as? String
        let launch = MeasurementLaunch(defaults: .standard, build: Int(build ?? "") ?? 0,
                                       hasRules: FileManager.default.fileExists(atPath: store.rulesURL.path),
                                       screenAllowed: screenAllowed)
        firstSetup = launch.welcome != nil
        welcomeStep = launch.welcome
        showScreenGuide = launch.showScreenGuide
        if launch.resume { start() }
        #endif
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

    // Keep the previous reading until a real boundary. A periodic check catches
    // same-process changes (Chrome tabs, ChatGPT windows, and idle input).
    private var clock = MeterClock()
    private var observers: [NSObjectProtocol] = []
    private var suspended = Set<String>()
    private var epoch = 0
    private var frontPID: pid_t?
    private var probe: Task<Void, Never>?
    private var cameraTask: Task<Void, Never>?
    private var presence = Presence.unknown
    private var lastCameraAt = Date.distantPast
    private var lastCheckAt = Date.distantPast
    private var lastSavedAt = Date.distantPast
    private var lastBrowserRead = Date.distantPast
    private var lastTitleRead = Date.distantPast
    private var lastImageRead = Date.distantPast
    private var recognizedPID: pid_t?
    private var activeChrome: Reading?
    private var stableName: String?

    private func watch(_ center: NotificationCenter, _ name: Notification.Name,
                       _ block: @escaping @MainActor (AppModel) -> Void) {
        observers.append(center.addObserver(forName:name,object:nil,queue:.main) { [weak self] _ in
            MainActor.assumeIsolated { if let self { block(self) } }
        })
    }

    @objc private func lockNotice(_ note: Notification) {
        let locked = note.name.rawValue == "com.apple.screenIsLocked"
        if locked { pauseForSystem("lock") } else { resumeFromSystem("lock") }
    }

    func watchLifecycle() {
        guard observers.isEmpty else { return }
        let workspace = NSWorkspace.shared.notificationCenter
        watch(.default, NSApplication.didBecomeActiveNotification) { $0.checkScreenAccess() }
        for name in [AVCaptureDevice.wasConnectedNotification, AVCaptureDevice.wasDisconnectedNotification] {
            watch(.default, name) { $0.refreshPermissions() }
        }
        watch(workspace, NSWorkspace.didActivateApplicationNotification) { $0.inspectFront() }
        watch(workspace, NSWorkspace.willSleepNotification) { $0.pauseForSystem("sleep") }
        watch(workspace, NSWorkspace.didWakeNotification) { $0.resumeFromSystem("sleep") }
        watch(workspace, NSWorkspace.screensDidSleepNotification) { $0.pauseForSystem("display") }
        watch(workspace, NSWorkspace.screensDidWakeNotification) { $0.resumeFromSystem("display") }
        watch(workspace, NSWorkspace.sessionDidResignActiveNotification) { $0.pauseForSystem("session") }
        watch(workspace, NSWorkspace.sessionDidBecomeActiveNotification) { $0.resumeFromSystem("session") }
        let distributed = DistributedNotificationCenter.default()
        for name in ["com.apple.screenIsLocked", "com.apple.screenIsUnlocked"] {
            distributed.addObserver(self, selector:#selector(lockNotice(_:)), name:Notification.Name(name),
                                    object:nil, suspensionBehavior:.deliverImmediately)
        }
        watch(.default, NSApplication.willTerminateNotification) { model in
            model.pauseForSystem("terminate")
            model.flush()
        }
    }

    func start() {
        guard !running else { return }
        // The menu bar can also start measurement while setup is visible.
        if welcomeStep != nil { closeWelcome(startMeasuring: false) }
        running = true
        UserDefaults.standard.set(true, forKey: "measureOnOpen")
        status = "측정을 시작하는 중"
        day = today
        reload()
        activity = ProcessInfo.processInfo.beginActivity(
            options: .userInitiatedAllowingIdleSystemSleep, reason: "공부 시간 자동 측정")
        requestCameraIfNeeded()
        lastShareAt = .distantPast
        lastCheckAt = .distantPast
        inspectFront()
        loop = Task { [weak self] in
            while !Task.isCancelled {
                do { try await Task.sleep(for:.seconds(2)) } catch { return }
                guard let self else { break }
                self.inspectFront()
            }
        }
    }

    func stop() {
        loop?.cancel()
        loop = nil
        if let activity { ProcessInfo.processInfo.endActivity(activity) }
        activity = nil
        running = false
        UserDefaults.standard.set(false, forKey: "measureOnOpen")
        endObservation(at:MeterInstant())
        if clock.pending.isEmpty { health.reset() }
        status = "멈춤"
    }

    private func invalidateSource() {
        epoch += 1
        probe?.cancel()
        probe = nil
        activeChrome = nil
        stableName = nil
        recognizedPID = nil
        frontPID = nil
        lastBrowserRead = .distantPast
        lastTitleRead = .distantPast
    }

    private func endObservation(at now: MeterInstant) {
        invalidateSource()
        cancelPresenceCheck()
        clock.transition(to:nil,at:now)
        flush()
        run.reset()
        lastSample = nil
        lastCategory = nil
        studyingUntil = nil
        reload()
    }

    private func pauseForSystem(_ reason: String) {
        let wasActive = suspended.isEmpty
        suspended.insert(reason)
        cancelCameraTest()
        guard running, wasActive else { return }
        endObservation(at:MeterInstant())
        status = "다음 측정 대기 중"
    }

    private func resumeFromSystem(_ reason: String) {
        suspended.remove(reason)
        if suspended.isEmpty { refreshPermissions() }
        if running && suspended.isEmpty {
            followToday()
            inspectFront()
        }
    }

    func followToday() {
        let now = today
        if now == lastToday { return }
        if day == lastToday { day = now }
        let prior = lastToday
        lastToday = now
        lastShareAt = .distantPast
        if running {
            clock.transition(to:clock.current,at:MeterInstant())
            flush()
        }
        if let previous = try? store.load(day:prior) { history.set(prior, records: previous) }
        run.reset()
        lastSample = nil
        lastCategory = nil
        studyingUntil = nil
        todayStudy = 0
        if running { status = "다음 측정 대기 중" }
        reload()
    }

    // Synchronous commits on stop, sleep, switch and quit. For a stable app
    // batch writes, keeping the original start point through every checkpoint.
    private func flush() {
        let days = Set(clock.pending.map(\.day)).sorted()
        guard !days.isEmpty else { return }
        var success = Set<String>()
        lastSavedAt = Date()
        for key in days {
            let pieces = clock.pending.filter { $0.day == key }
            do {
                let indexed = try store.commit(pieces,day:key,titles:chatTitles)
                success.insert(key)
                if pieces.contains(where: { $0.row.isChatStudy && $0.chat != nil }) {
                    chatWriteError = !indexed
                    health.observe(.titles,failed:!indexed,at:lastSavedAt)
                }
                for piece in pieces where key == today { run.observe(piece.row,day:key) }
                if key != today, let rows = try? store.load(day:key) { history.set(key,records:rows) }
            } catch {
                run.reset()
            }
        }
        clock.committed(through:success)
        health.observe(.storage,failed:!clock.pending.isEmpty,at:lastSavedAt)
    }

    private func use(_ next: Reading?, at point: MeterInstant, force: Bool = false) {
        let date = point.date
        let changed = next != clock.current
        let continuous = clock.transition(to:next,at:point)
        if !continuous { run.reset() }
        let residual = (history.days[today]?.studyMS ?? 0) % 60_000
        guard force || changed || !continuous || status == "측정을 시작하는 중" ||
              (!clock.pending.isEmpty && abs(date.timeIntervalSince(lastSavedAt)) >= 20) ||
              (clock.studyMS + residual >= 60_000 && health.issue != .storage) ||
              (next != nil && lastCategory == nil) else { return }
        flush()
        if let row = next?.row {
            if row.category != .study { run.reset() }
            studyingUntil = row.category == .study ? date.addingTimeInterval(85) : nil
            lastSample = date
            lastCategory = row.category
            let name = Activity(app:row.app,title:row.title,category:row.category,minutes:0).displayName
            let stamp = MinuteRecord.timeText((point.ms / 60_000 + 540) % 1440)
            status = [stamp,row.category.label,row.app.isEmpty ? "" : name].filter { !$0.isEmpty }.joined(separator:"  ")
        } else {
            studyingUntil = nil
            run.reset()
            lastSample = nil
            lastCategory = nil
            status = "다른 앱으로 전환하면 측정해요"
        }
        reload()
    }

    private func cancelCameraTask() {
        cameraTask?.cancel()
        cameraTask = nil
        testingCamera = false
        reconnectingCamera = false
    }

    private func cancelPresenceCheck() {
        cancelCameraTask()
        presence = .unknown
    }

    private func resetCamera() {
        cancelPresenceCheck()
        lastCameraAt = .distantPast
        cameraResult = nil
        cameraCheckedAt = nil
        health.observe(.camera, failed: false, at: Date())
    }

    func cancelCameraTest() {
        if testingCamera { cancelCameraTask() }
    }

    func testCamera() {
        guard useCamera, !testingCamera, suspended.isEmpty, !InputActivity.isLocked() else { return }
        refreshPermissions()
        cancelCameraTask()
        beginCameraCheck(manual: true)
    }

    private func beginCameraCheck(manual: Bool) {
        let id = currentCamera?.id
        testingCamera = manual
        cameraTask = Task { [weak self, camera] in
            guard !Task.isCancelled else { return }
            let result = await camera.check(cameraID: id) { [weak self] in
                guard !Task.isCancelled else { return }
                self?.reconnectingCamera = true
            }
            guard let self, !Task.isCancelled else { return }
            self.cameraTask = nil
            self.testingCamera = false
            self.reconnectingCamera = false
            guard result.outcome != .cancelled, self.useCamera, self.suspended.isEmpty,
                  !InputActivity.isLocked(), self.currentCamera?.id == id else { return }
            // A manual test can run with measurement stopped. Its result never
            // changes the timer, the idle threshold, or the last automatic check.
            if !manual && (!self.running || !Classifier.needsCamera(idleSeconds: InputActivity.idleSeconds())) {
                self.presence = .unknown
                return
            }
            let now = Date()
            self.cameraResult = result
            self.cameraCheckedAt = now
            self.health.recordCamera(result, at: now)
            if result.outcome == .permission { self.refreshPermissions() }
            if !manual {
                self.presence = result.outcome.presence
                self.inspectFront()
            }
        }
    }

    private func atDesk(idle: Double, now: Date) -> Bool {
        if !Classifier.needsCamera(idleSeconds: idle) {
            if cameraTask != nil && !testingCamera { cancelCameraTask() }
            presence = .unknown
            return true
        }
        if useCamera && cameraTask == nil && abs(now.timeIntervalSince(lastCameraAt)) >= 60 {
            lastCameraAt = now
            beginCameraCheck(manual: false)
        }
        return Classifier.isAtDesk(presence: useCamera ? presence : .unknown, idleSeconds: idle)
    }

    private func inspectFront() {
        guard running else { return }
        #if PREVIEW
        return
        #else
        if InputActivity.isLocked() {
            if !suspended.contains("lockedSession") { pauseForSystem("lockedSession") }
            return
        }
        // An explicit lock event stays in force until its matching unlock.
        suspended.remove("lockedSession")
        guard suspended.isEmpty else { return }
        followToday()
        let now = MeterInstant()
        let date = now.date
        if abs(date.timeIntervalSince(lastCheckAt)) >= 30 {
            lastCheckAt = date
            refreshPermissions()
            do {
                rules = try store.loadRules()
                appChoices = try store.loadAppChoices()
                if problem == "분류 설정을 읽을 수 없어 이전 기준을 사용해요." { problem = nil }
            } catch { problem = "분류 설정을 읽을 수 없어 이전 기준을 사용해요." }
            checkScreenAccess()
        }
        let app = NSWorkspace.shared.frontmostApplication
        let pid = app?.processIdentifier
        let switched = pid != frontPID
        if switched {
            invalidateSource()
            frontPID = pid
        }
        guard let front = app, pid != ProcessInfo.processInfo.processIdentifier else {
            if !testingCamera && cameraTask != nil { cancelPresenceCheck() }
            use(nil,at:now)
            return
        }
        let id = front.bundleIdentifier
        let atKeyboard = atDesk(idle: InputActivity.idleSeconds(), now: date)
        guard atKeyboard || (id == "com.google.Chrome" &&
              LecturePlayback.continues(activeChrome, sites: sites, cameraEnabled: useCamera,
                                         hasVideo: { LecturePlayback.playing(in: front.processIdentifier) })) else {
            if probe != nil || clock.current?.row.category != .away { invalidateSource() }
            use(Reading(.away, presence == .absent ? "얼굴이 안 보임" : "입력 없음"),at:now)
            return
        }
        if id == "com.google.Chrome" {
            if let recent = activeChrome { use(recent,at:now) }
            else if switched || clock.current?.row.category == .away {
                // End the previous app immediately. Resolve this short gap only
                // when Chrome replies for the same foreground generation.
                clock.transition(to:nil,at:now)
                flush()
            }
            if probe == nil && abs(date.timeIntervalSince(lastBrowserRead)) >= 1.8 {
                lastBrowserRead = date
                readChrome(front)
            }
            return
        }
        if switched { health.observe(.chrome,failed:false,at:date) }
        let (category, reason, source) = Classifier.application(
            app: front.localizedName ?? "", bundleID: id, rules: rules, choice: appChoices.category)
        func native(_ type: Category, _ reason: String, _ title: String? = nil) -> Reading {
            Reading(type,reason,app:source.app,bundle:id,chat:title)
        }
        if category == .study && source.app == "ChatGPT" && chatTitles != nil {
            if abs(date.timeIntervalSince(lastTitleRead)) >= 1.8 {
                checkScreenAccess()
                lastTitleRead = date
                stableName = ChatWindow.read(front)
                health.observe(.screen, failed: !screenAllowed && !AXIsProcessTrusted(), at:date)
            }
            use(native(category,reason,stableName),at:now)
        } else if WindowStudy.eligible(app:source.app,bundleID:id,classification:category) {
            checkScreenAccess()
            let allowed = screenAllowed
            health.observe(.screen,failed:!allowed,at:date)
            use(allowed && recognizedPID == pid ? native(.study,"학습 자료 인식") : native(category,reason),at:now)
            if allowed && probe == nil && abs(date.timeIntervalSince(lastImageRead)) >= 60 {
                lastImageRead = date
                let generation = epoch
                probe = Task { [weak self] in
                    let learned = await WindowStudy.recognizesStudy(pid:front.processIdentifier)
                    guard let self, self.epoch == generation, !Task.isCancelled else { return }
                    self.probe = nil
                    self.recognizedPID = learned ? front.processIdentifier : nil
                    self.inspectFront()
                }
            }
        } else {
            use(native(category,reason),at:now)
        }
        #endif
    }

    private func readChrome(_ front: NSRunningApplication) {
        let generation = epoch
        let allowTitles = chatTitles != nil
        probe = Task { [weak self,sites] in
            let result = await ChromeSensor.read { host in allowTitles && sites.category(for:host) == .study }
            guard let self, self.epoch == generation, !Task.isCancelled else { return }
            self.probe = nil
            guard self.running, self.suspended.isEmpty, !InputActivity.isLocked(),
                  NSWorkspace.shared.frontmostApplication?.processIdentifier == front.processIdentifier else { return }
            var host: String?, name: String?
            let failed: Bool
            switch result {
            case .conversation(let domain,let title): host = domain; name = title; failed = false
            case .host(let domain): host = domain; failed = false
            case .privateTab, .unsupported: failed = false
            case .unavailable, .denied: failed = true
            }
            let now = MeterInstant()
            self.health.observe(.chrome,failed:failed,at:now.date)
            let (category,reason,source) = Classifier.chrome(host,sites:self.sites)
            let reading = Reading(category,reason,app:source.app,domain:source.domain,chat:name)
            // A tab may change while we await the Apple Event. Never extend the
            // lecture exception to the next site or a private/unreadable tab.
            if !self.useCamera && !Classifier.isAtDesk(presence: .unknown, idleSeconds: InputActivity.idleSeconds()),
               !LecturePlayback.continues(reading, sites: self.sites, cameraEnabled: false,
                                           hasVideo: { LecturePlayback.playing(in: front.processIdentifier) }) {
                self.invalidateSource()
                self.use(Reading(.away, "입력 없음"), at: now)
                return
            }
            if self.activeChrome == nil, !failed, host != nil {
                self.clock.resolveChrome(reading,at:now)
            }
            let first = self.activeChrome == nil
            self.activeChrome = reading
            self.use(reading,at:now,force:first)
        }
    }

    // MARK: 보기와 고치기

    private var lastShareAt = Date.distantPast
    private var lastSharedStudyState = false
    private var delayedShare: Task<Void, Never>?
    private func shareLatest() {
        delayedShare?.cancel()
        delayedShare = nil
        let key = today
        guard historyReady else { return }
        guard let metrics = history.days[key] else { friends.suspendUpdates(); return }
        lastShareAt = Date()
        lastSharedStudyState = (studyingUntil ?? .distantPast) > lastShareAt
        friends.update(day:key,minutes:metrics.study,studyingUntil:studyingUntil,runMinutes:sharedRun,
                       weekMinutes:history.weekTotal(through:key), tierUnits:tierToShare)
    }
    private func scheduleShare(runMinutes: Int?) {
        sharedRun = runMinutes
        let wait = 10 + lastShareAt.timeIntervalSinceNow
        let studying = (studyingUntil ?? .distantPast) > Date()
        guard running, suspended.isEmpty, studying == lastSharedStudyState,
              wait > 0, wait <= 10 else { shareLatest(); return }
        guard delayedShare == nil else { return }
        delayedShare = Task { [weak self] in
            do { try await Task.sleep(for:.seconds(wait)) } catch { return }
            self?.shareLatest()
        }
    }

    func reload() {
        let current = today
        var runNow: Int?
        do {
            let todaysRecords = try store.load(day: current)
            if day == current { records = todaysRecords }
            history.set(current, records:todaysRecords)
            todayStudy = history.days[current]?.study ?? 0
            runNow = run.minutes(day:current, records:todaysRecords)
            if problem == "\(current) 기록을 읽을 수 없어요. 파일은 그대로 두었어요." { problem = nil }
        } catch {
            if day == current { records = [] }
            history.days.removeValue(forKey: current)
            history.unreadable.insert(current)
            problem = "\(current) 기록을 읽을 수 없어요. 파일은 그대로 두었어요."
            delayedShare?.cancel()
            delayedShare = nil
            friends.suspendUpdates()
        }
        if day != current {
            do {
                records = try store.load(day: day)
                history.set(day, records:records)
                if problem == "\(day) 기록을 읽을 수 없어요. 파일은 그대로 두었어요." { problem = nil }
            } catch {
                records = []
                history.days.removeValue(forKey: day)
                history.unreadable.insert(day)
                problem = "\(day) 기록을 읽을 수 없어요. 파일은 그대로 두었어요."
            }
        }
        streak = history.streak(through:current)
        updateTier()
        if history.days[current] != nil { scheduleShare(runMinutes:runNow) }
    }

    func showDay(_ key: String) {
        guard key <= today else { return }
        problem = nil
        day = key
        reload()
    }

    func moveDay(_ amount: Int) {
        let key = StudyDay.move(day, by: amount)
        if key > today { return }
        problem = nil
        day = key
        reload()
    }

    /// 일반 수정은 선택한 날에만 적용한다.
    func correct(_ item: Activity, to category: Category) {
        do { try applyCorrection(item, to: category, rememberSite: false) }
        catch { problem = "고친 내용을 저장하지 못했어요." }
    }

    func applyApplicationCorrection(_ item: Activity, to category: Category) throws {
        defer { reload() }
        appChoices = try store.correctApplication(item, on:day, to:category, remember:true)
    }

    func applyCorrection(_ item: Activity, to category: Category, rememberSite: Bool) throws {
        defer { reload() }
        if let updated = try store.correctActivity(item, on: day, to: category, rememberSite: rememberSite) {
            sites = updated
        }
    }

    /// 이어진 구간 하나만 고친다. 종이에 공부했는데 "자리 비움"이 된 경우에 쓴다.
    func correctRun(_ range: ClosedRange<Int>, to category: Category, matching source: MinuteRecord? = nil) {
        edit { record in
            if let source, (record.app != source.app || record.title != source.title ||
                source.category != record.category || source.bundleID != record.bundleID) { return }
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

    func welcomeCategory(app: String, id: String?) -> Category {
        Classifier.application(app: app, bundleID: id, rules: rules, choice: appChoices.category).0
    }

    func saveSites(_ value: SiteRules) throws {
        try store.saveSites(value)
        sites = value
    }

    func setCamera(_ on: Bool) {
        resetCamera()
        useCamera = on
        refreshPermissions()
        requestCameraIfNeeded()
    }

    private func requestCameraIfNeeded() {
        if useCamera && AVCaptureDevice.authorizationStatus(for: .video) == .notDetermined {
            Task {
                _ = await AVCaptureDevice.requestAccess(for: .video)
                refreshPermissions()
            }
        }
    }

    func refreshPermissions() {
        let previous = currentCamera?.id
        let allowed = AVCaptureDevice.authorizationStatus(for: .video) == .authorized
        let devices = CameraSensor.cameras()
        let permissionChanged = allowed != cameraAllowed
        if permissionChanged { cameraAllowed = allowed }
        if devices != cameras { cameras = devices }
        if permissionChanged || previous != currentCamera?.id { resetCamera() }
    }

    func dismissScreenGuide() {
        showScreenGuide = false
    }

    // Observe only, without prompting. A running timer picks up the restored
    // sources on the next normal sample, even if the main window is closed.
    func checkScreenAccess() {
        #if !PREVIEW
        let allowed = CGPreflightScreenCaptureAccess()
        guard allowed != screenAllowed else { return }
        screenAllowed = allowed
        MeasurementLaunch.recordScreenAccess(allowed, defaults: .standard)
        lastTitleRead = .distantPast
        lastImageRead = .distantPast
        stableName = nil
        recognizedPID = nil
        if allowed {
            permissionCheck?.cancel()
            permissionCheck = nil
            health.observe(.screen, failed: false, at: Date())
            screenSettingsOpened = nil
            showScreenGuide = false
        }
        #endif
    }

    // Only a user action may open System Settings or ask macOS for access.
    func openScreenSettings() {
        #if !PREVIEW
        checkScreenAccess()
        guard !screenAllowed else { return }
        // The update guide links directly to the pane. On first setup the
        // system permission request also registers our app in the list.
        if !showScreenGuide {
            _ = CGRequestScreenCaptureAccess()
            checkScreenAccess()
            guard !screenAllowed else { return }
        }
        screenSettingsOpened = openPrivacySettings("Privacy_ScreenCapture")
        permissionCheck?.cancel()
        permissionCheck = Task { [weak self] in
            // Bounded local checks while the user is in System Settings.
            for _ in 0..<60 {
                do { try await Task.sleep(for: .seconds(2)) } catch { return }
                guard let self, !self.screenAllowed else { return }
                self.checkScreenAccess()
            }
        }
        #endif
    }

    @discardableResult
    func openPrivacySettings(_ section: String) -> Bool {
        NSWorkspace.shared.open(URL(string: "x-apple.systempreferences:com.apple.preference.security?\(section)")!)
    }
}
