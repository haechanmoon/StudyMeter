import Foundation

func testChatTitles() {
    check("ChatGPT only, never lookalike or standalone Codex windows",
          ChatWindow.permitted(id: "com.openai.chat", name: "ChatGPT") &&
          ChatWindow.permitted(id: "com.openai.codex", name: "ChatGPT") &&
          !ChatWindow.permitted(id: "com.openai.codex", name: "Codex") &&
          !ChatWindow.permitted(id: "other", name: "ChatGPT"))
    check("Clean up title decorations", ChatTitle.clean("(3) ChatGPT —  DB\n  인덱스 - ChatGPT") == "DB 인덱스")
    check("No placeholder, URL or path as a conversation", ["", "  ChatGPT  ", "새 채팅", "Temporary Chat", "Codex",
        "https://chatgpt.com/c/no", "/Users/me/Desktop", "ChatGPT - Settings"].allSatisfy { ChatTitle.clean($0) == nil })
    let fm = FileManager.default
    let dir = fm.temporaryDirectory.resolvingSymlinksInPath().appendingPathComponent(UUID().uuidString)
    let storage = Store(folder: dir)
    let titles = ChatTitleStore(root: dir)
    defer { try? fm.removeItem(at: dir) }
    let first = "2026-12-01", second = "2026-12-02"
    let name = "DB 인덱스"
    let other = "큐 구현"
    let native = MinuteRecord(time: "23:59", category: .study, app: "ChatGPT", title: "", reason: "공부 앱")
    let web = record(0, .study, "chatgpt.com")
    let unknown = record(1, .study, "chat.openai.com")
    let notStudy = record(2, .distract, "chatgpt.com")
    let unrelated = record(3, .study, "example.org")
    do {
        check("Never redirect real titles to a custom log store", ChatTitleStore.local(for: storage) == nil)
        check("First sample is recorded", try storage.append(native, day: first))
        try titles.save(name, record: native, day: first)
        if try storage.append(native, day: first) { try titles.save("duplicate", record: native, day: first) }
        for row in [web, unknown, notStudy, unrelated] { try storage.append(row, day: first) }
        try titles.save(name, record: web, day: first)
        try titles.save(name, record: notStudy, day: first)
        try titles.save(name, record: unrelated, day: first)
        try storage.append(native, day: second)
        try titles.save(other, record: native, day: second)
        let index = try titles.load(day: first)
        check("No title for excluded minutes or unrelated apps", index == ["23:59": name, "00:00": name])
        let raw = try String(contentsOf: storage.dayURL(first), encoding: .utf8)
        check("No title in shared-purpose daily logs", !raw.contains(name) && raw.contains("chatgpt.com"))
        let folder = dir.appendingPathComponent("ChatTitles.noindex")
        let permissions = try fm.attributesOfItem(atPath: folder.path)[.posixPermissions] as? Int
        let path = folder.appendingPathComponent(first + ".json")
        let access = try fm.attributesOfItem(atPath: path.path)[.posixPermissions] as? Int
        let flags = try folder.resourceValues(forKeys: [.isExcludedFromBackupKey])
        check("Private folder, owner-only file and backup exclusion", permissions == 0o700 && access == 0o600 && flags.isExcludedFromBackup == true)
        let rows = Activity.groupingChats(Summary.activities(try storage.load(day: first)))
        check("Single ChatGPT study row, preserve excluded source", rows.first?.app == "ChatGPT" &&
              rows.first?.minutes == 3 && rows.count == 3 && rows.contains { $0.category == .distract })
        func report(_ days: [String], _ band: Int? = nil) -> ConversationReport {
            ConversationReport(range: ChatRange(days: days, band: band), store: storage, titles: titles)
        }
        check("Same title across app, web and midnight, keep unknown minutes", report([first]).items ==
              [.init(title: name, minutes: 2), .init(title: nil, minutes: 1)])
        check("Weekly aggregation and distinct days", report([first, second]).total == 4 &&
              report([first, second]).items[1].title == other && report([second]).total == 1)
        check("Time band limits the conversation breakdown", report([first], 6).total == 1 &&
              report([first], 7).total == 2 && report([first], 0).total == 0)
        var revised = try storage.load(day: first)
        revised[0].category = .distract
        try storage.save(revised, day: first)
        check("Corrections respected on next open", report([first]).total == 2)
        try Data("broken".utf8).write(to: path)
        check("Corrupt title index never loses study time", report([first]).failed &&
              report([first]).items == [.init(title: nil, minutes: 2)])
        do { try titles.save(name, record: web, day: first); check("Leave damaged title files untouched", false) }
        catch { check("Leave damaged title files untouched", try Data(contentsOf: path) == Data("broken".utf8)) }
        let link = dir.appendingPathComponent("symlink")
        try fm.createSymbolicLink(at: link, withDestinationURL: dir)
        do { try ChatTitleStore(root: link).save(name, record: web, day: second); check("Reject linked storage", false) }
        catch { check("Reject linked storage", true) }
    } catch { check("Unexpected private title error \(error)", false) }
}
