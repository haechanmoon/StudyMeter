import Foundation

/// The app only uses a public project key and the anonymous user's own session.
/// Never follow a redirect with credentials or include a response body in errors.
private final class MeterOrigin: NSObject, URLSessionTaskDelegate {
    func urlSession(_ session: URLSession, task: URLSessionTask,
                    willPerformHTTPRedirection response: HTTPURLResponse, newRequest request: URLRequest,
                    completionHandler: @escaping (URLRequest?) -> Void) {
        completionHandler(nil)
    }
}

actor MeterNetwork {
    private struct Configuration {
        let base: URL
        let key: String

        init?() {
            guard let file = Bundle.main.url(forResource: "MeterCloud", withExtension: "plist"),
                  let data = try? Data(contentsOf: file),
                  let info = try? PropertyListDecoder().decode([String: String].self, from: data),
                  let raw = info["URL"],
                  raw.range(of: #"^https://[a-z0-9-]+\.supabase\.co/?$"#, options: .regularExpression) != nil,
                  let base = URL(string: raw),
                  let key = info["PublishableKey"],
                  key.range(of: #"^sb_publishable_[A-Za-z0-9_-]{15,150}$"#, options: .regularExpression) != nil
            else { return nil }
            self.base = base
            self.key = key
        }
    }

    private enum Problem: LocalizedError {
        case config, storage, auth, limited, unavailable, rejected
        var errorDescription: String? {
            switch self {
            case .config: return "스터디방 연결을 지원하는 앱 버전이 필요해요."
            case .storage: return "이 Mac의 스터디방 연결 정보를 읽거나 저장할 수 없어요."
            case .auth: return "이 기기의 스터디방 연결을 인증할 수 없어요."
            case .limited: return "요청이 많아요. 잠시 후 다시 시도해 주세요."
            case .unavailable: return "스터디방 연결을 확인할 수 없어요. 인터넷 연결을 확인해 주세요."
            case .rejected: return "스터디방 요청을 처리할 수 없어요. 입력 내용을 확인해 주세요."
            }
        }
    }

    private struct Account: Codable {
        let project: String
        let id: UUID
        let access: String
        let refresh: String
        let expiry: Date
    }

    private struct AuthResponse: Decodable {
        struct User: Decodable { let id: UUID }
        let user: User
        let access_token: String
        let refresh_token: String
        let expires_in: Int
        let expires_at: TimeInterval?
    }

    #if METER_TEST
    // The smoke binary cannot open the installed app's session, even by default.
    private let file: URL
    private(set) var broadcasts = 0
    init(testSession: URL) { file = testSession }
    #else
    private static let appFile = FileManager.default.urls(for: .applicationSupportDirectory, in: .userDomainMask)[0]
        .appendingPathComponent("StudyMeter/Private", isDirectory: true)
        .appendingPathComponent("friends-session.json")
    private let file = MeterNetwork.appFile
    nonisolated static var hasAccount: Bool { FileManager.default.fileExists(atPath: appFile.path) }
    #endif

    nonisolated static var configured: Bool { Configuration() != nil }
    var sessionExists: Bool { FileManager.default.fileExists(atPath: file.path) }

    private let config = Configuration()
    private var saved: Account?
    private var authorizing: Task<Account, Error>?
    private var listener: Task<Void, Never>?
    private var socket: URLSessionWebSocketTask?
    private var joined = false
    private var awaitingHeartbeat: String?

    private let transport: URLSession = {
        let options = URLSessionConfiguration.ephemeral
        options.timeoutIntervalForRequest = 12
        options.httpCookieStorage = nil
        options.urlCache = nil
        options.urlCredentialStorage = nil
        return URLSession(configuration: options, delegate: MeterOrigin(), delegateQueue: nil)
    }()

    private func read(_ config: Configuration) throws -> Account? {
        guard sessionExists else { return nil }
        guard let parent = try? file.deletingLastPathComponent().resourceValues(forKeys: [.isSymbolicLinkKey]),
              parent.isSymbolicLink == false,
              let kind = try? file.resourceValues(forKeys: [.isRegularFileKey, .isSymbolicLinkKey]),
              kind.isRegularFile == true, kind.isSymbolicLink != true,
              let bytes = try? Data(contentsOf: file),
              let account = try? JSONDecoder().decode(Account.self, from: bytes),
              account.project == config.base.host, !account.refresh.isEmpty, !account.access.isEmpty
        else { throw Problem.storage }
        return account
    }

    private func store(_ account: Account) throws {
        let manager = FileManager.default
        var folder = file.deletingLastPathComponent()
        do {
            try manager.createDirectory(at: folder, withIntermediateDirectories: true,
                                        attributes: [.posixPermissions: 0o700])
            guard try folder.resourceValues(forKeys: [.isSymbolicLinkKey]).isSymbolicLink == false
                else { throw Problem.storage }
            try manager.setAttributes([.posixPermissions: 0o700], ofItemAtPath: folder.path)
            var values = URLResourceValues()
            values.isExcludedFromBackup = true
            try? folder.setResourceValues(values)
            try JSONEncoder().encode(account).write(to: file, options: .atomic)
            try manager.setAttributes([.posixPermissions: 0o600], ofItemAtPath: file.path)
        } catch { throw Problem.storage }
    }

    private func post(_ config: Configuration, path: String, body: [String: Any], bearer: String? = nil) async throws -> Data {
        guard let url = URL(string: path, relativeTo: config.base)?.absoluteURL,
              url.host == config.base.host, url.scheme == "https" else { throw Problem.config }
        var request = URLRequest(url: url)
        request.httpMethod = "POST"
        request.setValue("application/json", forHTTPHeaderField: "Content-Type")
        request.setValue(config.key, forHTTPHeaderField: "apikey")
        if let bearer { request.setValue("Bearer " + bearer, forHTTPHeaderField: "Authorization") }
        request.httpBody = try JSONSerialization.data(withJSONObject: body)
        let result: (Data, URLResponse)
        do { result = try await transport.data(for: request) }
        catch { throw Problem.unavailable }
        guard let response = result.1 as? HTTPURLResponse else { throw Problem.unavailable }
        switch response.statusCode {
        case 200..<300: return result.0
        case 429: throw Problem.limited
        case 401, 403: throw Problem.auth
        case 400, 409, 422:
            if bearer == nil { throw Problem.auth }
            throw Problem.rejected
        default: throw Problem.unavailable
        }
    }

    private func authenticate(_ config: Configuration, previous: Account?) async throws -> Account {
        let data: Data
        if let previous {
            data = try await post(config, path: "/auth/v1/token?grant_type=refresh_token",
                                  body: ["refresh_token": previous.refresh])
        } else {
            data = try await post(config, path: "/auth/v1/signup", body: [:])
        }
        guard let auth = try? JSONDecoder().decode(AuthResponse.self, from: data),
              !auth.access_token.isEmpty, !auth.refresh_token.isEmpty, auth.expires_in > 0,
              previous == nil || previous?.id == auth.user.id, let host = config.base.host
        else { throw Problem.auth }
        let account = Account(project: host, id: auth.user.id, access: auth.access_token,
                              refresh: auth.refresh_token,
                              expiry: auth.expires_at.map { Date(timeIntervalSince1970: $0) }
                                  ?? Date().addingTimeInterval(TimeInterval(auth.expires_in)))
        try store(account)
        saved = account
        return account
    }

    // A refresh token rotates. Concurrent RPCs and socket reconnects must use
    // the same refresh operation, even if an older request gets a late 401.
    private func account(_ config: Configuration, rejected: String? = nil) async throws -> Account {
        if let authorizing { return try await authorizing.value }
        if saved == nil { saved = try read(config) }
        if let saved, saved.access != rejected, saved.expiry.timeIntervalSinceNow > 75 { return saved }
        let task = Task { [saved] in try await self.authenticate(config, previous: saved) }
        authorizing = task
        defer { authorizing = nil }
        return try await task.value
    }

    func call(_ action: String, _ fields: [String: String] = [:]) async throws -> Data {
        guard let config else { throw Problem.config }
        let current = try await account(config)
        try Task.checkCancellation()
        let body: [String: Any] = ["op": action, "args": fields]
        let path = "/rest/v1/rpc/meter_action"
        do { return try await post(config, path: path, body: body, bearer: current.access) }
        catch Problem.auth {
            let updated = try await account(config, rejected: current.access)
            try Task.checkCancellation()
            return try await post(config, path: path, body: body, bearer: updated.access)
        }
    }

    /// Only the authenticated device receives invalidations. Always re-read
    /// the authorized server snapshot, never treat socket data as a friend.
    func listen(_ changed: @escaping @Sendable (String?) -> Void) async {
        guard let config, sessionExists, listener == nil else { return }
        listener = Task { [weak self] in
            var delay = 2
            while !Task.isCancelled {
                guard let self else { return }
                let start = Date()
                do { try await self.subscribe(config, changed: changed) }
                catch { /* A lost connection must not stop local measurement. */ }
                guard !Task.isCancelled else { return }
                if Date().timeIntervalSince(start) > 45 { delay = 2 }
                do { try await Task.sleep(for: .seconds(delay)) } catch { return }
                delay = min(delay * 2, 120)
            }
        }
    }

    func close() async {
        listener?.cancel()
        listener = nil
        socket?.cancel(with: .goingAway, reason: nil)
        socket = nil
    }

    private func subscribe(_ config: Configuration, changed: @escaping @Sendable (String?) -> Void) async throws {
        let identity = try await account(config)
        try Task.checkCancellation()
        var endpoint = URLComponents()
        endpoint.scheme = "wss"
        endpoint.host = config.base.host
        endpoint.path = "/realtime/v1/websocket"
        endpoint.queryItems = [URLQueryItem(name: "apikey", value: config.key), URLQueryItem(name: "vsn", value: "1.0.0")]
        guard let url = endpoint.url else { throw Problem.config }
        let topic = "realtime:meter:" + identity.id.uuidString.lowercased()
        var request = URLRequest(url: url)
        request.timeoutInterval = 75
        let task = transport.webSocketTask(with: request)
        task.maximumMessageSize = 64 * 1024
        socket = task
        joined = false
        awaitingHeartbeat = nil
        task.resume()
        let keepAlive = Task { [weak self] in await self?.heartbeat(task, expiry: identity.expiry) }
        defer {
            keepAlive.cancel()
            task.cancel(with: .goingAway, reason: nil)
            if socket === task { socket = nil }
        }
        let options: [String: Any] = [
            "private": true, "broadcast": ["ack": false, "self": false],
            "presence": ["key": "", "enabled": false], "postgres_changes": []
        ]
        try await Self.send(task, topic: topic, event: "phx_join", ref: "1",
                            payload: ["config": options, "access_token": identity.access])
        while !Task.isCancelled && socket === task {
            let packet = try await task.receive()
            guard socket === task, !Task.isCancelled else { return }
            guard case .string(let text) = packet,
                  let message = try? JSONSerialization.jsonObject(with: Data(text.utf8)) as? [String: Any],
                  let event = message["event"] as? String,
                  let origin = message["topic"] as? String,
                  let payload = message["payload"] as? [String: Any] else { continue }
            let ref = message["ref"] as? String
            if origin == "phoenix", event == "phx_reply", ref == awaitingHeartbeat {
                awaitingHeartbeat = nil
            } else if origin == topic {
                switch event {
                case "phx_reply" where ref == "1":
                    guard payload["status"] as? String == "ok" else { throw Problem.unavailable }
                    joined = true
                    changed(nil) // Reconcile any missed events after (re)joining.
                case "broadcast" where joined && payload["event"] as? String == "changed":
                    #if METER_TEST
                    broadcasts += 1
                    #endif
                    // Never trust a socket payload as a profile. Use only its
                    // ID to request a fresh, authorized row from the RPC.
                    let body = payload["payload"] as? [String: Any]
                    let id = (body?["peer"] as? String).flatMap(UUID.init(uuidString:))
                    changed(id?.uuidString.lowercased())
                case "phx_error", "phx_close":
                    throw Problem.unavailable
                case "system" where payload["status"] as? String == "error":
                    throw Problem.unavailable
                default: break
                }
            }
        }
    }

    private static func send(_ socket: URLSessionWebSocketTask, topic: String, event: String,
                             ref: String, payload: [String: Any]) async throws {
        var frame: [String: Any] = ["topic": topic, "event": event, "ref": ref, "payload": payload]
        if topic != "phoenix" { frame["join_ref"] = "1" }
        let data = try JSONSerialization.data(withJSONObject: frame)
        try await socket.send(.string(String(decoding: data, as: UTF8.self)))
    }

    private func heartbeat(_ socket: URLSessionWebSocketTask, expiry: Date) async {
        var ref = 2
        while !Task.isCancelled {
            do {
                try await Task.sleep(for: .seconds(ref == 2 ? 14 : 25))
                guard self.socket === socket else { return }
                // Rejoin before expiry to obtain fresh authentication and catch
                // any updates between the disconnect and the new subscription.
                guard joined, awaitingHeartbeat == nil, expiry.timeIntervalSinceNow > 50 else {
                    socket.cancel(with: .goingAway, reason: nil)
                    return
                }
                awaitingHeartbeat = String(ref)
                try await Self.send(socket, topic: "phoenix", event: "heartbeat", ref: String(ref), payload: [:])
                ref += 1
            } catch {
                if !Task.isCancelled { socket.cancel(with: .goingAway, reason: nil) }
                return
            }
        }
    }
}
