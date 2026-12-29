import Foundation

func testTiming() {
    let day = "2026-12-28", next = "2026-12-29"
    let noon = Int(StudyCalendar.date(day)!.timeIntervalSince1970) * 1_000
    func instant(_ ms: Int, uptime: Int? = nil) -> MeterInstant {
        MeterInstant(ms: noon + ms, uptimeMS: uptime ?? ms)
    }
    let editor = Reading(.study, "공부 앱", app: "IntelliJ IDEA")
    let terminal = Reading(.study, "공부 앱", app: "터미널")
    let slack = Reading(.distract, "제외 앱", app: "Slack")
    // Simulate foreground changes with a live heartbeat. No wall clock waits or sensors.
    func timeline(_ start: Int, _ spans: (Reading?, Int)...) -> MeterClock {
        var clock = MeterClock()
        var now = start
        for (source, duration) in spans {
            clock.transition(to: source, at: instant(now))
            let end = now + duration
            while now + 5_000 < end {
                now += 5_000
                clock.transition(to: source, at: instant(now))
            }
            now = end
        }
        clock.transition(to: nil, at: instant(now))
        return clock
    }

    let lecture = Reading(.study, "공부 사이트", app: "Google Chrome", domain: "www.uricpa.com")
    let videoLock: [String: Any] = ["AssertType": "PreventUserIdleDisplaySleep", "AssertLevel": 255,
                                "AssertName": "Video Wake Lock"]
    check("A playing Chrome video can keep an active academy tab studying without camera",
          LecturePlayback.continues(lecture, sites: .standard, cameraEnabled: false) { LecturePlayback.isVideo(videoLock) })
    check("A stopped video or an audio-only wake lock cannot count as video",
          !LecturePlayback.isVideo(videoLock.merging(["AssertLevel": 0]) { _, b in b }) &&
          !LecturePlayback.isVideo(videoLock.merging(["AssertName": "Audio Wake Lock"]) { _, b in b }) &&
          !LecturePlayback.isVideo(videoLock.merging(["AssertType": "PreventUserIdleSystemSleep"]) { _, b in b }))
    let idle = Reading(.away, "입력 없음")
    let countWhenPaused = LecturePlayback.continues(lecture, sites: .standard, cameraEnabled: false) { false }
    let watched = timeline(0, (lecture, 3 * 60_000), (lecture, 27 * 60_000),
                           (countWhenPaused ? lecture : idle, 60_000))
    check("Thirty minutes of playing and one minute paused while idle count just thirty minutes",
          watched.studyMS == 30 * 60_000 && !countWhenPaused)
    let excluded = SiteRules(study: ["uricpa.com"], excluded: ["www.uricpa.com"])
    let otherTab = Reading(.study, "공부 사이트", app: "Google Chrome", domain: "codetree.ai")
    let privateTab = Reading(.unclear, "사이트 확인 불가", app: "Google Chrome")
    var probes = 0
    func queried(_ value: Reading?, _ camera: Bool = false, _ sites: SiteRules = .standard) -> Bool {
        LecturePlayback.continues(value, sites: sites, cameraEnabled: camera) { probes += 1; return true }
    }
    check("No video override or probe for camera, excluded, private or unrelated tabs",
          !queried(lecture, true) && !queried(lecture, false, excluded) && !queried(privateTab) &&
          !queried(nil) && !queried(otherTab) && !queried(editor) && probes == 0)
    // In the sampling version these six seconds occupied two whole minutes.
    let edge = timeline(59_000, (editor, 6_000))
    let six = edge.pending.map(\.row)
    check("12:00:59 to 12:01:05 is six seconds, not two minutes",
          six.map(\.time) == ["12:00", "12:01"] && six.map(\.elapsed) == [1_000, 5_000] &&
          edge.studyMS == 6_000 && DayMetrics(six).study == 0)
    let chrome = Reading(.study, "공부 사이트",app:"Google Chrome",domain:"codetree.ai")
    var active = MeterClock()
    active.transition(to:nil,at:instant(0))
    active.resolveChrome(chrome,at:instant(120))
    active.transition(to:chrome,at:instant(120))
    active.transition(to:nil,at:instant(1_500))
    check("Chrome confirmation covers just the validated short probe without a phantom activity",
          active.studyMS == 1_500 && active.pending.count == 1 && active.pending[0].row.title == "codetree.ai")
    active.resolveChrome(chrome,at:instant(5_000))
    active.transition(to:nil,at:instant(5_000))
    check("A slow Chrome reply never claims the unobserved gap",active.studyMS == 1_500)
    let mixed = timeline(0, (slack, 10_000), (editor, 30_000), (terminal, 20_000))
    let clips = mixed.pending.map(\.row)
    check("Ten excluded seconds and two study apps share one minute",
          clips.map(\.elapsed) == [10_000, 30_000, 20_000] && clips.map(\.offsetMS) == [0, 10_000, 40_000] &&
          Summary(clips).desk == 1 && DayMetrics(clips).studyMS == 50_000 &&
          Summary.representativeMinutes(clips).values.first?.app == editor.row.app)
    let complete = clips + timeline(60_000, (terminal, 10_000)).pending.map(\.row)
    let totals = DayMetrics(complete)
    let activities = Summary.activities(complete).filter { $0.category == .study }
    check("Pool sub-minute time across applications, hourly and weekly views",
          totals.study == 1 && totals.longest == 1 && Summary(complete).minutes(.study) == 1 &&
          Summary.hourly(complete)[7].minutes(.study) == 1 && activities.map(\.totalMS) == [30_000, 30_000] &&
          WeekBreakdown(keys: [day]) { _ in complete }.minutes(.init(key: day, band: StudyCell.band(at: 12))) == 1)
    var run = LiveStudyRun()
    for row in complete { run.observe(row, day: day) }
    check("One continuous minute across study apps", run.minutes(day: day, records: complete) == 1)
    run.reset()
    run.observe(complete.last!, day: day)
    check("A restart cannot revive a previous run", run.minutes(day: day, records: complete) == nil)

    let hour = timeline(3_570_000, (editor, 120_000)).pending.map(\.row)
    let byHour = Summary.hourly(hour)
    check("Crossing an hour preserves each side and all fractions in the total",
          byHour[7].counts[.study] == 30_000 && byHour[8].counts[.study] == 90_000 &&
          DayMetrics(hour).study == 2 && DayMetrics(hour).longest == 2)
    let video = Reading(.distract, "제외 앱", app: "YouTube")
    let partial = timeline(0, (editor, 50_000), (video, 50_000)).pending.map(\.row)
    var fractions = StudyHistory()
    for key in [day, next] { fractions.set(key, records: partial) }
    let merged = fractions.week(containing: day, through: next)
    check("Weekly desk, video and peak-hour totals round only after pooling both days",
          merged.study == 1 && merged.desk == 3 && merged.youtube == 1 &&
          merged.peakHour == 12 && merged.peakMinutes == 1)
    let midnight = timeline(12 * 3_600_000 - 30_000, (editor, 60_000))
    check("Midnight is continuous on the same Seoul study day",
          midnight.pending.map(\.day) == [day, day] && midnight.pending.map(\.row.time) == ["23:59", "00:00"] &&
          DayMetrics(midnight.pending.map(\.row)).longest == 1)
    let paused = timeline(0, (editor, 29_875), (nil, 120_000), (editor, 30_125))
    check("A pause keeps both fractional intervals without filling the gap",
          paused.studyMS == 60_000 && DayMetrics(paused.pending.map(\.row)).longest == 0)
    for (reason, wall, uptime) in [("sleep", 90_000, 90_000), ("wall jump", 5_000, 100),
                                    ("rewind", -1_000, 5_000), ("uptime reset", 5_000, -1)] {
        var clock = MeterClock()
        clock.transition(to: editor, at: instant(0))
        let ok = clock.transition(to: terminal, at: instant(wall, uptime: uptime))
        clock.transition(to: nil, at: instant(wall + 1_500, uptime: uptime + 1_500))
        check("No backfill after \(reason), fresh time still counts",
              !ok && clock.studyMS == 1_500 && clock.pending.allSatisfy { $0.row.app == terminal.row.app })
    }

    let fm = FileManager.default
    let dir = fm.temporaryDirectory.resolvingSymlinksInPath().appendingPathComponent(UUID().uuidString)
    let store = Store(folder: dir)
    let titles = ChatTitleStore(root: dir)
    defer { try? fm.removeItem(at: dir) }
    do {
        try fm.createDirectory(at: dir, withIntermediateDirectories: false)
        var rollover = timeline(17 * 3_600_000 - 30_000, (editor, 60_000))
        check("Exactly 05:00 starts a new study day", rollover.pending.map(\.day) == [day, next] &&
              rollover.pending.map(\.row.time) == ["04:59", "05:00"])
        for key in [day, next] {
            _ = try store.commit(rollover.pending, day: key, titles: nil)
            rollover.committed(through: [key])
            check("Only acknowledged slices are cleared for \(key)", rollover.studyMS == (key == day ? 30_000 : 0))
        }
        let history = StudyHistory.load(from: store)
        let week = WeekBreakdown(keys: [day, next]) { try store.load(day: $0) }
        check("Weekly totals aggregate both sides of 05:00 before rounding",
              history.days[day]?.studyMS == 30_000 && history.days[next]?.studyMS == 30_000 &&
              history.week(containing: day, through: next).study == 1 && week.activities.first?.minutes == 1 &&
              StudyTrends(history: history, today: "2027-01-04").best?.minutes == 1)
        let old = MinuteRecord(time: "12:00", category: .study, app: "Legacy", title: "", reason: "기존 기록")
        try store.save([old], day: day)
        _ = try store.commit(edge.pending, day: day, titles: nil)
        _ = try store.commit(edge.pending, day: day, titles: nil)
        let upgraded = try store.load(day: day)
        check("A legacy whole minute and repeated writes cannot double count",
              upgraded.first == old && upgraded.count == 2 && DayMetrics(upgraded).studyMS == 65_000)
        let overlap = timeline(63_000, (editor, 7_000))
        _ = try store.commit(overlap.pending, day: day, titles: nil)
        let resumed = try store.load(day: day)
        check("Reopening inside a saved slice adds only the new tail",
              resumed.count == 2 && resumed.last?.elapsed == 10_000 && DayMetrics(resumed).studyMS == 70_000)

        let a = "테스트 인덱스", b = "테스트 격리 수준"
        let first = Reading(.study, "앱", app: "ChatGPT", chat: a)
        let second = Reading(.study, "앱", app: "ChatGPT", chat: b)
        let web = Reading(.study, "사이트", app: "Google Chrome", domain: "chatgpt.com", chat: a)
        let unnamed = Reading(.study, "앱", app: "ChatGPT", chat: "새 채팅")
        let discussion = timeline(0, (first, 30_000), (second, 20_000), (web, 30_000), (unnamed, 40_000))
        try store.save([], day: day)
        let ok = try store.commit(discussion.pending, day: day, titles: titles)
        _ = try store.commit(discussion.pending, day: day, titles: titles)
        let chatRows = try store.load(day: day)
        let index = try titles.load(day: day)
        let raw = try String(contentsOf: store.dayURL(day), encoding: .utf8)
        check("Separate private keys for two conversations in one minute",
              ok && index["12:00/0"] == a && index["12:00/30000"] == b && !raw.contains(a) && !raw.contains(b))
        let report = ConversationReport(range: .init(days: [day]), store: store, titles: titles)
        check("Chat subtotals include short titles, web, and unknown without rounding each slice",
              !report.failed && report.total == 2 && report.items.count == 3 &&
              report.items.first?.title == a && report.items.first?.minutes == 1 &&
              report.items[1].title == b && report.items[2].title == nil &&
              Activity.groupingChats(Summary.activities(chatRows)).first?.minutes == report.total)
    } catch { check("Timing test storage error \(error)", false) }
}
