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
    history.days = ["2026-11-30": met, "2026-12-01": short, "2026-12-06": met,
                    "2026-12-07": met, "2026-12-08": short, "2026-11-08": met,
                    "2026-12-05": met, "2026-12-04": DayMetrics([record(250, .distract)])]
    history.unreadable = ["2026-12-05"]
    func patterns() -> StudyPatterns {
        StudyPatterns(history: history, weekEnd: "2026-12-13", today: "2026-12-07")
    }
    check("Insufficient observations do not imply a pattern", patterns().insight == nil)
    history.days["2026-12-02"] = met
    history.days["2026-12-03"] = short
    let result = patterns()
    check("Study days only, exclude Sunday, today, future, unreadable and old dates",
          result.start == "2026-11-09" && result.end == "2026-12-06" &&
          result.reached?.count == 2 && result.shorter?.count == 2)
    check("First start, noon and 18:00 means", result.reached?.clock == "08:00" &&
          result.reached?.noon == 240 && result.shorter?.noon == 60 && result.shorter?.evening == 120 &&
          result.insight?.contains("3시간 일찍") == true)
    let midnight = StudyPatterns.Average([period(23, 50),period(1, 60)])
    check("After-midnight start and cutoff averages", midnight?.clock == "00:00" && midnight?.evening == 0)
    let past = StudyPatterns(history: history, weekEnd: "2026-11-29", today: "2026-12-07")
    check("Previously selected weeks ignore later days", past.end == "2026-11-29" && past.insight == nil)
}
