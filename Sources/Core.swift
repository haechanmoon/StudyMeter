import Foundation

// 화면, 카메라와 상관없는 순수 로직. Tests/main.swift 에서 테스트한다.

enum Category: String, Codable, CaseIterable {
    case study, distract, unclear, away

    var label: String {
        switch self {
        case .study: return "공부"
        case .distract: return "제외"
        case .unclear: return "확인 필요"
        case .away: return "자리 비움"
        }
    }
}

enum Presence { case present, absent, unknown }

/// title은 기존 기록과의 호환을 위한 키다. 새 기록은 Chrome 도메인만 이 키에 저장한다.
struct MinuteRecord: Codable, Equatable {
    var time: String      // "14:03"
    var category: Category
    var app: String
    var title: String
    var reason: String
    // A legacy row owns the entire minute. New rows are non-overlapping slices
    // within it. No conversation title or window text belongs to this file.
    var bundleID: String? = nil
    var offsetMS: Int? = nil
    var durationMS: Int? = nil
    var elapsed: Int { durationMS ?? 60_000 }
    var startMS: Int { position * 60_000 + (offsetMS ?? 0) }
    var endMS: Int { startMS + elapsed }
    var titleKey: String { offsetMS.map { time + "/" + String($0) } ?? time }

    static let clockMinutes = Dictionary(uniqueKeysWithValues: (0..<1440).map { (timeText($0), $0) })
    static func validated(_ input: [MinuteRecord]) -> [MinuteRecord] {
        var ends = [String:Int]()
        var rows = [MinuteRecord]()
        rows.reserveCapacity(input.count)
        for row in input {
            let offset = row.offsetMS ?? 0
            guard clockMinutes[row.time] != nil, (0..<60_000).contains(offset),
                  (row.durationMS == nil) == (row.offsetMS == nil),
                  row.elapsed > 0, row.elapsed <= 60_000 - offset,
                  offset >= (ends[row.time] ?? 0) else { continue }
            ends[row.time] = offset + row.elapsed
            rows.append(row)
        }
        return rows
    }

    var minuteOfDay: Int {
        let parts = time.split(separator: ":").compactMap { Int($0) }
        if parts.count != 2 { return 0 }
        return parts[0] * 60 + parts[1]
    }

    /// 하루의 시작(새벽 5시)부터 몇 분째인지. 새벽 1시는 밤 11시보다 뒤에 온다.
    var position: Int { (minuteOfDay - StudyDay.startHour * 60 + 1440) % 1440 }

    static func timeText(position: Int) -> String {
        timeText((position + StudyDay.startHour * 60) % 1440)
    }

    static func timeText(_ minute: Int) -> String {
        String(format: "%02d:%02d", minute / 60, minute % 60)
    }
}

// Older rules files may also contain keywords or title corrections. Decoding
// only these two lists keeps those files usable without applying old matches.
struct Rules: Codable, Equatable {
    var studyApps: [String]
    var distractApps: [String]

    static let personalApps = ["터미널", "Terminal", "ChatGPT"]
    static let standard = Rules(
        studyApps: ["IntelliJ IDEA", "IntelliJ IDEA CE", "Code", "Visual Studio Code", "Anki"] + personalApps,
        distractApps: ["KakaoTalk", "카카오톡", "Messages", "메시지", "Discord", "TV", "Steam"])
}

struct ActivitySource {
    let app: String
    let domain: String

    init(app: String, domain: String = "") {
        self.app = app
        self.domain = domain
    }
}

enum Classifier {
    static func normalize(_ text: String) -> String {
        text.precomposedStringWithCanonicalMapping.lowercased()
    }

    static func containsApp(_ app: String, _ list: [String]) -> Bool {
        list.contains { normalize($0) == normalize(app) }
    }

    /// 얼굴이 보이거나, 방금 키보드/마우스를 썼으면 자리에 있는 것으로 본다.
    static func isAtDesk(presence: Presence, idleSeconds: Double) -> Bool {
        switch presence {
        case .present: return true
        case .absent: return idleSeconds < 60
        case .unknown: return idleSeconds < 180
        }
    }

    /// 1분 안에 키보드/마우스를 썼으면 자리에 있는 게 확실하니 카메라를 켜지 않는다.
    static func needsCamera(idleSeconds: Double) -> Bool {
        idleSeconds >= 60
    }

    // Avoid collecting terminal paths, commands or conversation titles.
    static func personalStudyName(app: String, bundleID: String?, rules: Rules) -> String? {
        if containsApp(app, rules.distractApps) || SiteRules.isExcludedApp(app) { return nil }
        let name = normalize(app)
        if bundleID == "com.apple.Terminal" || name == "terminal" || name == "터미널" { return "터미널" }
        if bundleID == "com.openai.chat" || bundleID == "com.openai.codex" || name == "chatgpt" { return "ChatGPT" }
        return nil
    }

    static func isChrome(_ name: String) -> Bool {
        containsApp(name, ["Google Chrome", "Chrome", "Google Chrome Beta", "Google Chrome Canary", "Google Chrome Dev"])
    }

    // Chrome is classified by the current tab's host only.
    static func chrome(_ host: String?, sites: SiteRules) -> (Category, String, ActivitySource) {
        let domain = host.flatMap(SiteRules.host)
        let info = ActivitySource(app: "Google Chrome", domain: domain ?? "")
        guard let domain else { return (.unclear, "사이트 확인 불가", info) }
        switch sites.category(for: domain) {
        case .study: return (.study, "공부 사이트", info)
        case .distract: return (.distract, "제외 사이트", info)
        default: return (.unclear, "미등록 사이트", info)
        }
    }

    // Keep explicit rules and protected apps ahead of any per-bundle choices.
    static func configuredApplication(app: String, bundleID: String?, rules: Rules) -> (Category, String, ActivitySource)? {
        let source = ActivitySource(app: app)
        if bundleID == "com.google.Chrome" || isChrome(app) {
            return (.unclear, "사이트 확인 불가", source)
        }
        if bundleID == "com.tinyspeck.slackmacgap" || SiteRules.isExcludedApp(app) || containsApp(app, rules.distractApps) {
            return (.distract, "제외 앱", source)
        }
        if let name = personalStudyName(app: app, bundleID: bundleID, rules: rules) {
            return (.study, "공부 앱", ActivitySource(app: name))
        }
        if !app.isEmpty && containsApp(app, rules.studyApps) {
            return (.study, "공부 앱", source)
        }
        return nil
    }

    static let goodnotesBundleID = "com.goodnotesapp.x"
    private static let goodnotesNames = ["Goodnotes", "Goodnotes 5", "Goodnotes 6", "굿노트", "굿노트 5", "굿노트 6"]

    static func application(app: String, bundleID: String?, rules: Rules,
                            choice: ((String?, String) -> Category?)? = nil) -> (Category, String, ActivitySource) {
        if let configured = configuredApplication(app: app, bundleID: bundleID, rules: rules) {
            return configured
        }
        // Existing installs can already have a saved exclusion for Goodnotes.
        // Resolve the default at read time so no user's rules file needs rewriting.
        let id = bundleID?.lowercased() ?? ""
        let goodnotes = id.isEmpty ? containsApp(app, goodnotesNames) : id == goodnotesBundleID
        let source = ActivitySource(app: goodnotes ? "Goodnotes" : app)
        if goodnotes && rules.distractApps.contains(where: { containsApp($0, goodnotesNames) }) {
            return (.distract, "제외 앱", source)
        }
        if let selected = choice?(bundleID, source.app) {
            return (selected, "앱 분류 설정", source)
        }
        if goodnotes {
            return (.study, "공부 앱", source)
        }
        return (.unclear, "미등록 앱", source)
    }
}

struct Activity: Identifiable, Equatable {
    var app: String
    var title: String
    var category: Category
    var minutes: Int
    var remainderMS = 0
    var totalMS: Int { minutes * 60_000 + remainderMS }
    mutating func add(_ ms: Int) {
        let value = totalMS + ms
        minutes = value / 60_000
        remainderMS = value % 60_000
    }
    var durationLabel: String { minutes == 0 && remainderMS > 0 ? "1분 미만" : Summary.durationText(minutes) }
    var id: String { "\(category.rawValue)|\(app)|\(title)" }
    var displayName: String {
        guard !title.isEmpty else { return app.isEmpty ? "확인할 수 없는 앱" : app }
        guard Classifier.isChrome(app) else { return title }
        if SiteRules.isUricpa(title) { return "우리경영아카데미" }
        let names = ["codetree.ai": "코드트리", "acmicpc.net": "백준", "programmers.co.kr": "프로그래머스",
                     "toss.tech": "토스 테크",
                     "leetcode.com": "LeetCode", "inflearn.com": "인프런", "youtube.com": "YouTube",
                     "github.com": "GitHub", "chatgpt.com": "ChatGPT", "chat.openai.com": "ChatGPT", "slack.com": "Slack"]
        if title == UserDefaults.standard.string(forKey: "studyRoomHost") { return "토스 가자!" }
        return names[title.hasPrefix("www.") ? String(title.dropFirst(4)) : title] ?? title
    }
}

struct Summary: Equatable {
    var counts: [Category: Int] = [:]

    init(_ records: [MinuteRecord]) {
        for record in MinuteRecord.validated(records) {
            counts[record.category, default: 0] += record.elapsed
        }
    }

    func minutes(_ category: Category) -> Int { (counts[category] ?? 0) / 60_000 }
    var desk: Int { counts.filter { $0.key != .away }.values.reduce(0, +) / 60_000 }
    var studyPercent: Int {
        if desk == 0 { return 0 }
        return Int((Double(minutes(.study)) / Double(desk) * 100).rounded())
    }

    static func durationText(_ minutes: Int) -> String {
        if minutes < 60 { return "\(minutes)분" }
        if minutes % 60 == 0 { return "\(minutes / 60)시간" }
        return "\(minutes / 60)시간 \(minutes % 60)분"
    }

    /// The first bin begins at 05:00 Seoul time, the last ends at 04:59.
    static func hourly(_ records: [MinuteRecord]) -> [Summary] {
        let grouped = Dictionary(grouping: records) { $0.position / 60 }
        return (0..<24).map { Summary(grouped[$0] ?? []) }
    }

    static func activities(_ records: [MinuteRecord]) -> [Activity] {
        var groups: [String: Activity] = [:]
        for record in MinuteRecord.validated(records) where record.category != .away {
            var item = Activity(app: record.app, title: record.title, category: record.category, minutes: 0)
            item = groups[item.id] ?? item
            item.add(record.elapsed)
            groups[item.id] = item
        }
        return groups.values.sorted {
            if $0.totalMS != $1.totalMS { return $0.totalMS > $1.totalMS }
            return $0.id < $1.id
        }
    }

    /// Keep the one-cell-per-minute grid, using the longest activity for its tint.
    static func representativeMinutes(_ records: [MinuteRecord]) -> [Int:MinuteRecord] {
        Dictionary(MinuteRecord.validated(records).map { ($0.position, $0) },
                   uniquingKeysWith: { $0.elapsed >= $1.elapsed ? $0 : $1 })
    }

    /// 어떤 분과 이어져 있는, 같은 분류의 구간.
    static func run(around position: Int, in records: [MinuteRecord]) -> ClosedRange<Int>? {
        var byMinute: [Int: Category] = [:]
        for record in records { byMinute[record.position] = record.category }
        guard let category = byMinute[position] else { return nil }
        var start = position
        var end = position
        while byMinute[start - 1] == category { start -= 1 }
        while byMinute[end + 1] == category { end += 1 }
        return start...end
    }
}

struct CameraInfo: Equatable, Identifiable {
    var id: String
    var name: String
    var external: Bool

    /// 직접 고른 카메라 > 따로 연결한 웹캠 > 내장 카메라 순서로 쓴다.
    static func choose(from cameras: [CameraInfo], preferred: String?) -> CameraInfo? {
        cameras.first { $0.id == preferred } ?? cameras.first { $0.external } ?? cameras.first
    }
}

enum Schedule {
    /// 다음 분의 5초까지 남은 시간. 측정이 길어져 그 시각이 지났으면 바로 잰다.
    static func delay(measuredAt: TimeInterval, now: TimeInterval) -> TimeInterval {
        let nextMinute = ((measuredAt / 60).rounded(.down) + 1) * 60
        return max(0, nextMinute + 5 - now)
    }
}

/// 자정이 아니라 새벽 5시에 날짜가 바뀐다. 새벽 1시 공부는 전날 기록이 된다.
enum StudyDay {
    static let startHour = 5

    static var seoul: Calendar {
        var calendar = Calendar(identifier: .gregorian)
        calendar.timeZone = TimeZone(identifier: "Asia/Seoul")!
        return calendar
    }

    static func key(_ date: Date, calendar: Calendar = seoul) -> String {
        let hour = calendar.component(.hour, from: date)
        if hour >= startHour { return calendarKey(date, calendar: calendar) }
        let yesterday = calendar.date(byAdding: .day, value: -1, to: date)!
        return calendarKey(yesterday, calendar: calendar)
    }

    static func calendarKey(_ date: Date, calendar: Calendar = Calendar(identifier: .gregorian)) -> String {
        let parts = calendar.dateComponents([.year, .month, .day], from: date)
        return String(format: "%04d-%02d-%02d", parts.year!, parts.month!, parts.day!)
    }

    static func move(_ key: String, by days: Int) -> String {
        let numbers = key.split(separator: "-").compactMap { Int($0) }
        if numbers.count != 3 { return key }
        let calendar = Calendar(identifier: .gregorian)
        let noon = DateComponents(year: numbers[0], month: numbers[1], day: numbers[2], hour: 12)
        guard let date = calendar.date(from: noon),
              let moved = calendar.date(byAdding: .day, value: days, to: date) else { return key }
        return calendarKey(moved)
    }
}

/// 날짜마다 JSON 파일 하나.
struct Store {
    let folder: URL

    static func defaultFolder() -> URL {
        if let custom = ProcessInfo.processInfo.environment["STUDYMETER_DIR"] {
            return URL(fileURLWithPath: custom, isDirectory: true)
        }
        return FileManager.default.urls(for: .applicationSupportDirectory, in: .userDomainMask)[0]
            .appendingPathComponent("StudyMeter", isDirectory: true)
    }

    var rulesURL: URL { folder.appendingPathComponent("rules.json") }

    func dayURL(_ day: String) -> URL { folder.appendingPathComponent("\(day).json") }

    func load(day: String) throws -> [MinuteRecord] {
        let url = dayURL(day)
        if !FileManager.default.fileExists(atPath: url.path) { return [] }
        return try JSONDecoder().decode([MinuteRecord].self, from: Data(contentsOf: url))
    }

    func save(_ records: [MinuteRecord], day: String) throws {
        try write(records, to: dayURL(day))
    }

    /// 1분에 기록은 하나만. 이미 있으면 추가하지 않는다.
    @discardableResult
    func append(_ record: MinuteRecord, day: String) throws -> Bool {
        var records = try load(day: day)
        if records.contains(where: { $0.time == record.time }) { return false }
        records.append(record)
        try save(records, day: day)
        return true
    }

    func loadRules() throws -> Rules {
        if !FileManager.default.fileExists(atPath: rulesURL.path) {
            try saveRules(.standard)
            return .standard
        }
        return try JSONDecoder().decode(Rules.self, from: Data(contentsOf: rulesURL))
    }

    var sitesURL: URL { folder.appendingPathComponent("sites.json") }

    func loadSites() throws -> SiteRules {
        guard FileManager.default.fileExists(atPath: sitesURL.path) else { return .standard }
        return try JSONDecoder().decode(SiteRules.self, from: Data(contentsOf: sitesURL))
    }

    func saveSites(_ sites: SiteRules) throws { try write(sites, to: sitesURL) }

    func saveRules(_ rules: Rules) throws { try write(rules, to: rulesURL) }

    func write<T: Encodable>(_ value: T, to url: URL) throws {
        let manager = FileManager.default
        try manager.createDirectory(at: folder, withIntermediateDirectories: true,
                                    attributes: [.posixPermissions: 0o700])
        let encoder = JSONEncoder()
        encoder.outputFormatting = [.prettyPrinted, .sortedKeys, .withoutEscapingSlashes]
        try encoder.encode(value).write(to: url, options: .atomic)
        try manager.setAttributes([.posixPermissions: 0o600], ofItemAtPath: url.path)
    }
}
