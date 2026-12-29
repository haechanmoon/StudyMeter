import Foundation

func testWeeklyStudy() {
    let day = "2026-11-30"
    let cell = StudyCell(key: day, band: 7)
    let samples = [
        MinuteRecord(time: "04:59", category: .study, app: "ChatGPT", title: "Private title", reason: ""),
        record(0, .study, "chatgpt.com"), record(0, .study, "other.com"), record(300, .study, "github.com"),
        record(360, .distract, "youtube.com"), record(360, .study, "github.com"), record(1439, .away),
        MinuteRecord(time: "99:99", category: .study, app: "Terminal", title: "", reason: "")
    ]
    let report = WeekBreakdown(keys: [day, "broken"]) { key in
        guard key == day else { throw CocoaError(.fileReadCorruptFile) }
        return samples
    }
    check("Broken days never silently reported as measured", report.failed == ["broken"])
    check("Study-only totals agree on duplicate and invalid minutes",
          report.activities.map(\.minutes) == [2, 1] && report.activities.reduce(0) { $0 + $1.minutes } == DayMetrics(samples).study)
    check("Mac and Chrome ChatGPT combined without a private title",
          report.activities.first?.displayName == "ChatGPT" && report.activities.first?.title == "")
    check("Weekly study day edges", report.minutes(cell) == 2 && report.minutes(StudyCell(key: day, band: 0)) == 1 &&
          StudyCell.band(at: 4) == 7 && StudyCell.band(at: 5) == 0 &&
          StudyCell.band(at: 23) == 6 && StudyCell.band(at: 6) == 1 && StudyCell.band(at: 9) == 2)
    check("Measured zero separate from no data", report.measured.contains(StudyCell(key: day, band: 1)) &&
          !report.measured.contains(StudyCell(key: day, band: 5)) && report.minutes(StudyCell(key: day, band: 1)) == 0)
    check("Study starts at 05:00, not calendar midnight", DayMetrics(samples).firstStudy == 0)
    func period(_ start: Int, _ count: Int) -> DayMetrics {
        DayMetrics((0..<count).map { record((start * 60 + $0) % 1440, .study) })
    }
    var history = StudyHistory()
    let met = period(8, 480), short = period(11, 120)
    func patterns() -> StudyPatterns {
        StudyPatterns(history: history, weekEnd: "2026-12-13", today: "2026-12-07")
    }
    history.days = ["2026-12-07": met, "2026-12-08": short, "2026-11-08": met,
                    "2026-12-05": met, "2026-12-04": DayMetrics([record(250, .distract)])]
    history.unreadable = ["2026-12-05"]
    let empty = patterns()
    check("No samples from today, future, old, unreadable or non-study days",
          empty.overall == nil && empty.peakHour == nil && empty.startDifference == nil)
    check("First day previews today's values outside the historical groups",
          empty.todayPreview?.start == "08:00" && empty.todayPreview?.peak == 8 &&
          empty.reached == nil && empty.shorter == nil)
    let prior = StudyPatterns(history: history, weekEnd: "2026-12-06", today: "2026-12-07")
    check("An earlier week never previews today's study", prior.todayPreview == nil)
    check("First-day preview takes precedence over the pending message",
          empty.pendingStartMessage == nil && prior.pendingStartMessage == "공부 기록이 더 쌓이면 비교할 수 있어요.")
    history.days["2026-12-06"] = met
    let sunday = patterns()
    check("A single Sunday shows averages and peak without a comparison",
          sunday.overall?.count == 1 && sunday.overall?.clock == "08:00" && sunday.peakHour == 8 &&
          sunday.todayPreview == nil && sunday.reached?.count == 1 && sunday.shorter == nil && sunday.startDifference == nil)
    history.days["2026-11-09"] = met
    history.days["2026-12-01"] = short
    let partial = patterns()
    check("Overall average weights days equally, comparison waits for both groups",
          partial.overall?.clock == "09:00" && partial.shorter?.count == 1 && partial.startDifference == nil)
    check("A single short day is described without suggesting less study",
          partial.pendingStartMessage == "8시간 미만으로 공부한 날은 하루예요.")
    history.days["2026-12-03"] = short
    let result = patterns()
    check("Both ends of the 28-day range count, peak uses study time across all days",
          result.start == "2026-11-09" && result.end == "2026-12-06" &&
          result.reached?.count == 2 && result.shorter?.count == 2 &&
          result.overall?.count == 4 && result.peakHour == 11)
    check("First start, noon and 18:00 means", result.reached?.clock == "08:00" &&
          result.reached?.noon == 240 && result.shorter?.noon == 60 && result.shorter?.evening == 120 &&
          result.startDifference == 180)
    func message(_ days: [DayMetrics]) -> String? {
        var sample = StudyHistory()
        for (index, metrics) in days.enumerated() {
            sample.days[StudyDay.move(day, by: index)] = metrics
        }
        return StudyPatterns(history: sample, weekEnd: "2026-12-06", today: "2026-12-07").pendingStartMessage
    }
    check("One full day with two shorter days needs one more full day",
          message([short, met, short]) == "8시간 이상 공부한 날이 하루 더 필요해요.")
    check("Two shorter days without a full day need two full days",
          message([short, short]) == "8시간 이상 공부한 날이 이틀 필요해요.")
    check("Neither group is ready", message([short, met]) == "공부 기록이 더 쌓이면 비교할 수 있어요.")
    check("Consistently reaching the goal does not ask for a short day",
          message([met, met]) == "공부한 2일 모두 8시간을 채웠어요.")
    check("Ready and tied comparisons suppress the pending message",
          result.pendingStartMessage == nil && message([met, met, period(8, 60), period(8, 60)]) == nil)
    let midnight = StudyPatterns.Average([period(23, 50),period(1, 60)])
    check("After-midnight start and cutoff averages", midnight?.clock == "00:00" && midnight?.evening == 0)
    let past = StudyPatterns(history: history, weekEnd: "2026-11-29", today: "2026-12-07")
    check("Previously selected weeks ignore later days", past.end == "2026-11-29" &&
          past.overall?.count == 2 && past.shorter == nil && past.startDifference == nil)
    history.days = [day: DayMetrics([record(0, .study), record(300, .study)])]
    check("Tied peak starts at 05:00 before midnight", patterns().peakHour == 5)
    func slice(_ time: String, _ ms: Int) -> MinuteRecord {
        MinuteRecord(time: time, category: .study, app: "Terminal", title: "", reason: "",
                     offsetMS: 0, durationMS: ms)
    }
    history.days = [day: DayMetrics([slice("09:00", 35_000), slice("10:00", 45_000), slice("14:00", 20_000)])]
    let fractional = patterns()
    check("Sub-minute slices count before rounding and determine the peak",
          fractional.peakHour == 10 && fractional.overall?.noon == 1 && fractional.overall?.evening == 2)
    check("Hourly profile keeps split minutes, starts at 05:00", fractional.hourlyMS[4] == 35_000 &&
          fractional.hourlyMS[5] == 45_000 && fractional.hourlyMS.reduce(0, +) == 100_000)
    check("First-day preview chart only when no complete day exists",
          empty.hourlyMS[3] == 3_600_000 && sunday.hourlyMS[3] == 3_600_000)
    history = StudyHistory(days: [day: met, "2026-12-02": short, "2026-12-06": met])
    let complete = history.week(containing: day, through: "2026-12-06")
    check("Sunday contributes to total but not average; missing weekdays count as zero",
          complete.study == 1080 && complete.dailyAverage(history: history, through: "2026-12-06") == 100)
    check("Current week divides by elapsed weekdays only", complete.dailyAverage(history: history, through: "2026-12-02") == 200)
    history.unreadable.insert("2026-12-01")
    check("Unreadable days are not treated as rest", complete.dailyAverage(history: history, through: "2026-12-02") == 300)
    history.unreadable.removeAll()
    history.days["2026-12-07"] = short
    let partialWeek = history.week(containing: "2026-12-07", through: "2026-12-07")
    let intervals = PreviousStudyIntervals(day: day, records: (480..<960).map { record($0, .study) })
    let noon = StudyCalendar.date("2026-12-07")!
    check("Ongoing comparison clips last Monday at the same wall time",
          partialWeek.difference(history: history, at: noon, partialDay: intervals) == 120 - 240)
    check("No comparison when required intervals are missing",
          partialWeek.difference(history: history, at: noon, partialDay: nil) == nil)
    let overnight = PreviousStudyIntervals(day: day, records: [record(0,.study), record(60,.study), record(299,.study)])
    check("Last week's cutoff includes after-midnight intervals and clips a running minute",
          overnight.milliseconds(through: noon.addingTimeInterval(13 * 3600 + 30)) == 90_000)
    check("05:00 resets comparison", overnight.milliseconds(through: noon.addingTimeInterval(-7 * 3600)) == 0)
    check("Full comparison includes last Sunday",
          history.week(containing:"2026-12-07", through:"2026-12-13")
            .difference(history:history, at:StudyCalendar.date("2026-12-14")!, partialDay:nil) == 120 - 1080)
}
