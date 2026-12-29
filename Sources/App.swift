import AppKit
import SwiftUI

extension Color {
    static func meter(_ light: Int, _ dark: Int) -> Color {
        Color(nsColor: NSColor(name: nil) { appearance in
            let hex = appearance.bestMatch(from: [.aqua, .darkAqua]) == .darkAqua ? dark : light
            return NSColor(srgbRed: CGFloat(hex >> 16 & 255) / 255, green: CGFloat(hex >> 8 & 255) / 255,
                           blue: CGFloat(hex & 255) / 255, alpha: 1)
        })
    }
    static let paper = meter(0xffffff, 0x1c1d21)
    static let side = meter(0xf7f7f8, 0x161618)
    static let sideText = meter(0x252529, 0xeeeeef)
    static let sideMuted = meter(0x64656c, 0xa7a7af)
    static let sideIcon = meter(0x414247, 0xcdced4)
    static let sideSelected = meter(0xe8e8eb, 0x2c2c30)
    static let sideAccent = meter(0x4b48cd, 0xb4b4ff)
    static let ink = meter(0x1c1d21, 0xf5f6f8)
    static let rule = meter(0xe8e8eb, 0x36363c)
    static let secondaryInk = meter(0x48494f, 0xc9cad2)
    static let muted = meter(0x606b7e, 0xa8afbd)
    static let subtleInk = meter(0x63646c, 0xadaeb6)
    static let blueInk = meter(0x4b48cd, 0xb4b4ff)
    static let studyAccent = meter(0x504ee3, 0xa2a4ff)
    static let live = meter(0x08734f, 0x68d9b0)
}

extension Category {
    var dailyColor: Color {
        switch self {
        case .study: return Color.meter(0x7175d0, 0x8c90e7)
        case .distract: return Color.meter(0xb5693a, 0xdea077)
        case .unclear: return Color.meter(0x8967b6, 0xb8a1db)
        case .away: return Color.meter(0x858f9b, 0x68727f)
        }
    }
    var icon: String {
        switch self {
        case .study: return "book.closed"
        case .distract: return "minus.circle"
        case .unclear: return "questionmark.circle"
        case .away: return "chair"
        }
    }
}

enum Panel: Identifiable {
    case sites(String), options, screenGuide
    var id: Int {
        switch self { case .sites: return 0; case .options: return 1; case .screenGuide: return 3 }
    }
}

enum StudyPage { case daily, history, weekly }

struct ContentView: View {
    @State private var page: StudyPage
    @State private var fromPage: StudyPage?
    @State private var reportWeek: String?
    @State private var historyDay: String?
    @State private var returnToWeek = false
    @State private var showCalendar = false
    @State private var pickedDate = Date()
    init(model: AppModel, initial: StudyPage = .daily, week: String? = nil, showDetails: Bool = false) {
        self.model = model
        _page = State(initialValue: initial)
        _reportWeek = State(initialValue: week)
        _expanded = State(initialValue: showDetails)
    }
    @ObservedObject var model: AppModel
    @State private var panel: Panel?
    @State private var roomPage: RoomPage?
    @State private var sidebarVisible = true
    @StateObject private var tierPanel = TierPresentation()
    @State private var expanded: Bool
    @State private var showMinutes = false
    @State private var filter: Category? = .study

    private var date: Date {
        let numbers = model.day.split(separator: "-").compactMap { Int($0) }
        guard numbers.count == 3 else { return Date() }
        return StudyDay.seoul.date(from: DateComponents(year: numbers[0], month: numbers[1], day: numbers[2], hour: 12)) ?? Date()
    }
    private var dateLabel: String {
        let formatter = DateFormatter()
        formatter.locale = Locale(identifier: "ko_KR")
        formatter.timeZone = StudyDay.seoul.timeZone
        formatter.dateFormat = model.day.prefix(4) == model.today.prefix(4) ? "M월 d일 EEEE" : "yyyy년 M월 d일 EEEE"
        return formatter.string(from: date)
    }
    private var viewingToday: Bool { model.day == model.today }

    var body: some View {
        GeometryReader { window in
            let layout = DailyLayout(window.size, showingSidebar: sidebarVisible,
                                     showingScreenNotice: model.health.issue != nil,
                                     additionalNotice: model.health.cameraWarning && model.health.issue != .camera)
            HStack(spacing: 0) {
                if sidebarVisible {
                    sidebar(layout)
                        .frame(width: layout.rail)
                        .background(Color.side)
                        .zIndex(1)
                }
                VStack(spacing: 0) {
                    if !sidebarVisible {
                        HStack {
                            toggleSidebar
                            Spacer()
                            profileButton(collapsed: true).frame(width: 158)
                            settingsButton
                        }
                        .padding(.leading, 88).padding(.trailing, 22)
                        .frame(height: 40)
                        .background(WindowDragArea())
                    }
                    switch page {
                    case .history:
                        StudyHistoryPage(model: model, selection: $historyDay,
                                         returnToWeek: returnToWeek,
                                         backToWeek: { page = .weekly }, openDay: openDay)
                    case .weekly:
                        WeeklyReportPage(model: model, selectedWeek: $reportWeek) { key in
                            showHistory(key, fromWeek: true)
                        }
                    case .daily:
                        header(layout)
                        Rectangle().fill(Color.rule).frame(height: 1)
                        dailyContent(layout)
                    }
                }
                .frame(maxWidth: .infinity, maxHeight: .infinity)
                .foregroundStyle(Color.ink)
                .background(Color.paper)
            }
        }
        .overlay {
            TierProfileLayer(model: model, friends: model.friends, panel: tierPanel, collapsed: !sidebarVisible) {
                showHistory(nil)
            }
        }
        .overlay {
            if let event = model.celebration, panel == nil {
                TierCelebration(event: event) { model.celebration = nil }
                    .id(event.id)
            }
        }
        .onChange(of: sidebarVisible) { tierPanel.show(.closed) }
        .onChange(of: panel?.id) { tierPanel.show(.closed) }
        .onChange(of: model.celebration) { tierPanel.show(.closed) }
        .ignoresSafeArea(.container, edges: .top)
        .frame(minWidth: 820, minHeight: 540)
        .sheet(item: $roomPage) { RoomSheet(friends: model.friends, page: $0) }
        .sheet(item: $panel) { destination in
            switch destination {
            case .sites(let suggested): SiteEditor(model: model, suggested: suggested)
            case .options: MeterSettings(model: model)
            case .screenGuide:
                ScreenAccessGuide(model: model)
                    .onDisappear { model.dismissScreenGuide() }
            }
        }
        .onChange(of: model.showScreenGuide, initial: true) { _, show in
            if show && panel == nil { panel = .screenGuide }
            if !show, case .screenGuide = panel { panel = nil }
        }
        .onChange(of: model.day) { filter = .study; showMinutes = false; expanded = false }
        .onReceive(NotificationCenter.default.publisher(for: NSApplication.didBecomeActiveNotification)) { _ in
            model.followToday()
            model.refreshPermissions()
            model.friends.refreshIfStale()
        }
    }

    private func dailyContent(_ layout: DailyLayout) -> some View {
        ScrollView {
            VStack(spacing: 0) {
                if let issue = model.health.issue {
                    notice(issue.notice, issue: issue, layout: layout)
                    if issue != .camera && model.health.cameraWarning {
                        notice(MeasurementHealth.Check.camera.notice, issue: .camera, layout: layout)
                    }
                } else if let message = model.problem {
                    notice(message, issue: nil, layout: layout)
                }
                HStack(spacing: 0) {
                    ZStack {
                        StudyDial(minutes: Summary(model.records).minutes(.study),
                                  day: model.day, viewingToday: viewingToday,
                                  compact: layout.compact, radius: layout.radius) {
                            status(compact: layout.compact)
                        }
                        .position(x: layout.dialWidth / 2, y: layout.dialY)
                        if viewingToday {
                            measureButton(compact: layout.compact)
                                .position(x: layout.dialWidth / 2, y: layout.controlY)
                        }
                    }
                    .frame(width: layout.dialWidth)
                    Group {
                        if model.records.isEmpty {
                            empty
                        } else {
                            ActivityList(model: model, filter: $filter, compact: layout.compact) { panel = .sites($0) }
                                .padding(.top, layout.activityTop)
                                .frame(maxHeight: .infinity, alignment: .top)
                        }
                    }
                    .padding(.leading, layout.compact ? 14 : 27)
                    .padding(.trailing, layout.inset)
                    .frame(maxWidth: .infinity)
                }
                .frame(height: layout.summaryHeight)
                VStack(spacing: 0) {
                    StudyChart(records: model.records, day: model.day, compact: layout.compact,
                               plotHeight: max(44, layout.plotHeight - (expanded ? (layout.compact ? 25 : 12) : 0)),
                               expanded: $expanded, showMinutes: $showMinutes)
                        .padding(.top, 2)
                    if expanded && showMinutes && !model.records.isEmpty {
                        minuteGrid.padding(.top, 18)
                    }
                }.padding(.horizontal, layout.inset)
            }
            .frame(maxWidth: layout.bodyWidth)
            .frame(maxWidth: .infinity)
            .padding(.bottom, layout.compact ? 15 : 26)
        }
        .scrollBounceBehavior(.basedOnSize)
        .id(model.day)
    }

    private func notice(_ message: String, issue: MeasurementHealth.Check?, layout: DailyLayout) -> some View {
        HStack(spacing: 10) {
            Image(systemName: issue == .screen ? "text.viewfinder" : issue == .camera ? "video.slash" : "exclamationmark.circle")
                .foregroundStyle(issue == .screen ? Color.blueInk : .secondaryInk)
                .accessibilityHidden(true)
            Text(message).fixedSize(horizontal: false, vertical: true)
            Spacer(minLength: 0)
            if let issue {
                healthAction(for: issue)
                    .buttonStyle(.plain).foregroundStyle(Color.blueInk)
                    .fontWeight(.medium).fixedSize()
            }
        }
        .font(.system(size: layout.compact ? 12.5 : 13))
        .padding(.horizontal, 12).padding(.vertical, 9)
        .background(Color.side, in: RoundedRectangle(cornerRadius: 9))
        .padding(.horizontal, layout.inset).padding(.top, 12)
    }

    @ViewBuilder private func healthAction(for issue: MeasurementHealth.Check) -> some View {
        switch issue {
        case .screen:
            Button {
                panel = .screenGuide
            } label: {
                HStack(spacing: 5) {
                    Text("설정 방법 보기")
                    Image(systemName: "chevron.right")
                        .font(.system(size: 10, weight: .semibold)).accessibilityHidden(true)
                }
                .contentShape(Rectangle())
            }
            .accessibilityHint("화면 기록을 켜는 세 단계를 안내합니다.")
        case .chrome:
            Button("자동화 설정") { model.openPrivacySettings("Privacy_Automation") }
        case .camera:
            Button("카메라 설정") {
                if model.cameraAllowed { panel = .options }
                else { model.openPrivacySettings("Privacy_Camera") }
            }
        case .storage, .titles:
            EmptyView()
        }
    }

    private func toToday() {
        filter = .study
        fromPage = nil
        page = .daily
        model.showDay(model.today)
    }

    private func showHistory(_ key: String?, fromWeek: Bool = false) {
        fromPage = nil
        historyDay = key
        returnToWeek = fromWeek
        page = .history
    }

    private func openDay(_ key: String) {
        guard key <= model.today else { return }
        fromPage = page
        model.showDay(key)
        page = .daily
    }

    private func profileButton(collapsed: Bool) -> some View {
        TierProfileButton(model: model, friends: model.friends, panel: tierPanel, collapsed: collapsed)
    }

    private var settingsButton: some View {
        Button { panel = .options } label: {
            Image(systemName: "gearshape")
                .font(.system(size: 15.5))
                .foregroundStyle(Color.sideMuted)
                .frame(width: 30, height: 32)
                .contentShape(Rectangle())
        }
        .accessibilityLabel("설정").help("설정")
        .keyboardShortcut(",", modifiers: .command)
        .buttonStyle(.plain)
    }

    private var toggleSidebar: some View {
        let title = sidebarVisible ? "사이드바 가리기" : "사이드바 보기"
        return Button {
            sidebarVisible.toggle()
        } label: {
            Image(systemName: "sidebar.left")
                .font(.system(size: 14, weight: .medium))
                .frame(width: 32, height: 28).contentShape(Rectangle())
        }
        .buttonStyle(.plain).foregroundStyle(Color.sideMuted)
        .keyboardShortcut("s", modifiers: [.command, .control])
        .accessibilityLabel(title).help(title)
    }

    private func sidebar(_ layout: DailyLayout) -> some View {
        let compact = layout.compact
        return VStack(alignment: .leading, spacing: 0) {
            HStack {
                Spacer()
                toggleSidebar
            }
            .padding(.trailing, compact ? 7 : 11)
            .frame(height: compact ? 44 : 52)
            .padding(.bottom, compact ? 6 : 8)
            .background(WindowDragArea())

            VStack(spacing: compact ? 2 : 3) {
                sideButton("오늘", "timer", compact, active: page == .daily && viewingToday) { toToday() }
                sideButton("일별 기록", "calendar", compact, active: page == .history || (page == .daily && !viewingToday)) {
                    showHistory(nil)
                }
                sideButton("주간 통계", "chart.bar", compact, active: page == .weekly) {
                    reportWeek = nil
                    page = .weekly
                }
            }
            FriendBoard(model:model, friends:model.friends, compact:compact) { roomPage = $0 }
                .frame(maxHeight: .infinity, alignment: .topLeading)
                .padding(.top, compact ? 10 : 15)
            HStack(spacing: 1) {
                profileButton(collapsed: false)
                settingsButton
            }
            .padding(.horizontal, layout.rail < 205 ? 7 : 14)
            .frame(height: compact ? 68 : 78)
            .overlay(alignment: .top) {
                Rectangle().fill(Color.meter(0xe2e2e6, 0x333339)).frame(height: 1)
                    .padding(.horizontal, compact ? 14 : 20)
            }
        }
    }

    private func sideButton(_ text: String, _ icon: String, _ compact: Bool, active: Bool, action: @escaping () -> Void) -> some View {
        Button(action: action) {
            SidebarLabel(title: text, icon: icon, compact: compact, active: active)
        }
        .buttonStyle(.plain)
        .accessibilityAddTraits(active ? .isSelected : [])
    }

    private func chooseDate() {
        pickedDate = date
        showCalendar = true
    }

    private func header(_ layout: DailyLayout) -> some View {
        HStack(spacing: 8) {
            if let previous = fromPage {
                Button {
                    page = previous
                    fromPage = nil
                } label: {
                    Label("일별 기록", systemImage: "chevron.backward")
                }.foregroundStyle(Color.blueInk)
            } else {
                Text(viewingToday ? "오늘" : "일별 기록").foregroundStyle(Color.ink)
                    .font(.system(size: layout.compact ? 18 : 20, weight: .semibold))
                    .accessibilityAddTraits(.isHeader).allowsHitTesting(false)
            }
            Spacer()
            if !viewingToday {
                Button("오늘로") { toToday() }.foregroundStyle(Color.blueInk)
            }
            Button {
                showHistory(StudyDay.move(model.day, by: -1))
            } label: {
                Image(systemName: "chevron.left").frame(width: 26, height: 30).contentShape(Rectangle())
            }.accessibilityLabel("이전 날").keyboardShortcut("[", modifiers: .command)
            Button(action: chooseDate) {
                Text(dateLabel).font(.system(size: layout.compact ? 13 : 14, weight: .medium))
                    .monospacedDigit().foregroundStyle(Color.ink)
                    .frame(minHeight: 30).contentShape(Rectangle())
            }
            .overlay { WindowDragArea(singleClick: chooseDate).accessibilityHidden(true) }
            .help("날짜 찾기")
            .popover(isPresented: $showCalendar) {
                DatePicker("날짜 찾기", selection: $pickedDate,
                           in: ...(StudyCalendar.date(model.today) ?? Date()).addingTimeInterval(43199),
                           displayedComponents: .date)
                    .datePickerStyle(.graphical).labelsHidden()
                    .environment(\.timeZone, StudyDay.seoul.timeZone)
                    .environment(\.locale, Locale(identifier: "ko_KR"))
                    .padding()
                    .onChange(of: pickedDate) {
                        let key = StudyDay.calendarKey(pickedDate, calendar: StudyDay.seoul)
                        showCalendar = false
                        if key == model.today { toToday() }
                        else if key < model.today { showHistory(key) }
                    }
            }
            Button {
                let next = StudyDay.move(model.day, by: 1)
                if next == model.today { toToday() } else { showHistory(next) }
            } label: {
                Image(systemName: "chevron.right").frame(width: 26, height: 30).contentShape(Rectangle())
            }.disabled(viewingToday).accessibilityLabel("다음 날").keyboardShortcut("]", modifiers: .command)
        }
        .font(.system(size: layout.compact ? 11 : 12, weight: .medium)).foregroundStyle(Color.secondaryInk)
        .padding(.horizontal, layout.inset)
        .frame(height: layout.compact ? 55 : 64)
        .background(WindowDragArea())
        .buttonStyle(.plain)
    }

    private func measureButton(compact: Bool) -> some View {
        Button { model.running ? model.stop() : model.start() } label: {
            HStack(spacing: 8) {
                Image(systemName: model.running ? "pause.fill" : "play.fill")
                    .font(.system(size: compact ? 10 : 11, weight: .medium))
                Text(model.running ? "측정 정지" : "측정 시작")
                    .font(.system(size: compact ? 12.5 : 13.5, weight: .semibold))
            }
            .frame(width: compact ? 94 : 108, height: compact ? 32 : 37)
            .foregroundStyle(model.running ? Color.ink : Color.white)
            .background(model.running ? Color.meter(0xf2f2f3, 0x303136) : Color.meter(0x504ee3, 0x5755d7), in: Capsule())
            .contentShape(Capsule())
        }.buttonStyle(.plain).fixedSize().keyboardShortcut("s", modifiers: [.command, .shift])
    }

    private func status(compact: Bool) -> some View {
        let category = model.running ? model.lastCategory : nil
        let tone: Color = category == .study ? .live : (category == .unclear ? .blueInk : .subtleInk)
        let detail = model.status.replacingOccurrences(of: #"^\d{2}:\d{2}\s+"#, with: "", options: .regularExpression)
        let name = category.map { detail.hasPrefix($0.label) ? String(detail.dropFirst($0.label.count)).trimmingCharacters(in: .whitespaces) : "" } ?? ""
        return HStack(spacing: 6) {
            Circle().fill(tone).frame(width: 6.5, height: 6.5)
                .background(Circle().fill(tone.opacity(0.11)).padding(-3.5))
                .accessibilityHidden(true)
            if let category {
                HStack(spacing: 4) {
                    if !name.isEmpty { Text(name).lineLimit(1).truncationMode(.tail) }
                    Text(category == .study ? "공부 중" : category == .unclear ? "미분류" : category.label).fixedSize()
                }
            } else {
                Text(model.running ? model.status : "측정 꺼짐").lineLimit(1)
            }
        }
        .font(.system(size: compact ? 12.5 : 14, weight: .medium)).foregroundStyle(tone)
        .accessibilityElement(children: .combine)
        .help(model.status)
    }

    private var empty: some View {
        VStack(spacing: 12) {
            Image(systemName: viewingToday ? "timer" : "calendar").font(.system(size: 33, weight: .light)).foregroundStyle(Color.subtleInk)
            Text(!viewingToday ? "이날은 기록이 없어요" : model.running ? "첫 기록을 기다리고 있어요" : "공부할 준비가 됐나요?")
                .font(.system(size: 16, weight: .semibold))
            if viewingToday {
                Text(model.running ? "공부할 앱이나 사이트를 열면 자동으로 기록해요." : "측정을 시작하면 공부한 활동이 여기에 표시돼요.")
                    .foregroundStyle(Color.subtleInk)
                Button("공부 사이트 확인") { panel = .sites("") }.buttonStyle(.link).padding(.top, 2)
            } else {
                Button("오늘로 돌아가기") { model.showDay(model.today) }.buttonStyle(.link)
            }
        }.multilineTextAlignment(.center).frame(maxWidth: .infinity).padding(.vertical, 30)
    }

    private var minuteGrid: some View {
        let byMinute = Summary.representativeMinutes(model.records)
        let hours = Set(byMinute.keys.map { $0 / 60 }).sorted()
        return VStack(alignment: .leading, spacing: 5) {
            Text("한 칸은 1분이에요. 칸을 눌러 1분 또는 이어진 구간을 수정하세요.")
                .font(.callout).foregroundStyle(Color.subtleInk).padding(.bottom, 7)
            ForEach(hours, id: \.self) { row in
                HStack(spacing: 1) {
                    Text("\((row + StudyDay.startHour) % 24)시").font(.caption).monospacedDigit()
                        .foregroundStyle(Color.subtleInk).frame(width: 34, alignment: .leading)
                    ForEach(0..<60, id: \.self) { minute in
                        cell(byMinute[row * 60 + minute])
                    }
                }
            }
        }
    }

    @ViewBuilder private func cell(_ record: MinuteRecord?) -> some View {
        if let record {
            MinuteButton(model: model, record: record)
        } else { RoundedRectangle(cornerRadius: 2).fill(Color.primary.opacity(0.06)).frame(height: 17) }
    }
}

private extension MeasurementHealth.Check {
    var notice: String {
        switch self {
        case .screen: return "더 정확한 공부 시간 자동 측정을 위해 화면 기록을 켜 주세요."
        case .chrome: return "Chrome 탭의 주소를 읽지 못해 미분류로 기록하고 있어요."
        case .camera: return "카메라 확인에 실패했어요. 입력이 3분간 없으면 자리 비움으로 기록해요."
        case .storage: return "공부 기록을 저장하지 못했어요. Mac의 여유 공간과 폴더 권한을 확인해 주세요."
        case .titles: return "ChatGPT 대화 제목을 저장하지 못했어요. 공부 시간은 기록됐어요."
        }
    }
}

struct StudyMeterApp: App {
    @StateObject private var model: AppModel
    @ObservedObject private var friends: Friends
    @Environment(\.openWindow) private var openWindow
    @State private var checkingNotification = false
    #if canImport(Sparkle) && !PREVIEW
    private let updates = StudyUpdates()
    #endif

    init() {
        let model = AppModel()
        model.launch()
        _model = StateObject(wrappedValue: model)
        _friends = ObservedObject(wrappedValue: model.friends)
    }

    var body: some Scene {
        Window("StudyMeter", id: "main") {
            if let step = model.welcomeStep {
                WelcomeFlow(model: model, step: step)
            } else {
                ContentView(model: model)
            }
        }
            .windowStyle(.hiddenTitleBar)
            .defaultSize(width: 1060, height: 746)
            .commands {
                #if canImport(Sparkle) && !PREVIEW
                UpdateCommands(updates: updates)
                #endif
                CommandGroup(after: .help) {
                    Button("시작 안내 다시 보기") {
                        openWindow(id: "main")
                        NSApp.activate()
                        guard NSApp.mainWindow?.attachedSheet == nil, model.welcomeStep == nil,
                              !model.showScreenGuide else { return }
                        model.visitWelcome(.welcome)
                    }
                    .disabled(model.showScreenGuide)
                    Button(checkingNotification ? "알림 확인 중…" : "공부 시작 알림 테스트") {
                        guard !checkingNotification else { return }
                        checkingNotification = true
                        Task { @MainActor in
                            let result = await friends.alerts.testDelivery()
                            checkingNotification = false
                            let alert = NSAlert()
                            alert.messageText = "공부 시작 알림 테스트"
                            alert.informativeText = result
                            alert.addButton(withTitle: "확인")
                            if let window = NSApp.mainWindow, window.attachedSheet == nil {
                                _ = await alert.beginSheetModal(for: window)
                            } else {
                                alert.runModal()
                            }
                        }
                    }
                    .disabled(checkingNotification)
                    .keyboardShortcut("n", modifiers: [.command, .option, .shift])
                }
            }
        StudyMenu(model: model, minutes: model.todayStudy, running: model.running,
                  count: friends.studyingCount)
    }
}

#if !PREVIEW
@main
enum Main {
    @MainActor static func main() {
        StudyMeterApp.main()
    }
}
#endif
