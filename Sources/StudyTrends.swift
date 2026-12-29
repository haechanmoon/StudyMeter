import Foundation

/// A finished week runs from Monday 05:00 through the next Monday 04:59 in Seoul.
struct StudyTrends {
    struct Week: Equatable {
        let monday: String
        var elapsedMS = 0
        var minutes: Int { elapsedMS / 60_000 }
        var goalDays = 0
        var measured = false
        var unreadable = false

        var available: Bool { measured && !unreadable }
    }

    let weeks: [Week]
    let best: Week?
    let average: Int?
    let priorAverage: Int?

    init(history: StudyHistory, today: String) {
        let cutoff = StudyCalendar.monday(today)
        var totals: [String: Week] = [:]
        for (key, day) in history.days where key < cutoff && (day.desk > 0 || day.studyMS > 0) {
            let monday = StudyCalendar.monday(key)
            var week = totals[monday] ?? Week(monday: monday)
            week.measured = true
            week.elapsedMS += day.studyMS
            if StudyGoal.required(on: key) && day.study >= StudyGoal.minutes { week.goalDays += 1 }
            totals[monday] = week
        }
        for key in history.unreadable where key < cutoff {
            let monday = StudyCalendar.monday(key)
            totals[monday, default: Week(monday: monday)].unreadable = true
        }
        best = totals.values.filter { $0.available && $0.minutes > 0 }.max {
            ($0.minutes, $0.monday) < ($1.minutes, $1.monday)
        }
        let recent = (1...8).reversed().map { index in
            let monday = StudyDay.move(cutoff, by: -7 * index)
            return totals[monday] ?? Week(monday: monday)
        }
        weeks = recent

        // A missing week is unknown. Do not count it as a zero or slide an older week into its place.
        func mean(_ block: ArraySlice<Week>) -> Int? {
            guard block.allSatisfy({ $0.available }) else { return nil }
            return (block.reduce(0) { $0 + $1.minutes } + 2) / 4
        }
        average = mean(recent.suffix(4))
        priorAverage = mean(recent.prefix(4))
    }
}
