import Foundation

enum ChatTitle {
    static func clean(_ value: String?) -> String? {
        guard let value, !value.isEmpty, value.utf8.count <= 4096 else { return nil }
        var text = value.precomposedStringWithCanonicalMapping
            .replacingOccurrences(of: #"[\p{Cc}\u2028\u2029\u202A-\u202E\u2066-\u2069]+"#, with: " ", options: .regularExpression)
            .replacingOccurrences(of: #"\s+"#, with: " ", options: .regularExpression)
            .trimmingCharacters(in: .whitespacesAndNewlines)
        text = text.replacingOccurrences(of: #"^\(\d+\+?\)\s*"#, with: "", options: .regularExpression)
        for app in ["Google Chrome", "ChatGPT", "Codex"] {
            for sep in [" - ", " – ", " — ", " | ", " · "] {
                if text.hasSuffix(sep + app) { text.removeLast(sep.count + app.count) }
                if text.hasPrefix(app + sep) { text.removeFirst(app.count + sep.count) }
            }
        }
        let lowered = text.lowercased()
        guard !["", "chatgpt", "codex", "openai", "chatgpt.com", "chat.openai.com", "chatgpt plus",
                "new chat", "새 채팅", "새 대화", "새로운 채팅", "temporary chat", "임시 채팅",
                "chatgpt settings", "settings", "설정", "로그인", "log in", "sign up", "chatgpt desktop"].contains(lowered),
              !lowered.contains("://"), !lowered.contains("chatgpt.com/"), !lowered.contains("chat.openai.com/"),
              !lowered.hasPrefix("/users/"), !lowered.hasPrefix("temporary chat "),
              !lowered.hasPrefix("임시 채팅 ") else { return nil }
        return String(text.prefix(160))
    }
}

extension Activity {
    var isChatStudy: Bool {
        category == .study && (app == "ChatGPT" ||
            (Classifier.isChrome(app) && ["chatgpt.com", "www.chatgpt.com", "chat.openai.com", "www.chat.openai.com"].contains(title)))
    }

    // Presentation only. Keep the original rows for per-site reclassification.
    static func groupingChats(_ rows: [Activity]) -> [Activity] {
        let chats = rows.filter(\.isChatStudy)
        guard !chats.isEmpty else { return rows }
        var combined = Activity(app: "ChatGPT", title: "", category: .study, minutes: 0)
        combined.add(chats.reduce(0) { $0 + $1.totalMS })
        var result = rows.filter { !$0.isChatStudy }
        result.insert(combined, at: result.firstIndex { $0.totalMS <= combined.totalMS } ?? result.count)
        return result
    }
}

/// A separate, local-only index. Never attach a title to MinuteRecord, status, a friend payload or a URL.
struct ChatTitleStore {
    let root: URL
    private var directory: URL { root.appendingPathComponent("ChatTitles.noindex", isDirectory: true) }

    static func local(for store: Store) -> ChatTitleStore? {
        let root = FileManager.default.urls(for: .applicationSupportDirectory, in: .userDomainMask)[0]
            .appendingPathComponent("StudyMeter", isDirectory: true)
        guard ProcessInfo.processInfo.environment["STUDYMETER_DIR"] == nil,
              store.folder.standardizedFileURL == root.standardizedFileURL else { return nil }
        return ChatTitleStore(root: root)
    }

    private func file(_ day: String, create: Bool) throws -> URL? {
        guard day.range(of: #"^[0-9]{4}-[0-9]{2}-[0-9]{2}$"#, options: .regularExpression) != nil,
              root.isFileURL, root.standardizedFileURL.path == root.resolvingSymlinksInPath().path else {
            throw CocoaError(.fileWriteNoPermission)
        }
        let manager = FileManager.default
        var folder = directory
        let base = try root.resourceValues(forKeys: [.volumeIsLocalKey, .isUbiquitousItemKey, .isDirectoryKey])
        guard base.volumeIsLocal == true, base.isUbiquitousItem != true, base.isDirectory == true else {
            throw CocoaError(.fileWriteNoPermission)
        }
        if !manager.fileExists(atPath: folder.path) {
            guard create else { return nil }
            try manager.createDirectory(at: folder, withIntermediateDirectories: false, attributes: [.posixPermissions: 0o700])
        }
        let info = try folder.resourceValues(forKeys: [.isDirectoryKey, .isSymbolicLinkKey, .isUbiquitousItemKey, .volumeIsLocalKey])
        guard info.isDirectory == true, info.isSymbolicLink != true, info.isUbiquitousItem != true,
              info.volumeIsLocal == true else { throw CocoaError(.fileWriteNoPermission) }
        if create {
            try manager.setAttributes([.posixPermissions: 0o700], ofItemAtPath: folder.path)
            var flags = URLResourceValues()
            flags.isExcludedFromBackup = true
            try folder.setResourceValues(flags)
            guard try folder.resourceValues(forKeys: [.isExcludedFromBackupKey]).isExcludedFromBackup == true else {
                throw CocoaError(.fileWriteNoPermission)
            }
        }
        let url = folder.appendingPathComponent(day + ".json")
        if manager.fileExists(atPath: url.path) {
            let values = try url.resourceValues(forKeys: [.isSymbolicLinkKey, .isRegularFileKey, .isUbiquitousItemKey])
            guard values.isSymbolicLink != true, values.isRegularFile == true, values.isUbiquitousItem != true else {
                throw CocoaError(.fileReadNoPermission)
            }
        }
        return url
    }

    private func read(_ url: URL) throws -> [String: String] {
        guard FileManager.default.fileExists(atPath: url.path) else { return [:] }
        return try JSONDecoder().decode([String: String].self, from: Data(contentsOf: url))
    }

    func load(day: String) throws -> [String: String] {
        guard let url = try file(day, create: false) else { return [:] }
        return try read(url)
    }

    func save(_ title: String, record: MinuteRecord, day: String) throws {
        guard record.isChatStudy, let title = ChatTitle.clean(title), DayMetrics.minutes[record.time] != nil else { return }
        try saveEntries([record.titleKey:title], day:day)
    }

    func saveEntries(_ additions: [String:String], day: String) throws {
        guard let url = try file(day, create:true) else { return }
        var entries = try read(url)
        entries.merge(additions) { _, new in new }
        try JSONEncoder().encode(entries).write(to: url, options: .atomic)
        try FileManager.default.setAttributes([.posixPermissions: 0o600], ofItemAtPath: url.path)
    }
}

extension MinuteRecord {
    var isChatStudy: Bool { Activity(app: app, title: title, category: category, minutes: 1).isChatStudy }
}

struct ChatRange: Equatable {
    var days: [String]
    var band: Int? = nil
}

struct ConversationReport {
    struct Item: Identifiable, Equatable {
        let title: String?
        let minutes: Int
        var id: String? { title }
    }
    let items: [Item]
    let failed: Bool
    let total: Int

    init(range: ChatRange, store: Store, titles: ChatTitleStore?) {
        var counts: [String: Int] = [:]
        var unknown = 0
        var failed = false
        for day in Set(range.days) {
            let entries: [String: String]
            do { entries = try titles?.load(day: day) ?? [:] }
            catch { entries = [:]; failed = true }
            do {
                for row in MinuteRecord.validated(try store.load(day: day)) {
                    guard let minute = DayMetrics.minutes[row.time],
                          row.isChatStudy, range.band == nil || StudyCell.band(at: minute / 60) == range.band else { continue }
                    if let title = entries[row.titleKey], !title.isEmpty {
                        counts[title, default: 0] += row.elapsed
                    } else {
                        unknown += row.elapsed
                    }
                }
            } catch { failed = true }
        }
        total = (unknown + counts.values.reduce(0,+)) / 60_000
        var result = counts.sorted { a, b in
            a.value == b.value ? a.key.localizedStandardCompare(b.key) == .orderedAscending : a.value > b.value
        }.map { Item(title: $0.key, minutes: $0.value / 60_000) }
        if unknown > 0 { result.append(Item(title: nil, minutes: unknown / 60_000)) }
        self.items = result
        self.failed = failed
    }
}
