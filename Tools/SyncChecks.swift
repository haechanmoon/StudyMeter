import Foundation
import UserNotifications

// Compiled in a separate executable in place of MeterNetwork. No network calls.
@MainActor final class MeterNetwork {
    static var hasAccount = false
    static let configured = true
    static var failHiding = false
    static var log = [(op:String,fields:[String:String])]()
    static var notification: (@Sendable (String?) -> Void)?
    static var sharing = false
    static var fixture: [[String:Any]]?
    static var rooms: [[String:Any]] = []
    static func room(_ id: String, ids: [String], owner: String = "me") -> [String:Any] {
        ["id":id,"name":id,"owner":owner,"ids":ids,"allowInvites":true]
    }
    static var onUpdate: (() -> Void)?
    static var publications: [[String:String]] {
        log.filter { $0.op == "share" || $0.op == "update" }.map(\.fields)
    }
    func call(_ op: String, _ fields: [String:String]) async throws -> Data {
        precondition(fields["rooms"] == "1")
        Self.log.append((op,fields))
        Self.hasAccount = true
        if op == "hide" && Self.failHiding { throw URLError(.notConnectedToInternet) }
        if op == "hide" { Self.sharing = false }
        if op == "share" { Self.sharing = true }
        if op == "update" { Self.onUpdate?() }
        if op == "previewRoom" || op == "joinRoom" {
            guard fields["code"] == "CDEF1234" else { return Data(#"{"error":"code"}"#.utf8) }
            if op == "previewRoom" {
                return Data(#"{"id":"other","name":"other","ownerName":"나래","count":1}"#.utf8)
            }
            guard fields["room"] == "other" else { return Data(#"{"error":"code"}"#.utf8) }
            Self.rooms.append(Self.room("other",ids:["b","me"],owner:"b"))
        }
        if op == "createRoom" {
            Self.rooms.append(Self.room(fields["roomName"]!,ids:["me"]))
        }
        if let id = fields["room"] ?? fields["roomName"],
           let index = Self.rooms.firstIndex(where: { $0["id"] as? String == id }) {
            switch op {
            case "createRoom","roomInvite":
                Self.rooms[index]["code"] = "ABCD1234"
                Self.rooms[index]["expiresAt"] = Date().addingTimeInterval(1800).timeIntervalSince1970
            case "roomRevoke","roomRemove":
                Self.rooms[index]["code"] = nil
                Self.rooms[index]["expiresAt"] = nil
                if op == "roomRemove", let ids = Self.rooms[index]["ids"] as? [String] {
                    Self.rooms[index]["ids"] = ids.filter { $0 != fields["id"] }
                }
            case "roomPolicy":
                Self.rooms[index]["allowInvites"] = fields["allow"] == "true"
            case "leaveRoom":
                Self.rooms.remove(at:index)
            default: break
            }
        }
        let ids = Self.rooms.flatMap { $0["ids"] as? [String] ?? [] }
        let members: [[String:Any]] = Self.fixture ?? (ids.contains("b")
            ? [["id":"b","name":"나래","state":"study","minutes":70,"runMinutes":13,"weekMinutes":670,
                "updatedAt":Date().timeIntervalSince1970,"sparse":true]] : [])
        var row: [String:Any] = ["name":"하늘","sharing":Self.sharing,"members":members]
        if fields["peer"] == nil {
            row["me"] = "me"
            row["rooms"] = Self.rooms
            if op == "createRoom" { row["createdRoom"] = fields["roomName"] }
        }
        if op == "update", fields["sync"] == "2", !members.isEmpty {
            return Data(#"{"ack":true}"#.utf8)
        }
        if let id = fields["peer"] {
            row["partial"] = id
            row["members"] = members.filter { $0["id"] as? String == id }
        }
        return try JSONSerialization.data(withJSONObject:row)
    }
    func listen(_ changed: @escaping @Sendable (String?) -> Void) async { Self.notification = changed }
    func close() async { Self.notification = nil }
}

@main struct SyncChecks {
    static func checkCadence() {
        func active(_ minute: Int, day: String = "2026-12-29") -> SharedTime {
            SharedTime(day: day, minutes: minute, studying: true, runMinutes: minute,
                       weekMinutes: 140 + minute, tierUnits: minute * 60_000)
        }
        let stop = SharedTime(day: "2026-12-29", minutes: 60, studying: false)
        func due(_ val: SharedTime, _ old: SharedTime, _ time: Double, legacy: Bool = false) -> Bool {
            FriendSync.shouldPublish(val, after: old, elapsed: time, legacyOnline: legacy)
        }
        precondition(!due(active(5), active(0), 299))
        precondition(due(active(5), active(0), 300))
        precondition(due(active(2), active(0), 120, legacy: true))
        precondition(!due(active(2), active(0), 120))
        precondition(due(active(60), stop, 1) && due(stop, active(60), 1))
        precondition(due(active(0, day: "2026-12-30"), active(60), 1))
        precondition(due(active(12), active(30), 1))
        precondition(!due(stop, stop, 86_400, legacy: true))
        precondition(due(SharedTime(day: stop.day, minutes: 59, studying: false), stop, 1))
        // One full day at 10s ticks, including eight sessions and sixteen hours at rest.
        var last: SharedTime?
        var sent = 0, count = 0
        for tick in stride(from: 0, to: 86400, by: 10) {
            let slot = tick / 5400, second = tick % 5400
            let minute = min(8, slot) * 60 + (slot < 8 ? min(60, second / 60) : 0)
            let study = slot < 8 && second < 3600
            let value = SharedTime(day: stop.day, minutes: minute, studying: study,
                                   runMinutes: second / 60, weekMinutes: 600 + minute,
                                   tierUnits: 60_000 * minute)
            if FriendSync.shouldPublish(value, after: last, elapsed: Double(tick - sent), legacyOnline: false) {
                count += 1
                sent = tick
                last = value
            }
        }
        precondition(count == 104)
        print("PASS 24-hour simulation: 8 one-hour sessions, 104 publications, no idle repeats")
    }

    @MainActor static func main() async throws {
        checkCadence()
        let domain = "test." + UUID().uuidString
        let defaults = UserDefaults(suiteName:domain)!
        defer { defaults.removePersistentDomain(forName:domain) }
        let f = Friends(defaults:defaults,banners:TestBanners())
        let day = StudyDay.key(Date())
        func wait() async throws { try await Task.sleep(for:.milliseconds(60)) }
        f.resume()
        f.refresh()
        f.update(day:day,minutes:42,studyingUntil:Date().addingTimeInterval(75),runMinutes:18)
        try await wait()
        precondition(!MeterNetwork.hasAccount && MeterNetwork.log.isEmpty)
        f.createRoom("하늘",roomName:"first")
        try await wait()
        precondition(!f.sharing && f.connected && f.selectedRoom?.code == "ABCD1234")
        precondition(f.roomAction == 1 && f.createdRoom == "first" && f.me == "me")
        f.roomRevoke("first")
        try await wait()
        precondition(f.selectedRoom?.code == nil && !f.sharing && MeterNetwork.log.last?.op == "roomRevoke")
        f.roomPolicy("first",allow:false)
        try await wait()
        precondition(f.selectedRoom?.allowInvites == false && f.roomAction == 3)
        f.roomInvite("first")
        let activeUntil = Date().addingTimeInterval(80)
        let credit = 25_200 * 360_000
        f.update(day:day,minutes:53,studyingUntil:activeUntil,runMinutes:23,weekMinutes:453,tierUnits:credit)
        try await wait()
        precondition(f.selectedRoom?.code != nil && !f.sharing && MeterNetwork.publications.isEmpty)
        precondition(!MeterNetwork.log.contains { $0.fields["minutes"] != nil || $0.fields["runMinutes"] != nil ||
                     $0.fields["weekMinutes"] != nil || $0.fields["tierUnits"] != nil })
        MeterNetwork.rooms[0]["ids"] = ["me","b"]
        MeterNetwork.notification?(nil)
        try await wait()
        precondition(f.members.first?.studying == true && f.members.first?.minutes == 70 && f.roomAction == 4)
        precondition(f.members.first?.runMinutes == 13 && f.members.first?.weekMinutes == 670)
        precondition(f.sharing && MeterNetwork.log.last?.op == "share")
        precondition(f.members.first?.tierUnits == nil) // Legacy peer.
        precondition(MeterNetwork.publications == [["rooms":"1","sync":"2","day":day,"minutes":"53","studying":"true","runMinutes":"23",
                     "weekMinutes":"453","tierUnits":String(credit)]])
        let afterShare = MeterNetwork.log.count
        f.update(day:day,minutes:53,studyingUntil:activeUntil,runMinutes:23,weekMinutes:453,tierUnits:credit+1)
        try await wait()
        precondition(MeterNetwork.log.count == afterShare)
        // Interleaved run, weekly, tier and daily increments stay local until the next checkpoint.
        for i in 1...4 {
            f.update(day:day,minutes:53+i,studyingUntil:activeUntil,runMinutes:23+i,
                     weekMinutes:453+i,tierUnits:credit+i*360_000)
            try await wait()
        }
        precondition(MeterNetwork.log.count == afterShare)
        f.update(day:day,minutes:57,studyingUntil:.distantPast,runMinutes:27,
                 weekMinutes:457,tierUnits:credit+4*360_000)
        try await wait()
        precondition(MeterNetwork.log.last?.fields == ["rooms":"1","day":day,"minutes":"57","studying":"false",
                     "weekMinutes":"457","tierUnits":String(credit+4*360_000),"sync":"2"])
        precondition(f.members.count == 1 && f.sharing)
        // A correction while stopped still publishes without starting an idle loop.
        f.update(day:day,minutes:54,studyingUntil:nil)
        try await wait()
        precondition(MeterNetwork.log.count == afterShare+2 && MeterNetwork.log.last?.fields["minutes"] == "54")
        let afterExpiry = MeterNetwork.log.count
        f.update(day:day,minutes:54,studyingUntil:nil)
        try await wait()
        precondition(MeterNetwork.log.count == afterExpiry)
        // Remove the last friend before the update response reaches Friends.
        MeterNetwork.failHiding = true
        MeterNetwork.onUpdate = { f.roomRemove("first",id:"b") }
        f.update(day:day,minutes:54,studyingUntil:activeUntil,runMinutes:1)
        try await wait()
        MeterNetwork.onUpdate = nil
        precondition(f.members.isEmpty && MeterNetwork.sharing)
        precondition(!f.sharing && f.pendingHide && MeterNetwork.log.last?.op == "hide")
        f.update(day:day,minutes:55,studyingUntil:activeUntil,runMinutes:2)
        let after = Friends(defaults:defaults,banners:TestBanners())
        MeterNetwork.failHiding = false
        after.resume()
        try await wait()
        precondition(!after.pendingHide && !after.sharing && !MeterNetwork.sharing)
        precondition(!MeterNetwork.log.contains { $0.fields["minutes"] == "55" })
        precondition(after.members.isEmpty)

        // Old consent and stale direct-only contacts must never start room sharing.
        let legacyDomain = "test." + UUID().uuidString
        let legacyDefaults = UserDefaults(suiteName:legacyDomain)!
        defer { legacyDefaults.removePersistentDomain(forName:legacyDomain) }
        legacyDefaults.set(true,forKey:"meter.allowSharing")
        MeterNetwork.log = []
        MeterNetwork.rooms = []
        MeterNetwork.fixture = [["id":"a","name":"가람","state":"study","minutes":50,
                                 "updatedAt":Date().timeIntervalSince1970]]
        let joiner = Friends(defaults:legacyDefaults,banners:TestBanners())
        joiner.update(day:day,minutes:37,studyingUntil:activeUntil,runMinutes:7)
        joiner.resume()
        try await wait()
        precondition(joiner.members.isEmpty && !joiner.sharing && MeterNetwork.publications.isEmpty)
        MeterNetwork.fixture = nil
        joiner.previewRoom("invalid")
        joiner.previewRoom("0000-0000")
        try await wait()
        precondition(MeterNetwork.log.filter { $0.op == "previewRoom" }.count == 1 && joiner.message != nil)
        precondition(joiner.roomAction == 0 && joiner.preview == nil)
        joiner.previewRoom("cdef-1234")
        try await wait()
        precondition(joiner.preview?.ownerName == "나래" && joiner.preview?.count == 1 && joiner.roomAction == 1)
        precondition(joiner.rooms.isEmpty && !joiner.sharing && MeterNetwork.publications.isEmpty)
        joiner.joinRoom("하늘",code:"cdef-1234",room:joiner.preview!.id)
        try await wait()
        precondition(joiner.preview == nil && joiner.selectedRoom?.owner == "b" && joiner.roomAction == 2)
        precondition(joiner.members.count == 1 && joiner.sharing && MeterNetwork.log.last?.op == "share")
        precondition(MeterNetwork.publications == [["rooms":"1","sync":"2","day":day,"minutes":"37","studying":"true","runMinutes":"7"]])
        joiner.createRoom("하늘",roomName:"second")
        try await wait()
        precondition(joiner.rooms.count == 2 && joiner.selectedRoom?.id == "second")
        precondition(joiner.members(in:joiner.selectedRoom).isEmpty && joiner.studyingCount == 1)
        let beforeSwitch = MeterNetwork.log.count
        joiner.selectRoom("other")
        joiner.selectRoom("not-a-member")
        precondition(joiner.selectedRoom?.id == "other" && joiner.members(in:joiner.selectedRoom).count == 1)
        precondition(MeterNetwork.log.count == beforeSwitch && joiner.roomAction == 3)
        joiner.leaveRoom("other")
        try await wait()
        precondition(joiner.selectedRoom?.id == "second" && joiner.members.isEmpty && !joiner.sharing)
        precondition(MeterNetwork.log.last?.op == "hide" && joiner.roomAction == 4)
        print("PASS Room creation, invite policy, revoke, preview, join, switch, leave, legacy privacy, invalid codes, totals, run expiry, in-flight removal and deferred hide")
        // Build only. No authorization dialog or real notifications during tests.
        let first = MacStudyBanners.testRequest()
        let next = MacStudyBanners.testRequest()
        precondition(first.identifier != next.identifier && first.identifier.hasPrefix("diagnostic.studyStart."))
        precondition(first.trigger == nil && first.content.threadIdentifier == "study-start-test")
        precondition(first.content.title.contains("테스트") && first.content.body.contains("이 Mac"))
        precondition(first.content.sound == nil && first.content.userInfo.isEmpty)
        print("PASS Isolated local notification test identifiers and payload, no friend data")
        try await checkStartAlerts()
        try await checkMenuCounts()
    }
}

// Notifications are entirely local. Never use the Mac notification center here.
@MainActor private final class TestBanners: FriendBannerService {
    var authorized = true
    var checks: [Bool] = []
    var delivered: [String] = []
    var cleared: [String] = []
    var onCheck: (() -> Void)?

    func allowed(request: Bool) async throws -> Bool {
        checks.append(request)
        onCheck?()
        return authorized
    }

    func send(id: String, name: String) async throws {
        delivered.append(id + ":" + name)
    }

    func clear(id: String) { cleared.append(id) }
}

@MainActor private func checkStartAlerts() async throws {
    let domain = "test.alerts." + UUID().uuidString
    let defaults = UserDefaults(suiteName: domain)!
    defer { defaults.removePersistentDomain(forName: domain) }
    let sink = TestBanners()
    let alerts = StudyStartAlerts(defaults: defaults, service: sink)
    let now = Date(timeIntervalSince1970: 1_700_043_200)
    func status(_ id: String, _ state: String, _ t: TimeInterval, run: Int? = nil) -> FriendStatus {
        FriendStatus(id:id, name:"친구"+id, minutes:70, state:state,
                     updatedAt:now.addingTimeInterval(t), runMinutes:run)
    }
    let a = status("a","rest",-10)
    let b = status("b","rest",-10)
    let first = status("a","study",0)
    let second = status("b","study",0)
    let stale = status("a","study",-61)
    precondition(!FriendActivity.started(stale,after:status("a","rest",-90),at:now))
    precondition(!FriendActivity.started(first,after:status("a","rest",0),at:now))
    precondition(!FriendActivity.started(first,after:status("a","private",-2),at:now))
    precondition(!FriendActivity.started(first,after:b,at:now))
    precondition(!FriendActivity.started(status("a","study",0,run:17),after:status("a","offline",-210),at:now))
    let peers = FriendSnapshot(name:"나",sharing:true,code:nil,expiresAt:nil,members:[first,second])
    precondition(FriendActivity.count(peers.visible(at:now.addingTimeInterval(179))) == 2)
    precondition(FriendActivity.count(peers.visible(at:now.addingTimeInterval(180))) == 0)

    // Default off and never ask for permission until this friend is enabled.
    alerts.canInterrupt = { true }
    alerts.observe(previous:[],members:[a,b],at:now)
    alerts.observe(previous:[a,b],members:[first,b],at:now)
    await alerts.checkPermission()
    await alerts.set(true, for:"stranger")
    precondition(alerts.enabled.isEmpty && sink.checks.isEmpty)
    sink.authorized = false
    await alerts.set(true, for:"a")
    precondition(alerts.enabled.isEmpty && alerts.issue != nil)
    sink.authorized = true
    await alerts.set(true, for:"a")
    precondition(alerts.enabled == ["a"] && alerts.issue == nil)
    // Enabling an ongoing study, another friend's start, resync and repeated
    // study heartbeats must all be silent.
    alerts.observe(previous:[first,b],members:[first,second],at:now)
    alerts.observe(previous:[a,b],members:[first,b],at:now,resync:true)
    alerts.observe(previous:[first,b],members:[first,b],at:now)
    try await Task.sleep(for:.milliseconds(20))
    precondition(sink.delivered.isEmpty && sink.checks == [true,true])

    func startA(_ t: TimeInterval) async throws {
        let rest = status("a","rest",t-1)
        let study = status("a","study",t)
        alerts.observe(previous:[rest,b],members:[study,b],at:now.addingTimeInterval(t))
        try await Task.sleep(for:.milliseconds(20))
    }
    sink.authorized = false
    try await startA(2)
    precondition(alerts.issue != nil && sink.delivered.isEmpty && sink.checks.last == false)
    sink.authorized = true
    await alerts.checkPermission()
    precondition(alerts.issue == nil)
    alerts.canInterrupt = { false }
    try await startA(4)
    alerts.canInterrupt = { true }
    alerts.observe(previous:[first,b],members:[status("a","study",5),b],at:now.addingTimeInterval(5))
    // A switch to local study while waiting for the OS must block delivery too.
    sink.onCheck = { alerts.canInterrupt = { false } }
    try await startA(6)
    sink.onCheck = nil
    alerts.canInterrupt = { true }
    // A peer who stopped before the permission check finished gets no alert.
    sink.onCheck = { alerts.observe(previous:[first,b],members:[a,b],at:now.addingTimeInterval(9)) }
    try await startA(8)
    sink.onCheck = nil
    precondition(sink.delivered.isEmpty)
    try await startA(10)
    await alerts.set(true,for:"b")
    alerts.observe(previous:[first,b],members:[first,status("b","study",11)],at:now.addingTimeInterval(11))
    try await Task.sleep(for:.milliseconds(20))
    precondition(sink.delivered == ["a:친구a","b:친구b"])
    // Persist preferences and the one-hour per-friend cooldown over a restart.
    let restored = StudyStartAlerts(defaults:defaults,service:sink)
    restored.canInterrupt = { true }
    precondition(restored.enabled == ["a","b"])
    restored.observe(previous:[],members:[first,second],at:now)
    for t: TimeInterval in [3609,3610] {
        let rest = [status("a","rest",t-0.5),status("b","rest",t-0.5)]
        let active = [status("a","study",t),status("b","study",t)]
        restored.observe(previous:rest,members:active,at:now.addingTimeInterval(t))
        restored.observe(previous:active,members:active,at:now.addingTimeInterval(t))
        try await Task.sleep(for:.milliseconds(20))
        precondition(sink.delivered.count == (t == 3609 ? 2 : 3))
    }
    precondition(sink.delivered.last == "a:친구a")
    await restored.set(false, for:"a")
    restored.observe(previous:[a,b],members:[b],at:now.addingTimeInterval(3620))
    restored.observe(previous:[b],members:[],at:now.addingTimeInterval(3621))
    precondition(sink.cleared == ["a","b"])
    precondition(StudyStartAlerts(defaults:defaults,service:sink).enabled.isEmpty)
    print("PASS Local opt-in, denied and revoked permission, active study suppression, stale statuses, in-flight changes, per-friend cooldown and persistence")
}

@MainActor private func checkMenuCounts() async throws {
    let domain = "test.counts." + UUID().uuidString
    let defaults = UserDefaults(suiteName:domain)!
    defer { defaults.removePersistentDomain(forName:domain) }
    let sink = TestBanners()
    let friends = Friends(defaults:defaults,banners:sink)
    friends.alerts.canInterrupt = { true }
    MeterNetwork.hasAccount = true
    MeterNetwork.sharing = false
    MeterNetwork.log = []
    MeterNetwork.rooms = [
        MeterNetwork.room("first",ids:["me","a","b","old"]),
        MeterNetwork.room("second",ids:["me","a","hidden"]),
        MeterNetwork.room("third",ids:["me","hidden"]),
        MeterNetwork.room("foreign",ids:["x","y"],owner:"x")
    ]
    // Feed complete snapshots through the same decode/accept path as live sync.
    func snapshot(_ a: String, _ b: String, count: Int) async throws {
        let seen = Date().timeIntervalSince1970
        MeterNetwork.fixture = [
            ["id":"a","name":"지우","state":a,"minutes":30,"updatedAt":seen],
            ["id":"b","name":"수현","state":b,"minutes":45,"updatedAt":seen],
            ["id":"old","name":"오래됨","state":"study","minutes":30,"updatedAt":seen-200],
            ["id":"hidden","name":"비공개","state":"private"],
            ["id":"me","name":"하늘","state":"study","minutes":20,"updatedAt":seen],
            ["id":"x","name":"외부","state":"study","minutes":20,"updatedAt":seen],
            ["id":"a","name":"지우","state":a,"minutes":30,"updatedAt":seen]
        ]
        friends.refresh()
        try await Task.sleep(for:.milliseconds(40))
        precondition(friends.studyingCount == count)
        precondition(friends.rooms.count == 3 && friends.members.count == 4)
        precondition(friends.members(in:friends.rooms[0]).count == 3)
        precondition(friends.members(in:friends.rooms[1]).count == 2)
    }
    try await snapshot("rest","rest",count:0)
    await friends.alerts.set(true,for:"a")
    for _ in 0..<2 {
        try await snapshot("study","rest",count:1)
        try await snapshot("study","study",count:2)
        try await snapshot("rest","rest",count:0)
    }
    precondition(sink.delivered == ["a:지우"])
    precondition(MeterNetwork.log.count == 7 && MeterNetwork.log.allSatisfy { $0.op == "read" })
    friends.refreshIfStale()
    try await Task.sleep(for:.milliseconds(40))
    precondition(MeterNetwork.log.count == 7)
    // The unrequested row must not change. A partial read cannot withdraw consent
    // or wipe another friend's notification settings, including during reconnect.
    MeterNetwork.fixture?[0]["minutes"] = 44
    MeterNetwork.fixture?[1]["minutes"] = 61
    MeterNetwork.notification?("b")
    try await Task.sleep(for:.milliseconds(60))
    precondition(MeterNetwork.log.last?.fields == ["rooms":"1","peer":"b"])
    precondition(friends.members.count == 4 && friends.alerts.enabled == ["a"])
    precondition(friends.members.first { $0.id == "a" }?.minutes == 30)
    precondition(friends.members.first { $0.id == "b" }?.minutes == 61)
    MeterNetwork.notification?(nil)
    try await Task.sleep(for:.milliseconds(60))
    precondition(MeterNetwork.log.last?.fields == ["rooms":"1"])
    precondition(friends.members.first { $0.id == "a" }?.minutes == 44)
    MeterNetwork.fixture?.removeAll { $0["id"] as? String == "b" }
    MeterNetwork.notification?("b")
    try await Task.sleep(for:.milliseconds(60))
    precondition(!friends.members.contains { $0.id == "b" } && friends.alerts.enabled == ["a"])
    precondition(MeterNetwork.log.suffix(2).map { $0.fields } == [["rooms":"1","peer":"b"],["rooms":"1"]])
    print("PASS Targeted peer read, unrelated rows and opt-ins preserved, membership reconciliation")
    friends.roomRemove("first",id:"a")
    try await Task.sleep(for:.milliseconds(40))
    precondition(friends.members.contains { $0.id == "a" } && friends.alerts.enabled == ["a"])
    precondition(!friends.members(in:friends.rooms[0]).contains { $0.id == "a" })
    friends.roomRemove("second",id:"a")
    try await Task.sleep(for:.milliseconds(40))
    precondition(!friends.members.contains { $0.id == "a" } && friends.alerts.enabled.isEmpty)
    precondition(sink.cleared == ["a"] && sink.delivered == ["a:지우"])
    MeterNetwork.fixture = nil
    print("PASS Three rooms, deduplicated sidebar/menu count 0→1→2→0 twice, no extra requests, no stale or private members counted, disconnect clears notifications")
}
