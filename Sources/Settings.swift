import AppKit
import SwiftUI

struct SiteEditor: View {
    @ObservedObject var model: AppModel
    @Environment(\.dismiss) private var dismiss
    @State private var draft: SiteRules
    @State private var entry: String
    @State private var studying = true
    @State private var error: String?
    @State private var restore = false

    init(model: AppModel, suggested: String = "") {
        self.model = model
        _draft = State(initialValue: model.sites)
        _entry = State(initialValue: suggested)
    }

    private func add() {
        guard let host = SiteRules.host(entry) else { error = "올바른 웹 주소를 입력해 주세요."; return }
        var next = draft
        next.study.removeAll { $0 == host }
        next.excluded.removeAll { $0 == host }
        if studying && next.category(for: host) == .distract {
            error = "상위 도메인이 제외 목록에 있어요. 해당 규칙부터 삭제해 주세요."
            return
        }
        if studying { next.study.insert(host, at: 0) }
        else { next.excluded.insert(host, at: 0) }
        draft = next
        error = nil
        entry = ""
    }

    private var domains: [String] { studying ? draft.study : draft.excluded }

    var body: some View {
        VStack(alignment: .leading, spacing: 16) {
            Label("Chrome 사이트 관리", systemImage: "globe").font(.title2.bold())
            Text("목록에 없는 사이트는 ‘확인 필요’로 기록해요. 하위 도메인에도 적용하며 제외 규칙이 우선해요.")
                .foregroundStyle(.secondary)
            Picker("분류", selection: $studying) {
                Text("공부  \(draft.study.count)").tag(true)
                Text("제외  \(draft.excluded.count)").tag(false)
            }.pickerStyle(.segmented).labelsHidden()
            HStack {
                TextField("사이트 주소 붙여넣기", text: $entry).onSubmit(add)
                    .textFieldStyle(.roundedBorder)
                Button(studying ? "공부에 추가" : "제외에 추가", action: add)
                    .disabled(entry.trimmingCharacters(in: .whitespacesAndNewlines).isEmpty)
            }.controlSize(.large)
            if let error { Text(error).foregroundStyle(.red) }
            List {
                ForEach(domains, id: \.self) { host in
                    HStack {
                        Image(systemName: studying ? "checkmark.circle" : "minus.circle")
                            .foregroundStyle(studying ? Color.accentColor : .secondary)
                        Text(host)
                        Spacer()
                        Button {
                            if studying { draft.study.removeAll { $0 == host } }
                            else { draft.excluded.removeAll { $0 == host } }
                            error = nil
                        } label: { Image(systemName: "trash") }
                        .buttonStyle(.borderless).accessibilityLabel(host + " 삭제")
                    }.padding(.vertical, 4)
                }
            }.listStyle(.inset).clipShape(RoundedRectangle(cornerRadius: 10))
            HStack {
                Button("기본 목록 복원") { restore = true }
                Spacer()
                Button("취소") { dismiss() }.keyboardShortcut(.cancelAction)
                Button("저장") {
                    if !entry.trimmingCharacters(in: .whitespacesAndNewlines).isEmpty {
                        add()
                        if error != nil { return }
                    }
                    do { try model.saveSites(draft); dismiss() }
                    catch { self.error = "사이트 목록을 저장하지 못했어요." }
                }.buttonStyle(.borderedProminent)
            }
        }
        .padding(24).frame(width: 530, height: 510)
        .confirmationDialog("직접 추가한 사이트를 지우고 기본 목록으로 되돌릴까요?", isPresented: $restore) {
            Button("기본 목록으로 복원", role: .destructive) { draft = .standard; entry = ""; error = nil }
        }
    }
}

struct ScreenAccessGuide: View {
    @ObservedObject var model: AppModel
    @Environment(\.dismiss) private var dismiss
    @Environment(\.accessibilityReduceMotion) private var reduceMotion
    @State private var showRecovery = false
    @State private var contentHeight: CGFloat?

    var body: some View {
        VStack(alignment: .leading, spacing: 18) {
            VStack(alignment: .leading, spacing: 8) {
                Label {
                    Text("화면 기록 설정하기")
                        .font(.system(size: 18, weight: .semibold))
                        .accessibilityAddTraits(.isHeader)
                } icon: {
                    Image(systemName: "text.viewfinder")
                        .font(.system(size: 21, weight: .medium)).foregroundStyle(Color.blueInk)
                }
                Text("ChatGPT는 창 제목으로 대화별 공부 시간을 구분해요. 미분류 앱은 이 Mac에서 현재 창의 글자를 읽어 공부 여부를 판단해요.")
                    .foregroundStyle(Color.secondaryInk)
                    .lineSpacing(3).fixedSize(horizontal: false, vertical: true)
            }
            VStack(alignment: .leading, spacing: 10) {
                step(1, "아래 **설정 열기**를 눌러요.")
                step(2, "화면 기록 목록에서 **StudyMeter**를 켜요.")
                step(3, "**종료 후 다시 열기**가 보이면 선택해요.")
                if model.screenSettingsOpened == false, let hint = model.screenSettingsHint {
                    Text(hint).settingsNote()
                }
            }
            VStack(alignment: .leading, spacing: 0) {
                Button {
                    showRecovery.toggle()
                } label: {
                    HStack(spacing: 8) {
                        Image(systemName: "chevron.right")
                            .font(.system(size: 10, weight: .semibold))
                            .rotationEffect(.degrees(showRecovery ? 90 : 0))
                            .animation(reduceMotion ? nil : .easeInOut(duration: 0.18), value: showRecovery)
                            .frame(width: 12).accessibilityHidden(true)
                        Text("이미 켜져 있는데도 안 되나요?").fontWeight(.medium)
                        Spacer(minLength: 0)
                    }
                    .padding(.horizontal, 12).frame(minHeight: 36)
                    .contentShape(Rectangle())
                }
                .buttonStyle(.plain)
                .accessibilityValue(showRecovery ? "펼쳐짐" : "접힘")
                .accessibilityHint(showRecovery ? "해결 방법 접기" : "해결 방법 펼치기")
                if showRecovery {
                    VStack(alignment: .leading, spacing: 9) {
                        step(1, "**StudyMeter**를 선택하고 **−** 버튼을 눌러요.")
                        step(2, "**+** 버튼을 눌러 **StudyMeter**를 다시 추가해요.")
                        step(3, "권한을 허용하고 앱을 다시 열어요.")
                        Button {
                            NSWorkspace.shared.activateFileViewerSelecting([Bundle.main.bundleURL])
                        } label: {
                            HStack(spacing: 5) {
                                Text("Finder에서 StudyMeter 위치 보기")
                                Image(systemName: "arrow.up.right").font(.caption).accessibilityHidden(true)
                            }
                        }
                        .buttonStyle(.plain).foregroundStyle(Color.blueInk)
                        .padding(.leading, 30).padding(.vertical, 2)
                    }
                    .padding(.horizontal, 12).padding(.top, 4).padding(.bottom, 12)
                }
            }
            .background(Color.side, in: RoundedRectangle(cornerRadius: 10))
            HStack(spacing: 10) {
                Spacer()
                Button("나중에") { dismiss() }.keyboardShortcut(.cancelAction)
                Button(action: model.openScreenSettings) {
                    HStack(spacing: 5) {
                        Text("설정 열기")
                        Image(systemName: "arrow.up.right").font(.caption).accessibilityHidden(true)
                    }
                }
                .keyboardShortcut(.defaultAction).tint(Color.meter(0x504ee3, 0x5755d7))
            }
            .controlSize(.large)
        }
        .font(.system(size: 13.5)).foregroundStyle(Color.ink)
        .padding(24).frame(width: 436).fixedSize()
        // macOS can retain the initial sheet height as the help section expands.
        .onGeometryChange(for: CGFloat.self) { $0.size.height.rounded(.up) } action: { contentHeight = $0 }
        .frame(height: contentHeight)
        .onChange(of: model.screenAllowed, initial: true) { _, allowed in
            if allowed { dismiss() }
        }
    }

    private func step(_ number: Int, _ instruction: LocalizedStringKey) -> some View {
        HStack(alignment: .firstTextBaseline, spacing: 10) {
            Text(verbatim: String(number))
                .font(.system(size: 11.5, weight: .semibold, design: .rounded))
                .foregroundStyle(Color.blueInk).frame(width: 20, height: 20)
                .background(Color.studyAccent.opacity(0.12), in: Circle())
            Text(instruction).fixedSize(horizontal: false, vertical: true)
        }
        .accessibilityElement(children: .combine)
    }
}

struct MeterSettings: View {
    @ObservedObject var model: AppModel
    @Environment(\.dismiss) private var dismiss
    @State private var editSites = false
    @State private var showScreenHelp = false

    var body: some View {
        VStack(spacing: 0) {
            HStack {
                Text("측정 설정").font(.title2.bold())
                Spacer()
                Button("완료") { dismiss() }.keyboardShortcut(.defaultAction)
            }.padding(.horizontal, 24).padding(.vertical, 19)
            Divider()
            ScrollView {
                VStack(alignment: .leading, spacing: 16) {
                    Toggle("로그인할 때 앱 열기", isOn: Binding(get: { model.opensAtLogin }, set: model.setOpensAtLogin))
                    Divider()
                    VStack(alignment: .leading, spacing: 9) {
                        HStack {
                            Label("Chrome 사이트", systemImage: "globe").font(.headline)
                            Spacer()
                            Button("사이트 관리") { editSites = true }
                        }
                        Text("맨 앞에 있는 Chrome 탭만 확인해요. 시크릿 창과 주소를 읽을 수 없는 탭은 ‘확인 필요’로 기록해요.")
                            .settingsNote()
                        Button("자동화 설정 열기") { model.openPrivacySettings("Privacy_Automation") }
                            .buttonStyle(.link)
                    }
                    Divider()
                    VStack(alignment: .leading, spacing: 9) {
                        HStack {
                            Label("화면 글자 인식", systemImage: "text.viewfinder").font(.headline)
                            Spacer()
                            if model.screenAllowed {
                                Text("자동").font(.callout).foregroundStyle(Color.muted)
                            } else {
                                Button("연결 방법") { showScreenHelp = true }
                                    .buttonStyle(.link).accessibilityLabel("화면 기록 권한 연결 방법")
                                Button("화면 기록 권한 설정", action: model.openScreenSettings)
                            }
                        }
                        Text("ChatGPT는 창 제목만 읽어요. 미분류 앱은 이 Mac에서 현재 창의 글자를 확인하고 화면 이미지는 저장하지 않아요.")
                            .settingsNote()
                        if let hint = model.screenSettingsHint { Text(hint).settingsNote() }
                    }
                    Divider()
                    VStack(alignment: .leading, spacing: 9) {
                        Toggle("자리 확인에 카메라 사용", isOn: Binding(get: { model.useCamera }, set: model.setCamera))
                        if model.useCamera {
                            Text("입력이 1분간 없으면 잠깐 확인해요. 영상은 저장하지 않아요.")
                                .settingsNote()
                            if model.cameraAllowed {
                                HStack(spacing: 12) {
                                    Picker("카메라", selection: Binding(get: { model.currentCamera?.id ?? "" }, set: model.selectCamera)) {
                                        if model.cameras.isEmpty { Text("없음").tag("") }
                                        ForEach(model.cameras) { Text($0.name).tag($0.id) }
                                    }
                                    .disabled(model.cameras.isEmpty)
                                    if model.testingCamera {
                                        Button("취소", action: model.cancelCameraTest)
                                            .accessibilityLabel("카메라 테스트 취소")
                                    } else {
                                        Button("연결 테스트", action: model.testCamera)
                                            .accessibilityLabel("카메라 연결 테스트")
                                    }
                                }
                                cameraStatus
                            } else {
                                Button("카메라 설정 열기") { model.openPrivacySettings("Privacy_Camera") }
                            }
                        } else {
                            Text("입력이 3분간 없으면 자리 비움으로 기록해요.").settingsNote()
                        }
                    }
                }
                .toggleStyle(.switch).padding(.horizontal, 24).padding(.vertical, 20)
            }
        }.frame(width: 500, height: model.useCamera ? 565 : 500)
        .onAppear {
            model.checkScreenAccess()
            model.refreshPermissions()
        }
        .onDisappear { model.cancelCameraTest() }
        .sheet(isPresented: $editSites) { SiteEditor(model: model) }
        .sheet(isPresented: $showScreenHelp) { ScreenAccessGuide(model: model) }
    }

    @ViewBuilder private var cameraStatus: some View {
        if model.testingCamera || model.reconnectingCamera {
            HStack(spacing: 8) {
                ProgressView().controlSize(.small)
                Text(model.reconnectingCamera ? "다시 연결하고 있어요…" : "영상을 확인하고 있어요…")
                    .settingsNote()
            }
        } else if let result = model.cameraResult, let time = model.cameraCheckedAt {
            HStack(alignment: .firstTextBaseline, spacing: 7) {
                Image(systemName: result.successful ? "checkmark.circle.fill" : "exclamationmark.triangle")
                    .foregroundStyle(result.successful ? Color.live : Color.secondaryInk)
                    .accessibilityHidden(true)
                Text(result.message).fixedSize(horizontal: false, vertical: true)
                Spacer(minLength: 0)
                Text(time, style: .time).foregroundStyle(Color.muted).monospacedDigit().fixedSize()
            }
            .font(.callout).foregroundStyle(Color.secondaryInk)
            .accessibilityElement(children: .combine)
        }
    }
}

private extension Text {
    func settingsNote() -> some View {
        font(.callout).foregroundStyle(Color.muted)
            .lineSpacing(3).fixedSize(horizontal: false, vertical: true)
    }
}

struct FriendSettings: View {
    @ObservedObject var friends: Friends
    @Environment(\.dismiss) private var dismiss
    @State private var nickname = ""
    @State private var enteringCode = false
    @State private var input = ""
    @State private var copied = false
    @State private var removing: FriendStatus?

    private var name: String { nickname.trimmingCharacters(in: .whitespacesAndNewlines) }
    private var unsaved: Bool { friends.connected && name != friends.nickname }
    private var canConnect: Bool { !name.isEmpty && !unsaved && !friends.busy }
    private var normalized: String? { InviteCode.normalized(input) }

    var body: some View {
        VStack(spacing: 0) {
            HStack(spacing: 10) {
                Text("친구 연결").font(.system(size: 18, weight: .semibold))
                if friends.busy { ProgressView().controlSize(.small).accessibilityLabel("연결 중") }
                Spacer()
                Button("완료") { dismiss() }.keyboardShortcut(.cancelAction).buttonStyle(.plain).foregroundStyle(Color.sideIcon).font(.system(size: 14, weight: .medium))
            }.padding(.horizontal, 24).padding(.vertical, 18)
            Divider()
            if friends.configured {
                ScrollView {
                    VStack(alignment: .leading, spacing: 18) {
                        profile
                        connection
                        if let message = friends.message {
                            Text(message).font(.callout).fixedSize(horizontal: false, vertical: true)
                        }
                        if !friends.members.isEmpty {
                            Divider()
                            ConnectedFriends(friends: friends, alerts: friends.alerts) { removing = $0 }
                        }
                    }.padding(.horizontal, 24).padding(.vertical, 18)
                }
            } else {
                ContentUnavailableView("친구 연결을 사용할 수 없어요", systemImage: "person.2.slash",
                                       description: Text("이 앱에는 친구 연결 서버가 설정되어 있지 않아요.\n공부 시간은 이 Mac에 계속 기록돼요."))
            }
        }
        .frame(width: 500, height: friends.members.isEmpty ? (friends.code == nil ? 332 : 362) : 510)
        .onAppear {
            nickname = friends.nickname
            if friends.connected && friends.configured { friends.refresh() }
        }
        .onChange(of: friends.nickname) { nickname = friends.nickname }
        .onChange(of: friends.code) { copied = false }
        .onChange(of: friends.members.map(\.id)) { before, after in
            if after.count > before.count && enteringCode && !input.isEmpty {
                input = ""
                enteringCode = false
            }
        }
        .confirmationDialog("친구 연결 해제", isPresented: Binding(
            get: { removing != nil },
            set: { if !$0 { removing = nil } }
        ), titleVisibility: .visible, presenting: removing) { friend in
            Button("연결 해제", role: .destructive) { friends.remove(friend.id) }
            Button("취소", role: .cancel) {}
        } message: { friend in
            Text("\(friend.name)님과 연결을 해제하면 서로의 상태와 공부 시간이 보이지 않아요.")
        }
    }

    private var profile: some View {
        VStack(alignment: .leading, spacing: 7) {
            HStack(spacing: 12) {
                Text("내 닉네임").font(.system(size: 14, weight: .medium))
                TextField("친구에게 보일 이름", text: $nickname)
                    .textFieldStyle(.roundedBorder).controlSize(.large)
                    .disabled(friends.busy)
                    .onSubmit {
                        if unsaved && !name.isEmpty { friends.rename(name) }
                    }
                if unsaved {
                    Button("저장") { friends.rename(name) }.disabled(friends.busy || name.isEmpty)
                }
            }
            if unsaved { Text("닉네임을 저장한 뒤 친구를 연결해 주세요.").settingsNote() }
        }
    }

    private var connection: some View {
        VStack(alignment: .leading, spacing: 13) {
            Picker("친구 연결", selection: $enteringCode) {
                Text("친구 초대").tag(false)
                Text("코드로 참여").tag(true)
            }.pickerStyle(.segmented).labelsHidden().controlSize(.large).frame(maxWidth: .infinity).disabled(friends.busy)
            if enteringCode {
                HStack(spacing: 10) {
                    TextField("친구가 보낸 코드 8자리", text: $input)
                        .textFieldStyle(.roundedBorder)
                        .onSubmit(join)
                        .disabled(friends.busy)
                    Button("연결", action: join).buttonStyle(.borderedProminent)
                        .disabled(!canConnect || normalized == nil)
                }.controlSize(.large)
                if !input.isEmpty && normalized == nil {
                    Text("숫자와 영문 A~F로 된 8자리를 확인해 주세요.").settingsNote()
                }
            } else if let code = friends.code, let date = friends.expiresAt {
                TimelineView(.periodic(from: .now, by: 1)) { context in
                    let left = Int(ceil(date.timeIntervalSince(context.date)))
                    if left > 0 {
                        activeCode(code, remaining: left)
                    } else {
                        makeCode(expired: true)
                    }
                }
            } else {
                makeCode(expired: false)
            }
            HStack(alignment: .top, spacing: 9) {
                Image(systemName: "lock").font(.system(size: 13)).foregroundStyle(Color.sideMuted)
                VStack(alignment: .leading, spacing: 4) {
                    Text("연결한 친구와 닉네임, 공부 상태, 갱신 시각, 오늘과 이번 주 합계, 연속 공부 시간, 누적 티어 점수를 공유해요.")
                        .font(.system(size: 12.5)).foregroundStyle(Color.sideMuted)
                        .fixedSize(horizontal: false, vertical: true)
                    Text("대화 제목과 앱 이름은 공유하지 않아요.")
                        .font(.system(size: 12.5, weight: .medium)).foregroundStyle(Color.sideIcon)
                }
            }
        }
    }

    private func join() {
        guard canConnect, let code = normalized else { return }
        friends.join(name, code: code)
    }

    private func makeCode(expired: Bool) -> some View {
        HStack(spacing: 15) {
            VStack(alignment: .leading, spacing: 5) {
                Text(expired ? "코드가 만료됐어요" : "초대 코드").font(.headline)
                Text("10분 동안 한 명만 사용할 수 있어요.").settingsNote()
            }
            Spacer()
            Button(expired ? "새 코드 만들기" : "코드 만들기") { friends.invite(name) }
                .buttonStyle(.borderedProminent).controlSize(.large).disabled(!canConnect)
        }
    }

    private func activeCode(_ code: String, remaining: Int) -> some View {
        let formatted = InviteCode.display(code)
        return VStack(spacing: 10) {
            HStack {
                Text(formatted).font(.system(size: 22, weight: .semibold, design: .monospaced))
                    .textSelection(.enabled)
                Spacer()
                Button {
                    NSPasteboard.general.clearContents()
                    copied = NSPasteboard.general.setString(formatted, forType: .string)
                } label: {
                    Label(copied ? "복사됨" : "복사", systemImage: copied ? "checkmark" : "doc.on.doc")
                }
                .buttonStyle(.borderedProminent).tint(Color.meter(0x504ee3, 0x5755d7))
                .controlSize(.large).disabled(friends.busy)
            }
            HStack {
                Image(systemName: "clock")
                Text(String(format: "%d:%02d 남음", remaining / 60, remaining % 60)).monospacedDigit()
                Text("한 명만 사용 가능").padding(.leading, 6)
                Spacer()
                Button("코드 취소") { friends.revoke() }.buttonStyle(.plain).disabled(friends.busy)
            }.font(.callout).foregroundStyle(Color.subtleInk)
        }
        .padding(.horizontal, 16).padding(.vertical, 14)
        .background(Color.side, in: RoundedRectangle(cornerRadius: 12))
    }

}

private struct ConnectedFriends: View {
    @ObservedObject var friends: Friends
    @ObservedObject var alerts: StudyStartAlerts
    let remove: (FriendStatus) -> Void

    var body: some View {
        VStack(alignment: .leading, spacing: 0) {
            HStack {
                Text("연결된 친구")
                Spacer()
                if alerts.requesting != nil {
                    ProgressView().controlSize(.small)
                    Text("Mac에서 알림 권한 확인 중")
                } else {
                    Label("공부 시작 알림", systemImage: "bell")
                        .labelStyle(.titleAndIcon)
                }
            }.font(.system(size: 12.5, weight: .medium)).foregroundStyle(Color.sideMuted)
                .padding(.bottom, 6)
            ForEach(friends.members) { friend in
                HStack {
                    Text(friend.name).font(.system(size: 14, weight: .medium)).lineLimit(1).help(friend.name)
                    Spacer()
                    Toggle(friend.name + " 공부 시작 알림", isOn: Binding(
                        get: { alerts.enabled.contains(friend.id) },
                        set: { value in Task { await alerts.set(value, for: friend.id) } }
                    ))
                    .labelsHidden().toggleStyle(.switch).controlSize(.small).tint(Color.live)
                    .disabled(alerts.requesting != nil || friends.busy)
                    .help("내가 공부 중이 아닐 때만 알려요. 같은 친구는 1시간에 한 번까지 받아요.")
                    Menu {
                        Button("연결 해제", role: .destructive) { remove(friend) }
                    } label: {
                        Image(systemName: "ellipsis").font(.system(size: 15, weight: .semibold))
                            .foregroundStyle(Color.sideMuted).frame(width: 24, height: 28)
                    }
                    .menuStyle(.borderlessButton).menuIndicator(.hidden).fixedSize()
                    .disabled(friends.busy)
                    .accessibilityLabel(friend.name + " 연결 관리")
                }.frame(height: 34)
            }
            if let issue = alerts.issue {
                Text(issue).font(.callout).foregroundStyle(Color.secondaryInk)
                    .fixedSize(horizontal: false, vertical: true).padding(.top, 6)
            }
        }
        .task { await alerts.checkPermission() }
        .onReceive(NotificationCenter.default.publisher(for: NSApplication.didBecomeActiveNotification)) { _ in
            Task { await alerts.checkPermission() }
        }
    }
}
