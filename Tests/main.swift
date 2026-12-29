import AppKit
import Vision

var failures = 0
func check(_ name: String, _ ok: Bool) {
    print(ok ? "PASS" : "FAIL", name)
    if !ok { failures += 1 }
}
func category(_ app: String, _ rules: Rules = .standard) -> Category {
    Classifier.application(app: app, bundleID: nil, rules: rules).0
}
func record(_ minute: Int, _ c: Category, _ title: String = "t") -> MinuteRecord {
    MinuteRecord(time: MinuteRecord.timeText(minute), category: c, app: "Chrome", title: title, reason: "")
}
func blankImage() -> CGImage {
    let picture = NSImage(size: NSSize(width: 900, height: 200), flipped: false) { rect in
        NSColor.white.setFill(); rect.fill()
        return true
    }
    return picture.cgImage(forProposedRect: nil, context: nil, hints: nil)!
}

var selectors: [UInt32] = []
let detected = ChromeSensor.resolve { query in
    let code = query.forKeyword(UInt32(keyAEKeyData))?.typeCodeValue ?? 0
    selectors.append(code)
    if code == 0x6d6f6465 { return "normal" }
    let parent = query.forKeyword(UInt32(keyAEContainer))
    let window = parent?.forKeyword(UInt32(keyAEContainer))
    check("URL selector restricted to active tab of window one", parent?.forKeyword(UInt32(keyAEKeyData))?.typeCodeValue == 0x61635461 &&
        window?.forKeyword(UInt32(keyAEDesiredClass))?.typeCodeValue == 0x6377696e &&
        window?.forKeyword(UInt32(keyAEKeyData))?.int32Value == 1)
    return "https://www.codetree.ai/exercise?private=123"
}
check("Chrome sensor retains host only", detected == .host("www.codetree.ai") && selectors == [0x6d6f6465, 0x55524c20, 0x6d6f6465])
var privateReads = 0
let hidden = ChromeSensor.resolve { _ in privateReads += 1; return "incognito" }
check("Incognito skips URL", hidden == .privateTab && privateReads == 1)
check("Missing permission returns denied", ChromeSensor.resolve { _ in throw NSError(domain:NSOSStatusErrorDomain,code:-1743) } == .denied)
check("No open window fails closed", ChromeSensor.resolve { _ in nil } == .unavailable)
testSiteRules()
testStudyOCR()
testFriendExchange()
testSparseFriends()
testWeeklyExchange()
func chrome(_ host: String?) -> Category {
    Classifier.chrome(host, sites: .standard).0
}
check("Chrome coding sites", chrome("leetcode.com") == .study && chrome("www.codetree.ai") == .study)
check("Chrome YouTube always excluded", chrome("www.youtube.com") == .distract)
check("No fallback for unrecognized Chrome", chrome(nil) == .unclear && chrome("weather.com") == .unclear)
check("ChatGPT web", chrome("chatgpt.com") == .study && chrome("chat.openai.com") == .study)
check("ChatGPT mentioned on Slack is excluded", chrome("https://app.slack.com/chatgpt.com") == .distract)
let browserSource = Classifier.chrome("https://example.com/a?q=1#test", sites: .standard).2
check("Chrome keeps only the domain", browserSource.app == "Google Chrome" && browserSource.domain == "example.com")
check("Unreadable Chrome tab has no domain", Classifier.chrome(nil, sites: .standard).2.domain.isEmpty)
check("Only exact names classify desktop apps", category("IntelliJ IDEA") == .study &&
      category("Terminal News") == .unclear && category("ChatGPT Notes") == .unclear)
check("Unknown apps require review", category("Safari") == .unclear && category("Preview") == .unclear)
check("Desktop exclusions work without titles", category("Slack") == .distract &&
      category("카카오톡") == .distract && category("YouTube") == .distract)
check("Native records contain no domain", ["IntelliJ IDEA", "Slack", "Safari", "ChatGPT", "Terminal"].allSatisfy {
    Classifier.application(app: $0, bundleID: nil, rules: .standard).2.domain.isEmpty
})

// Load an older rules file directly to verify that only the app lists still apply.
let oldConfig = Data(#"{"studyApps":["My Editor","Google Chrome","Slack","Both"],"distractApps":["Break","Both"],"studyKeywords":["Safari"],"distractKeywords":["Preview"],"corrections":{"google chrome|":"study","other|":"study","slack|":"study"}}"#.utf8)
do {
    let legacy = try JSONDecoder().decode(Rules.self, from: oldConfig)
    check("Legacy app lists still apply", category("My Editor", legacy) == .study && category("Break", legacy) == .distract)
    check("Exclusions take precedence", category("Both", legacy) == .distract && category("Slack", legacy) == .distract)
    check("Browser and Slack bundle IDs override a recognized app name",
          Classifier.application(app: "My Editor", bundleID: "com.google.Chrome", rules: legacy).0 == .unclear &&
          Classifier.application(app: "My Editor", bundleID: "com.tinyspeck.slackmacgap", rules: legacy).0 == .distract)
    check("Legacy matches cannot mark a whole browser or unknown app", category("Google Chrome", legacy) == .unclear &&
          category("Other", legacy) == .unclear && category("Safari", legacy) == .unclear && category("Preview", legacy) == .unclear)
    check("Personal apps recognized with old rules", category("터미널", legacy) == .study &&
          category("Terminal", legacy) == .study && category("ChatGPT", legacy) == .study)
    let terminal = Classifier.application(app: "", bundleID: "com.apple.Terminal", rules: legacy)
    let chat = Classifier.application(app: "", bundleID: "com.openai.codex", rules: legacy)
    check("Native bundle IDs resolve to safe app names", terminal.0 == .study && terminal.2.app == "터미널" &&
          chat.0 == .study && chat.2.app == "ChatGPT")
    let encoded = try JSONSerialization.jsonObject(with: JSONEncoder().encode(legacy)) as? [String: Any]
    check("New rules contain only app lists", encoded?.count == 2 && encoded?["studyApps"] != nil && encoded?["distractApps"] != nil)
} catch { check("Load old configuration", false) }

check("Face, no typing = at desk", Classifier.isAtDesk(presence: .present, idleSeconds: 3000))
check("No face but typing = at desk", Classifier.isAtDesk(presence: .absent, idleSeconds: 5))
check("No face, no typing = away", !Classifier.isAtDesk(presence: .absent, idleSeconds: 90))
check("No camera, long idle = away", !Classifier.isAtDesk(presence: .unknown, idleSeconds: 300))
check("Typing keeps camera off", !Classifier.needsCamera(idleSeconds: 5))
check("Idle minute turns camera on", Classifier.needsCamera(idleSeconds: 60))
check("Camera is skipped only when it cannot change the answer", Classifier.isAtDesk(presence: .absent, idleSeconds: 59.9))
check("Absent exactly at 60 seconds", !Classifier.isAtDesk(presence: .absent, idleSeconds: 60))
check("Disabled camera uses three-minute boundary", Classifier.isAtDesk(presence: .unknown, idleSeconds: 179.9) &&
      !Classifier.isAtDesk(presence: .unknown, idleSeconds: 180))

let day = [record(600, .study), record(601, .study), record(602, .away), record(603, .distract), record(605, .study)]
let summary = Summary(day)
check("Desk time excludes away", summary.desk == 4 && summary.minutes(.study) == 3 && summary.studyPercent == 75)
check("Empty day has no divide by zero", Summary([]).studyPercent == 0)
check("Run stops at change", Summary.run(around: 300, in: day) == 300...301)
check("Run stops at gap", Summary.run(around: 305, in: day) == 305...305)
check("Run on empty minute", Summary.run(around: 304, in: day) == nil)
check("Activities skip away", Summary.activities(day).map(\.minutes) == [3, 1])
check("Duration text", Summary.durationText(190) == "3시간 10분" && Summary.durationText(60) == "1시간" && Summary.durationText(5) == "5분")

let hourBins = Summary.hourly([record(300, .study),record(359, .distract),record(360, .unclear),
                              record(1439, .study),record(0, .study),record(299, .away)])
check("Study day starts at 05:00 with separate categories", hourBins.count == 24 &&
      hourBins[0].minutes(.study) == 1 && hourBins[0].minutes(.distract) == 1 && hourBins[1].minutes(.unclear) == 1)
check("Hourly plot crosses midnight", hourBins[18].minutes(.study) == 1 && hourBins[19].minutes(.study) == 1 &&
      hourBins[23].minutes(.away) == 1)
check("Unmeasured hours are not absences", Summary.hourly([]).count == 24 && Summary.hourly([]).allSatisfy { $0.counts.isEmpty })
check("Study-only and detail totals agree", Category.allCases.allSatisfy { category in
    Summary.hourly(day).reduce(0) { $0 + $1.minutes(category) } == summary.minutes(category)
})
var seoul = Calendar(identifier: .gregorian)
seoul.timeZone = TimeZone(identifier: "Asia/Seoul")!
func at(_ y: Int, _ m: Int, _ d: Int, _ h: Int, _ min: Int) -> Date {
    seoul.date(from: DateComponents(year: y, month: m, day: d, hour: h, minute: min))!
}
testStudyProgress()
testStudyAnalytics()
check("Before midnight", StudyDay.key(at(2026, 12, 22, 23, 59), calendar: seoul) == "2026-12-22")
check("After midnight is still yesterday", StudyDay.key(at(2026, 12, 23, 0, 0), calendar: seoul) == "2026-12-22")
check("04:59 is still yesterday", StudyDay.key(at(2026, 12, 23, 4, 59), calendar: seoul) == "2026-12-22")
check("05:00 is the new day", StudyDay.key(at(2026, 12, 23, 5, 0), calendar: seoul) == "2026-12-23")
check("New Year's night", StudyDay.key(at(2027, 1, 1, 2, 0), calendar: seoul) == "2026-12-31")
check("Moving between days", StudyDay.move("2026-12-31", by: 1) == "2027-01-01" && StudyDay.move("2026-03-01", by: -1) == "2026-02-28")
check("Run crosses midnight", Summary.run(around: record(0, .study).position, in: [record(1439, .study), record(0, .study), record(1, .study)]) == 1139...1141)
check("Position back to clock time", MinuteRecord.timeText(position: record(75, .study).position) == "01:15")

let builtIn = CameraInfo(id: "a", name: "FaceTime", external: false)
let webcam = CameraInfo(id: "b", name: "Brio", external: true)
check("Webcam before built-in", CameraInfo.choose(from: [builtIn, webcam], preferred: nil) == webcam)
check("My chosen camera first", CameraInfo.choose(from: [builtIn, webcam], preferred: "a") == builtIn)
check("Unplugged choice falls back", CameraInfo.choose(from: [builtIn], preferred: "b") == builtIn)
check("No camera", CameraInfo.choose(from: [], preferred: "b") == nil)
check("Next tick at :05", Schedule.delay(measuredAt: 602, now: 605) == 60)
check("Crossing a minute skips nothing", Schedule.delay(measuredAt: 659, now: 663) == 2)
check("Late tick runs now", Schedule.delay(measuredAt: 600, now: 9000) == 0)

let folder = FileManager.default.temporaryDirectory.appendingPathComponent("studymeter-test-\(UUID().uuidString)")
let store = Store(folder: folder)
do {
    try store.append(record(600, .study), day: "2026-01-01")
    try store.append(record(600, .distract), day: "2026-01-01")
    try store.append(record(601, .away), day: "2026-01-01")
    let loaded = try store.load(day: "2026-01-01")
    check("One record per minute", loaded == [record(600, .study), record(601, .away)])
    check("Missing day is empty", try store.load(day: "2026-01-02").isEmpty)
    check("Rules file created", try store.loadRules() == .standard && FileManager.default.fileExists(atPath: store.rulesURL.path))
    let initialSites = try store.loadSites()
    var configured = initialSites
    configured.study.append("example.com")
    try store.saveSites(configured)
    let reloaded = try store.loadSites()
    check("Saved personal rules applied on relaunch", initialSites == .standard && reloaded.category(for: "example.com") == .study)
    let mode = try FileManager.default.attributesOfItem(atPath: store.dayURL("2026-01-01").path)[.posixPermissions] as? Int
    check("Log readable only by me", mode == 0o600)
    try Data("broken".utf8).write(to: store.dayURL("2026-01-03"))
    var refused = false
    do { try store.append(record(1, .study), day: "2026-01-03") } catch { refused = true }
    let after = try String(contentsOf: store.dayURL("2026-01-03"), encoding: .utf8)
    check("Broken log is not overwritten", refused && after == "broken")

    let previous = Data(#"[{"time":"11:25","category":"study","app":"Preview","title":"기존 문서","reason":"기존 판정"}]"#.utf8)
    try previous.write(to: store.dayURL("2026-01-04"))
    try store.append(MinuteRecord(time: "11:26", category: .unclear, app: "Preview", title: "", reason: "미등록 앱"), day: "2026-01-04")
    let mixed = try store.load(day: "2026-01-04")
    check("Appending a new sample preserves a previous record", mixed.count == 2 && mixed.first?.title == "기존 문서" &&
          mixed.first?.reason == "기존 판정" && mixed.last?.title == "" && Summary(mixed).minutes(.study) == 1)
    check("Blank picture has no person", try !ImageReader.hasPerson(VNImageRequestHandler(cgImage: blankImage())))
} catch { check("No unexpected error: \(error)", false) }
try? FileManager.default.removeItem(at: folder)

testRanks()
testTiers()
testTiming()
testAppChoices()
runMeasurementHealthTests()
runMeasurementLaunchTests()
testChatTabs()
testChatTitles()
testStudyTrends()
testWeeklyStudy()
await runCameraCheckTests()
print(failures == 0 ? "ALL PASSED" : "\(failures) FAILED")
exit(failures == 0 ? 0 : 1)
