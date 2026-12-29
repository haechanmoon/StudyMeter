import Foundation

func testStudyTrends() {
    let monday = "2027-01-04"
    var history = StudyHistory()
    func minutes(_ count: Int, _ category: Category = .study) -> DayMetrics {
        DayMetrics((0..<count).map {
            MinuteRecord(time: MinuteRecord.timeText(position: $0), category: category,
                         app: "Terminal", title: "", reason: "")
        })
    }
    func report() -> StudyTrends { StudyTrends(history: history, today: "2027-01-08") }
    let empty = report()
    check("Eight Monday-aligned completed weeks", empty.weeks.count == 8 &&
          empty.weeks.first?.monday == "2026-11-09" && empty.weeks.last?.monday == "2026-12-28")
    check("No implied averages or best before measurement", empty.best == nil && empty.average == nil)
    history.days[monday] = minutes(1300)
    history.days["2027-01-15"] = minutes(1400)
    check("Incomplete and future weeks excluded", report().best == nil)
    let recorded = minutes(60)
    for index in 1...8 { history.days[StudyDay.move(monday, by: -7 * index)] = recorded }
    history.days["2027-01-02"] = minutes(480)
    history.days["2027-01-03"] = minutes(500)
    history.days["2026-08-03"] = minutes(1100)
    let trend = report()
    check("Sunday study counts but Sunday goal is optional", trend.weeks.last?.minutes == 1040 &&
          trend.weeks.last?.goalDays == 1)
    check("Four weeks vs previous four", trend.average == 305 && trend.priorAverage == 60)
    check("Best can predate chart", trend.best?.monday == "2026-08-03")
    history.unreadable = ["2026-08-04", "2026-12-30"]
    let broken = report()
    check("Partial reads cannot win or change an average", broken.best?.monday == "2026-12-21" &&
          broken.average == nil && broken.weeks.last?.unreadable == true)
    history.unreadable = []
    history.days["2026-12-21"] = minutes(0)
    check("Visiting a blank date does not create a measured week", report().average == nil)
    history.days["2026-12-21"] = minutes(1, .distract)
    check("Tracked zero is distinct from missing", report().average == 290)
}
