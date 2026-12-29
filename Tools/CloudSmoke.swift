import Foundation

// This executable is built separately, never linked into the app. No invitation
// code, member ID, token, or server-provided error is printed to the terminal.
private struct Failure: LocalizedError {
    let errorDescription: String?
    init(_ message: String) { errorDescription = message }
}

private struct Snapshot: Decodable {
    struct Member: Decodable {
        let id: String
        let name: String
        let minutes: Int?
        let runMinutes: Int?
        let state: String
        let sparse: Bool?
    }
    struct Room: Decodable {
        let id: String
        let name: String
        let owner: String
        let ids: [String]
        let allowInvites: Bool
        let code: String?
        let expiresAt: Double?
    }
    let me: String?
    let rooms: [Room]?
    let createdRoom: String?
    let name: String
    let sharing: Bool
    let code: String?
    let members: [Member]
    let partial: String?

    func onlyFriend(_ name: String, state: String, minutes: Int?, runMinutes: Int? = nil) throws -> Member {
        guard members.count == 1, let friend = members.first, !friend.id.isEmpty,
              friend.name == name, friend.state == state, friend.minutes == minutes,
              friend.runMinutes == runMinutes else {
            throw Failure("친구의 이름, 공개 상태 또는 시간이 예상과 달라요.")
        }
        return friend
    }
}

private actor Notifications {
    private(set) var count = 0
    private(set) var lastPeer: String?
    func increment(_ peer: String?) { count += 1; lastPeer = peer }

    // Only inspect local callback counts. Reading the database in this loop
    // would hide failures of the private Realtime channel.
    func awaitChange(on network: MeterNetwork, since baseline: (Int, Int)? = nil) async throws {
        let deadline = ContinuousClock.now + .seconds(16)
        let minimum = baseline.map { $0.1 + 1 } ?? 0
        let target = (baseline?.0 ?? 0) + 1
        while ContinuousClock.now < deadline {
            if count >= target, await network.broadcasts >= minimum { return }
            try await Task.sleep(for: .milliseconds(50))
        }
        throw Failure(baseline == nil ? "비공개 채널에 연결되지 않았어요." : "상태 변경 알림을 받지 못했어요.")
    }
}

@main private struct CloudSmoke {
    static func day() -> String {
        let formatter = DateFormatter()
        formatter.locale = Locale(identifier: "en_US_POSIX")
        formatter.calendar = Calendar(identifier: .gregorian)
        formatter.timeZone = TimeZone(identifier: "Asia/Seoul")
        formatter.dateFormat = "yyyy-MM-dd"
        return formatter.string(from: Date().addingTimeInterval(-5 * 3600))
    }

    static func rpc(_ peer: MeterNetwork, _ op: String, _ fields: [String: String] = [:]) async throws -> Data {
        let data: Data
        do { data = try await peer.call(op, fields) }
        catch { throw Failure("\(op) 요청 실패 — \(error.localizedDescription)") }
        guard let result = try? JSONSerialization.jsonObject(with: data) as? [String: Any],
              result["error"] == nil || result["error"] is NSNull,
              result["ok"] as? Bool != false else { throw Failure("\(op) 요청이 거절됐어요.") }
        return data
    }

    static func snapshot(_ peer: MeterNetwork, _ op: String = "read",
                         _ fields: [String: String] = [:]) async throws -> Snapshot {
        let data = try await rpc(peer, op, fields)
        guard let state = try? JSONDecoder().decode(Snapshot.self, from: data) else {
            throw Failure("\(op) 응답의 형식이 예상과 달라요.")
        }
        return state
    }

    static func exercise(_ alpha: MeterNetwork, _ beta: MeterNetwork) async throws {
        let invite = try await snapshot(alpha, "invite", ["name": "ALPHA"])
        guard invite.name == "ALPHA", !invite.sharing, invite.members.isEmpty,
              let code = invite.code, !code.isEmpty else { throw Failure("새 초대장의 기본값이 잘못됐어요.") }
        let join = try await snapshot(beta, "join", ["name": "BETA", "code": code])
        guard join.name == "BETA", !join.sharing else { throw Failure("가입할 때 공유가 켜졌어요.") }
        _ = try join.onlyFriend("ALPHA", state: "private", minutes: nil)
        let connected = try await snapshot(alpha)
        guard connected.code == nil else { throw Failure("사용한 초대 코드가 남아 있어요.") }
        let friend = try connected.onlyFriend("BETA", state: "private", minutes: nil)
        print("✓ 두 계정 연결과 양쪽 기본 비공개 상태 확인")

        let notices = Notifications()
        await alpha.listen { id in Task { await notices.increment(id) } }
        try await notices.awaitChange(on: alpha)
        print("✓ ALPHA 비공개 채널 연결")

        for (op, state) in [("share", "study"), ("update", "rest"), ("hide", "private")] {
            let sharing = state != "private"
            let fields = sharing ? ["day": day(), "minutes": "12", "studying": String(state == "study"),
                                    "runMinutes": state == "study" ? "7" : "0"] : [:]
            // Capture counts before the RPC, as a broadcast may beat the HTTP response.
            let baseline = (await notices.count, await alpha.broadcasts)
            let sent = try await snapshot(beta, op, fields)
            guard sent.sharing == sharing else { throw Failure("\(op) 이후 공유 상태가 잘못됐어요.") }
            try await notices.awaitChange(on: alpha, since: baseline)
            let seen = try await snapshot(alpha)
            _ = try seen.onlyFriend("BETA", state: state, minutes: sharing ? 12 : nil,
                                    runMinutes: state == "study" ? 7 : nil)
            print("✓ 실시간 알림과 친구 화면 응답 확인 (\(state))")
        }

        for (op, active, minutes) in [("share", true, 12), ("update", true, 17), ("update", false, 18)] {
            let baseline = (await notices.count, await alpha.broadcasts)
            let fields = ["sync": "2", "day": day(), "minutes": String(minutes), "studying": String(active),
                          "runMinutes": active ? String(minutes-11) : "0", "weekMinutes": String(300+minutes)]
            let data = try await rpc(beta, op, fields)
            if op == "update" {
                guard let ack = try? JSONDecoder().decode([String:Bool].self, from: data), ack == ["ack":true] else {
                    throw Failure("시간 갱신 응답이 예상과 달라요.")
                }
            }
            try await notices.awaitChange(on: alpha, since: baseline)
            guard await notices.lastPeer == friend.id else { throw Failure("변경된 친구가 확인되지 않아요.") }
            let read = try await rpc(alpha, "read", ["peer":friend.id])
            let list = try JSONDecoder().decode(Snapshot.self, from: read)
            let entry = try list.onlyFriend("BETA", state:active ? "study" : "rest", minutes:minutes,
                                            runMinutes: active ? minutes-11 : nil)
            guard entry.sparse == true, list.partial == friend.id else { throw Failure("친구별 조회 실패") }
            print("✓ 친구 한 명 갱신, 공부 중 \(active), \(minutes)분, 갱신 응답 \(data.count)B, 조회 응답 \(read.count)B")
        }

        await alpha.close()
        _ = try await rpc(alpha, "remove", ["id": friend.id])
        let afterAlpha = try await snapshot(alpha)
        let afterBeta = try await snapshot(beta)
        guard afterAlpha.members.isEmpty, afterBeta.members.isEmpty else { throw Failure("친구 연결이 남아 있어요.") }
        print("✓ 두 계정 모두 연결 해제 확인")
    }

    // Reuse only the two temporary compatibility accounts. A room-aware
    // read opts the profile out of the old pair model permanently.
    static func exerciseRooms(_ alpha: MeterNetwork, _ beta: MeterNetwork) async throws {
        func rooms(_ peer: MeterNetwork, _ op: String = "read",
                   _ fields: [String: String] = [:]) async throws -> Snapshot {
            let view = try await snapshot(peer, op, fields.merging(["rooms":"1"]) { _, mode in mode })
            guard view.rooms != nil, view.me != nil, view.code == nil, view.partial == nil else {
                throw Failure("스터디방 응답의 형식이 예상과 달라요.")
            }
            return view
        }
        let created = try await rooms(alpha, "createRoom", ["name":"ALPHA", "roomName":"StudyMeter test"])
        guard let room = created.rooms?.first, room.id == created.createdRoom,
              let code = room.code, code.count == 8, room.owner == created.me, room.allowInvites,
              room.ids == [room.owner], (room.expiresAt ?? 0) > Date().timeIntervalSince1970,
              !created.sharing, created.members.isEmpty else { throw Failure("방 만들기 또는 초대 코드 발급 실패") }
        let fields = ["room":room.id]
        let preview = try await rpc(beta, "previewRoom", ["rooms":"1","code":code])
        guard let summary = try JSONSerialization.jsonObject(with: preview) as? [String:Any],
              summary.count == 4, summary["id"] as? String == room.id, summary["count"] as? Int == 1,
              summary["name"] as? String == room.name, summary["ownerName"] as? String == "ALPHA" else {
            throw Failure("참여 전 방 정보가 예상과 달라요.")
        }
        let before = try await rooms(beta)
        guard before.rooms?.isEmpty == true, !before.sharing, before.members.isEmpty else {
            throw Failure("미리보기만으로 참여하거나 정보가 공개됐어요.")
        }
        let notices = Notifications()
        await alpha.listen { id in Task { await notices.increment(id) } }
        try await notices.awaitChange(on: alpha)
        let baseline = (await notices.count, await alpha.broadcasts)
        let joined = try await rooms(beta, "joinRoom", ["room":room.id, "code":code, "name":"BETA"])
        try await notices.awaitChange(on: alpha, since: baseline)
        let connected = try await rooms(alpha)
        let peer = try connected.onlyFriend("BETA", state:"private", minutes:nil)
        guard joined.rooms?.first?.code == nil, joined.rooms?.first?.id == room.id,
              joined.me == peer.id, Set(connected.rooms?.first?.ids ?? []) == [room.owner,peer.id],
              await notices.lastPeer == nil else { throw Failure("방 참여 또는 멤버 변경 알림 실패") }
        print("✓ 스터디방 생성, 미리보기, 코드 참여 및 실시간 멤버 변경 확인")

        for studying in [true, false] {
            let baseline = (await notices.count, await alpha.broadcasts)
            let payload = ["rooms":"1","day":day(),"sync":"2","studying":String(studying),
                           "minutes":"20","runMinutes":studying ? "2" : "0","weekMinutes":"100"]
            _ = try await rpc(beta, studying ? "share" : "update", payload)
            try await notices.awaitChange(on: alpha, since: baseline)
            guard await notices.lastPeer == peer.id else { throw Failure("스터디방 변경 알림 실패") }
            let read = try await snapshot(alpha, "read", ["rooms":"1","peer":peer.id])
            _ = try read.onlyFriend("BETA", state:studying ? "study" : "rest", minutes:20,
                                    runMinutes:studying ? 2 : nil)
            guard read.partial == peer.id else { throw Failure("스터디방 멤버별 조회 실패") }
        }
        await alpha.close()
        let issued = try await rooms(beta, "roomInvite", fields)
        guard let issuedCode = issued.rooms?.first?.code, issuedCode != code else {
            throw Failure("멤버 초대 코드 발급 실패")
        }
        _ = try await rooms(alpha, "roomPolicy", ["room":room.id, "allow":"false"])
        let restricted = try await rooms(beta)
        guard restricted.rooms?.first?.allowInvites == false, restricted.rooms?.first?.code == nil else {
            throw Failure("방장 전용 모드에서 멤버 코드가 남아 있어요.")
        }
        let left = try await rooms(beta, "leaveRoom", fields)
        let solo = try await rooms(alpha)
        guard left.rooms?.isEmpty == true, left.members.isEmpty,
              solo.members.isEmpty, solo.rooms?.first?.ids == [room.owner] else { throw Failure("방 나가기 실패") }
        _ = try await rooms(beta, "hide")
        print("✓ 스터디방 실시간 공부 시작·정지, 멤버 초대, 초대 권한 전환 및 나가기 확인")
    }

    static func main() async {
        guard CommandLine.arguments == [CommandLine.arguments[0], "--live"], MeterNetwork.configured else {
            print("cloudtest.sh --live와 테스트용 설정 파일이 필요해요.")
            exit(2)
        }
        let root = FileManager.default.temporaryDirectory.appendingPathComponent("meter-smoke-" + UUID().uuidString)
        let alpha = MeterNetwork(testSession: root.appendingPathComponent("alpha/session.json"))
        let beta = MeterNetwork(testSession: root.appendingPathComponent("beta/session.json"))
        var failed = false
        do {
            try FileManager.default.createDirectory(at: root, withIntermediateDirectories: false,
                                                    attributes: [.posixPermissions: 0o700])
            try await exercise(alpha, beta)
            try await exerciseRooms(alpha, beta)
        } catch {
            print("✗ \(error.localizedDescription)")
            failed = true
        }
        // Do not call forget on an unused account. That would create a new one.
        for peer in [alpha, beta] {
            await peer.close()
            guard await peer.sessionExists else { continue }
            do {
                let cleared = try await snapshot(peer, "forget")
                guard cleared.name.isEmpty, !cleared.sharing, cleared.members.isEmpty else {
                    throw Failure("삭제 후 프로필이 남아 있어요.")
                }
            }
            catch {
                print("✗ 테스트 프로필 정리 실패 — \(error.localizedDescription)")
                failed = true
            }
        }
        do { try FileManager.default.removeItem(at: root) }
        catch {
            print("✗ 임시 세션 정리 실패")
            failed = true
        }
        if failed { exit(1) }
        print("✓ 테스트 프로필 및 임시 세션 정리 완료")
    }
}
