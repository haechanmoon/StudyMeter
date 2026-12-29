import SwiftUI
import AppKit

@main @MainActor enum ProfileChecks {
    static func main() throws {
        _ = NSApplication.shared
        NSApp.setActivationPolicy(.prohibited)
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
        let path = "build/previews/"
        try FileManager.default.createDirectory(atPath: path, withIntermediateDirectories: true)
        func wait(_ seconds: Double) { RunLoop.main.run(until: Date().addingTimeInterval(seconds)) }
        func loadModel() -> AppModel {
            let m = AppModel(store: store, friends: peers)
            for _ in 0..<400 where !m.historyReady { wait(0.04) }
            precondition(m.historyReady && m.celebration == nil)
            return m
        }
        func render<T: View>(_ root: T, _ name: String, width: CGFloat = 1060, height: CGFloat = 746, dark: Bool = false, settle: Double = 0.30) throws {
            let view = NSHostingView(rootView: root.frame(width:width,height:height))
            let window = NSWindow(contentRect: NSRect(x:0,y:0,width:width,height:height),styleMask: [.titled,.resizable],backing: .buffered,defer: false)
            window.isReleasedWhenClosed = false
            window.appearance = NSAppearance(named:dark ? .darkAqua : .aqua)
            window.contentView = view
            view.layoutSubtreeIfNeeded()
            wait(settle)
            view.layoutSubtreeIfNeeded()
            guard let picture = view.bitmapImageRepForCachingDisplay(in:view.bounds) else { exit(1) }
            window.effectiveAppearance.performAsCurrentDrawingAppearance { view.cacheDisplay(in:view.bounds,to:picture) }
            let file = URL(fileURLWithPath:path+name+".png")
            try picture.representation(using:.png,properties:[:])!.write(to:file)
            window.close()
            print("Rendered",name)
        }
        let records = (380..<860).map { MinuteRecord(time:MinuteRecord.timeText($0),category:.study,app:"ChatGPT",title:"",reason:"") }
        let full = try JSONEncoder().encode(records)
        func seed(_ count:Int) throws {
            var added = 0
            for n in 1...400 {
                let d = StudyDay.move(day,by:-n)
                if !StudyGoal.required(on:d) {continue}
                try full.write(to:store.dayURL(d))
                added += 1
                if added == count {break}
            }
        }
        try seed(5)
        let model = loadModel()
        let target = StudyGoal.required(on:day) ? day : StudyDay.move(day,by:-1)
        precondition(model.studyTier.points == 500)
        if target == day {
            try store.save(Array(records.prefix(479)),day:day)
            model.reload()
            precondition(model.celebration == nil)
            try full.write(to:store.dayURL(day))
            model.reload()
            precondition(model.celebration?.index == 1)
            model.celebration = nil
            model.reload()
            precondition(model.celebration == nil)
            let reopened = loadModel()
            precondition(reopened.tierLedger == model.tierLedger)
            print("PASS live promotion, correction-free replay and restart")
        }
        try seed(257)
        try store.save(Array(records.prefix(292)),day:day)
        let current = loadModel()
        precondition(current.tierLedger.promotions.count == 6)
        current.running = true
        current.lastCategory = .study
        current.status = "20:20  공부  ChatGPT"
        prefs.set(true, forKey:"meter.allowSharing")
        let members = [
            FriendStatus(id:"a",name:"지우",minutes:365,state:"study",updatedAt:Date(),runMinutes:42,weekMinutes:1327,tierUnits:18100 * 360000),
            FriendStatus(id:"b",name:"수현",minutes:153,state:"rest",updatedAt:Date(),weekMinutes:750,tierUnits:25792 * 360000),
            FriendStatus(id:"c",name:"도윤",minutes:74,state:"rest",updatedAt:Date(),weekMinutes:684),
            FriendStatus(id:"d",name:"서윤",minutes:55,state:"study",updatedAt:Date(),runMinutes:39,weekMinutes:174)
        ]
        peers.example(FriendSnapshot(name:"가온",sharing:true,code:nil,expiresAt:nil,members:members,
            me:"qa-me", rooms:[StudyRoom(id:"qa",name:"스터디방",owner:"qa-me",
                                        ids:["qa-me"] + members.map(\.id),allowInvites:true)]))
        setenv("STUDYMETER_PREVIEW_FRIEND","b",1)
        try render(ContentView(model:current),"tier-dark",dark:true)
        try render(ContentView(model:current),"tier-compact",width:820,height:540)
        unsetenv("STUDYMETER_PREVIEW_FRIEND")
        let panel = TierPresentation()
        panel.show(.pinned)
        let content = ContentView(model:current)
          .overlay { TierProfileLayer(model:current,friends:peers,panel:panel,collapsed:false,openStreak:{}) }
        try render(content,"tier-profile")
        panel.show(.history)
        try render(content,"tier-history",width:820,height:540,dark:true)
        let event = current.tierLedger.promotions.last!
        try render(TierCelebration(event:event,dismiss:{}).environment(\.appearsActive,true).background(Color.paper),"tier-promotion",width:460,height:395,settle:1.45)
        print("PASS history rebuilt correctly from 257 past study days")
    }
}
