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
            guard !days.isEmpty else { return nil }
            // Round only after combining every slice, including partial minutes.
            func meanMinutes(_ milliseconds: (DayMetrics) -> Int) -> Int {
                let divisor = days.count * 60_000
                return (days.reduce(0) { $0 + milliseconds($1) } + divisor / 2) / divisor
            }
            count = days.count
            start = meanMinutes { ($0.firstStudy ?? 0) * 60_000 }
            noon = meanMinutes { $0.studyBefore(hour: 12) }
            evening = meanMinutes { $0.studyBefore(hour: 18) }
        }
    }

    // On a user's first day show live values without counting an unfinished
    // day as below eight hours or including it in completed-day averages.
    let todayPreview: (start: String, peak: Int)?
    // Ordered from 05:00 to 04:59. Keep partial minutes until after aggregation.
    let hourlyMS: [Int]
    let overall: Average?
    let peakHour: Int?
    let reached: Average?
    let shorter: Average?
    let end: String
    let start: String
    var startDifference: Int? {
        guard let reached, let shorter, reached.count >= 2, shorter.count >= 2 else { return nil }
        return shorter.start - reached.start
    }

    /// Show progress towards a comparison without encouraging shorter study days.
    var pendingStartMessage: String? {
        guard todayPreview == nil, startDifference == nil else { return nil }
        let longDays = reached?.count ?? 0
        let shortDays = shorter?.count ?? 0
        if shortDays >= 2 {
            return longDays == 1
                ? "8시간 이상 공부한 날이 하루 더 필요해요."
                : "8시간 이상 공부한 날이 이틀 필요해요."
        }
        if longDays >= 2 {
            return shortDays == 0
                ? "공부한 \(longDays)일 모두 8시간을 채웠어요."
                : "8시간 미만으로 공부한 날은 하루예요."
        }
        return "공부 기록이 더 쌓이면 비교할 수 있어요."
    }

    init(history: StudyHistory, weekEnd: String, today: String) {
        let last = min(weekEnd, StudyDay.move(today, by: -1))
        let first = StudyDay.move(last, by: -27)
        end = last
        start = first
        // Sundays count as observations even though they have no daily goal.
        let samples = history.days.compactMap { key, day -> DayMetrics? in
            guard key >= first, key <= last, day.firstStudy != nil,
                  !history.unreadable.contains(key) else { return nil }
            return day
        }
        if samples.isEmpty, weekEnd >= today, !history.unreadable.contains(today),
           let day = history.days[today], let firstStudy = day.firstStudy,
           let peak = DayMetrics.peak(in: [day]).hour {
            todayPreview = (MinuteRecord.timeText(position: firstStudy), peak)
        } else {
            todayPreview = nil
        }
        let plottedDays = todayPreview == nil ? samples : [history.days[today]].compactMap { $0 }
        hourlyMS = (0..<24).map { index in
            let hour = (StudyDay.startHour + index) % 24
            return plottedDays.reduce(0) { $0 + $1.hourlyMS[hour] }
        }
        overall = Average(samples)
        peakHour = DayMetrics.peak(in: samples).hour
        let goal = StudyGoal.minutes
        reached = Average(samples.filter { $0.study >= goal })
        shorter = Average(samples.filter { $0.study < goal })
    }
}

/// Read just the comparison day's intervals once, without app or title data.
struct PreviousStudyIntervals {
    let day: String
    private let spans: [Range<Int>]

    init(day: String, records: [MinuteRecord]) {
        self.day = day
        spans = MinuteRecord.validated(records).compactMap {
            $0.category == .study ? $0.startMS..<$0.endMS : nil
        }
    }

    func milliseconds(through now: Date) -> Int {
        let parts = StudyDay.seoul.dateComponents([.hour, .minute, .second], from: now)
        let hour = ((parts.hour ?? 0) + 24 - StudyDay.startHour) % 24
        let seconds = (hour * 60 + (parts.minute ?? 0)) * 60 + (parts.second ?? 0)
        let cutoff = seconds * 1_000
        return spans.reduce(0) { $0 + max(0, min($1.upperBound, cutoff) - $1.lowerBound) }
    }
}

extension WeekMetrics {
    // Include elapsed rest days as zero; Sunday is excluded from the mean only.
    func dailyAverage(history: StudyHistory, through today: String) -> Int? {
        let eligible = keys.filter { $0 <= today && StudyGoal.required(on: $0) && !history.unreadable.contains($0) }
        guard !eligible.isEmpty else { return nil }
        let ms = eligible.reduce(0) { $0 + (history.days[$1]?.studyMS ?? 0) }
        let divisor = 60_000 * eligible.count
        return (ms + divisor / 2) / divisor
    }

    func difference(history: StudyHistory, at now: Date, partialDay: PreviousStudyIntervals?) -> Int? {
        let today = StudyDay.key(now)
        let elapsed = keys.filter { $0 <= today }
        let comparison = elapsed.map { StudyDay.move($0, by: -7) }
        guard history.unreadable.isDisjoint(with: elapsed + comparison),
              comparison.contains(where: { (history.days[$0]?.studyMS ?? 0) > 0 }) else { return nil }
        var previousMS = 0
        for key in comparison {
            guard let day = history.days[key], day.studyMS > 0 else { continue }
            if elapsed.last == today, key == comparison.last {
                guard let partialDay, partialDay.day == key else { return nil }
                previousMS += partialDay.milliseconds(through: now)
            } else {
                previousMS += day.studyMS
            }
        }
        return study - previousMS / 60_000
    }
}
