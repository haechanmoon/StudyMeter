import Foundation

func testAppChoices() {
    let goodnotesID = "com.goodnotesapp.x"
    let oldRules = Rules(studyApps: ["My IDE"], distractApps: [])
    let notes = Classifier.application(app: "", bundleID: goodnotesID, rules: oldRules)
    check("Goodnotes on upgraded Macs uses the bundle ID without reading a window title",
          notes.0 == .study && notes.2.app == "Goodnotes" && notes.2.domain.isEmpty &&
          !WindowStudy.eligible(app: notes.2.app, bundleID: goodnotesID, classification: notes.0))
    check("Goodnotes supports exact localized names if the app ID is unavailable",
          ["GoodNotes", "GoodNotes 5", "Goodnotes 6", "굿노트", "굿노트 6"].allSatisfy {
              Classifier.application(app: $0, bundleID: nil, rules: .standard).0 == .study
          })
    check("Goodnotes never matches other apps, helpers or browsers",
          Classifier.application(app: "Goodnotes Helper", bundleID: nil, rules: .standard).0 == .unclear &&
          Classifier.application(app: "Goodnotes", bundleID: goodnotesID + ".helper", rules: .standard).0 == .unclear &&
          Classifier.application(app: "Goodnotes", bundleID: "com.google.Chrome", rules: .standard).0 == .unclear &&
          Classifier.application(app: "Goodnotes", bundleID: "com.tinyspeck.slackmacgap", rules: .standard).0 == .distract)
    let optOut = Rules(studyApps: [], distractApps: ["Goodnotes"])
    check("Goodnotes respects explicit exclusions after a language change",
          Classifier.application(app: "굿노트", bundleID: goodnotesID, rules: optOut).0 == .distract)
    let stored = Data(#"{"choices":{"com.goodnotesapp.x":"distract"}}"#.utf8)
    let saved = try? JSONDecoder().decode(AppChoices.self, from: stored)
    check("Pre-update Goodnotes exclusion wins over the new study default", saved.map {
        Classifier.application(app: "Goodnotes", bundleID: goodnotesID, rules: .standard,
                               choice: $0.category).0 == .distract
    } == true)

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
