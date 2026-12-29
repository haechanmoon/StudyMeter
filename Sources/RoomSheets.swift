import AppKit
import SwiftUI

enum RoomPage: Hashable, Identifiable {
    case create, join, invite(String), manage(String), preferences
    var id: Self { self }
}

/// Only a successful interactive action can advance a form. A snapshot from
/// another member joining a room must not dismiss the local join confirmation.
struct RoomSheet: View {
    @ObservedObject var friends: Friends
    @State private var page: RoomPage
    let onJoined: (() -> Void)?

    @Environment(\.dismiss) private var dismiss
    @State private var nickname = ""
    @State private var newName = ""
    @State private var input = ""
    @State private var confirming: RoomPreview?
    @State private var afterSuccess: Next?
    @State private var confirmAction: Confirmation?
    @State private var height: CGFloat?
    @State private var copied: String?
    @FocusState private var focus: Field?

    init(friends: Friends, page: RoomPage, onJoined: (() -> Void)? = nil) {
        self.friends = friends
        self.onJoined = onJoined
        _page = State(initialValue: page)
        _nickname = State(initialValue: friends.nickname)
    }

    private enum Field { case nickname, room, code }
    private enum Next { case created, checked, joined, left }
    private struct Confirmation {
        var title: String
        var detail: String
        var button: String
        var perform: () -> Void
    }

    private var name: String { nickname.trimmingCharacters(in: .whitespacesAndNewlines) }
    private var visibleName: String { friends.nickname.isEmpty ? name : friends.nickname }
    private var roomName: String { newName.trimmingCharacters(in: .whitespacesAndNewlines) }
    private var normalized: String? { InviteCode.normalized(input) }
    private var nameValid: Bool { (1...20).contains(visibleName.unicodeScalars.count) }
    private var tooLong: Bool { roomName.unicodeScalars.count > 24 }
    private var duplicate: Bool {
        friends.rooms.contains { $0.name.localizedCaseInsensitiveCompare(roomName) == .orderedSame }
    }

    var body: some View {
        VStack(alignment: .leading, spacing: 0) {
            if !friends.configured {
                title("스터디방을 사용할 수 없어요")
                note("이 앱에 서버가 설정되지 않았어요. 개인 공부 기록은 이 Mac에 계속 저장돼요.")
                closeRow
            } else {
                switch page {
                case .create: create
                case .join:
                    if let confirming { accept(confirming) } else { enter }
                case .manage(let id), .invite(let id):
                    if let room = friends.rooms.first(where: { $0.id == id }) {
                        if page == .invite(id) { invite(room) } else { manage(room) }
                    } else {
                        title("이 방에 참여하고 있지 않아요.")
                        closeRow
                    }
                case .preferences: preferences
                }
            }
        }
        .font(.system(size: 13.5))
        .foregroundStyle(Color.ink)
        .padding(24)
        .frame(width: page == .preferences ? 448 : 414)
        .fixedSize(horizontal: false, vertical: true)
        .background(Color.paper)
        .onGeometryChange(for: CGFloat.self) { $0.size.height.rounded(.up) } action: { height = $0 }
        .frame(height: height)
        .disabled(friends.busy)
        .interactiveDismissDisabled(friends.busy)
        .onAppear {
            friends.clearRoomMessage()
            if page == .create { focus = .room }
            if page == .join { focus = .code }
        }
        .onChange(of: friends.nickname) { nickname = friends.nickname }
        .onChange(of: friends.roomAction) { complete() }
        .onChange(of: friends.busy) { _, busy in
            if !busy && friends.message != nil { afterSuccess = nil }
        }
        .confirmationDialog(confirmAction?.title ?? "", isPresented: Binding(
            get: { confirmAction != nil }, set: { if !$0 { confirmAction = nil } }),
            titleVisibility: .visible, presenting: confirmAction
        ) { action in
            Button(action.button, role: .destructive, action: action.perform)
            Button("취소", role: .cancel) {}
        } message: { Text($0.detail) }
    }

    private func complete() {
        let next = afterSuccess
        afterSuccess = nil
        switch next {
        case .created:
            if let id = friends.createdRoom { page = .invite(id) } else { dismiss() }
        case .checked:
            confirming = friends.preview
            focus = friends.nickname.isEmpty ? .nickname : nil
        case .joined:
            dismiss()
            onJoined?()
        case .left: dismiss()
        case nil: break
        }
    }

    private func title(_ text: String, people: Bool = false) -> some View {
        HStack(spacing: 9) {
            if people {
                Image(systemName: "person.2").font(.system(size: 17, weight: .medium))
                    .foregroundStyle(Color.sideIcon).accessibilityHidden(true)
            }
            Text(text).font(.system(size: 18, weight: .semibold)).kerning(-0.32)
                .lineLimit(2).help(text).accessibilityAddTraits(.isHeader)
            Spacer(minLength: 0)
            if friends.busy { ProgressView().controlSize(.small).accessibilityLabel("처리 중") }
        }
    }

    private func note(_ text: String, icon: String = "lock") -> some View {
        HStack(alignment: .firstTextBaseline, spacing: 7) {
            Image(systemName: icon).font(.system(size: 11, weight: .medium)).accessibilityHidden(true)
            Text(text).font(.system(size: 12.5)).lineSpacing(3).fixedSize(horizontal: false, vertical: true)
        }.foregroundStyle(Color.subtleInk).padding(.top, 12)
    }

    @ViewBuilder private var error: some View {
        if let message = friends.message {
            Text(message).font(.system(size: 12.5)).lineSpacing(2)
                .foregroundStyle(Color.meter(0xb52e2b, 0xff9e91))
                .fixedSize(horizontal: false, vertical: true).padding(.top, 10)
        }
    }

    private func field(_ label: String, hint: String, text: Binding<String>, kind: Field) -> some View {
        TextField("", text: text, prompt: Text(hint).foregroundColor(.subtleInk))
            .textFieldStyle(.plain).disableAutocorrection(true)
            .font(.system(size: kind == .code ? 16 : 14.5, design: kind == .code ? .monospaced : .default))
            .focused($focus, equals: kind)
            .accessibilityLabel(label)
            .padding(.horizontal, 14).frame(height: 45)
            .overlay {
                RoundedRectangle(cornerRadius: 12)
                    .strokeBorder(focus == kind ? Color.studyAccent : Color.meter(0xd3d3d9, 0x4c4d54),
                                  lineWidth: focus == kind ? 1.4 : 1)
                    .allowsHitTesting(false)
            }
            .onChange(of: text.wrappedValue) { friends.clearRoomMessage() }
    }

    private func actions(_ label: String, enabled: Bool, previous: (() -> Void)? = nil,
                         perform: @escaping () -> Void) -> some View {
        HStack(spacing: 8) {
            Spacer()
            Button(previous == nil ? "취소" : "이전") {
                if let previous { previous() } else { dismiss() }
            }.buttonStyle(RoomPress()).keyboardShortcut(.cancelAction)
            Button(label, action: perform).buttonStyle(RoomPress(primary: true))
                .keyboardShortcut(.defaultAction).disabled(!enabled)
        }.padding(.top, 23)
    }

    private var closeRow: some View {
        HStack {
            Spacer()
            Button("완료") { dismiss() }.buttonStyle(RoomPress(primary: true)).keyboardShortcut(.cancelAction)
        }.padding(.top, 20)
    }

    @ViewBuilder private var nameEntry: some View {
        if friends.nickname.isEmpty {
            field("내 닉네임", hint: "멤버에게 보일 내 닉네임", text: $nickname, kind: .nickname)
                .padding(.top, 10)
            if name.unicodeScalars.count > 20 { note("닉네임은 20자까지 쓸 수 있어요.", icon: "info.circle") }
        }
    }
    private var shareNote: some View {
        note("닉네임, 티어, 공부 상태와 오늘·이번 주 공부 시간을 멤버와 공유해요.", icon: "person.2")
    }

    private var create: some View {
        Group {
            title("스터디방 만들기", people: true)
            field("방 이름", hint: "방 이름", text: $newName, kind: .room).padding(.top, 19)
                .onSubmit { if friends.nickname.isEmpty { focus = .nickname } else { makeRoom() } }
            nameEntry.onSubmit(makeRoom)
            if tooLong { note("방 이름은 24자까지 쓸 수 있어요.", icon: "info.circle") }
            else if duplicate { note("참여 중인 방과 이름이 같아요. 다른 이름을 써 주세요.", icon: "info.circle") }
            shareNote
            error
            actions("만들기", enabled: canCreate, perform: makeRoom)
        }
    }

    private var canCreate: Bool { !roomName.isEmpty && !tooLong && !duplicate && nameValid }
    private func makeRoom() {
        guard canCreate, !friends.busy else { return }
        afterSuccess = .created
        friends.createRoom(visibleName, roomName: roomName)
    }

    private var enter: some View {
        Group {
            title("초대 코드로 참여")
            field("초대 코드", hint: "XXXX-XXXX", text: $input, kind: .code)
                .padding(.top, 19).onSubmit(checkCode)
            if !input.isEmpty && normalized == nil {
                note("숫자와 영문 A~F로 된 8자리를 확인해 주세요.", icon: "info.circle")
            }
            error
            actions("방 확인", enabled: normalized != nil, perform: checkCode)
        }
    }

    private func checkCode() {
        guard let normalized, !friends.busy else { return }
        afterSuccess = .checked
        friends.previewRoom(normalized)
    }

    private func accept(_ preview: RoomPreview) -> some View {
        Group {
            title(preview.name, people: true)
            Text("방장 \(preview.ownerName)　멤버 \(preview.count)명")
                .font(.system(size: 12.5)).foregroundStyle(Color.subtleInk).padding(.top, 7)
                .lineLimit(2)
            Divider().padding(.top, 17)
            if friends.nickname.isEmpty {
                nameEntry.padding(.top, 7).onSubmit(joinRoom)
            } else {
                Text(visibleName + "님으로 참여해요.").font(.system(size: 14, weight: .medium)).padding(.top, 17)
            }
            shareNote
            note("앱 이름과 대화 제목은 공유하지 않아요.")
            error
            actions("참여하기", enabled: nameValid, previous: {
                friends.clearRoomMessage()
                confirming = nil
                focus = .code
            }, perform: joinRoom)
        }
    }

    private func joinRoom() {
        guard let confirming, let normalized, nameValid, !friends.busy else { return }
        afterSuccess = .joined
        friends.joinRoom(visibleName, code: normalized, room: confirming.id)
    }

    private func invite(_ room: StudyRoom) -> some View {
        Group {
            HStack {
                title(room.name, people: true)
                Text("\(room.ids.count) / 10명").monospacedDigit().fixedSize()
                    .font(.system(size: 12.5, weight: .medium)).foregroundStyle(Color.subtleInk)
            }
            if room.owner != friends.me && !room.allowInvites {
                note("이 방에서는 방장만 초대할 수 있어요.")
            } else {
                TimelineView(.periodic(from: .now, by: 1)) { time in
                    let left = max(0, Int(ceil(room.expiresAt?.timeIntervalSince(time.date) ?? 0)))
                    if let code = room.code, left > 0 {
                        activeCode(code, seconds: left, room: room)
                    } else if room.ids.count >= 10 {
                        note("방 정원이 다 찼어요.", icon: "person.2")
                    } else {
                        VStack(alignment: .leading, spacing: 0) {
                            note("같은 코드로 30분 동안 여러 명이 참여할 수 있어요.", icon: "clock")
                            Button("초대 코드 만들기") { friends.roomInvite(room.id) }
                                .buttonStyle(RoomPress(primary: true)).keyboardShortcut(.defaultAction).padding(.top, 18)
                        }
                    }
                }
                .onChange(of: room.code) { copied = nil }
            }
            error
            closeRow
        }
    }

    private func activeCode(_ code: String, seconds: Int, room: StudyRoom) -> some View {
        VStack(alignment: .leading, spacing: 0) {
            HStack {
                Text("초대 코드")
                Spacer()
                Label(String(format: "%02d:%02d 남음", seconds / 60, seconds % 60), systemImage: "clock")
                    .monospacedDigit()
            }.font(.system(size: 12.5, weight: .medium)).foregroundStyle(Color.subtleInk)
                .padding(.top, 21)
            HStack {
                Text(InviteCode.display(code)).textSelection(.enabled)
                    .font(.system(size: 21, weight: .semibold, design: .monospaced)).kerning(0.45)
                Spacer()
                if room.ids.count < 10 {
                    Button {
                        guard let expiry = room.expiresAt, expiry > Date() else { return }
                        NSPasteboard.general.clearContents()
                        if NSPasteboard.general.setString(InviteCode.display(code), forType: .string) { copied = code }
                    } label: {
                        Label(copied == code ? "복사됨" : "복사", systemImage: copied == code ? "checkmark" : "doc.on.doc")
                            .font(.system(size: 13, weight: .medium)).foregroundStyle(Color.sideAccent).fixedSize()
                            .frame(height: 32).contentShape(Rectangle())
                    }.buttonStyle(.plain).accessibilityLabel("초대 코드 복사")
                }
            }.padding(.horizontal, 15).frame(height: 54)
                .background(Color.sideText.opacity(0.055), in: RoundedRectangle(cornerRadius: 12)).padding(.top, 7)
            HStack(spacing: 12) {
                Text(room.ids.count < 10 ? "30분간 여러 명이 참여해요." : "방 정원이 다 찼어요.")
                Spacer(minLength: 2)
                Button("코드 만료") { friends.roomRevoke(room.id) }.help("지금 코드로 더 이상 참여할 수 없게 해요.")
                if room.ids.count < 10 {
                    Button("새 코드 받기") { friends.roomInvite(room.id) }.foregroundStyle(Color.sideAccent)
                        .help("이전 코드를 만료시키고 새로 발급해요.")
                }
            }.buttonStyle(.plain).font(.system(size: 12.5)).foregroundStyle(Color.subtleInk).padding(.top, 11)
        }
    }

    private func manage(_ room: StudyRoom) -> some View {
        let isOwner = room.owner == friends.me
        return Group {
            title(room.name, people: true)
            if isOwner {
                Toggle("멤버 초대 허용", isOn: Binding(
                    get: { room.allowInvites },
                    set: { friends.roomPolicy(room.id, allow: $0) }
                )).toggleStyle(.switch).controlSize(.small).tint(Color.studyAccent)
                    .padding(.top, 18)
                    .help("끄면 방장만 초대할 수 있고, 다른 멤버가 만든 코드는 만료돼요.")
            }
            Divider().padding(.top, 16)
            ScrollView {
                VStack(alignment: .leading, spacing: 0) {
                    ForEach(room.ids.sorted { $0 == room.owner && $1 != room.owner }, id: \.self) { id in
                        let myself = id == friends.me
                        let label = myself ? friends.nickname : friends.members.first { $0.id == id }?.name ?? "멤버"
                        HStack(spacing: 8) {
                            Text(label).lineLimit(1).help(label)
                            if myself { Text("나").font(.system(size: 12)).foregroundStyle(Color.blueInk) }
                            if room.owner == id { Text("방장").font(.system(size: 12)).foregroundStyle(Color.subtleInk) }
                            Spacer()
                            if isOwner && !myself {
                                Button("내보내기") {
                                    confirmAction = Confirmation(
                                        title: label + "님을 이 방에서 내보낼까요?",
                                        detail: "이 방의 초대 코드가 모두 만료돼요. 다른 방과 개인 공부 기록은 그대로 남아요.",
                                        button: "내보내기"
                                    ) { friends.roomRemove(room.id, id: id) }
                                }
                                .buttonStyle(.plain).font(.system(size: 12.5)).foregroundStyle(Color.subtleInk)
                                .accessibilityLabel(label + "님을 방에서 내보내기")
                            }
                        }.frame(height: 39)
                        Divider()
                    }
                }
            }.frame(height: CGFloat(min(5, room.ids.count)) * 40).scrollBounceBehavior(.basedOnSize)
            error
            HStack(spacing: 9) {
                if !isOwner {
                    Button("방 나가기") {
                        confirmAction = Confirmation(
                            title: room.name + "에서 나갈까요?",
                            detail: "다른 방과 개인 공부 기록은 그대로 남아요.",
                            button: "나가기"
                        ) {
                            afterSuccess = .left
                            friends.leaveRoom(room.id)
                        }
                    }.buttonStyle(.plain).font(.system(size: 13)).foregroundStyle(Color.subtleInk)
                }
                Spacer()
                Button("닫기") { dismiss() }.buttonStyle(RoomPress()).keyboardShortcut(.cancelAction)
                if isOwner || room.allowInvites {
                    Button("멤버 초대") {
                        friends.clearRoomMessage()
                        page = .invite(room.id)
                    }.buttonStyle(RoomPress(primary: true))
                }
            }.padding(.top, 20)
        }
    }

    private var canRename: Bool { !name.isEmpty && name.unicodeScalars.count <= 20 && name != friends.nickname }
    private func saveName() {
        if canRename && !friends.busy { friends.rename(name) }
    }
    private var preferences: some View {
        Group {
            title("스터디방 설정", people: true)
            HStack(spacing: 10) {
                Text("내 닉네임").fontWeight(.medium)
                field("내 닉네임", hint: "멤버에게 보일 이름", text: $nickname, kind: .nickname)
                    .onSubmit(saveName)
                Button("저장", action: saveName).buttonStyle(RoomPress()).disabled(!canRename)
            }.padding(.top, 18)
            if name.unicodeScalars.count > 20 { note("닉네임은 20자까지 쓸 수 있어요.", icon: "info.circle") }
            error
            Divider().padding(.vertical, 16)
            if friends.members.isEmpty {
                Label("공부 시작 알림", systemImage: "bell").font(.system(size: 14, weight: .medium))
                note("함께 공부하는 멤버가 생기면 알림을 받을 사람을 고를 수 있어요.", icon: "info.circle")
            } else {
                MemberAlerts(friends: friends, alerts: friends.alerts)
            }
            closeRow
        }
    }
}

private struct MemberAlerts: View {
    @ObservedObject var friends: Friends
    @ObservedObject var alerts: StudyStartAlerts

    var body: some View {
        let members = friends.members.sorted {
            let order = $0.name.localizedStandardCompare($1.name)
            return order == .orderedSame ? $0.id < $1.id : order == .orderedAscending
        }
        VStack(alignment: .leading, spacing: 0) {
            HStack {
                Label("공부 시작 알림", systemImage: "bell").font(.system(size: 14, weight: .medium))
                Spacer()
                if alerts.requesting != nil {
                    ProgressView().controlSize(.small)
                    Text("Mac에서 알림 권한 확인 중").font(.callout)
                }
            }
            Text("내가 공부 중이 아닐 때만 알려요.").font(.system(size: 12.5)).foregroundStyle(Color.subtleInk)
                .padding(.top, 6).padding(.bottom, 9)
            ScrollView {
                LazyVStack(alignment: .leading, spacing: 0) {
                    ForEach(members) { peer in
                        HStack(spacing: 8) {
                            Text(peer.name).lineLimit(1).help(peer.name)
                            let names = friends.rooms.filter { $0.ids.contains(peer.id) }.map(\.name)
                            Text(names.joined(separator: " · ")).font(.system(size: 12)).foregroundStyle(Color.subtleInk)
                                .lineLimit(1).help(names.joined(separator: " · ")).layoutPriority(-1)
                            Spacer()
                            Toggle(peer.name + " 공부 시작 알림", isOn: Binding(
                                get: { alerts.enabled.contains(peer.id) },
                                set: { value in Task { await alerts.set(value, for: peer.id) } }
                            ))
                            .labelsHidden().toggleStyle(.switch).controlSize(.small).tint(Color.live)
                            .disabled(alerts.requesting != nil)
                            .help("같은 멤버의 공부 시작은 1시간에 한 번까지 알려요.")
                        }.frame(height: 36)
                    }
                }
            }.frame(height: CGFloat(min(members.count, 5)) * 36).scrollBounceBehavior(.basedOnSize)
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

private struct RoomPress: ButtonStyle {
    var primary = false
    @Environment(\.isEnabled) private var enabled
    func makeBody(configuration: Configuration) -> some View {
        configuration.label
            .font(.system(size: 13.5, weight: primary ? .semibold : .medium))
            .padding(.horizontal, primary ? 18 : 14).frame(height: 35)
            .foregroundStyle(primary ? Color.paper : Color.secondaryInk)
            .background(primary ? Color.ink : Color.sideText.opacity(0.055), in: Capsule())
            .opacity(!enabled ? 0.38 : (configuration.isPressed ? 0.68 : 1))
            .contentShape(Capsule())
    }
}
