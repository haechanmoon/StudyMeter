import AppKit
import SwiftUI

struct ActivityList: View {
    @ObservedObject var model: AppModel
    @Binding var filter: Category?
    let compact: Bool
    let editSite: (String) -> Void

    private var title: String {
        switch filter {
        case .study: return "공부한 활동"
        case .distract: return "제외한 활동"
        case .unclear: return "미분류"
        case .away, nil: return "전체 활동"
        }
    }

    private var categoryMenu: some View {
        Menu {
            Picker("활동 분류", selection: $filter) {
                Text("공부한 활동").tag(Category?.some(.study))
                Text("제외한 활동").tag(Category?.some(.distract))
                Text("미분류").tag(Category?.some(.unclear))
                Text("전체 활동").tag(Category?.none)
            }.pickerStyle(.inline)
        } label: {
            HStack(spacing: 6) {
                Text(title).font(.system(size: compact ? 14.5 : 16, weight: .semibold)).foregroundStyle(Color.ink)
                Image(systemName: "chevron.down").font(.system(size: 10, weight: .semibold)).foregroundStyle(Color.subtleInk)
            }.frame(minHeight: 28).contentShape(Rectangle())
        }
        .menuStyle(.button).buttonStyle(.plain).menuIndicator(.hidden).fixedSize()
        .accessibilityLabel("활동 분류").accessibilityValue(title)
        .help("보여 줄 활동 선택")
    }

    private func header(unclear: Int) -> some View {
        HStack(spacing: 0) {
            categoryMenu
            Spacer(minLength: 5)
            if filter == .unclear {
                Button { filter = .study } label: {
                    Label("공부한 활동", systemImage: "chevron.left")
                        .frame(minHeight: 28).contentShape(Rectangle())
                }.buttonStyle(.plain).foregroundStyle(Color.blueInk)
            } else if unclear > 0 {
                let time = unclear < 60_000 ? "1분 미만" : Summary.durationText(unclear / 60_000)
                Button { filter = .unclear } label: {
                    HStack(spacing: 5) {
                        ViewThatFits(in: .horizontal) {
                            Text("미분류 " + time).fixedSize()
                            Text("미분류 확인")
                        }
                        Image(systemName: "chevron.right").font(.system(size: 9.5, weight: .semibold))
                    }
                    .monospacedDigit().padding(.horizontal, 9).frame(height: compact ? 24 : 26)
                    .background(Color.meter(0xf3f3f5, 0x2a2a30), in:RoundedRectangle(cornerRadius:7))
                    .contentShape(Rectangle())
                }.buttonStyle(.plain).foregroundStyle(Color.secondaryInk)
                    .accessibilityLabel("미분류 " + time + " 확인")
                    .help("분류가 필요한 활동 " + time + " 확인")
            }
        }
        .font(.system(size: compact ? 12 : 13, weight: .medium)).lineLimit(1)
        .frame(height: 28).padding(.bottom, compact ? 6 : 13)
    }

    var body: some View {
        let activities = Summary.activities(model.records)
        let unclear = activities.filter { $0.category == .unclear }.reduce(0) { $0 + $1.totalMS }
        let visible = activities.filter { filter == nil || $0.category == filter }
        let grouped = Activity.groupingChats(visible)
        let current = model.day == model.today ? model.liveStudy : nil
        let rows = CGFloat(min(6, max(1, grouped.count)))
        VStack(alignment: .leading, spacing: 0) {
            header(unclear: unclear)
            if grouped.isEmpty {
                Text(filter == .study ? "아직 공부로 기록된 활동이 없어요." : "해당하는 활동이 없어요.")
                    .font(.system(size: compact ? 12.5 : 14)).foregroundStyle(Color.subtleInk)
                    .frame(maxWidth: .infinity, alignment: .leading).padding(compact ? 12 : 16)
                    .meterOutline(compact: compact)
            } else {
                ScrollView {
                    LazyVStack(alignment: .leading, spacing: 0) {
                        ForEach(grouped) { item in
                            let live = item.id == current?.id || (item.isChatStudy && current?.isChatStudy == true)
                            Group {
                                if item.isChatStudy {
                                    ChatDisclosure(model: model, range: ChatRange(days: [model.day]), minutes: item.minutes,
                                                   sources: visible.filter(\.isChatStudy), editSite: editSite) {
                                        ActivityLabel(item: item, compact: compact, showCategory: filter == nil, live: live)
                                    }
                                } else {
                                    ActivityRow(model: model, item: item, compact: compact, showCategory: filter == nil,
                                                live: live, editSite: { editSite(item.title) })
                                }
                            }
                            .overlay(alignment: .top) {
                                if item.id != grouped.first?.id { ActivityDivider(compact: compact) }
                            }
                            .padding(.horizontal, compact ? 10 : 16)
                        }
                    }
                }
                .frame(height: (compact ? 35 : 44) * rows)
                .scrollBounceBehavior(.basedOnSize)
                .scrollIndicatorsFlash(trigger: grouped.count > 6)
                .padding(.vertical, 3)
                .meterOutline(compact: compact)
                .id(filter)
            }
        }
        .onChange(of: unclear) {
            if unclear == 0 && filter == .unclear { filter = .study }
        }
    }
}

/// The selected history day may differ from the one being measured. Keep this
/// list read-only and load conversation titles only for its explicit day.
struct HistoricalActivities: View {
    let model: AppModel
    let day: String
    let records: [MinuteRecord]
    let compact: Bool

    var body: some View {
        let items = Activity.groupingChats(Summary.activities(records).filter { $0.category == .study })
        if items.isEmpty {
            Text("공부 기록이 없어요.").font(.system(size: compact ? 13 : 14))
                .foregroundStyle(Color.subtleInk).frame(maxWidth: .infinity, maxHeight: .infinity)
        } else {
            ScrollView {
                LazyVStack(alignment: .leading, spacing: 0) {
                    ForEach(items) { item in
                        let label = ActivityLabel(item: item, compact: compact, showCategory: false, historical: true)
                        Group {
                            if item.isChatStudy {
                                ChatDisclosure(model: model, range: ChatRange(days: [day]), minutes: item.minutes) { label }
                            } else {
                                label.accessibilityElement(children: .combine).help(item.displayName)
                            }
                        }
                        .overlay(alignment: .top) {
                            if item.id != items.first?.id { ActivityDivider(compact: compact) }
                        }
                    }
                }
            }
            .scrollBounceBehavior(.basedOnSize)
            .id(day)
        }
    }
}

private struct ActivityDivider: View {
    let compact: Bool

    var body: some View {
        Rectangle().fill(Color.rule).frame(height: 1)
            .padding(.leading, compact ? 28 : 33).allowsHitTesting(false).accessibilityHidden(true)
    }
}

struct ActivityDurationLabel: View {
    let item: Activity
    let compact: Bool
    var live = false
    @Environment(\.accessibilityReduceMotion) private var reduceMotion

    var body: some View {
        HStack(spacing: 6) {
            if live {
                WritingPencil(alternate: true).help("지금 공부 중")
            }
            HStack(alignment: .firstTextBaseline, spacing: 4) {
                if item.minutes >= 60 { value(item.minutes / 60, unit: "시간") }
                if item.minutes == 0 || item.minutes % 60 > 0 {
                    value(item.minutes == 0 && item.remainderMS > 0 ? 1 : item.minutes % 60,
                          unit: item.minutes == 0 && item.remainderMS > 0 ? "분 미만" : "분")
                }
            }
        }
        .fixedSize()
        .foregroundStyle(live ? Color.live : Color.ink)
        .animation(reduceMotion ? nil : .easeOut(duration: 0.2), value: live)
        .accessibilityElement(children: .ignore)
        .accessibilityLabel((live ? "공부 중, " : "") + item.durationLabel)
    }

    private func value(_ n: Int, unit: String) -> some View {
        HStack(alignment: .firstTextBaseline, spacing: 2) {
            Text(String(n)).font(.system(size: compact ? 14 : 15.5, weight: .semibold, design: .rounded))
                .monospacedDigit()
            Text(unit).font(.system(size: compact ? 12 : 12.5, weight: .medium))
                .foregroundStyle(live ? Color.live : Color.secondaryInk)
        }
    }
}

struct ActivityIcon: View {
    let item: Activity

    var compact = false
    var inList = false

    private static let templateIcon: NSImage? = {
        let app = NSWorkspace.shared.urlForApplication(withBundleIdentifier: "com.openai.chat")
            ?? URL(fileURLWithPath: "/Applications/ChatGPT.app")
        return NSImage(contentsOf: app.appendingPathComponent("Contents/Resources/chatgptTemplate@2x.png"))
    }()

    private static let chatGPTImage: NSImage? = {
        let workspace = NSWorkspace.shared
        let apps = ["com.openai.codex", "com.openai.chat"].compactMap {
            workspace.urlForApplication(withBundleIdentifier: $0)
        } + [URL(fileURLWithPath: "/Applications/ChatGPT.app")]
        for app in apps {
            let logo = app.appendingPathComponent("Contents/Resources/icon-chatgpt.png")
            if let image = NSImage(contentsOf: logo) { return image }
        }
        guard let app = apps.first(where: { FileManager.default.fileExists(atPath: $0.path) }) else { return nil }
        return workspace.icon(forFile: app.path)
    }()

    private var chatGPT: Image {
        if inList, let icon = Self.templateIcon {
            return Image(nsImage: icon).renderingMode(.template).resizable()
        }
        guard let image = Self.chatGPTImage else { return Image(systemName: "bubble.left") }
        return Image(nsImage: image).renderingMode(.original).resizable()
    }

    private var image: Image {
        if Classifier.isChrome(item.app) {
            let host = SiteRules.host(item.title) ?? ""
            if SiteRules.isUricpa(host) { return Image(systemName: "graduationcap") }
            if host == "chatgpt.com" || host.hasSuffix(".chatgpt.com") ||
                host == "chat.openai.com" || host.hasSuffix(".chat.openai.com") { return chatGPT }
            if host == "slack.com" || host.hasSuffix(".slack.com") { return Image(systemName: "bubble.left.and.bubble.right") }
            switch host.hasPrefix("www.") ? String(host.dropFirst(4)) : host {
            case "codetree.ai", "programmers.co.kr", "leetcode.com", "github.com": return Image(systemName: "chevron.left.forwardslash.chevron.right")
            case "acmicpc.net", "solved.ac": return Image(systemName: "number")
            case "toss.tech": return Image(systemName: "newspaper")
            case let host where host == UserDefaults.standard.string(forKey: "studyRoomHost"): return Image(systemName: "book.closed")
            case "youtube.com", "youtu.be": return Image(systemName: "play.rectangle")
            case "inflearn.com": return Image(systemName: "graduationcap")
            default: return Image(systemName: "globe")
            }
        }
        switch Classifier.normalize(item.app) {
        case "intellij idea", "intellij idea ce", "code", "visual studio code": return Image(systemName: "curlybraces")
        case "터미널", "terminal": return Image(systemName: "terminal")
        case "goodnotes", "굿노트": return Image(systemName: "square.and.pencil")
        case "chatgpt": return chatGPT
        case "slack", "슬랙": return Image(systemName: "bubble.left.and.bubble.right")
        case "메시지", "messages", "카카오톡", "kakaotalk", "discord": return Image(systemName: "bubble.left")
        case "anki": return Image(systemName: "rectangle.on.rectangle")
        default: return Image(systemName: "macwindow")
        }
    }

    var body: some View {
        let size: CGFloat = inList ? (compact ? 19 : 21) : 25
        image.font(.system(size: compact ? 13.5 : 15, weight: .regular))
            .foregroundStyle(inList ? Color.secondaryInk : Color.subtleInk)
            .frame(width: size, height: size).accessibilityHidden(true)
    }
}

private struct ActivityLabel: View {
    let item: Activity
    let compact: Bool
    let showCategory: Bool
    var live = false
    var historical = false

    var body: some View {
        HStack(spacing: 0) {
            ActivityIcon(item: item, compact: compact, inList: true)
                .frame(width: 20).padding(.trailing, compact ? 8 : 13)
            Text(item.displayName).lineLimit(1).truncationMode(.middle).fontWeight(.regular)
            if item.isChatStudy {
                Image(systemName:"chevron.right").font(.system(size:10,weight:.medium)).foregroundStyle(Color.subtleInk)
                    .padding(.leading,6).accessibilityHidden(true)
            }
            Spacer(minLength: 6)
            if showCategory {
                HStack(spacing: 4) {
                    Circle().fill(item.category.dailyColor).frame(width: 6, height: 6)
                    Text(item.category == .unclear ? "미분류" : item.category.label).font(.system(size: compact ? 11 : 12))
                        .foregroundStyle(Color.subtleInk)
                }.fixedSize().padding(.trailing, compact ? 8 : 12)
            }
            ActivityDurationLabel(item: item, compact: compact, live: live)
        }.font(.system(size: compact ? 13.5 : 14.5))
            .foregroundStyle(Color.ink)
            .frame(height: historical ? (compact ? 33 : 43) : (compact ? 35 : 44))
    }
}

private struct ActivityRow: View {
    let model: AppModel
    let item: Activity
    let compact: Bool
    let showCategory: Bool
    let live: Bool
    let editSite: () -> Void
    @State private var hovering = false
    @State private var editing = false

    var body: some View {
        Button { editing = true } label: {
            ActivityLabel(item: item, compact: compact, showCategory: showCategory, live: live)
            .background(Color.ink.opacity(hovering ? 0.04 : 0), in: RoundedRectangle(cornerRadius: 8))
            .contentShape(Rectangle())
        }.buttonStyle(.plain).onHover { hovering = $0 }
        .accessibilityLabel("\(item.displayName), \(live ? "공부 중" : item.category.label), \(item.durationLabel)")
        .accessibilityHint(model.sites.unregisteredHost(for: item) != nil ? "사이트 분류 및 등록" : "분류 수정")
        .help((item.title.isEmpty ? item.displayName : item.title) + " 분류 수정")
        .popover(isPresented: $editing) {
            if let host = model.sites.unregisteredHost(for: item) {
                SiteQuickEditor(host: host, minutes: item.minutes) { category, remember in
                    try model.applyCorrection(item, to: category, rememberSite: remember)
                    editing = false
                }
            } else if let id = AppChoices.identity(for: item, in: model.records) {
                let saved = model.appChoices.category(for: id, app: item.app)
                if item.category == .unclear && saved == nil {
                    SiteQuickEditor(host: item.displayName, minutes: item.minutes, application: true,
                                    apply: { category, remember in
                        if remember {
                            try model.applyApplicationCorrection(item, to: category)
                        } else {
                            try model.applyCorrection(item, to: category, rememberSite: false)
                        }
                        editing = false
                    }, remember: false)
                } else {
                    ActivityEditor(item: item, correct: { model.correct(item, to: $0) }, editSite: editSite,
                                   editing: $editing, selection: item.category, savedChoice: saved,
                                   saveChoice: { try model.applyApplicationCorrection(item, to: $0) })
                }
            } else {
                ActivityEditor(item: item, correct: { model.correct(item, to: $0) }, editSite: editSite,
                               editing: $editing, selection: item.category)
            }
        }
    }
}

struct SiteQuickEditor: View {
    let host: String
    let minutes: Int
    var application = false
    let apply: (Category, Bool) throws -> Void
    @State var remember = true
    @State private var message: String?

    private func choose(_ category: Category) {
        do { try apply(category, remember) }
        catch let error as SiteRegistrationError { message = error.localizedDescription }
        catch { message = "저장하지 못했어요. 다시 시도해 주세요." }
    }

    var body: some View {
        VStack(alignment: .leading, spacing: 15) {
            HStack(spacing: 8) {
                Image(systemName: application ? "app" : "globe").foregroundStyle(Color.studyAccent).accessibilityHidden(true)
                Text(verbatim: host).font(.headline).lineLimit(2).truncationMode(.middle).help(host)
                Spacer(minLength: 0)
                Text(minutes > 0 ? Summary.durationText(minutes) : "1분 미만").monospacedDigit().fixedSize().foregroundStyle(Color.subtleInk)
            }
            VStack(alignment: .leading, spacing: 5) {
                Toggle(application ? "앞으로도 이 앱에 적용" : "앞으로도 이 사이트에 적용", isOn: $remember)
                    .toggleStyle(.checkbox).tint(Color.studyAccent)
                    .onChange(of: remember) { message = nil }
                Text(remember ? (application ? "다음부터 이 앱을 자동으로 분류해요." : "다음부터 하위 도메인도 자동으로 분류해요.")
                     : "선택한 날의 미분류 시간만 바꿔요.")
                    .font(.callout).foregroundStyle(Color.subtleInk).padding(.leading, 20)
            }
            if let message {
                Text(message).font(.callout).foregroundStyle(.red).fixedSize(horizontal: false, vertical: true)
            }
            HStack(spacing: 10) {
                Button { choose(.study) } label: {
                    Label("공부로 분류", systemImage: Category.study.icon).frame(maxWidth: .infinity)
                }.buttonStyle(.borderedProminent).tint(Color.studyAccent)
                Button { choose(.distract) } label: {
                    Label("공부에서 제외", systemImage: Category.distract.icon).frame(maxWidth: .infinity)
                }.buttonStyle(.bordered)
            }.controlSize(.large)
        }.frame(width: 294).padding(19)
    }
}

// Give each presentation a fresh draft. Setting a draft in the opening
// button can leave the first SwiftUI popover with the prior selection.
struct ActivityEditor: View {
    let item: Activity
    let correct: (Category) -> Void
    let editSite: () -> Void
    @Binding var editing: Bool
    @State var selection: Category
    var savedChoice: Category? = nil
    var saveChoice: ((Category) throws -> Void)? = nil
    @State private var remember = false
    @State private var message: String?
    private var chrome: Bool { Classifier.isChrome(item.app) }
    private var canRemember: Bool {
        saveChoice != nil && (selection == .unclear ? savedChoice != nil : selection != savedChoice)
    }

    private func save() {
        if remember && canRemember, let saveChoice {
            do { try saveChoice(selection) }
            catch { message = "분류를 저장하지 못했어요. 다시 시도해 주세요."; return }
        } else {
            correct(selection)
        }
        editing = false
    }

    var body: some View {
        VStack(alignment: .leading, spacing: 14) {
            Text(item.displayName).font(.headline).lineLimit(2)
            Text(remember && canRemember
                 ? (selection == .unclear ? "다음부터 앱을 다시 자동으로 판별해요." : "선택한 날과 앞으로의 기록에 적용해요.")
                 : "선택한 날짜의 이 활동 \(item.durationLabel)만 수정해요.")
                .foregroundStyle(Color.subtleInk).fixedSize(horizontal: false, vertical: true)
            Picker("분류", selection: $selection) {
                ForEach([Category.study, .distract, .unclear], id: \.self) { Text($0.label).tag($0) }
            }.pickerStyle(.segmented).labelsHidden()
            .onChange(of: selection) { remember = false; message = nil }
            if canRemember {
                Toggle(selection == .unclear ? "저장한 앱 분류 해제" : "앞으로도 이 앱에 적용", isOn: $remember)
                    .toggleStyle(.checkbox).tint(Color.studyAccent)
            }
            if let message {
                Text(message).font(.callout).foregroundStyle(.red).fixedSize(horizontal: false, vertical: true)
            }
            HStack {
                if chrome && !item.title.isEmpty {
                    Button("사이트 설정") { editing = false; editSite() }.buttonStyle(.link)
                        .help("앞으로 이 사이트를 분류할 기준을 설정해요.")
                }
                Spacer()
                Button("취소") { editing = false }.keyboardShortcut(.cancelAction)
                Button("수정", action: save)
                    .keyboardShortcut(.defaultAction).disabled(selection == item.category && !(remember && canRemember))
            }
        }.frame(width: 285).padding(20)
    }
}

struct MinuteButton: View {
    let model: AppModel
    let record: MinuteRecord
    @State private var editing = false

    var body: some View {
        Button {
            editing = true
        } label: {
            RoundedRectangle(cornerRadius: 2).fill(record.category.dailyColor).frame(height: 17)
                .contentShape(Rectangle())
        }.buttonStyle(.plain)
        .help("\(record.time) \(record.category.label)\n\(record.app) \(record.title)\n\(record.reason)")
        .accessibilityLabel("\(record.time) \(record.app) \(record.category.label) 수정")
        .popover(isPresented: $editing) {
            let range = Summary.run(around: record.position, in: model.records.filter {
                $0.app == record.app && $0.title == record.title &&
                $0.bundleID == record.bundleID && $0.category == record.category
            })
            MinuteEditor(model: model, record: record, interval: range, editing: $editing, selection: record.category)
        }
    }
}

private struct MinuteEditor: View {
    let model: AppModel
    let record: MinuteRecord
    let interval: ClosedRange<Int>?
    @Binding var editing: Bool
    @State var selection: Category
    @State private var entire = false

    private func length(_ range: ClosedRange<Int>) -> String {
        let ms = MinuteRecord.validated(model.records).filter {
            range.contains($0.position) && $0.app == record.app && $0.title == record.title &&
            $0.bundleID == record.bundleID && $0.category == record.category
        }.reduce(0) { $0 + $1.elapsed }
        if ms < 1_000 { return "1초 미만" }
        if ms < 60_000 { return String(ms / 1_000) + "초" }
        return Summary.durationText(ms / 60_000)
    }

    var body: some View {
        VStack(alignment: .leading, spacing: 13) {
            Text(record.title.isEmpty ? record.app : record.title).font(.headline).lineLimit(2)
            if let range = interval, range.count > 1 {
                let start = MinuteRecord.timeText(position: range.lowerBound)
                let end = MinuteRecord.timeText(position: range.upperBound)
                Picker("수정할 구간", selection: $entire) {
                    Text("\(record.time) 한 칸만").tag(false)
                    Text("\(start)–\(end) 전체 (\(length(range)))").tag(true)
                }.pickerStyle(.radioGroup).labelsHidden()
            } else {
                Text(record.time + "  " + length(record.position...record.position)).foregroundStyle(Color.subtleInk)
            }
            Picker("분류", selection: $selection) {
                ForEach(Category.allCases, id: \.self) { Text($0.label).tag($0) }
            }.pickerStyle(.segmented).labelsHidden()
            HStack {
                Spacer()
                Button("취소") { editing = false }.keyboardShortcut(.cancelAction)
                Button("수정") {
                    editing = false
                    let single = record.position...record.position
                    model.correctRun(entire ? (interval ?? single) : single, to: selection, matching: record)
                }.keyboardShortcut(.defaultAction).disabled(selection == record.category)
            }
        }.frame(width: 285).padding(20)
    }
}
