import AppKit
import SwiftUI

extension Category {
    /// 색각 이상에서도 구분되는지 확인된 색. 자리 비움은 회색.
    var color: Color {
        switch self {
        case .study: return Self.dynamic(light: 0x257DE0, dark: 0x338CED)
        case .distract: return Self.dynamic(light: 0xF47230, dark: 0xE76624)
        case .unclear: return Self.dynamic(light: 0x00B894, dark: 0x00A888)
        case .away: return Self.dynamic(light: 0xB4B4B4, dark: 0x6A6A6A)
        }
    }

    static func dynamic(light: Int, dark: Int) -> Color {
        Color(nsColor: NSColor(name: nil) { appearance in
            let isDark = appearance.bestMatch(from: [.aqua, .darkAqua]) == .darkAqua
            let hex = isDark ? dark : light
            return NSColor(srgbRed: CGFloat(hex >> 16 & 255) / 255, green: CGFloat(hex >> 8 & 255) / 255,
                           blue: CGFloat(hex & 255) / 255, alpha: 1)
        })
    }
}

struct ContentView: View {
    @ObservedObject var model: AppModel

    var body: some View {
        ScrollView {
            VStack(alignment: .leading, spacing: 22) {
                header
                if let problem = model.problem { notice(problem) }
                permissions
                settings
                numbers
                timeline
                activities
            }
            .padding(24)
        }
        .frame(minWidth: 720, minHeight: 560)
        .background(Color(nsColor: .windowBackgroundColor))
        .onReceive(NotificationCenter.default.publisher(for: NSApplication.didBecomeActiveNotification)) { _ in
            model.followToday()
        }
    }

    private var header: some View {
        HStack(spacing: 12) {
            Button { model.moveDay(-1) } label: { Image(systemName: "chevron.left") }
                .accessibilityLabel("이전 날")
            Text(model.day == model.today ? "오늘" : model.day).font(.title2.bold()).monospacedDigit()
            if model.day == model.today {
                Text(model.day).foregroundStyle(.secondary).monospacedDigit()
            }
            Button { model.moveDay(1) } label: { Image(systemName: "chevron.right") }
                .disabled(model.day >= model.today)
                .accessibilityLabel("다음 날")
            Spacer()
            Text(model.status).foregroundStyle(.secondary).lineLimit(1).truncationMode(.tail)
            Button("규칙 편집") { model.openRules() }
            Button(model.running ? "정지" : "시작") { model.running ? model.stop() : model.start() }
                .buttonStyle(.borderedProminent)
                .tint(Category.study.color)
        }
    }

    @ViewBuilder private var permissions: some View {
        if model.running && !model.cameraAllowed {
            HStack {
                notice("카메라 권한이 없어 키보드/마우스로만 자리에 있는지 판단해요.")
                Button("설정 열기") { model.openPrivacySettings("Privacy_Camera") }
            }
        }
        if model.running && !model.screenAllowed {
            HStack {
                notice("화면 기록 권한이 없어 창 제목을 볼 수 없어요. 허용한 뒤 앱을 다시 켜 주세요.")
                Button("설정 열기") { model.openPrivacySettings("Privacy_ScreenCapture") }
            }
        }
    }

    private var settings: some View {
        HStack(spacing: 10) {
            Picker("카메라", selection: Binding(get: { model.currentCamera?.id ?? "" }, set: { model.selectCamera($0) })) {
                if model.cameras.isEmpty { Text("없음").tag("") }
                ForEach(model.cameras) { Text($0.name).tag($0.id) }
            }
            .fixedSize()
            Text(model.cameraResult).foregroundStyle(.secondary).monospacedDigit()
            Spacer()
            Toggle("로그인하면 자동 실행", isOn: Binding(get: { model.opensAtLogin }, set: { model.setOpensAtLogin($0) }))
        }
        .font(.callout)
    }

    private func notice(_ text: String) -> some View {
        Label(text, systemImage: "exclamationmark.triangle").font(.callout)
    }

    private var numbers: some View {
        let summary = Summary(model.records)
        return VStack(alignment: .leading, spacing: 10) {
            Text("진짜 공부한 시간").foregroundStyle(.secondary)
            Text(Summary.durationText(summary.minutes(.study))).font(.system(size: 46, weight: .bold))
            Text(summary.desk == 0 ? "아직 기록이 없어요. 시작을 누르면 1분마다 기록돼요."
                 : "책상에 있던 \(Summary.durationText(summary.desk)) 중 \(summary.studyPercent)%")
                .foregroundStyle(.secondary)
            HStack(spacing: 18) {
                ForEach(Category.allCases, id: \.self) { category in
                    HStack(spacing: 6) {
                        RoundedRectangle(cornerRadius: 2).fill(category.color).frame(width: 11, height: 11)
                        Text("\(category.label) \(Summary.durationText(summary.minutes(category)))").monospacedDigit()
                    }
                }
            }
            .font(.callout)
            .padding(.top, 4)
        }
    }

    @ViewBuilder private var timeline: some View {
        let byMinute = Dictionary(model.records.map { ($0.position, $0) }, uniquingKeysWith: { first, _ in first })
        let hours = byMinute.keys.map { $0 / 60 }
        if let first = hours.min(), let last = hours.max() {
            VStack(alignment: .leading, spacing: 5) {
                Text("시간표").font(.headline)
                Text("한 칸이 1분이고, 하루는 새벽 5시에 시작해요. 잘못 잰 구간은 오른쪽 클릭으로 고칠 수 있어요.")
                    .font(.caption).foregroundStyle(.secondary)
                ForEach(first...last, id: \.self) { row in
                    HStack(spacing: 2) {
                        Text("\((row + StudyDay.startHour) % 24)시").font(.caption).monospacedDigit().foregroundStyle(.secondary)
                            .frame(width: 34, alignment: .leading)
                        ForEach(0..<60, id: \.self) { minute in
                            cell(byMinute[row * 60 + minute])
                        }
                    }
                }
            }
        }
    }

    @ViewBuilder private func cell(_ record: MinuteRecord?) -> some View {
        if let record {
            RoundedRectangle(cornerRadius: 2).fill(record.category.color).frame(height: 18)
                .help("\(record.time) \(record.category.label)\n\(record.app) \(record.title)\n\(record.reason)")
                .contextMenu {
                    if let range = Summary.run(around: record.position, in: model.records) {
                        Text("\(MinuteRecord.timeText(position: range.lowerBound)) ~ \(MinuteRecord.timeText(position: range.upperBound))")
                        ForEach(Category.allCases, id: \.self) { category in
                            Button("\(category.label)(으)로 바꾸기") { model.correctRun(range, to: category) }
                        }
                    }
                }
        } else {
            RoundedRectangle(cornerRadius: 2).fill(Color.primary.opacity(0.05)).frame(height: 18)
        }
    }

    @ViewBuilder private var activities: some View {
        let items = Summary.activities(model.records)
        if !items.isEmpty {
            VStack(alignment: .leading, spacing: 8) {
                Text("뭘 했나").font(.headline)
                Text("분류를 바꾸면 같은 창은 다음부터도 그렇게 기록돼요.").font(.caption).foregroundStyle(.secondary)
                ForEach(items.prefix(40)) { item in
                    HStack(spacing: 10) {
                        RoundedRectangle(cornerRadius: 2).fill(item.category.color).frame(width: 11, height: 11)
                        VStack(alignment: .leading, spacing: 1) {
                            Text(item.title.isEmpty ? item.app : item.title).lineLimit(1)
                            if !item.title.isEmpty {
                                Text(item.app).font(.caption).foregroundStyle(.secondary)
                            }
                        }
                        Spacer()
                        Text(Summary.durationText(item.minutes)).monospacedDigit()
                        Menu(item.category.label) {
                            ForEach([Category.study, .distract, .unclear], id: \.self) { category in
                                Button(category.label) { model.correct(item, to: category) }
                            }
                        }
                        .frame(width: 92)
                    }
                    Divider()
                }
            }
        }
    }
}

struct MenuContent: View {
    @ObservedObject var model: AppModel
    @Environment(\.openWindow) private var openWindow

    var body: some View {
        Text(model.status)
        Button(model.running ? "정지" : "시작") { model.running ? model.stop() : model.start() }
        Button("결과 보기") {
            openWindow(id: "main")
            NSApp.activate()
        }
        Divider()
        Button("종료") { NSApp.terminate(nil) }
    }
}

struct StudyMeterApp: App {
    @StateObject private var model: AppModel

    init() {
        let model = AppModel()
        model.launch()
        _model = StateObject(wrappedValue: model)
    }

    var body: some Scene {
        Window("공부시간 측정", id: "main") { ContentView(model: model) }
            .defaultSize(width: 860, height: 760)
        MenuBarExtra {
            MenuContent(model: model)
        } label: {
            Image(systemName: model.running ? "book.fill" : "book")
            Text(Summary.durationText(model.todayStudy))
        }
    }
}

@main
enum Main {
    @MainActor static func main() {
        let arguments = CommandLine.arguments
        if let index = arguments.firstIndex(of: "--snapshot"), arguments.count > index + 1 {
            snapshot(to: arguments[index + 1], dark: arguments.contains("--dark"))
        } else {
            StudyMeterApp.main()
        }
    }

    /// 화면 모양 확인용. 카메라와 화면 권한 없이 창 내용을 그림으로 저장한다.
    @MainActor static func snapshot(to path: String, dark: Bool) {
        _ = NSApplication.shared
        let view = NSHostingView(rootView: ContentView(model: AppModel()))
        let window = NSWindow(contentRect: NSRect(x: 0, y: 0, width: 860, height: 760),
                              styleMask: [.titled], backing: .buffered, defer: false)
        window.appearance = NSAppearance(named: dark ? .darkAqua : .aqua)
        window.contentView = view
        view.layoutSubtreeIfNeeded()
        RunLoop.main.run(until: Date().addingTimeInterval(0.5))
        guard let picture = view.bitmapImageRepForCachingDisplay(in: view.bounds) else { exit(1) }
        window.effectiveAppearance.performAsCurrentDrawingAppearance {
            view.cacheDisplay(in: view.bounds, to: picture)
        }
        try? picture.representation(using: .png, properties: [:])?.write(to: URL(fileURLWithPath: path))
    }
}
