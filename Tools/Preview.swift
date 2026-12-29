import SwiftUI
import AppKit

@main
enum Preview {
    // Use the same id in different rooms to exercise deduplication in the
    // menu bar and alerts. All snapshots stay inside the offline PREVIEW build.
    private static func roomSnapshot(_ members: [FriendStatus]) -> FriendSnapshot {
        let me = "qa-me"
        let ids = members.map(\.id)
        precondition((3...17).contains(ids.count))
        let owned = StudyRoom(id: "backend", name: "백엔드 스터디", owner: me,
                              ids: [me] + ids.prefix(9), allowInvites: true,
                              code: "B29EA418", expiresAt: Date().addingTimeInterval(1750))
        let shared = StudyRoom(id: "morning", name: "아침 공부", owner: ids[0],
                               ids: [me, ids[0], ids[2]], allowInvites: true,
                               code: nil, expiresAt: nil)
        let restricted = StudyRoom(id: "reading", name: "책 읽는 사람들", owner: ids[1],
                                   ids: [me, ids[1]] + ids.dropFirst(9),
                                   allowInvites: false, code: nil, expiresAt: nil)
        return FriendSnapshot(name: "가온", sharing: true, code: nil, expiresAt: nil, members: members,
                              partial: nil, me: me, rooms: [owned, shared, restricted], createdRoom: nil)
    }

    @MainActor static func main() throws {
        _ = NSApplication.shared
        let dir = FileManager.default.temporaryDirectory.appendingPathComponent(UUID().uuidString)
        let key = "qa." + UUID().uuidString
        let prefs = UserDefaults(suiteName: key)!
        let store = Store(folder: dir)
        try FileManager.default.createDirectory(at: dir, withIntermediateDirectories: false)
        defer {
            prefs.removePersistentDomain(forName: key)
            try? FileManager.default.removeItem(at: dir)
        }
        let day = StudyDay.key(Date())
        let peers = Friends(defaults: prefs)
        let model = AppModel(store: store, friends: peers)
        let path = "build/previews/"
        try FileManager.default.createDirectory(atPath: path, withIntermediateDirectories: true)
        func wait(_ seconds: Double) { RunLoop.main.run(until: Date().addingTimeInterval(seconds)) }
        func render<T: View>(_ root: T, _ name: String, width: CGFloat = 966, height: CGFloat = 744, dark: Bool = false) throws {
            let view = NSHostingView(rootView: root.frame(width: width, height: height))
            let window = NSWindow(contentRect: NSRect(x: 0,y: 0,width: width,height: height),
                                  styleMask: [.titled], backing: .buffered, defer: false)
            window.appearance = NSAppearance(named: dark ? .darkAqua : .aqua)
            window.contentView = view
            view.layoutSubtreeIfNeeded()
            wait(name.hasPrefix("welcome") || name.hasPrefix("personal") || name == "compact" || name == "long-day" ? 0.85 : 0.42)
            view.layoutSubtreeIfNeeded()
            guard let picture = view.bitmapImageRepForCachingDisplay(in: view.bounds) else { exit(1) }
            window.effectiveAppearance.performAsCurrentDrawingAppearance { view.cacheDisplay(in: view.bounds, to: picture) }
            let file = URL(fileURLWithPath: path + name + ".png")
            try picture.representation(using: .png, properties: [:])!.write(to: file)
            print("Rendered", name)
        }
        if ProcessInfo.processInfo.environment["METER_ROOM_PREVIEWS"] == "1" {
            try render(WelcomeFlow(model: model, step: .ready), "welcome-room", width: 820, height: 540)
            try render(ContentView(model: model), "room-empty", width: 820, height: 540)
            try render(RoomSheet(friends: peers, page: .create), "room-create", width: 414, height: 310)
            try render(RoomSheet(friends: peers, page: .join), "room-join", width: 414, height: 224, dark: true)
            prefs.set(true, forKey: "meter.allowRoomSharing")
            let now = Date()
            peers.example(roomSnapshot([
                FriendStatus(id: "a", name: "지우", minutes: 185, state: "study", updatedAt: now,
                             runMinutes: 42, weekMinutes: 1327, tierUnits: 18100 * 360000),
                FriendStatus(id: "b", name: "수현", minutes: 96, state: "rest", updatedAt: now, weekMinutes: 684),
                FriendStatus(id: "c", name: "도윤", minutes: 47, state: "study", updatedAt: now,
                             runMinutes: 9, weekMinutes: 269)
            ]))
            precondition(peers.rooms.count == 3 && peers.members.count == 3 && peers.studyingCount == 2)
            peers.selectRoom("reading")
            precondition(peers.members(in: peers.selectedRoom).map(\.id) == ["b"] && peers.studyingCount == 2)
            peers.selectRoom("backend")
            try render(ContentView(model: model), "room-joined", width: 1060, height: 746)
            try render(ContentView(model: model), "room-dark", width: 820, height: 540, dark: true)
            try render(MeterPopup(model: model).background(Color.paper), "room-popup", width: 320, height: 486)
            try render(RoomPicker(friends:peers, selected:nil, popup:true, select:{ _ in }, open:{ _ in })
                .background(Color.paper), "room-filter", width:223, height:158, dark:true)
            try render(RoomSheet(friends: peers, page: .invite("backend")), "room-invite", width: 414, height: 267)
            try render(RoomSheet(friends: peers, page: .manage("backend")), "room-owner", width: 414, height: 360)
            try render(RoomSheet(friends: peers, page: .manage("reading")), "room-member", width: 414, height: 285, dark: true)
            try render(RoomSheet(friends: peers, page: .preferences), "room-alerts", width: 448, height: 390)
            return
        }
        if ProcessInfo.processInfo.environment["METER_WELCOME_PREVIEWS"] == "1" {
            if let icon = NSImage(contentsOfFile: "Resources/AppIcon.icns") { NSApp.applicationIconImage = icon }
            for step in WelcomeStep.allCases {
                for dark in [false, true] {
                    let label = "welcome-\(step.rawValue)-" + (dark ? "dark" : "light")
                    try render(WelcomeFlow(model: model, step: step), label, width: 1060, height: 746, dark: dark)
                }
                try render(WelcomeFlow(model: model, step: step), "small-\(step.rawValue)", width: 820, height: 540)
            }
            return
        }
        if ProcessInfo.processInfo.environment["METER_HYBRID_PREVIEWS"] == "1" {
            try render(ContentView(model: model), "hybrid-empty", width: 820, height: 540)
            try dailyFixtures(store: store, prefs: prefs, peers: peers, day: day) { view, name, w, h, dark in
                try render(view, "hybrid-" + name, width: w, height: h, dark: dark)
            }
            return
        }
        try render(ContentView(model: model), "first-open",width: 820, height: 540)
        try render(RoomSheet(friends: peers, page: .create), "connect", width: 414, height: 310)
        try render(SiteEditor(model: model).background(Color.paper), "sites", width: 530, height: 510)
        var log: [MinuteRecord] = []
        func add(_ start: Int, _ count: Int, _ category: Category, _ app: String, _ domain: String = "") {
            precondition(domain.isEmpty || Classifier.isChrome(app))
            for t in start..<(start+count) {
                log.append(MinuteRecord(time: MinuteRecord.timeText(t),category: category,app:app,title:domain,reason:"예시"))
            }
        }
        add(515, 81, .study, "Google Chrome","www.codetree.ai")
        add(596, 10, .distract,"Slack")
        add(612, 63, .study, "Google Chrome","www.acmicpc.net")
        add(675, 12, .unclear,"Google Chrome","developer.mozilla.org")
        add(692, 21, .study,"터미널")
        add(714, 48, .away,"")
        add(789, 60, .study,"IntelliJ IDEA")
        add(849, 9, .distract,"Google Chrome","www.youtube.com")
        add(878, 18, .study,"ChatGPT")
        add(975, 49, .study,"Google Chrome","toss.tech")
        // Seed historical dates in this preview's temporary store only.
        for index in 1...138 {
            let key = StudyDay.move(day,by:-index)
            let weekday = StudyCalendar.weekday(key)
            if weekday == 6 || index > 17 && index % 9 == 0 { continue }
            let shortDay = weekday == 5 || (weekday != 0 && index % 4 == 0)
            let target = shortDay ? 165 + index * 47 % 261 : StudyGoal.minutes + index * 29 % 83
            var minute = shortDay ? 610 + index * 31 % 135 : 485 + index * 17 % 43
            var sample = [MinuteRecord]()
            func block(_ count: Int, _ category: Category, _ app: String, _ domain: String = "") {
                for tick in minute..<(minute + count) {
                    sample.append(MinuteRecord(time: MinuteRecord.timeText(tick), category: category,
                                               app: app, title: domain, reason: "예시"))
                }
                minute += count
            }
            // Monday's opening session always covers the 09:00–09:09 correction below.
            let problems = index.isMultiple(of: 2) ? "www.codetree.ai" : "www.acmicpc.net"
            var remaining = target
            for session in 0...6 {
                let duration = min(remaining, 76 + (index * 7 + session * 11) % 25)
                switch session {
                case 0, 3: block(duration, .study, "Google Chrome", problems)
                case 1, 4:
                    let review = min(duration, 12 + index * 5 % 18)
                    block(duration - review, .study, "IntelliJ IDEA")
                    if session == 1 { block(review, .study, "ChatGPT") }
                    else { block(review, .study, "Google Chrome", "chatgpt.com") }
                case 2: block(duration, .study, "Google Chrome", "toss.tech")
                default: block(duration, .study, "터미널")
                }
                remaining -= duration
                if remaining == 0 { break }
                switch session {
                case 2, 5: block(51 + index * 13 % 41, .away, "")
                case 1: block(8 + index * 3 % 21, .distract, "Google Chrome", "www.youtube.com")
                default: block(6 + (index + session) % 10, .distract, "Slack")
                }
            }
            precondition(remaining == 0)
            try store.save(sample,day:key)
        }
        try store.save(log, day:day)
        let demo = ChatTitleStore(root: dir)
        for (index, row) in log.filter(\.isChatStudy).enumerated() {
            let topic = index < 9 ? "트랜잭션 격리 수준 비교" : (index < 14 ? "BFS로 최단 경로 구하기" : "캐시 무효화와 재고 정합성")
            try demo.save(topic, record: row, day: day)
        }
        model.reload()
        let seeded = AppModel(store:store,friends:peers)
        for _ in 0..<200 where !seeded.historyReady { wait(0.04) }
        precondition(seeded.historyReady && seeded.streak >= 14)
        let sample = [FriendStatus(id:"a",name:"지우",minutes:185,state:"study",updatedAt:Date(),runMinutes:42,weekMinutes:1327),
                      FriendStatus(id:"b",name:"수현",minutes:96,state:"rest",updatedAt:Date(),weekMinutes:684),
                      FriendStatus(id:"c",name:"도윤",minutes:47,state:"offline",updatedAt:Date().addingTimeInterval(-300))]
        prefs.set(true, forKey: "meter.allowRoomSharing")
        peers.example(roomSnapshot(sample))
        peers.selectRoom("backend")
        seeded.lastCategory = .study
        seeded.lastSample = Date()
        seeded.running = true
        seeded.status = "17:04  공부  토스 테크"
        let prior = StudyDay.move(StudyCalendar.monday(day),by:-7)
        // Match the default and minimum window sizes in both appearances.
        for (suffix, w, h, dark) in [("",1060.0,746.0,false),("-dark",1060.0,746.0,true),
                                     ("-small",820.0,540.0,false),("-small-dark",820.0,540.0,true)] {
            try render(ContentView(model: seeded, initial: .history), "history" + suffix,
                       width: w, height: h, dark: dark)
            try render(ContentView(model: seeded, initial: .weekly, week: prior), "weekly" + suffix,
                       width: w, height: h, dark: dark)
        }
        try render(ContentView(model:seeded, initial:.weekly),"this-week")
        model.lastCategory = .study
        model.lastSample = Date()
        model.running = true
        model.status = "17:04  공부  토스 테크"
        let sources = Summary.activities(log).filter(\.isChatStudy)
        let range = ChatRange(days: [day])
        let demoReport = ConversationReport(range: range, store: store, titles: demo)
        precondition(demoReport.total == 18 && demoReport.items.map(\.minutes) == [9,5,4])
        try render(ChatDetails(model: seeded, range: range, minutes: 18, sources: sources).frame(height: 244).background(Color.paper),
                   "chat-titles", width: 364, height: 244)
        try render(ChatDetails(model: seeded, range: range, minutes: 18, sources: sources).frame(height: 244).background(Color.paper),
                   "chat-titles-dark", width: 364, height: 244, dark: true)
        try render(ContentView(model:seeded), "personal", width:1060,height:746)
        try render(MeterSettings(model:model).background(Color.paper), "options", width:500, height:500)
        try render(ContentView(model:seeded), "personal-dark", width:1060,height:746, dark:true)
        try render(ContentView(model:seeded), "compact", width:820, height:540, dark:true)
        try render(ContentView(model: seeded, showDetails: true), "hourly-detail", height:712, dark:true)
        try render(ContentView(model: seeded, showDetails: true), "hourly-detail-small", width:820, height:540)
        // Stress the minimum window width without touching the user's data.
        let longName = "아주 긴 이름을 사용하는 학습 자료를 읽는 앱"
        let fullDay = (0..<754).map { minute in
            MinuteRecord(time: MinuteRecord.timeText(position: minute), category: .study,
                         app: longName, title: "", reason: "예시")
        }
        seeded.records = fullDay
        seeded.status = "16:33  공부  " + longName
        try render(ContentView(model: seeded), "long-day", width:820, height:540)
        seeded.records = log.filter { $0.category != .study }
        seeded.lastCategory = nil
        seeded.status = "다른 앱으로 전환하면 측정해요"
        try render(ContentView(model: seeded), "needs-review", width:820, height:540)
        seeded.records = log
        seeded.lastCategory = .study
        seeded.status = "17:04  공부  토스 테크"
        try render(ActivityList(model: seeded, filter: .constant(nil), compact: true, editSite: { _ in })
            .padding(24).background(Color.paper), "all-activities", width: 580, height: 535)
        try render(RoomSheet(friends: peers, page: .preferences), "sharing", width: 448, height: 390)
        try render(MeterPopup(model:model).background(Color.paper), "popup",width:320, height:486)
        precondition(peers.sharing && peers.members.count == 3)
        let originalRules = try store.loadRules()
        let originalSites = try store.loadSites()
        let item = Activity(app: "Google Chrome", title: "developer.mozilla.org", category: .unclear, minutes: 12)
        for remember in [true, false] {
            try render(SiteQuickEditor(host: item.title, minutes: item.minutes,
                                       apply: { _, _ in }, remember: remember)
                        .background(Color.paper), remember ? "quick-site" : "quick-site-once",
                       width: 332, height: 164, dark: !remember)
        }
        model.correct(item, to: .study)
        let reloadedSites = try store.loadSites()
        precondition(model.todayStudy == 304 && reloadedSites == originalSites)
        let idea = Activity(app:"IntelliJ IDEA",title:"",category:.study,minutes:60)
        model.correct(idea,to:.distract)
        let after = try store.loadRules()
        precondition(model.todayStudy == 244 && after == originalRules)
        precondition(model.history.days[day]?.study == 244)
        print("PASS Chrome and app edits update the daily and weekly metrics")
        let before = seeded.history.week(containing:prior,through:day)
        seeded.showDay(prior)
        seeded.correctRun(300...309,to:.distract)
        let afterEdit = seeded.history.week(containing:prior,through:day)
        precondition(before.study-afterEdit.study == 10 && seeded.todayStudy == 244)
        print("PASS past edits revise only the selected day, not today")
        try store.save(log, day: day)
        model.reload()
        try model.applyCorrection(item, to: .study, rememberSite: true)
        precondition(model.todayStudy == 304 && model.history.days[day]?.study == 304)
        precondition(Classifier.chrome(item.title, sites: model.sites).0 == .study)
        let reopened = AppModel(store: store, friends: peers)
        precondition(reopened.todayStudy == 304 && reopened.sites == model.sites)
        print("PASS Quick site classification updates the live classifier and survives a relaunch")
    }

    /// Render the actual daily view with a reproducible mix of six activities.
    /// This preview runs only with the temporary store and offline Friends instance.
    @MainActor static func dailyFixtures(
        store: Store, prefs: UserDefaults, peers: Friends, day: String,
        capture: (ContentView, String, CGFloat, CGFloat, Bool) throws -> Void
    ) throws {
        var log: [MinuteRecord] = []
        func block(_ start: Int, _ count: Int, _ app: String, _ site: String = "", _ category: Category = .study) {
            for minute in start..<(start + count) {
                log.append(MinuteRecord(time: MinuteRecord.timeText(minute), category: category,
                                        app: app, title: site, reason: "예시"))
            }
        }
        let chrome = "Google Chrome"
        block(528, 57, chrome, "www.codetree.ai")
        block(600, 24, chrome, "www.codetree.ai")
        block(624, 15, chrome, "www.acmicpc.net")
        block(660, 28, chrome, "www.acmicpc.net")
        block(780, 20, chrome, "www.acmicpc.net")
        block(800, 12, "IntelliJ IDEA")
        block(840, 46, "IntelliJ IDEA")
        block(900, 2, "IntelliJ IDEA")
        block(902, 19, chrome, "toss.tech")
        block(960, 12, chrome, "developer.mozilla.org", .unclear)
        block(1020, 2, chrome, "toss.tech")
        block(1022, 10, "터미널")
        block(1080, 8, "터미널")
        block(1088, 20, "ChatGPT")
        block(1140, 9, "ChatGPT")
        block(1200, 20, "ChatGPT")
        precondition(Summary(log).minutes(.study) == 292 && Summary(log).minutes(.unclear) == 12)
        for offset in 0..<15 {
            try store.save(log, day: StudyDay.move(day, by: -offset))
        }
        let model = AppModel(store: store, friends: peers)
        for _ in 0..<200 where !model.historyReady {
            RunLoop.main.run(until: Date().addingTimeInterval(0.025))
        }
        precondition(model.historyReady && model.streak == 15)
        model.running = true
        model.lastCategory = .study
        model.lastSample = Date()
        model.status = "20:20  공부  ChatGPT"
        var members = [
            FriendStatus(id: "a", name: "지우", minutes: 365, state: "study", updatedAt: Date(), runMinutes: 42, weekMinutes: 1327),
            FriendStatus(id: "b", name: "도윤", minutes: 47, state: "offline", updatedAt: Date(), weekMinutes: 250),
            FriendStatus(id: "c", name: "수현", minutes: 96, state: "rest", updatedAt: Date(), weekMinutes: 684)
        ]
        prefs.set(true, forKey: "meter.allowRoomSharing")
        func populate() {
            peers.example(roomSnapshot(members))
            peers.selectRoom("backend")
        }
        func shot(_ name: String, _ w: CGFloat, _ h: CGFloat, dark: Bool = false, details: Bool = false) throws {
            try capture(ContentView(model: model, showDetails: details), name, w, h, dark)
        }
        try shot("no-friends", 1060, 746, dark: true)
        populate()
        try shot("wide", 1060, 746)
        try shot("wide-dark", 1060, 746, dark: true)
        try shot("compact", 820, 560)
        try shot("compact-dark", 820, 560, dark: true)
        try shot("minimum", 820, 540)
        model.rankPeriod = .week
        try shot("weekly-friends", 1060, 746)
        try shot("weekly-friends-dark", 820, 540, dark: true)
        model.rankPeriod = .today
        try shot("default", 966, 712)
        try shot("large", 1440, 930)
        try shot("expanded", 1060, 746, details: true)
        try shot("expanded-small", 820, 540, dark: true, details: true)
        model.showDay(StudyDay.move(StudyCalendar.monday(day), by: -1))
        try shot("sunday", 820, 540)
        model.showDay(day)
        model.running = false
        try shot("paused", 1060, 746)
        model.running = true
        model.records = log.filter { $0.category == .unclear }
        model.lastCategory = .unclear
        model.status = "16:12  확인 필요  developer.mozilla.org"
        try shot("unclear", 820, 540)
        let longName = "긴 이름을 사용하는 프로젝트 학습 자료를 읽는 앱"
        model.lastCategory = .study
        model.status = "21:30  공부  " + longName
        model.records = (0..<754).map { offset in
            MinuteRecord(time: MinuteRecord.timeText(position: offset), category: .study,
                         app: offset < 300 ? longName : "스터디 도구 \(offset / 30)", title: "", reason: "예시")
        }
        for i in 1...12 {
            members.append(FriendStatus(id: "friend-\(i)", name: "긴 이름을 쓰는 친구 \(i)",
                                        minutes: 859, state: "study", updatedAt: Date(), runMinutes: 749))
        }
        populate()
        try shot("overflow", 820, 540)
        try shot("overflow-wide", 1060, 746, dark: true)
        model.rankPeriod = .week
        try shot("legacy",820,540)
    }
}
