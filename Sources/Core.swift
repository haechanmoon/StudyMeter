import Foundation

// 화면, 카메라와 상관없는 순수 로직. Tests/main.swift 에서 테스트한다.

enum Category: String, Codable, CaseIterable {
    case study, distract, unclear, away

    var label: String {
        switch self {
        case .study: return "공부"
        case .distract: return "딴짓"
        case .unclear: return "애매함"
        case .away: return "자리 비움"
        }
    }
}

enum Presence { case present, absent, unknown }

/// 1분에 하나씩 쌓이는 기록. 사진과 화면 글자는 저장하지 않는다.
struct MinuteRecord: Codable, Equatable {
    var time: String      // "14:03"
    var category: Category
    var app: String
    var title: String
    var reason: String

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

struct Rules: Codable, Equatable {
    var studyApps: [String]
    var studyKeywords: [String]
    var distractApps: [String]
    var distractKeywords: [String]
    var corrections: [String: Category]   // 내가 직접 고친 것. "앱|창 제목" -> 분류

    static let standard = Rules(
        studyApps: ["IntelliJ IDEA", "IntelliJ IDEA CE", "Code", "Visual Studio Code", "Anki"],
        studyKeywords: ["leetcode", "neetcode", "baekjoon", "백준", "programmers", "프로그래머스",
                        "hackerrank", "solved.ac", "algorithm", "알고리즘", "자료구조", "data structure",
                        "코딩테스트", "코딩 테스트", "coding interview", "live coding", "time complexity",
                        "binary tree", "linked list", "dynamic programming", "sliding window", "two pointer",
                        "hashmap", "java", "자바", "강의", "lecture", "tutorial"],
        distractApps: ["KakaoTalk", "카카오톡", "Messages", "메시지", "Discord", "TV", "Steam"],
        distractKeywords: ["youtube", "netflix", "넷플릭스", "instagram", "tiktok", "twitch", "치지직",
                           "reddit", "facebook", "/ x", "웹툰", "webtoon", "쿠팡", "coupang", "tving", "티빙"],
        corrections: [:])
}

struct ScreenInfo {
    var app: String
    var title: String
}

enum Classifier {
    static func normalize(_ text: String) -> String {
        text.precomposedStringWithCanonicalMapping.lowercased()
    }

    /// 유튜브의 "(3) 제목" 같은 알림 숫자를 떼어 같은 창으로 묶는다.
    static func cleanTitle(_ title: String) -> String {
        title.replacingOccurrences(of: #"^\(\d+\+?\)\s*"#, with: "", options: .regularExpression)
            .trimmingCharacters(in: .whitespacesAndNewlines)
    }

    static func correctionKey(app: String, title: String) -> String {
        normalize(app) + "|" + normalize(title)
    }

    static func matches(_ text: String, _ keywords: [String]) -> [String] {
        let target = normalize(text)
        return keywords.filter { !$0.isEmpty && target.contains(normalize($0)) }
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

    /// 앱과 창 제목만으로 판정한다. 모르겠으면 nil.
    static func classifyByTitle(_ screen: ScreenInfo, rules: Rules) -> (Category, String)? {
        let key = correctionKey(app: screen.app, title: screen.title)
        if let corrected = rules.corrections[key] {
            return (corrected, "직접 고친 분류")
        }
        if let word = matches(screen.title, rules.studyKeywords).first {
            return (.study, "제목: \(word)")
        }
        if containsApp(screen.app, rules.distractApps) {
            return (.distract, "앱: \(screen.app)")
        }
        if let word = matches(screen.title, rules.distractKeywords).first {
            return (.distract, "제목: \(word)")
        }
        if containsApp(screen.app, rules.studyApps) {
            return (.study, "앱: \(screen.app)")
        }
        return nil
    }

    /// 제목으로 모를 때만 화면 글자를 본다. 우연을 줄이려고 공부 단어가 2개 이상이어야 한다.
    static func classifyByScreenText(_ text: String, rules: Rules) -> (Category, String) {
        let found = matches(text, rules.studyKeywords)
        if found.count >= 2 {
            return (.study, "화면 글자: \(found.prefix(2).joined(separator: ", "))")
        }
        return (.unclear, "공부인지 알 수 없음")
    }
}

struct Activity: Identifiable, Equatable {
    var app: String
    var title: String
    var category: Category
    var minutes: Int
    var id: String { "\(category.rawValue)|\(app)|\(title)" }
}

struct Summary: Equatable {
    var counts: [Category: Int] = [:]

    init(_ records: [MinuteRecord]) {
        for record in records {
            counts[record.category, default: 0] += 1
        }
    }

    func minutes(_ category: Category) -> Int { counts[category] ?? 0 }
    var desk: Int { minutes(.study) + minutes(.distract) + minutes(.unclear) }
    var studyPercent: Int {
        if desk == 0 { return 0 }
        return Int((Double(minutes(.study)) / Double(desk) * 100).rounded())
    }

    static func durationText(_ minutes: Int) -> String {
        if minutes < 60 { return "\(minutes)분" }
        if minutes % 60 == 0 { return "\(minutes / 60)시간" }
        return "\(minutes / 60)시간 \(minutes % 60)분"
    }

    static func activities(_ records: [MinuteRecord]) -> [Activity] {
        var groups: [String: Activity] = [:]
        for record in records where record.category != .away {
            var item = Activity(app: record.app, title: record.title, category: record.category, minutes: 0)
            item.minutes = (groups[item.id]?.minutes ?? 0) + 1
            groups[item.id] = item
        }
        return groups.values.sorted {
            if $0.minutes != $1.minutes { return $0.minutes > $1.minutes }
            return $0.id < $1.id
        }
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

    static func key(_ date: Date, calendar: Calendar = Calendar(identifier: .gregorian)) -> String {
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
    func append(_ record: MinuteRecord, day: String) throws {
        var records = try load(day: day)
        if records.contains(where: { $0.time == record.time }) { return }
        records.append(record)
        try save(records, day: day)
    }

    func loadRules() throws -> Rules {
        if !FileManager.default.fileExists(atPath: rulesURL.path) {
            try saveRules(.standard)
            return .standard
        }
        return try JSONDecoder().decode(Rules.self, from: Data(contentsOf: rulesURL))
    }

    func saveRules(_ rules: Rules) throws { try write(rules, to: rulesURL) }

    private func write<T: Encodable>(_ value: T, to url: URL) throws {
        let manager = FileManager.default
        try manager.createDirectory(at: folder, withIntermediateDirectories: true,
                                    attributes: [.posixPermissions: 0o700])
        let encoder = JSONEncoder()
        encoder.outputFormatting = [.prettyPrinted, .sortedKeys, .withoutEscapingSlashes]
        try encoder.encode(value).write(to: url, options: .atomic)
        try manager.setAttributes([.posixPermissions: 0o600], ofItemAtPath: url.path)
    }
}
