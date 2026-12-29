import Foundation
func testStudyProgress() {
    let monday = "2026-12-28"
    let tuesday = "2026-12-29"
    let sunday = "2026-12-27"
    check("UI weeks cross year",StudyCalendar.monday("2027-01-01") == monday)
    check("Monday and Sunday",StudyCalendar.weekday(monday)==0 && StudyCalendar.weekday(sunday)==6)
    let start = at(2026,12,28,19,5)
    check("Projected finish", StudyGoal.forecast(minutes:323,at:start) == .attainable("오후 9:42"))
    check("Taking a break pushes finish", StudyGoal.forecast(minutes:323,at:start.addingTimeInterval(600)) == .attainable("오후 9:52"))
    check("Studying keeps finish stable", StudyGoal.forecast(minutes:333,at:start.addingTimeInterval(600)) == .attainable("오후 9:42"))
    check("Finish crosses midnight",StudyGoal.forecast(minutes:390,at:at(2026,12,28,23,30)) == .attainable("내일 오전 1:00"))
    check("Finish before study day change",StudyGoal.forecast(minutes:450,at:at(2026,12,29,4,29)) == .attainable("오전 4:59"))
    check("Forecast never claims tomorrow's minutes",StudyGoal.forecast(minutes:450,at:at(2026,12,29,4,30)) == .beyondDay)
    check("No projection after goal",StudyGoal.forecast(minutes:485,at:start) == .reached)
    check("Sunday free before Monday 5am",StudyGoal.forecast(minutes:303,at:at(2026,12,28,4,59)) == .free)
    check("New week at 5",StudyGoal.forecast(minutes:0,at:at(2026,12,28,5,0)) == .attainable("오후 1:00"))
    var run = LiveStudyRun()
    var items = [record(1438,.study),record(1439,.study),record(0,.study)]
    items[1].app = "Terminal"
    for r in items { run.observe(r,day:monday) }
    check("Live run crosses midnight and apps",run.minutes(day:monday, records:items)==3)
    run.observe(items[2],day:monday)
    check("Live duplicate sample",run.minutes(day:monday, records:items)==3)
    items[1].category = .distract
    check("Corrections shorten current run",run.minutes(day:monday, records:items)==1)
    items[1].category = .study
    run.reset()
    run.observe(items[2],day:monday)
    check("Pause and restart reset run",run.minutes(day:monday,records:items)==1)
    run.observe(record(1,.away),day:monday)
    check("Break clears run",run.minutes(day:monday,records:items)==nil)
    run.observe(items[2],day:monday)
    run.observe(record(2,.study),day:monday)
    check("Gaps reset run",run.minutes(day:monday,records:items+[record(2,.study)])==1)
    check("No runs on stale days",run.minutes(day:tuesday,records:items)==nil)
}
