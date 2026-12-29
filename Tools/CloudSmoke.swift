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
