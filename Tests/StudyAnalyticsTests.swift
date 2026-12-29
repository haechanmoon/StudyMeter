import Foundation

func testStudyAnalytics() {
    func sample(_ time: String, _ category: Category = .study,
                _ app: String = "Terminal", _ title: String = "") -> MinuteRecord {
        MinuteRecord(time: time, category: category, app: app, title: title, reason: "")
    }
    let empty = DayMetrics([])
    check("No activity is not a zero-percent focus day", empty.focusPercent == nil && empty.longest == 0)
    let midnight = DayMetrics([
        sample("00:01"), sample("23:59"), sample("00:00", .study, "Code"),
        sample("00:03"), sample("00:04", .unclear), sample("00:05"), sample("00:06", .away)
    ])
    check("Midnight run crosses apps, stops at a gap", midnight.longest == 3)
    check("Desk includes unclear but excludes away", midnight.study == 5 && midnight.desk == 6 && midnight.focusPercent == 83)
    check("Study-day boundary breaks a run", DayMetrics([sample("04:59"), sample("05:00")]).longest == 1)
    let duplicates = DayMetrics([sample("12:59"), sample("12:59", .distract), sample("24:00"), sample("12:60"), sample("")])
    check("Invalid and duplicate minutes cannot inflate the report", duplicates.study == 1 && duplicates.desk == 1)

    let videos = [
        sample("11:00", .distract, "Google Chrome", "www.youtube.com"),
        sample("11:01", .study, "Chrome", "m.youtube.com"),
        sample("11:02", .distract, "Chrome", "youtu.be"),
        sample("11:03", .distract, "Chrome", "www.youtube-nocookie.com"),
        sample("11:04", .distract, "YouTube"),
        sample("11:05", .away, "YouTube"),
        sample("11:06", .unclear, "Chrome", "notyoutube.com"),
        sample("11:07", .unclear, "Chrome", "youtube.com.example.com"),
        sample("11:08", .distract, "Slack", "YouTube"),
        sample("11:09", .unclear, "Chrome", "example.com/?q=youtube.com")
    ]
    check("YouTube includes reclassified study but excludes away and mentions", DayMetrics(videos).youtube == 5)

    var history = StudyHistory()
    let monday = "2026-12-28", tuesday = "2026-12-29", sunday = "2027-01-03"
    let none = history.week(containing: sunday, through: monday)
    check("Monday to Sunday across years", none.keys == [monday, tuesday, "2026-12-30", "2026-12-31",
                                                         "2027-01-01", "2027-01-02", sunday])
    check("No invented peak or focus on an empty week",
          none.peakHour == nil && none.peakMinutes == 0 && none.focusPercent == nil)
    history.set(monday, records: [sample("04:59"), sample("00:01"), sample("10:00"), sample("10:01")])
    history.set(tuesday, records: [sample("05:00"), sample("05:01"), sample("05:02"),
                                   sample("00:00"), sample("00:01"), sample("00:02"),
                                   sample("11:00", .unclear), sample("11:01", .distract, "유튜브")])
    history.set(sunday, records: videos)
    let week = history.week(containing: sunday, through: tuesday)
    check("Future days stay on the axis but do not count", week.keys == none.keys && week.study == 10 && week.youtube == 1)
    check("Focus uses all desk minutes, not the average of daily rates", week.desk == 12 && week.focusPercent == 83)
    check("Peak hour sums matching clock hours including midnight", week.peakHour == 0 && week.peakMinutes == 4)
    check("Longest run cannot span separate files", week.longest == 3)
    check("Sunday included after it arrives", history.week(containing: monday, through: sunday).youtube == 6)
    history.set(monday, records: [])
    check("Tied peak chooses the first study-day hour", history.week(containing: monday, through: tuesday).peakHour == 5)
    history.set(tuesday, records: [sample("10:00", .unclear)])
    let revised = history.week(containing: monday, through: tuesday)
    check("Corrected week with only non-study desk time", revised.focusPercent == 0 && revised.peakHour == nil)

    var streak = StudyHistory()
    let minute = [sample("23:59")]
    streak.set("2026-12-25", records: minute)
    streak.set("2026-12-26", records: minute)
    streak.set("2026-12-27", records: [sample("09:00", .away)])
    check("Resting Sunday and not-yet-started Monday preserve Saturday's streak", streak.streak(through: monday) == 2)
    check("A missed Monday breaks the streak", streak.streak(through: tuesday) == 0)
    streak.set(monday, records: minute)
    streak.set(tuesday, records: [sample("11:00", .distract)])
    check("No study yet today preserves previous streak", streak.streak(through: tuesday) == 3)
    streak.set("2026-12-27", records: minute)
    check("Studying on Sunday adds one real day", streak.streak(through: monday) == 4)
    check("Future days cannot extend the streak", streak.streak(through: "2026-12-26") == 2)

    let directory = FileManager.default.temporaryDirectory.appendingPathComponent("analytics-\(UUID().uuidString)")
    let store = Store(folder: directory)
    defer { try? FileManager.default.removeItem(at: directory) }
    check("First launch needs no existing folder", StudyHistory.load(from: store) == StudyHistory())
    do {
        try store.save(minute, day: "2024-02-29")
        for key in ["rules", "sites", "2025-02-29", "2024-2-29", "2024-03-01.bak", "2024-00-00"] {
            try store.save(minute, day: key)
        }
        try FileManager.default.createDirectory(at: store.dayURL("2024-03-02"), withIntermediateDirectories: false)
        try FileManager.default.createSymbolicLink(at: store.dayURL("2024-03-03"), withDestinationURL: store.dayURL("2024-02-29"))
        let broken = store.dayURL("2024-03-01")
        try Data("broken".utf8).write(to: broken)
        var loaded = StudyHistory.load(from: store)
        check("Cache reads regular files with valid dates only", loaded.days == ["2024-02-29": DayMetrics(minute)])
        check("A damaged day is flagged without rewriting it", loaded.unreadable == ["2024-03-01"] &&
              (try? Data(contentsOf: broken)) == Data("broken".utf8))
        loaded.set("2024-03-01", records: minute)
        check("Repaired day updates the cache and clears warning", loaded.unreadable.isEmpty &&
              loaded.streak(through: "2024-03-01") == 2)
    } catch { check("History fixture failed: \(error)", false) }
}
