import Foundation

enum StudyCalendar {
    static func date(_ day: String) -> Date? {
        let parts = day.split(separator:"-").compactMap { Int($0) }
        guard parts.count == 3 else { return nil }
        return StudyDay.seoul.date(from: DateComponents(year:parts[0], month:parts[1], day:parts[2], hour:12))
    }

    static func weekday(_ day: String) -> Int {
        guard let date = date(day) else { return 0 }
        return (StudyDay.seoul.component(.weekday, from: date) + 5) % 7
    }
    static let weekdayNames = ["월","화","수","목","금","토","일"]
    static func monday(_ day: String) -> String { StudyDay.move(day, by: -weekday(day)) }
    static func short(_ day: String) -> String {
        let month = Int(day.dropFirst(5).prefix(2)) ?? 0
        let number = Int(day.suffix(2)) ?? 0
        return "\(month)월 \(number)일"
    }
    static func dateAndWeekday(_ day: String) -> String {
        short(day) + " " + weekdayNames[weekday(day)] + "요일"
    }
    static func time(hour: Int, minute: Int) -> String {
        (hour < 12 ? "오전 " : "오후 ") + String(format: "%d:%02d", (hour + 11) % 12 + 1, minute)
    }
}

enum StudyGoal {
    static let minutes = 480
    static func required(on day: String) -> Bool { StudyCalendar.weekday(day) != 6 }

    enum Forecast: Equatable {
        case reached, free, attainable(String), beyondDay
    }
    static func forecast(minutes studied: Int, at now: Date) -> Forecast {
        let key = StudyDay.key(now)
        guard required(on: key) else { return .free }
        let remaining = minutes - max(studied, 0)
        guard remaining > 0 else { return .reached }
        let end = now.addingTimeInterval(Double(remaining) * 60)
        guard StudyDay.key(end) == key else { return .beyondDay }
        let parts = StudyDay.seoul.dateComponents([.hour,.minute], from:end)
        let next = StudyDay.seoul.isDate(now, inSameDayAs:end) ? "" : "내일 "
        return .attainable(next + StudyCalendar.time(hour:parts.hour ?? 0, minute:parts.minute ?? 0))
    }
}

/// Live streaks count measured minutes in the current uninterrupted session.
/// A correction can shorten the run but cannot extend it past a pause/restart.
struct LiveStudyRun {
    private var first: Int?
    private var previous: Int?
    private var day: String?

    mutating func reset() { self = LiveStudyRun() }

    mutating func observe(_ record: MinuteRecord, day newDay: String) {
        guard record.category == .study else { reset(); return }
        if day == newDay, record.endMS == previous { return }
        if day != newDay || record.startMS != previous { first = record.startMS }
        day = newDay
        previous = record.endMS
    }

    func minutes(day current: String, records: [MinuteRecord]) -> Int? {
        guard current == day, let previous, let first else { return nil }
        var cursor = previous
        for row in MinuteRecord.validated(records).reversed() where row.startMS < cursor {
            guard row.endMS >= cursor, row.category == .study else { break }
            cursor = max(first, row.startMS)
            if cursor == first { break }
        }
        let whole = (previous - cursor) / 60_000
        return whole > 0 ? whole : nil
    }
}
