import AppKit
import Vision

var failures = 0
func check(_ name: String, _ ok: Bool) {
    print(ok ? "PASS" : "FAIL", name)
    if !ok { failures += 1 }
}
func category(_ app: String, _ title: String, _ rules: Rules = .standard) -> Category? {
    Classifier.classifyByTitle(ScreenInfo(app: app, title: title), rules: rules)?.0
}
func record(_ minute: Int, _ c: Category, _ title: String = "t") -> MinuteRecord {
    MinuteRecord(time: MinuteRecord.timeText(minute), category: c, app: "Chrome", title: title, reason: "")
}
func image(_ text: String) -> CGImage {
    let picture = NSImage(size: NSSize(width: 900, height: 200), flipped: false) { rect in
        NSColor.white.setFill(); rect.fill()
        (text as NSString).draw(at: NSPoint(x: 30, y: 60), withAttributes: [.font: NSFont.systemFont(ofSize: 32), .foregroundColor: NSColor.black])
        return true
    }
    return picture.cgImage(forProposedRect: nil, context: nil, hints: nil)!
}

check("LeetCode is study", category("Google Chrome", "Coin Change - LeetCode") == .study)
check("Plain YouTube is distraction", category("Google Chrome", "funny cats - YouTube") == .distract)
check("YouTube lecture is study", category("Google Chrome", "Binary Tree 강의 - YouTube") == .study)
check("Decomposed Korean matches", category("Preview", "백준 문제".decomposedStringWithCanonicalMapping) == .study)
check("KakaoTalk is distraction", category("카카오톡", "친구") == .distract)
check("IntelliJ is study", category("IntelliJ IDEA", "Main.java") == .study)
check("Unknown page is undecided", category("Safari", "날씨") == nil)
check("Notification count removed", Classifier.cleanTitle("(12) cats - YouTube") == "cats - YouTube")
check("Problem number kept", Classifier.cleanTitle("322. Coin Change") == "322. Coin Change")

var fixed = Rules.standard
fixed.corrections[Classifier.correctionKey(app: "Safari", title: "날씨")] = .study
check("My correction wins", category("Safari", "날씨", fixed) == .study)
check("Correction is only for that title", category("Safari", "뉴스", fixed) == nil)

check("Face, no typing = at desk", Classifier.isAtDesk(presence: .present, idleSeconds: 3000))
check("No face but typing = at desk", Classifier.isAtDesk(presence: .absent, idleSeconds: 5))
check("No face, no typing = away", !Classifier.isAtDesk(presence: .absent, idleSeconds: 90))
check("No camera, long idle = away", !Classifier.isAtDesk(presence: .unknown, idleSeconds: 300))
check("Typing keeps camera off", !Classifier.needsCamera(idleSeconds: 5))
check("Idle minute turns camera on", Classifier.needsCamera(idleSeconds: 60))
check("Camera is skipped only when it cannot change the answer", Classifier.isAtDesk(presence: .absent, idleSeconds: 59.9))
check("One screen word is not enough", Classifier.classifyByScreenText("java", rules: .standard).0 == .unclear)
check("Two screen words = study", Classifier.classifyByScreenText("LeetCode linked list", rules: .standard).0 == .study)

let day = [record(600, .study), record(601, .study), record(602, .away), record(603, .distract), record(605, .study)]
let summary = Summary(day)
check("Desk time excludes away", summary.desk == 4 && summary.minutes(.study) == 3 && summary.studyPercent == 75)
check("Empty day has no divide by zero", Summary([]).studyPercent == 0)
check("Run stops at change", Summary.run(around: 300, in: day) == 300...301)
check("Run stops at gap", Summary.run(around: 305, in: day) == 305...305)
check("Run on empty minute", Summary.run(around: 304, in: day) == nil)
check("Activities skip away", Summary.activities(day).map(\.minutes) == [3, 1])
check("Duration text", Summary.durationText(190) == "3시간 10분" && Summary.durationText(60) == "1시간" && Summary.durationText(5) == "5분")

var seoul = Calendar(identifier: .gregorian)
seoul.timeZone = TimeZone(identifier: "Asia/Seoul")!
func at(_ y: Int, _ m: Int, _ d: Int, _ h: Int, _ min: Int) -> Date {
    seoul.date(from: DateComponents(year: y, month: m, day: d, hour: h, minute: min))!
}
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
    let mode = try FileManager.default.attributesOfItem(atPath: store.dayURL("2026-01-01").path)[.posixPermissions] as? Int
    check("Log readable only by me", mode == 0o600)
    try Data("broken".utf8).write(to: store.dayURL("2026-01-03"))
    var refused = false
    do { try store.append(record(1, .study), day: "2026-01-03") } catch { refused = true }
    let after = try String(contentsOf: store.dayURL("2026-01-03"), encoding: .utf8)
    check("Broken log is not overwritten", refused && after == "broken")

    let text = try ImageReader.text(in: image("LeetCode 백준 알고리즘 linked list"))
    check("Reads English and Korean from an image", Classifier.matches(text, ["leetcode", "알고리즘"]).count == 2)
    check("Blank picture has no person", try !ImageReader.hasPerson(VNImageRequestHandler(cgImage: image(""))))
} catch { check("No unexpected error: \(error)", false) }
try? FileManager.default.removeItem(at: folder)

print(failures == 0 ? "ALL PASSED" : "\(failures) FAILED")
exit(failures == 0 ? 0 : 1)
