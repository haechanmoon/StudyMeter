import Foundation

func testAppChoices() {
    let day = "2026-12-20", otherDay = "2026-12-19"
    let app = "Study Notes", bundle = "io.example.StudyNotes"
    let item = Activity(app: app, title: "", category: .unclear, minutes: 1)
    func record(_ id: String?, time: String = "11:23", category: Category = .unclear) -> MinuteRecord {
        var value = MinuteRecord(time: time, category: category, app: app, title: "", reason: "미등록 앱")
        value.bundleID = id
        return value
    }
    let missing: [String?] = [nil, "", "/tmp/app", "com.apple.Safari", "com.google.Chrome.canary",
                              "org.mozilla.firefox", "com.apple.finder", "com.1password.1password",
                              "company.thebrowser.Browser", "com.tinyspeck.slackmacgap", "com.openai.chat"]
    check("No app rule for missing identities, browsers or protected apps", missing.allSatisfy {
        AppChoices.identity(for: item, in: [record($0)]) == nil
    })
    check("No app rule for an ambiguous activity", AppChoices.identity(for: item, in: [
        record(bundle), record("com.other.client", time: "11:24")]) == nil)
    let folder = FileManager.default.temporaryDirectory.appendingPathComponent(UUID().uuidString)
    defer { try? FileManager.default.removeItem(at: folder) }
    let store = Store(folder: folder)
    do {
        var partial = record(bundle), excluded = record(bundle, category: .distract)
        partial.offsetMS = 1_000
        partial.durationMS = 19_500
        excluded.offsetMS = 20_500
        excluded.durationMS = 39_500
        let initial = [partial, excluded, record(bundle, time: "11:24")]
        try store.save(initial, day: day)
        try store.save(initial, day: otherDay)
        let once = try store.correctApplication(item, on: day, to: .study, remember: false)
        check("One-day Mac app correction never registers a rule", once == AppChoices() &&
              !FileManager.default.fileExists(atPath: store.appChoicesURL.path))
        try store.save(initial, day: day)
        let choice = try store.correctApplication(item, on: day, to: .study, remember: true)
        let reloaded = try store.loadAppChoices()
        let corrected = try store.load(day: day)
        var expected = initial
        for i in [0, 2] {
            expected[i].category = .study
            expected[i].reason = "직접 고침"
        }
        check("App correction preserves exact seconds, adjacent slices and other days", corrected == expected &&
              (try? store.load(day: otherDay)) == initial)
        check("Remembered app survives restart and renaming", choice == reloaded &&
              reloaded.category(for: bundle, app: "Another name") == .study)
        check("Rule requires bundle ID and respects exclusions", reloaded.category(for: "io.other.app", app: app) == nil &&
              reloaded.category(for: bundle, app: "Slack") == nil &&
              reloaded.category(for: bundle, app: "Google Chrome") == nil)
        let encoded = try String(contentsOf: store.appChoicesURL, encoding: .utf8)
        check("Rule file contains only app identity and category", !encoded.contains(app) &&
              !encoded.contains(day) && !encoded.contains("11:23"))
        var selected = item
        selected.category = .study
        let exclude = try store.correctApplication(selected, on: day, to: .distract, remember: true)
        check("Remembered app can be excluded", exclude.category(for: bundle, app: app) == .distract)
        selected.category = .distract
        let reset = try store.correctApplication(selected, on: day, to: .unclear, remember: true)
        check("Returning to unclassified removes an app rule", reset.category(for: bundle, app: app) == nil)
        try store.saveRules(Rules(studyApps: [], distractApps: [app]))
        let blocked = try? store.correctApplication(item, on: otherDay, to: .study, remember: true)
        check("Explicit app exclusions have priority", blocked == nil && (try? store.load(day: otherDay)) == initial)
        try store.saveRules(.standard)
        let broken = Data("invalid".utf8)
        try broken.write(to: store.appChoicesURL)
        let failed = try? store.correctApplication(item, on: otherDay, to: .study, remember: true)
        check("Unreadable rule file keeps both app rules and day intact", failed == nil &&
              (try? Data(contentsOf: store.appChoicesURL)) == broken && (try? store.load(day: otherDay)) == initial)
    } catch { check("Unexpected Mac app correction error \(error)", false) }
}
