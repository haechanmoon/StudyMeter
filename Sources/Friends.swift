import Foundation
import SwiftUI

// Checkpoints are relative to each sender, never a synchronized wall-clock burst.
enum FriendSync {
    static func shouldPublish(_ value: SharedTime, after previous: SharedTime?,
                              elapsed: TimeInterval, legacyOnline: Bool) -> Bool {
        guard let previous, value.day == previous.day,
              value.studying == previous.studying else { return true }
        // A stopped timer publishes only genuine corrections, never a keepalive.
        guard value.studying else { return previous != value }
        if value.minutes < previous.minutes { return true }
        // Older viewers expire a studying friend after three minutes.
        return elapsed < 0 || elapsed >= (legacyOnline ? 120 : 300)
    }
}

private struct UpdateReceipt: Decodable { let ack: Bool }

/// Only a confirmed link can start sharing. Serialize transitions and timer updates
/// so removing the final friend also clears an update already in flight.
@MainActor
final class Friends: ObservableObject {
    @Published private(set) var nickname = ""
    @Published private(set) var members: [FriendStatus] = []
    @Published private(set) var code: String?
    @Published private(set) var expiresAt: Date?
    @Published private(set) var connected = false
    @Published private(set) var sharing = false
    @Published private(set) var pendingHide = false
    @Published private(set) var message: String?
    @Published private(set) var busy = false

    let alerts: StudyStartAlerts
    var studyingCount: Int { FriendActivity.count(members) }
    private let defaults: UserDefaults
    private let network = MeterNetwork()
    private var current: (day: String, minutes: Int, until: Date?, runMinutes: Int?, weekMinutes: Int?, tierUnits: Int?)?
    private var lastPublished: (date: Date, value: SharedTime)?
    private var observed: FriendSnapshot?
    private var ticker: Task<Void, Never>?
    private var sending = false
    private var needsRefresh = false
    private var pendingPeers = Set<String>()
    private var lastFullRead = Date.distantPast
    private var pending: (String,[String:String])?
    private var nextAttempt = Date.distantPast
    private var retry = false
    private static let hideKey = "meter.hideWhenOnline"
    private static let consentKey = "meter.allowSharing"
    // Survives the inviter quitting between generating a code and the other person joining.
    private static let awaitingKey = "meter.membersBeforeInvite"

    #if PREVIEW
    let configured = true
    private let enabled = false
    func example(_ snapshot: FriendSnapshot) { accept(snapshot) }
    #else
    let configured = MeterNetwork.configured
    private var enabled: Bool { configured && MeterNetwork.hasAccount }
    #endif

    init(defaults: UserDefaults = .standard, banners: FriendBannerService? = nil) {
        self.defaults = defaults
        alerts = StudyStartAlerts(defaults: defaults, service: banners)
        pendingHide = defaults.bool(forKey: Self.hideKey)
    }

    func resume() {
        guard enabled else { return }
        schedule()
        refresh()
    }

    func refreshIfStale() {
        if Date().timeIntervalSince(lastFullRead) >= 300 { refresh() }
    }

    private func invalidate(_ id: String?) {
        guard let id, observed?.members.contains(where: { $0.id == id }) == true else {
            refresh()
            return
        }
        if !needsRefresh { pendingPeers.insert(id) }
        drain()
    }

    func refresh() {
        guard enabled else { return }
        needsRefresh = true
        nextAttempt = .distantPast
        drain()
    }

    func suspendUpdates() { current = nil }

    func update(day: String, minutes: Int, studyingUntil: Date?, runMinutes: Int? = nil,
                weekMinutes: Int? = nil, tierUnits: Int? = nil) {
        current = (day, minutes, studyingUntil, runMinutes, weekMinutes, tierUnits)
        if enabled { drain() }
    }

    func invite(_ name: String) { submit("invite", ["name":name]) }
    func join(_ name: String, code: String) {
        guard let normalized = InviteCode.normalized(code) else { return }
        submit("join", ["name":name, "code":normalized])
    }
    func revoke() { submit("revoke") }
    func remove(_ id: String) { submit("remove", ["id":id]) }
    func rename(_ name: String) { submit("rename", ["name":name]) }

    private func requestHide() {
        defaults.set(false, forKey: Self.consentKey)
        defaults.set(true, forKey: Self.hideKey)
        sharing = false
        pendingHide = true
        lastPublished = nil
    }

    private var value: SharedTime? {
        let now = Date()
        guard let current, current.day == StudyDay.key(now) else { return nil }
        return SharedTime(day: current.day, minutes: current.minutes,
                          studying: (current.until ?? .distantPast) > now, runMinutes: current.runMinutes,
                          weekMinutes: current.weekMinutes, tierUnits: current.tierUnits)
    }

    private func submit(_ op: String, _ fields: [String:String] = [:]) {
        guard configured, !busy else { return }
        if let name = fields["name"], name.isEmpty || name.unicodeScalars.count > 20 ||
            name.rangeOfCharacter(from: .controlCharacters) != nil {
            message = "닉네임은 1~20자로 입력해 주세요."
            return
        }
        #if !PREVIEW
        busy = true
        message = nil
        pending = (op, fields)
        nextAttempt = .distantPast
        drain()
        #endif
    }

    // Local expiry checks only. No periodic friend-list polling.
    private func schedule() {
        guard enabled, ticker == nil else { return }
        ticker = Task { [weak self] in
            while !Task.isCancelled {
                do { try await Task.sleep(for: .seconds(10)) } catch { return }
                guard let self else { break }
                if let expiry = self.expiresAt, expiry <= Date(), self.code != nil {
                    self.code = nil
                    self.needsRefresh = true
                }
                if let snapshot = self.observed {
                    let list = snapshot.visible(at: Date())
                    if list != self.members {
                        self.alerts.observe(previous: self.members, members: list, at: Date(), resync: true)
                        self.members = list
                    }
                }
                self.drain()
            }
        }
    }

    private func shouldPublish(_ value: SharedTime) -> Bool {
        let legacy = members.contains { $0.sparse != true && ($0.studying || $0.state == "rest") }
        return !sharing || FriendSync.shouldPublish(value, after: lastPublished?.value,
            elapsed: -(lastPublished?.date.timeIntervalSinceNow ?? 0), legacyOnline: legacy)
    }

    private func drain() {
        guard !sending else { return }
        let op: String
        var fields: [String:String] = [:]
        let interactive = pending != nil
        if let action = pending {
            (op,fields) = action
            pending = nil
        } else {
            guard enabled, nextAttempt <= Date() else { return }
            if pendingHide { op = "hide" }
            else if needsRefresh || retry {
                op = "read"
                needsRefresh = false
                pendingPeers.removeAll()
            } else if !members.isEmpty, defaults.bool(forKey: Self.consentKey),
                      let value, shouldPublish(value) {
                op = sharing ? "update" : "share"
                fields = value.fields
                fields["sync"] = "2"
            } else if let id = pendingPeers.popFirst() {
                op = "read"
                fields["peer"] = id
            } else { return }
        }
        sending = true
        Task { [weak self] in
            guard let self else { return }
            await self.perform(op, fields: fields)
            if interactive { self.busy = false }
            self.sending = false
            self.drain()
        }
    }

    private func receive(_ response: FriendSnapshot, requested: String?, after op: String) {
        guard let id = response.partial else {
            lastFullRead = Date()
            accept(response, after: op)
            return
        }
        // Never interpret one changed friend as the entire list. Reconcile
        // membership, invitation, or consent changes with a full read.
        guard id == requested, let previous = observed,
              let index = previous.members.firstIndex(where: { $0.id == id }),
              response.members.count == 1, response.members[0].id == id,
              previous.sharing == response.sharing, previous.code == response.code else {
            needsRefresh = true
            return
        }
        var raw = previous.members
        raw[index] = response.members[0]
        accept(FriendSnapshot(name: response.name, sharing: response.sharing, code: response.code,
                              expiresAt: response.expiresAt, members: raw), after: op)
    }

    private func accept(_ snapshot: FriendSnapshot, after action: String = "read") {
        connected = !snapshot.name.isEmpty
        nickname = snapshot.name
        observed = snapshot
        let now = Date()
        let incoming = snapshot.visible(at: now)
        alerts.observe(previous: members, members: incoming, at: now, resync: retry)
        members = incoming
        code = snapshot.code
        expiresAt = snapshot.expiresAt
        // A code alone is not a connection. Wait for the server to confirm a
        // successful join or an actual new member after issuing the code.
        let ids = members.map(\.id)
        let before = defaults.stringArray(forKey: Self.awaitingKey)
        let accepted = before.map { !Set(ids).subtracting($0).isEmpty } ?? false
        if action == "invite", code != nil {
            defaults.set(ids, forKey: Self.awaitingKey)
        } else if code == nil || action == "revoke" || action == "remove" {
            defaults.removeObject(forKey: Self.awaitingKey)
        }
        if !members.isEmpty && (action == "join" || accepted) {
            defaults.set(true, forKey: Self.consentKey)
            defaults.removeObject(forKey: Self.hideKey)
            pendingHide = false
        }
        if members.isEmpty { defaults.removeObject(forKey: Self.consentKey) }
        sharing = snapshot.sharing && !pendingHide && defaults.bool(forKey: Self.consentKey)
        if snapshot.sharing && !sharing { requestHide() }
        if !sharing { lastPublished = nil }
    }

    private func perform(_ op: String, fields: [String:String]) async {
        do {
            let sentAt = Date()
            let data = try await network.call(op,fields)
            let receipt = op == "update" && (try? JSONDecoder().decode(UpdateReceipt.self, from: data))?.ack == true
            let snapshot = receipt ? nil : try FriendSnapshot.decode(data)
            if op == "hide", snapshot?.sharing == false {
                defaults.removeObject(forKey: Self.hideKey)
                pendingHide = false
            }
            if op == "share" || op == "update", let day = fields["day"],
               let text = fields["minutes"], let minutes = Int(text) {
                // Remember exactly what was sent, even if another sample arrived in flight.
                let sent = SharedTime(day: day, minutes: minutes, studying: fields["studying"] == "true",
                                      runMinutes: fields["runMinutes"].flatMap(Int.init),
                                      weekMinutes: fields["weekMinutes"].flatMap(Int.init),
                                      tierUnits: fields["tierUnits"].flatMap(Int.init))
                lastPublished = (sentAt, sent)
            }
            if let snapshot { receive(snapshot, requested: fields["peer"], after: op) }
            if retry || (op != "read" && op != "update") { message = nil }
            retry = false
            nextAttempt = .distantPast
            if !members.isEmpty || (code != nil && (expiresAt?.timeIntervalSinceNow ?? 0) > 0) {
                await network.listen { [weak self] peer in Task { @MainActor in self?.invalidate(peer) } }
            } else {
                await network.close()
            }
        } catch let error as FriendSnapshot.Rejection {
            message = error.localizedDescription
            if error.error == "disabled" { sharing = false; needsRefresh = true }
            nextAttempt = Date().addingTimeInterval(30)
        } catch {
            message = error is DecodingError ? "친구 정보를 불러오지 못했어요." : error.localizedDescription
            retry = true
            nextAttempt = Date().addingTimeInterval(45)
        }
        schedule()
    }
}
