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
          empty.overall == nil && empty.peakHour == nil && empty.insight == nil)
    check("First day previews today's values outside the historical groups",
          empty.todayPreview?.start == "08:00" && empty.todayPreview?.peak == 8 &&
          empty.reached == nil && empty.shorter == nil)
    let prior = StudyPatterns(history: history, weekEnd: "2026-12-06", today: "2026-12-07")
    check("An earlier week never previews today's study", prior.todayPreview == nil)
    history.days["2026-12-06"] = met
    let sunday = patterns()
    check("A single Sunday shows averages and peak without a comparison",
          sunday.overall?.count == 1 && sunday.overall?.clock == "08:00" && sunday.peakHour == 8 &&
          sunday.todayPreview == nil && sunday.reached?.count == 1 && sunday.shorter == nil && sunday.insight == nil)
    history.days["2026-11-09"] = met
    history.days["2026-12-01"] = short
    let partial = patterns()
    check("Overall average weights days equally, comparison waits for both groups",
          partial.overall?.clock == "09:00" && partial.shorter?.count == 1 && partial.insight == nil)
    history.days["2026-12-03"] = short
    let result = patterns()
    check("Both ends of the 28-day range count, peak uses study time across all days",
          result.start == "2026-11-09" && result.end == "2026-12-06" &&
          result.reached?.count == 2 && result.shorter?.count == 2 &&
          result.overall?.count == 4 && result.peakHour == 11)
    check("First start, noon and 18:00 means", result.reached?.clock == "08:00" &&
          result.reached?.noon == 240 && result.shorter?.noon == 60 && result.shorter?.evening == 120 &&
          result.insight?.contains("3시간 일찍") == true)
    let midnight = StudyPatterns.Average([period(23, 50),period(1, 60)])
    check("After-midnight start and cutoff averages", midnight?.clock == "00:00" && midnight?.evening == 0)
    let past = StudyPatterns(history: history, weekEnd: "2026-11-29", today: "2026-12-07")
    check("Previously selected weeks ignore later days", past.end == "2026-11-29" &&
          past.overall?.count == 2 && past.shorter == nil && past.insight == nil)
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
}
