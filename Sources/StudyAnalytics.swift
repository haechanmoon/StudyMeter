import Foundation

private func focusPercentage(study: Int, desk: Int) -> Int? {
    guard desk > 0 else { return nil }
    return Int((Double(study) * 100 / Double(desk)).rounded())
}

/// The history cache retains only totals, never app names or window titles.
struct DayMetrics: Equatable {
    let studyMS: Int
    fileprivate let deskMS: Int
    fileprivate let youtubeMS: Int
    fileprivate let hourlyMS: [Int]
    let study: Int
    var desk: Int { deskMS / 60_000 }
    let longest: Int
    var youtube: Int { youtubeMS / 60_000 }
    let firstStudy: Int? // Offset from 05:00 in the study day.
    let hourly: [Int]  // Local clock hours, 00 through 23.
    var focusPercent: Int? { focusPercentage(study: study, desk: desk) }

    // Only valid HH:mm values produced by the recorder can occupy a minute.
    static let minutes = MinuteRecord.clockMinutes

    init(_ records: [MinuteRecord]) {
        let valid = MinuteRecord.validated(records).sorted { $0.startMS < $1.startMS }
        var hours = [Int](repeating: 0, count: 24)
        var desk = 0, youtube = 0, run = 0, longest = 0
        var first: Int?, previousEnd: Int?
        for record in valid {
            guard let minute = Self.minutes[record.time], record.category != .away else { continue }
            desk += record.elapsed
            if record.category == .study {
                if first == nil { first = record.position }
                if previousEnd != record.startMS { run = 0 }
                run += record.elapsed
                longest = max(run, longest)
                previousEnd = record.endMS
                hours[minute / 60] += record.elapsed
            }
            if Self.isYouTube(record) { youtube += record.elapsed }
        }
        self.studyMS = hours.reduce(0,+)
        self.firstStudy = studyMS >= 60_000 ? first : nil
        self.study = studyMS / 60_000
        self.deskMS = desk
        self.longest = longest / 60_000
        self.youtubeMS = youtube
        self.hourlyMS = hours
        self.hourly = hours.map { $0 / 60_000 }
    }

    func studyBefore(hour: Int) -> Int {
        hourlyMS[StudyDay.startHour..<hour].reduce(0,+)
    }

    static func peak(in days: [DayMetrics]) -> (hour: Int?, milliseconds: Int) {
        var peak: Int?, best = 0
        // Resolve ties in the order the user sees the study-day chart.
        for index in 0..<24 {
            let hour = (StudyDay.startHour + index) % 24
            let count = days.reduce(0) { $0 + $1.hourlyMS[hour] }
            if count > best { best = count; peak = hour }
        }
        return (peak, best)
    }

    private static func isYouTube(_ record: MinuteRecord) -> Bool {
        switch record.app.lowercased() {
        case "youtube", "유튜브", "youtube music", "유튜브 뮤직": return true
        default: break
        }
        guard record.title.lowercased().contains("youtu"),
              Classifier.isChrome(record.app), let host = SiteRules.host(record.title) else { return false }
        return ["youtube.com", "youtube-nocookie.com", "youtu.be"].contains {
            host == $0 || host.hasSuffix("." + $0)
        }
    }
}

struct WeekMetrics: Equatable {
    let keys: [String]
    let study: Int
    let desk: Int
    let longest: Int
    let peakHour: Int?
    let peakMinutes: Int
    let youtube: Int
    var focusPercent: Int? { focusPercentage(study: study, desk: desk) }

    fileprivate init(keys: [String], days: [DayMetrics]) {
        self.keys = keys
        study = days.reduce(0) { $0 + $1.studyMS } / 60_000
        desk = days.reduce(0) { $0 + $1.deskMS } / 60_000
        longest = days.map(\.longest).max() ?? 0
        youtube = days.reduce(0) { $0 + $1.youtubeMS } / 60_000
        let (peak, best) = DayMetrics.peak(in: days)
        peakHour = best >= 60_000 ? peak : nil
        peakMinutes = best / 60_000
    }
}

struct StudyHistory: Equatable {
    var days: [String: DayMetrics] = [:]
    var unreadable: Set<String> = []

    private static let calendar = StudyDay.seoul

    // Calendar.date(from:) can roll invalid dates into the next month.
    private static func date(_ key: String) -> Date? {
        guard key.utf8.count == 10 else { return nil }
        let parts = key.split(separator: "-", omittingEmptySubsequences: false)
        guard parts.count == 3, let year = Int(parts[0]), year > 0,
              let month = Int(parts[1]), let day = Int(parts[2]),
              let date = calendar.date(from: DateComponents(year: year, month: month, day: day, hour: 12)),
              StudyDay.calendarKey(date, calendar: calendar) == key else { return nil }
        return date
    }

    static func load(from store: Store) -> StudyHistory {
        var history = StudyHistory()
        let attributes: Set<URLResourceKey> = [.isRegularFileKey, .isSymbolicLinkKey]
        guard let files = try? FileManager.default.contentsOfDirectory(
            at: store.folder, includingPropertiesForKeys: Array(attributes), options: [.skipsHiddenFiles]
        ) else { return history }
        for file in files where file.pathExtension == "json" {
            let key = file.deletingPathExtension().lastPathComponent
            guard date(key) != nil else { continue }
            do {
                let kind = try file.resourceValues(forKeys: attributes)
                guard kind.isRegularFile == true, kind.isSymbolicLink == false else { continue }
                history.days[key] = DayMetrics(try store.load(day: key))
            } catch {
                history.unreadable.insert(key)
            }
        }
        return history
    }

    mutating func set(_ day: String, records: [MinuteRecord]) {
        guard Self.date(day) != nil else { return }
        days[day] = DayMetrics(records)
        unreadable.remove(day)
    }

    func streak(through today: String) -> Int {
        let calendar = Self.calendar
        var cursor = Self.date(today)
        var count = 0
        while let date = cursor {
            let key = StudyDay.calendarKey(date, calendar: calendar)
            if (days[key]?.study ?? 0) > 0 { count += 1 }
            else if key != today && calendar.component(.weekday, from: date) != 1 { break }
            cursor = calendar.date(byAdding: .day, value: -1, to: date)
        }
        return count
    }

    func week(containing day: String, through today: String) -> WeekMetrics {
        let calendar = Self.calendar
        guard let date = Self.date(day) else { return WeekMetrics(keys: [], days: []) }
        let sinceMonday = (calendar.component(.weekday, from: date) + 5) % 7
        let keys = (0..<7).compactMap { offset in
            calendar.date(byAdding: .day, value: offset - sinceMonday, to: date)
                .map { StudyDay.calendarKey($0, calendar: calendar) }
        }
        return WeekMetrics(keys: keys, days: keys.compactMap { $0 <= today ? days[$0] : nil })
    }
}
