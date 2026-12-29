import AppKit
import SwiftUI

/// The same disclosure is used in today's list, past days and both weekly views.
/// Neither the collapsed row nor its accessibility metadata contains any titles.
struct ChatDisclosure<Content: View>: View {
    let model: AppModel
    let range: ChatRange
    let minutes: Int
    var sources: [Activity] = []
    var editSite: ((String) -> Void)? = nil
    @ViewBuilder var content: () -> Content
    @State private var open = false
    @State private var selected: Activity?
    @State private var hover = false

    var body: some View {
        Button { selected = nil; open = true } label: {
            content().contentShape(Rectangle())
                .background(hover ? Color.ink.opacity(0.04) : Color.clear, in: RoundedRectangle(cornerRadius: 8))
        }
        .buttonStyle(.plain)
        .onHover { hover = $0 }
        .accessibilityLabel("ChatGPT, 공부, " + (minutes > 0 ? Summary.durationText(minutes) : "1분 미만"))
        .accessibilityHint("대화별 공부 시간 보기")
        .help("대화별 공부 시간 보기")
        .popover(isPresented: $open) {
            if let item = selected {
                ActivityEditor(item: item, correct: { model.correct(item, to: $0) },
                               editSite: { editSite?(item.title) }, editing: $open, selection: item.category)
            } else {
                ChatDetails(model: model, range: range, minutes: minutes, sources: sources,
                            select: { selected = $0 })
            }
        }
    }
}

struct ChatDetails: View {
    @ObservedObject var model: AppModel
    let range: ChatRange
    let minutes: Int
    var sources: [Activity] = []
    var select: (Activity) -> Void = { _ in }
    @State private var report: ConversationReport?

    private var needsPermission: Bool {
        #if PREVIEW
        return false
        #else
        return sources.contains { $0.app == "ChatGPT" } && !model.screenAllowed && !AXIsProcessTrusted()
        #endif
    }

    var body: some View {
        VStack(alignment: .leading, spacing: 12) {
            HStack(spacing: 8) {
                ActivityIcon(item: Activity(app: "ChatGPT", title: "", category: .study, minutes: minutes))
                Text("대화별 공부 시간").font(.system(size: 16, weight: .semibold))
                Spacer()
                Text(minutes > 0 ? Summary.durationText(minutes) : "1분 미만").font(.system(size: 16, weight: .semibold))
                    .monospacedDigit().foregroundStyle(Color.studyAccent)
            }
            Divider()
            if let report {
                let titled = report.items.filter { $0.title != nil }
                VStack(spacing: 5) {
                    if !titled.isEmpty {
                        ScrollView {
                            VStack(spacing: 0) {
                                ForEach(titled) { row in
                                    HStack(spacing: 10) {
                                        Text(verbatim: row.title ?? "")
                                            .lineLimit(1).truncationMode(.middle)
                                            .foregroundStyle(Color.sideText).help(Text(verbatim: row.title ?? ""))
                                        Spacer(minLength: 4)
                                        Text(row.minutes > 0 ? Summary.durationText(row.minutes) : "1분 미만").fontWeight(.medium)
                                            .monospacedDigit().fixedSize()
                                    }
                                    .font(.system(size: 14))
                                    .frame(height: 37).accessibilityElement(children: .combine)
                                }
                            }
                        }.frame(height: CGFloat(min(7, titled.count)) * 37)
                    }
                    if let unknown = report.items.first(where: { $0.title == nil }) {
                        HStack(spacing: 6) {
                            Image(systemName: "questionmark.circle")
                            Text("제목 미확인")
                            Spacer()
                            Text(unknown.minutes > 0 ? Summary.durationText(unknown.minutes) : "1분 미만").monospacedDigit().fixedSize()
                        }
                        .font(.system(size: 13)).foregroundStyle(Color.sideMuted)
                        .frame(height: 36)
                        .background { RoundedRectangle(cornerRadius: 8).fill(Color.side).padding(.horizontal, -8) }
                        .help("이전 기록과 제목을 읽지 못한 시간이에요.")
                        .accessibilityElement(children: .combine)
                    }
                }
                if model.chatWriteError || report.failed {
                    Label("일부 제목을 확인하지 못했어요. 공부 시간은 그대로예요.", systemImage: "exclamationmark.circle")
                        .font(.callout).foregroundStyle(Color.subtleInk).fixedSize(horizontal: false, vertical: true)
                } else if report.items.contains(where: { $0.title == nil }) {
                    if needsPermission {
                        Button("Mac 앱의 창 제목을 위한 화면 기록 권한 설정", action: model.openScreenSettings)
                            .buttonStyle(.link).font(.callout)
                        if let hint = model.screenSettingsHint {
                            Text(hint).font(.callout).foregroundStyle(Color.subtleInk)
                                .fixedSize(horizontal: false, vertical: true)
                        }
                    }
                }
            } else {
                ProgressView().controlSize(.small).frame(maxWidth: .infinity).frame(height: 34)
            }
            Divider()
            HStack {
                Label("제목은 이 Mac에만 저장", systemImage: "lock")
                    .foregroundStyle(Color.subtleInk).font(.callout)
                Spacer()
                if sources.count == 1, let item = sources.first {
                    Button("분류 수정") { select(item) }.buttonStyle(.plain).foregroundStyle(Color.sideIcon).font(.system(size: 12.5, weight: .medium))
                } else if !sources.isEmpty {
                    Menu("분류 수정") {
                        ForEach(sources) { item in
                            let label = Classifier.isChrome(item.app) ? "Chrome  " + item.title : "Mac 앱"
                            Button(label + "   " + item.durationLabel) { select(item) }
                        }
                    }.fixedSize().menuStyle(.borderlessButton)
                }
            }
        }
        .padding(20).frame(width: 364)
        .onAppear { model.checkScreenAccess() }
        .task(id: LoadKey(range: range, minutes: minutes)) {
            let result = await model.conversations(in: range)
            if !Task.isCancelled { report = result }
        }
        .onDisappear { report = nil }
    }
    private struct LoadKey: Equatable {
        let range: ChatRange
        let minutes: Int
    }
}
