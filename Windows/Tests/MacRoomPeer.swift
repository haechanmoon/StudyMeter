#if METER_TEST
import Foundation

// The cross-platform smoke test compiles this helper separately on macOS.
// Its stdin/stdout pipe is private to the Windows-room test process. It never
// reads an installed profile and never writes account data to the repository.
@main
private enum MacRoomPeer {
    private struct Failed: Error { }

    private struct Snapshot: Decodable {
        struct Room: Decodable {
            let id: String
            let code: String?
        }
        struct Member: Decodable {
            let id: String
            let state: String
            let minutes: Int?
            let weekMinutes: Int?
            let runMinutes: Int?
            let tierUnits: Int?
        }
        let rooms: [Room]?
        let members: [Member]
        let createdRoom: String?
    }

    private static func send(_ text: String) {
        FileHandle.standardOutput.write(Data((text + "\n").utf8))
    }

    private static func rpc(_ network: MeterNetwork, _ action: String, _ args: [String:String] = [:]) async throws -> Data {
        let result = try await network.call(action, args.merging(["rooms":"1"]) { _, right in right })
        guard let row = try JSONSerialization.jsonObject(with: result) as? [String: Any], row["error"] == nil
            else { throw Failed() }
        return result
    }

    private static func read(_ network: MeterNetwork, _ op: String = "read", _ fields: [String:String] = [:]) async throws -> Snapshot {
        let data = try await rpc(network, op, fields)
        return try JSONDecoder().decode(Snapshot.self, from: data)
    }

    private static func study(_ network: MeterNetwork, on: Bool) async throws {
        let formatter = DateFormatter()
        formatter.locale = Locale(identifier: "en_US_POSIX")
        formatter.timeZone = TimeZone(identifier: "Asia/Seoul")
        formatter.dateFormat = "yyyy-MM-dd"
        var fields = ["day": formatter.string(from: Date().addingTimeInterval(-5 * 3600)),
                      "studying": on ? "true" : "false", "sync":"2", "minutes": on ? "17" : "18",
                      "weekMinutes": on ? "317" : "318", "tierUnits":"3600000"]
        if on { fields["runMinutes"] = "4" }
        _ = try await rpc(network, on ? "share" : "update", fields)
    }

    private static func verify(_ network: MeterNetwork, active: Bool) async throws -> String {
        // Only read in response to socket events, even during the live test.
        var seen = 0
        for _ in 0..<160 {
            let events = await network.broadcasts
            if events > seen {
                seen = events
                let view = try await read(network)
                if view.members.count == 1, let peer = view.members.first,
                   peer.state == (active ? "study" : "rest"), peer.minutes == (active ? 31 : 32),
                   peer.weekMinutes == (active ? 431 : 432), peer.runMinutes == (active ? 6 : nil),
                   peer.tierUnits == (active ? 7200000 : 7560000) {
                    return peer.id
                }
            }
            try await Task.sleep(for: .milliseconds(125))
        }
        throw Failed()
    }

    private static func scenario(_ network: MeterNetwork) async throws {
        func create(_ name: String) async throws -> Snapshot.Room {
            let response = try await read(network, "createRoom", ["name":"Mac QA","roomName":name])
            guard let room = response.rooms?.first(where: { $0.id == response.createdRoom }), room.code != nil
                else { throw Failed() }
            return room
        }
        let first = try await create("StudyMeter QA 1")
        let second = try await create("StudyMeter QA 2")
        let (stream, ready) = AsyncStream<Bool>.makeStream()
        await network.listen { _ in ready.yield(true) }
        let timeout = Task {
            try await Task.sleep(for: .seconds(25))
            ready.yield(false)
        }
        var it = stream.makeAsyncIterator()
        guard await it.next() == true, let code = first.code, let extra = second.code else { throw Failed() }
        timeout.cancel()
        ready.finish()
        send("\(code) \(extra)")
        while let command = await Task.detached(operation: { readLine() }).value {
            switch command {
            case "study":
                _ = try await verify(network, active: true)
                try await study(network, on: true)
            case "restrict":
                let snapshot = try await read(network, "roomPolicy", ["room":first.id, "allow":"false"])
                guard snapshot.members.count == 1 else { throw Failed() }
            case "rest":
                _ = try await verify(network, active: false)
                try await study(network, on: false)
            case "remove":
                let snapshot = try await read(network)
                guard snapshot.members.count == 1, let member = snapshot.members.first else { throw Failed() }
                let after = try await read(network, "roomRemove", ["room":second.id,"id":member.id])
                guard after.members.isEmpty else { throw Failed() }
            case "finish": return
            default: throw Failed()
            }
            send("OK")
        }
    }

    static func main() async {
        guard CommandLine.arguments.last == "--live", MeterNetwork.configured else { exit(2) }
        let directory = FileManager.default.temporaryDirectory.appendingPathComponent(UUID().uuidString, isDirectory: true)
        do {
            try FileManager.default.createDirectory(at: directory, withIntermediateDirectories: false,
                                                    attributes: [.posixPermissions: 0o700])
        } catch { exit(3) }
        let network = MeterNetwork(testSession: directory.appendingPathComponent("session.json"))
        var failed = false
        do { try await scenario(network) } catch { failed = true }
        await network.close()
        if await network.sessionExists {
            do { _ = try await rpc(network, "forget") }
            catch { send("CLEANUP_FAILED"); failed = true }
        }
        do { try FileManager.default.removeItem(at: directory) } catch { failed = true }
        if failed { exit(4) }
    }
}
#endif
