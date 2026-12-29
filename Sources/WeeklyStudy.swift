import Foundation

struct StudyCell: Hashable {
    let key: String
    let band: Int

    // Break at midnight, treating 00:00 through 04:59 as part of the preceding study day.
    private static let bounds = [StudyDay.startHour, 6, 9, 12, 15, 18, 21, 24, 24 + StudyDay.startHour]
    static let bands = 0..<(bounds.count - 1)

    static func band(at hour: Int) -> Int {
        let h = hour < StudyDay.startHour ? hour + 24 : hour
        return bands.last { bounds[$0] <= h } ?? 0
    }

    static func label(_ index: Int) -> String {
        let end = bounds[index + 1]
        return String(format: "%02d – %02d", bounds[index] % 24, end == 24 ? end : end % 24)
    }
}

/// Loaded off the main thread only while the week is visible. No conversation titles
/// or raw samples enter the report, even if older logs contain window titles.
struct WeekBreakdown {
    private(set) var measured = Set<StudyCell>()
    private(set) var failed = Set<String>()
    private(set) var cells: [StudyCell: [Activity]] = [:]
    private(set) var activities: [Activity] = []

    init(keys: [String], load: (String) throws -> [MinuteRecord]) {
        var week: [String: Activity] = [:]
        var grouped: [StudyCell: [String: Activity]] = [:]
        var sites: [String: Activity] = [:]
        for key in keys {
            let records: [MinuteRecord]
            do { records = try load(key) }
            catch { failed.insert(key); continue }
            for r in MinuteRecord.validated(records) {
                guard let minute = DayMetrics.minutes[r.time] else { continue }
                let cell = StudyCell(key: key, band: StudyCell.band(at: minute / 60))
                measured.insert(cell)
                guard r.category == .study else { continue }
                let item: Activity
                if Classifier.isChrome(r.app) {
                    if let saved = sites[r.title] { item = saved }
                    else {
                        item = Activity(app: "Google Chrome", title: SiteRules.host(r.title) ?? "", category: .study, minutes: 0)
                        sites[r.title] = item
                    }
                } else {
                    item = Activity(app: r.app, title: "", category: .study, minutes: 0)
                }
                let name = item.displayName
                week[name, default: item].add(r.elapsed)
                grouped[cell, default: [:]][name, default: item].add(r.elapsed)
            }
        }
        func sorted(_ values: [String: Activity]) -> [Activity] {
            values.values.sorted {
                $0.totalMS != $1.totalMS ? $0.totalMS > $1.totalMS :
                    $0.displayName.localizedStandardCompare($1.displayName) == .orderedAscending
            }
        }
        activities = sorted(week)
        cells = grouped.mapValues(sorted)
    }

    func minutes(_ cell: StudyCell) -> Int {
        (cells[cell]?.reduce(0) { $0 + $1.totalMS } ?? 0) / 60_000
    }
}

struct StudyPatterns {
    struct Average {
        let count: Int
        let start: Int
        let noon: Int
        let evening: Int
        var clock: String { MinuteRecord.timeText(position: start) }

        init?(_ days: [DayMetrics]) {
            guard days.count >= 2 else { return nil }
            func average(_ f: (DayMetrics) -> Int) -> Int {
                (days.reduce(0) { $0 + f($1) } + days.count / 2) / days.count
            }
            count = days.count
            start = average { $0.firstStudy ?? 0 }
            noon = average { $0.hourly[StudyDay.startHour..<12].reduce(0,+) }
            evening = average { $0.hourly[StudyDay.startHour..<18].reduce(0,+) }
        }
    }

    let reached: Average?
    let shorter: Average?
    let end: String
    let start: String
    let insight: String?

    init(history: StudyHistory, weekEnd: String, today: String) {
        let last = min(weekEnd, StudyDay.move(today, by: -1))
        let first = StudyDay.move(last, by: -27)
        end = last
        start = first
        let samples = history.days.compactMap { key, day -> DayMetrics? in
            guard key >= first, key <= last, day.firstStudy != nil,
                  StudyGoal.required(on: key), !history.unreadable.contains(key) else { return nil }
            return day
        }
        let goal = StudyGoal.minutes
        reached = Average(samples.filter { $0.study >= goal })
        shorter = Average(samples.filter { $0.study < goal })
        if let met = reached, let missed = shorter {
            let diff = missed.start - met.start
            if abs(diff) >= 10 {
                insight = "8시간을 채운 날은 평균 " + Summary.durationText(abs(diff)) +
                    (diff > 0 ? " 일찍 공부를 시작했어요." : " 늦게 공부를 시작했어요.")
            } else {
                insight = "8시간을 채운 날은 정오까지 평균 " + Summary.durationText(met.noon) + " 공부했어요."
            }
        } else if let group = reached ?? shorter {
            insight = (reached != nil ? "8시간을 채운 날은" : "8시간 미만으로 공부한 날은") +
                " 평균 " + group.clock + "에 공부를 시작했어요."
        } else {
            insight = nil
        }
    }
}
