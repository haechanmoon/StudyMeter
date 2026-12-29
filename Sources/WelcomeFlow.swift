import AppKit
import SwiftUI

/// The main window owns setup so reopening the window or a system sheet never
/// starts a second timer. Only an unfinished first run persists its position.
struct WelcomeFlow: View {
    @ObservedObject var model: AppModel
    let step: WelcomeStep
    @State private var editor: Editor?
    @Environment(\.accessibilityReduceMotion) private var reduceMotion

    private enum Editor: Int, Identifiable {
        case sites, joinRoom
        var id: Int { rawValue }
    }

    var body: some View {
        GeometryReader { geometry in
            VStack(spacing: 0) {
                header
                ScrollView {
                    page(compact: geometry.size.height < 605)
                        .frame(width: 556)
                        .frame(maxWidth: .infinity, minHeight: max(0, geometry.size.height - 58))
                        .id(step)
                        .transition(reduceMotion ? .identity : .opacity)
                }
                .scrollBounceBehavior(.basedOnSize)
            }
        }
        .foregroundStyle(Color.ink)
        .background(Color.paper)
        .ignoresSafeArea(.container, edges: .top)
        .frame(minWidth: 820, minHeight: 540)
        .sheet(item: $editor) { destination in
            switch destination {
            case .sites: SiteEditor(model: model)
            case .joinRoom:
                RoomSheet(friends: model.friends, page: .join) {
                    model.closeWelcome(startMeasuring: true)
                }
            }
        }
        .onReceive(NotificationCenter.default.publisher(for: NSApplication.didBecomeActiveNotification)) { _ in
            model.refreshPermissions()
            model.checkScreenAccess()
            model.followToday()
        }
    }

    private func visit(_ destination: WelcomeStep) {
        withAnimation(reduceMotion ? nil : .easeInOut(duration: 0.18)) { model.visitWelcome(destination) }
    }

    private var header: some View {
        ZStack {
            WindowDragArea()
            HStack(spacing: 0) {
                ForEach(WelcomeStep.allCases, id: \.self) { item in
                    Button { visit(item) } label: {
                        Capsule()
                            .fill(item == step ? Color.studyAccent :
                                item.rawValue < step.rawValue ? Color.studyAccent.opacity(0.55) :
                                    Color.meter(0xdcdde4, 0x54555d))
                            .frame(width: item == step ? 22 : 7, height: 7)
                            .frame(width: 28, height: 32)
                            .contentShape(Rectangle())
                    }
                    .buttonStyle(.plain)
                    .accessibilityLabel("\(item.rawValue + 1)단계 " + item.title)
                    .accessibilityAddTraits(item == step ? .isSelected : [])
                    .help(item.title)
                }
            }
            if step != .ready {
                Button("건너뛰기") { visit(.ready) }
                    .buttonStyle(.plain).foregroundStyle(Color.subtleInk)
                    .font(.system(size: 13, weight: .medium))
                    .help("측정 시작과 초대 코드 참여로 이동")
                    .padding(.trailing, 24)
                    .frame(maxWidth: .infinity, alignment: .trailing)
            }
        }
        .frame(height: 58)
    }

    @ViewBuilder private func page(compact: Bool) -> some View {
        switch step {
        case .welcome:
            WelcomeIntro { visit(.permissions) }
                .padding(.bottom, 42)
        case .permissions, .classification:
            VStack(alignment: .leading, spacing: 0) {
                if step == .permissions {
                    WelcomePermissions(model: model, compact: compact)
                } else {
                    WelcomeExamples(model: model) { editor = .sites }
                }
                Spacer(minLength: compact ? 12 : 26)
                HStack {
                    previous
                    Spacer()
                    Button {
                        visit(step == .permissions ? .classification : .ready)
                    } label: {
                        HStack(spacing: 10) {
                            Text("계속하기")
                            Image(systemName: "arrow.right")
                        }
                    }.buttonStyle(WelcomeAction(compact: true)).keyboardShortcut(.defaultAction)
                }
            }
            .frame(maxHeight: 522)
            .padding(.top, compact ? 5 : 14).padding(.bottom, compact ? 14 : 26)
        case .ready:
            VStack(spacing: 0) {
                Spacer(minLength: compact ? 10 : 25)
                WelcomeReady(model: model, compact: compact) { editor = .joinRoom }
                Spacer(minLength: compact ? 10 : 25)
                previous.frame(maxWidth: .infinity, alignment: .leading)
            }
            .frame(maxHeight: 525)
            .padding(.bottom, compact ? 10 : 26)
        }
    }

    private var previous: some View {
        Button {
            if let last = WelcomeStep(rawValue: step.rawValue - 1) { visit(last) }
        } label: {
            Label("이전", systemImage: "chevron.left").frame(height: 34)
        }
        .font(.system(size: 14, weight: .medium)).buttonStyle(.plain).foregroundStyle(Color.subtleInk)
    }
}

private extension WelcomeStep {
    var title: String {
        switch self {
        case .welcome: return "환영"
        case .permissions: return "자동 측정 준비"
        case .classification: return "공부 시간 분류"
        case .ready: return "측정 시작"
        }
    }
}

private struct WelcomeAction: ButtonStyle {
    var compact = false

    func makeBody(configuration: Configuration) -> some View {
        configuration.label
            .font(.system(size: compact ? 14 : 15, weight: .semibold))
            .foregroundStyle(Color.meter(0xffffff, 0x161623))
            .frame(width: compact ? 120 : 188, height: compact ? 42 : 47)
            .background(Color.studyAccent, in: RoundedRectangle(cornerRadius: 12))
            .contentShape(Rectangle())
            .opacity(configuration.isPressed ? 0.78 : 1)
    }
}

private struct WelcomeIntro: View {
    var next: () -> Void
    @State private var appeared = false
    @Environment(\.accessibilityReduceMotion) private var reduceMotion

    var body: some View {
        VStack(spacing: 0) {
            ZStack {
                StudyArc(progress: appeared || reduceMotion ? 0.682 : 0, hasGoal: true, compact: true)
                    .animation(reduceMotion ? nil : .easeOut(duration: 0.85), value: appeared)
                    .accessibilityHidden(true)
                Image(nsImage: NSApp.applicationIconImage)
                    .resizable().scaledToFit().frame(width: 114, height: 114).accessibilityHidden(true)
            }
            .frame(width: 202, height: 202)
            .padding(.bottom, 33)
            Text("StudyMeter").font(.system(size: 38, weight: .bold)).tracking(-1.1)
                .accessibilityAddTraits(.isHeader)
            Text("공부에만 집중하세요. 기록은 알아서 할게요.")
                .font(.system(size: 16)).foregroundStyle(Color.secondaryInk).padding(.top, 10)
            Button(action: next) {
                HStack(spacing: 11) { Text("시작하기"); Image(systemName: "arrow.right") }
            }
            .buttonStyle(WelcomeAction()).keyboardShortcut(.defaultAction).padding(.top, 37)
        }
        .onAppear { appeared = true }
    }
}

private struct WelcomeReady: View {
    @ObservedObject var model: AppModel
    let compact: Bool
    let joinRoom: () -> Void
    @Environment(\.accessibilityReduceMotion) private var reduceMotion
    @State private var appeared = false
    var body: some View {
        VStack(spacing: 0) {
            Image(systemName: "checkmark").font(.system(size: 37, weight: .medium))
                .foregroundStyle(Color.studyAccent)
                .frame(width: 86, height: 86).background(Color.studyAccent.opacity(0.14), in: Circle())
                .scaleEffect(appeared || reduceMotion ? 1 : 0.82)
                .animation(reduceMotion ? nil : .spring(duration: 0.4), value: appeared)
                .accessibilityHidden(true)
            Text("준비가 끝났어요.").font(.system(size: 29, weight: .bold)).padding(.top, compact ? 17 : 26)
                .accessibilityAddTraits(.isHeader)
            Text("공부할 앱을 열면 시간이 쌓여요.\n창을 닫아도 메뉴 막대에서 계속 측정해요.")
                .font(.system(size: 16)).lineSpacing(6).multilineTextAlignment(.center)
                .foregroundStyle(Color.secondaryInk).padding(.top, 12)
            HStack(spacing: 18) {
                HStack(spacing: 6) {
                    Image(systemName: "book.fill")
                    Text(Summary.durationText(model.todayStudy))
                }.fontWeight(.semibold)
                Image(systemName: "wifi")
                Image(systemName: "battery.75percent")
                Text(Date(), style: .time)
            }
            .font(.system(size: 13)).monospacedDigit()
            .foregroundStyle(Color.secondaryInk)
            .padding(.horizontal, 20).frame(height: 42)
            .background(Color.meter(0xf4f4f7, 0x151518), in: RoundedRectangle(cornerRadius: 12))
            .padding(.vertical, compact ? 17 : 30)
            .accessibilityElement(children: .ignore).accessibilityLabel("메뉴 막대 예시")
            Button { model.closeWelcome(startMeasuring: true) } label: {
                Label(model.running ? "오늘로 돌아가기" : "측정 시작", systemImage: model.running ? "arrow.right" : "play.fill")
            }.buttonStyle(WelcomeAction()).keyboardShortcut(.defaultAction)
            Button(action: joinRoom) {
                HStack(spacing: 7) {
                    Image(systemName: "person.badge.plus")
                    Text("초대 코드로 참여하기")
                    Image(systemName: "chevron.right").font(.system(size: 10, weight: .semibold))
                }.frame(width: 188, height: 38).contentShape(Rectangle())
            }
            .buttonStyle(.plain).foregroundStyle(Color.blueInk)
            .font(.system(size: 13.5, weight: .medium)).padding(.top, 7)
            .accessibilityHint("스터디방에 참여하면 자동 측정을 시작해요.")
        }.onAppear { appeared = true }
    }
}

/// Site examples follow the actual saved rules, including edits in this step.
private struct WelcomeExamples: View {
    @ObservedObject var model: AppModel
    let editSites: () -> Void

    private enum Example: String, CaseIterable, Identifiable {
        case chat = "ChatGPT", terminal = "터미널", notes = "굿노트"
        case tree = "코드트리", baekjoon = "백준", youtube = "YouTube", slack = "Slack"

        var id: String { rawValue }
        var bundleID: String? {
            switch self {
            case .chat: return "com.openai.chat"
            case .terminal: return "com.apple.Terminal"
            case .notes: return Classifier.goodnotesBundleID
            case .slack: return "com.tinyspeck.slackmacgap"
            default: return nil
            }
        }
        var symbol: String {
            switch self {
            case .chat: return "bubble.left"
            case .terminal: return "terminal.fill"
            case .notes: return "square.and.pencil"
            case .tree: return "chevron.left.forwardslash.chevron.right"
            case .baekjoon: return "number"
            case .youtube: return "play.rectangle.fill"
            case .slack: return "bubble.left.and.bubble.right"
            }
        }
        @MainActor func category(_ model: AppModel) -> Category? {
            switch self {
            case .tree: return model.sites.category(for: "codetree.ai")
            case .baekjoon: return model.sites.category(for: "acmicpc.net")
            case .youtube: return model.sites.category(for: "youtube.com")
            default: return model.welcomeCategory(app: self == .notes ? "Goodnotes" : rawValue, id: bundleID)
            }
        }
    }

    var body: some View {
        VStack(alignment: .leading, spacing: 0) {
            Text("어떤 활동이 공부로 기록되나요?").font(.system(size: 26, weight: .bold))
                .accessibilityAddTraits(.isHeader)
            Text("자주 쓰는 앱과 사이트는 이렇게 분류해요.")
                .font(.system(size: 14)).foregroundStyle(Color.subtleInk).padding(.top, 8).padding(.bottom, 32)
            group("공부로 기록", icon: "checkmark.circle", category: .study)
            group("공부에서 제외", icon: "minus.circle", category: .distract)
            heading("직접 분류", icon: "questionmark.circle")
            Text("처음 보는 사이트는 ‘미분류’에 모아 둬요.\n공부 시간에 포함할지는 직접 정할 수 있어요.")
                .font(.system(size: 14)).foregroundStyle(Color.subtleInk).lineSpacing(6)
                .fixedSize(horizontal: false, vertical: true).padding(.top, 8).padding(.leading, 26)
        }
    }

    private func heading(_ title: String, icon: String, tint: Color = .secondaryInk) -> some View {
        HStack(spacing: 8) {
            Image(systemName: icon).font(.system(size: 16)).frame(width: 18).foregroundStyle(tint).accessibilityHidden(true)
            Text(title).font(.system(size: 14.5, weight: .semibold))
        }.accessibilityAddTraits(.isHeader)
    }

    private func group(_ title: String, icon: String, category: Category) -> some View {
        let entries = Example.allCases.filter { $0.category(model) == category }
        return VStack(alignment: .leading, spacing: 0) {
            HStack {
                heading(title, icon: icon, tint: category == .study ? .live : .secondaryInk)
                Spacer()
                if category == .study {
                    Button(action: editSites) {
                        HStack(spacing: 9) {
                            Text("공부 사이트 관리")
                            Image(systemName: "chevron.right").font(.system(size: 11, weight: .semibold))
                        }
                    }.buttonStyle(.plain).font(.system(size: 13.5, weight: .medium)).foregroundStyle(Color.blueInk)
                }
            }.frame(height: 26)
            LazyVGrid(columns: [GridItem(.adaptive(minimum: 92), spacing: 11, alignment: .leading)],
                      alignment: .leading, spacing: 9) {
                ForEach(entries) { item in
                    HStack(spacing: 6) {
                        Group {
                            if let bundle = item.bundleID, let url = NSWorkspace.shared.urlForApplication(withBundleIdentifier: bundle) {
                                Image(nsImage: NSWorkspace.shared.icon(forFile: url.path)).resizable()
                            } else {
                                Image(systemName: item.symbol)
                                    .font(.system(size: 17))
                                    .foregroundStyle(item == .youtube ? Color.red : Color.secondaryInk)
                            }
                        }.frame(width: 27, height: 27).accessibilityHidden(true)
                        Text(item.rawValue).font(.system(size: 13.5, weight: .medium)).fixedSize()
                    }
                }
            }.padding(.leading, 25).padding(.top, 13)
            Rectangle().fill(Color.rule).frame(height: 1).padding(.vertical, 21)
        }
    }
}
