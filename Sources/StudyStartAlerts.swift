import Foundation
import UserNotifications
import Combine

// The server only publishes snapshots. A new connection, a repeated refresh,
// or resuming an existing run must not be announced as a new study session.
enum FriendActivity {
    static func count(_ members: [FriendStatus]) -> Int {
        members.lazy.filter(\.studying).count
    }

    static func started(_ peer: FriendStatus, after old: FriendStatus, at now: Date) -> Bool {
        guard peer.id == old.id, peer.studying, let seen = peer.updatedAt,
              (-15...60).contains(now.timeIntervalSince(seen)),
              StudyDay.key(seen) == StudyDay.key(now),
              old.updatedAt.map({ seen > $0 }) ?? true else { return false }
        switch old.state {
        case "rest": return peer.runMinutes == nil || now.timeIntervalSince(old.updatedAt ?? .distantPast) < 180
        case "offline": return peer.runMinutes == nil
        default: return false
        }
    }
}

@MainActor
protocol FriendBannerService: AnyObject {
    func allowed(request: Bool) async throws -> Bool
    func send(id: String, name: String) async throws
    func clear(id: String)
}

@MainActor
final class MacStudyBanners: NSObject, FriendBannerService, UNUserNotificationCenterDelegate {
    var shouldPresent: ((String) -> Bool)?
    private static let prefix = "friend.start."
    private var checking: String?
    private var opened = false
    private var requestedBanner = false
    // Don't touch the notification center in previews, tests, or before an opt-in.
    private var center: UNUserNotificationCenter {
        let service = UNUserNotificationCenter.current()
        service.delegate = self
        return service
    }

    func allowed(request: Bool) async throws -> Bool {
        let service = center
        let settings = await service.notificationSettings()
        switch settings.authorizationStatus {
        case .authorized, .provisional: return true
        case .notDetermined where request: return try await service.requestAuthorization(options: .alert)
        default: return false
        }
    }

    func send(id: String, name: String) async throws {
        try await center.add(Self.request(key: Self.prefix + id, name: name))
    }

    private static func request(key: String, name: String, test: Bool = false) -> UNNotificationRequest {
        let content = UNMutableNotificationContent()
        content.title = name + "님이 공부를 시작했어요."
        if test { content.body = "이 Mac에서만 보낸 테스트 알림이에요." }
        content.threadIdentifier = test ? "study-start-test" : "study-starts"
        return UNNotificationRequest(identifier: key, content: content, trigger: nil)
    }

    static func testRequest() -> UNNotificationRequest {
        request(key: "diagnostic.studyStart." + UUID().uuidString, name: "테스트 친구", test: true)
    }

    // Use the same signed app and delegate, without creating a friend or changing the
    // real notification preferences. Only an exact, current test identifier is special.
    func testDelivery() async -> String {
        guard checking == nil else { return "이미 알림을 확인하고 있어요." }
        let request = Self.testRequest()
        checking = request.identifier
        opened = false
        requestedBanner = false
        defer { checking = nil }
        do {
            guard try await allowed(request: true) else {
                return "시스템 설정 → 알림 → StudyMeter에서 알림을 허용해 주세요."
            }
            let service = center
            try await service.add(request)
            var received = false
            for step in 0..<32 {
                try await Task.sleep(for: .milliseconds(250))
                if opened { return "테스트 알림을 눌러서 열었어요." }
                let notices = await service.deliveredNotifications()
                if notices.contains(where: { $0.request.identifier == request.identifier }) { received = true }
                if received && step >= 19 { break }
            }
            if opened { return "테스트 알림을 눌러서 열었어요." }
            guard received else {
                return "알림을 요청했지만 알림 센터에서 수신을 확인하지 못했어요. 알림 설정과 집중 모드를 확인해 주세요."
            }
            let settings = await service.notificationSettings()
            let result = "이 Mac의 알림 센터에 테스트 알림이 도착했어요."
            if settings.alertSetting != .enabled || settings.alertStyle == .none {
                return result + "\n화면 알림을 보려면 시스템 설정에서 배너를 켜 주세요."
            }
            return result + (requestedBanner ? "\n배너 표시도 요청했어요." : "")
        } catch {
            return "알림을 보낼 수 없어요. 응용 프로그램 폴더에서 실행했는지, Mac에서 알림을 허용했는지 확인해 주세요."
        }
    }

    nonisolated func userNotificationCenter(_ center: UNUserNotificationCenter,
                                           didReceive response: UNNotificationResponse) async {
        let key = response.notification.request.identifier
        guard response.actionIdentifier == UNNotificationDefaultActionIdentifier else { return }
        await MainActor.run {
            if key == self.checking { self.opened = true }
        }
    }

    func clear(id: String) {
        let keys = [Self.prefix + id]
        center.removePendingNotificationRequests(withIdentifiers: keys)
        center.removeDeliveredNotifications(withIdentifiers: keys)
    }

    nonisolated func userNotificationCenter(_ center: UNUserNotificationCenter,
                                           willPresent notification: UNNotification) async -> UNNotificationPresentationOptions {
        let key = notification.request.identifier
        return await MainActor.run {
            if key == self.checking {
                self.requestedBanner = true
                return [.banner, .list]
            }
            guard key.hasPrefix(Self.prefix),
                  self.shouldPresent?(String(key.dropFirst(Self.prefix.count))) == true else { return [] }
            return [.banner, .list]
        }
    }
}

@MainActor
final class StudyStartAlerts: ObservableObject {
    private static let optedIn = "meter.studyStart.enabled"
    private static let lastSent = "meter.studyStart.sent"
    private static let cooldown: TimeInterval = 3600
    private let defaults: UserDefaults
    private let banners: FriendBannerService
    private var sent: [String:Double]
    private var pending = Set<String>()
    private var active = Set<String>()
    private var connected = Set<String>()
    private var generation = [String:Int]()
    @Published private(set) var enabled: Set<String>
    @Published private(set) var requesting: String?
    @Published private(set) var issue: String?
    // Consult the live local measurement, not the last aggregate sent to the server.
    var canInterrupt: () -> Bool = { false }

    init(defaults: UserDefaults, service: FriendBannerService? = nil) {
        self.defaults = defaults
        self.enabled = Set(defaults.stringArray(forKey: Self.optedIn) ?? [])
        self.sent = defaults.dictionary(forKey: Self.lastSent) as? [String:Double] ?? [:]
        let service = service ?? MacStudyBanners()
        self.banners = service
        (service as? MacStudyBanners)?.shouldPresent = { [weak self] id in
            self?.canNotify(id) == true
        }
    }

    func testDelivery() async -> String {
        guard let mac = banners as? MacStudyBanners else { return "이 환경에서는 알림을 보낼 수 없어요." }
        return await mac.testDelivery()
    }

    private func canNotify(_ id: String) -> Bool {
        enabled.contains(id) && active.contains(id) && canInterrupt()
    }

    private func disable(_ id: String) {
        guard enabled.remove(id) != nil else { return }
        if pending.contains(id) { generation[id, default: 0] += 1 }
        defaults.set(Array(enabled), forKey: Self.optedIn)
        banners.clear(id: id)
    }

    private func permissionHint() {
        issue = "시스템 설정 → 알림에서 StudyMeter의 알림을 허용해 주세요."
    }

    func set(_ on: Bool, for id: String) async {
        guard connected.contains(id), requesting == nil else { return }
        issue = nil
        guard on else { disable(id); return }
        requesting = id
        defer { requesting = nil }
        do {
            guard try await banners.allowed(request: true) else { permissionHint(); return }
            guard connected.contains(id) else { return }
            enabled.insert(id)
            defaults.set(Array(enabled), forKey: Self.optedIn)
        } catch let error as UNError where error.code == .notificationsNotAllowed {
            issue = "응용 프로그램 폴더에서 앱을 실행하고 시스템 설정 → 알림을 확인해 주세요."
        } catch {
            issue = "알림 권한을 확인하지 못했어요. 다시 시도해 주세요."
        }
    }

    func checkPermission() async {
        guard !enabled.isEmpty, requesting == nil else { return }
        do {
            if try await banners.allowed(request: false) { issue = nil }
            else { permissionHint() }
        } catch { issue = "알림 권한을 확인하지 못했어요." }
    }

    func observe(previous: [FriendStatus], members: [FriendStatus], at now: Date, resync: Bool = false) {
        let ids = Set(members.map(\.id))
        for id in enabled.subtracting(ids) { disable(id) }
        if !Set(sent.keys).isSubset(of: ids) {
            sent = sent.filter { ids.contains($0.key) }
            defaults.set(sent, forKey: Self.lastSent)
        }
        connected = ids
        let studying = Set(members.filter(\.studying).map(\.id))
        for id in active.subtracting(studying) where pending.contains(id) {
            generation[id, default: 0] += 1
        }
        active = studying
        guard !resync, !enabled.isEmpty, !previous.isEmpty else { return }
        for friend in members where friend.studying && enabled.contains(friend.id) {
            let id = friend.id
            guard let old = previous.first(where: { $0.id == id }),
                  FriendActivity.started(friend, after: old, at: now),
                  now.timeIntervalSince1970 - (sent[id] ?? 0) >= Self.cooldown,
                  canInterrupt(), pending.insert(id).inserted else { continue }
            let revision = generation[id]
            Task { [weak self] in
                guard let self else { return }
                defer {
                    pending.remove(id)
                    generation.removeValue(forKey: id)
                }
                do {
                    guard try await banners.allowed(request: false) else { permissionHint(); return }
                    guard generation[id] == revision, canNotify(id) else { return }
                    try await banners.send(id: id, name: friend.name)
                    guard enabled.contains(id) else { banners.clear(id: id); return }
                    sent[id] = now.timeIntervalSince1970
                    defaults.set(sent, forKey: Self.lastSent)
                } catch {
                    issue = "공부 시작 알림을 보내지 못했어요."
                }
            }
        }
    }
}
