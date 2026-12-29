import SwiftUI

/// Shared by the sidebar and the menu bar. Switching periods never sends a request.
struct FriendBoard: View {
    @ObservedObject var model: AppModel
    @ObservedObject var friends: Friends
    let compact: Bool
    var settings: ((RoomPage) -> Void)? = nil
    @State private var menuRoomID: String?
    @State private var showingRooms = false
    @State private var hoveringRoom = false
    @Environment(\.accessibilityReduceMotion) private var reduceMotion

    private var popup: Bool { settings == nil }
    private var padding: CGFloat { popup ? 0 : (compact ? 8 : 13) }
    private var gutter: CGFloat { compact ? 8 : 7 }
    private var rowHeight: CGFloat { compact ? 46 : 52 }
    // The menu bar always counts unique peers. Its local room filter
    // must never change the room selected in the main window.
    private var current: StudyRoom? {
        popup ? friends.rooms.first { $0.id == menuRoomID } : friends.selectedRoom
    }

    private var heading: some View {
        let name = current?.name ?? "전체 멤버"
        return Button { showingRooms.toggle() } label: {
            HStack(spacing:5) {
                Text(name).lineLimit(1).truncationMode(.tail)
                    .font(.system(size:compact ? 12.5:13, weight:.semibold))
                Image(systemName:"chevron.down").font(.system(size:9,weight:.semibold))
                    .rotationEffect(.degrees(showingRooms ? 180 : 0))
            }
            .foregroundStyle(showingRooms || hoveringRoom ? Color.sideText : .sideMuted)
            .padding(6)
            .background(Color.sideSelected.opacity(hoveringRoom || showingRooms ? 0.82:0), in:RoundedRectangle(cornerRadius:7))
            .padding(.leading,-6).contentShape(Rectangle())
        }
        .buttonStyle(.plain)
        .help(popup ? "스터디방별 순위 보기" : "방 전환, 만들기 또는 코드로 참여")
        .accessibilityLabel("스터디방 전환, " + name)
        .onHover { hoveringRoom = $0 }
        .popover(isPresented:$showingRooms, arrowEdge:.bottom) {
            RoomPicker(friends:friends, selected:current, popup:popup, select:{ room in
                showingRooms = false
                if popup { menuRoomID = room?.id }
                else if let room { friends.selectRoom(room.id) }
            }, open:{ page in
                showingRooms = false
                settings?(page)
            })
        }
    }

    var body: some View {
        let rows = StudyRank.list(model.rankPeriod, me:model.rankingSelf, friends:friends.members(in:current))
        if friends.rooms.isEmpty {
            if let settings {
                VStack(alignment:.leading,spacing:2) {
                    Text("스터디방")
                        .font(.system(size:compact ? 12.5:13,weight:.semibold)).foregroundStyle(Color.sideMuted)
                        .padding(.leading,9).frame(height:29)
                    RoomOption(title:"방 만들기",icon:"plus") { settings(.create) }
                    RoomOption(title:"초대 코드로 참여",icon:"arrow.right.circle") { settings(.join) }
                    if let message = friends.message {
                        Text(message).font(.callout).foregroundStyle(Color.sideMuted).padding(.horizontal,9)
                    }
                }.padding(.horizontal,padding)
            }
        } else {
            if popup { Divider() }
            VStack(alignment:.leading,spacing:0) {
                HStack(spacing:0) {
                    heading
                    Spacer(minLength:6)
                    if popup {
                        RankSwitch(period:$model.rankPeriod).frame(width:142).fixedSize(horizontal:true,vertical:false)
                    } else if let settings, let room = current, room.owner == friends.me || room.allowInvites {
                        Button { settings(.invite(room.id)) } label: {
                            AddFriendSymbol()
                                .frame(width:16, height:16)
                                .frame(width:28,height:28).contentShape(Rectangle())
                        }
                        .buttonStyle(.plain).padding(.trailing,-5)
                        .accessibilityLabel("멤버 초대").help("초대 코드 보기")
                    }
                }
                .foregroundStyle(Color.sideMuted)
                .padding(.horizontal,popup ? 0 : gutter)
                .frame(height:popup || compact ? 28 : 31)

                if !popup && !rows.isEmpty {
                    RankSwitch(period:$model.rankPeriod)
                        .padding(.horizontal,gutter)
                        .padding(.top,compact ? 2 : 5)
                }
                if rows.isEmpty {
                    if let room = current, let settings, room.owner == friends.me || room.allowInvites {
                        RoomOption(title:"초대 코드 보기", icon:"link") { settings(.invite(room.id)) }
                    } else {
                        Text("아직 다른 멤버가 없어요.").font(.callout).foregroundStyle(Color.sideMuted)
                            .frame(height:30)
                    }
                }

                ScrollView {
                    LazyVStack(spacing:0) {
                        if !popup, let message = friends.message {
                            Text(message).font(.callout).foregroundStyle(Color.sideMuted)
                                .fixedSize(horizontal:false,vertical:true)
                                .padding(.horizontal,gutter).padding(.bottom,6)
                        }
                        ForEach(rows) { row in
                            RankLine(row:row, period:model.rankPeriod, compact:compact,
                                     tier:row.sharedTier,
                                     rowHeight:rowHeight, gutter:gutter)
                        }
                    }
                    .frame(maxWidth:.infinity,alignment:.leading)
                    .animation(reduceMotion ? nil : .smooth(duration:0.32),value:rows.map(\.id))
                }
                .scrollBounceBehavior(.basedOnSize)
                .frame(height:popup || rows.isEmpty ? CGFloat(min(rows.count,5))*rowHeight : nil)
                // Resolve the row's anchor outside the scroller so the detail can extend
                // past the narrow rail without shifting or clipping adjacent ranks.
                .overlayPreferenceValue(FriendPeek.self) { peek in
                    GeometryReader { proxy in
                        if let peek {
                            let bounds = proxy[peek.bounds]
                            if proxy.size.height > 0, (0...proxy.size.height).contains(bounds.midY) {
                                let overhang = (54 - rowHeight) / 2
                                FriendTierRow(row:peek.row, tier:peek.tier, focused:peek.focused)
                                    .offset(x: popup ? 0 : 9 - padding,
                                            y: max(-overhang, min(bounds.midY - 27, proxy.size.height - 54 + overhang)))
                                    .id(peek.row.id)
                                    .transition(reduceMotion ? .identity : .opacity.combined(with: .offset(x: -4)))
                            }
                        }
                    }
                    .animation(reduceMotion ? nil : .easeOut(duration: 0.17), value: peek?.row.id)
                    .allowsHitTesting(false)
                    .accessibilityHidden(true)
                }
                .padding(.top,8)
            }
            .padding(.horizontal,padding)
        }
    }
}

private struct AddFriendSymbol: View {
    var body: some View {
        Canvas { context, size in
            context.scaleBy(x: size.width / 24, y: size.height / 24)
            var path = Path()
            path.addEllipse(in: CGRect(x: 6.4, y: 3.6, width: 7.2, height: 7.2))
            path.move(to: CGPoint(x: 3, y: 19))
            path.addCurve(to: CGPoint(x: 10, y: 12.8),
                          control1: CGPoint(x: 3.3, y: 14.3), control2: CGPoint(x: 6.3, y: 12.8))
            path.addQuadCurve(to: CGPoint(x: 14.7, y: 14), control: CGPoint(x: 12.9, y: 12.8))
            path.move(to: CGPoint(x: 16, y: 17.5))
            path.addLine(to: CGPoint(x: 22, y: 17.5))
            path.move(to: CGPoint(x: 19, y: 14.5))
            path.addLine(to: CGPoint(x: 19, y: 20.5))
            context.stroke(path, with: .foreground, style: StrokeStyle(lineWidth: 1.7, lineCap: .round))
        }
    }
}

private struct RankSwitch: View {
    @Binding var period: RankPeriod
    @Namespace private var highlight
    @Environment(\.accessibilityReduceMotion) private var reduceMotion

    var body: some View {
        HStack(spacing:0) {
            ForEach(RankPeriod.allCases) { value in
                let selected = value == period
                Button {
                    period = value
                } label: {
                    Text(value.rawValue)
                        .font(.system(size:12,weight:selected ? .semibold : .medium))
                        .foregroundStyle(selected ? Color.sideText : Color.sideMuted)
                        .frame(maxWidth:.infinity,minHeight:24)
                        .contentShape(Rectangle())
                        .background {
                            if selected {
                                RoundedRectangle(cornerRadius:6,style:.continuous)
                                    .fill(Color.meter(0xffffff,0x404047))
                                    .shadow(color:.black.opacity(0.09),radius:1.3,y:0.7)
                                    .matchedGeometryEffect(id:"active",in:highlight)
                            }
                        }
                }
                .buttonStyle(.plain)
                .accessibilityLabel(value.rawValue + " 공부 순위")
                .accessibilityAddTraits(selected ? .isSelected : [])
                .help(value == .week ? "월요일 새벽 5시부터 합산한 순위" : "새벽 5시부터 합산한 순위")
            }
        }
        .animation(reduceMotion ? nil : .easeInOut(duration:0.18),value:period)
        .padding(2)
        .background(Color.meter(0xe9e9ed,0x28282e),in:RoundedRectangle(cornerRadius:8,style:.continuous))
    }
}

private extension StudyRank {
    var displayName: String { isMe && person.name.isEmpty ? "나" : person.name }

    // Earlier clients share daily/weekly totals, not lifetime points.
    var sharedTier: StudyTier? {
        guard person.state != "private", let units = person.tierUnits else { return nil }
        return StudyTier(units: units)
    }
}

private struct FriendPeek: PreferenceKey {
    struct Detail {
        let bounds: Anchor<CGRect>
        let row: StudyRank
        let tier: StudyTier
        let focused: Bool
    }

    static var defaultValue: Detail? { nil }
    static func reduce(value: inout Detail?, nextValue: () -> Detail?) {
        guard let next = nextValue() else { return }
        if value == nil || !next.focused { value = next }
    }
}

private struct FriendTierRow: View {
    let row: StudyRank
    let tier: StudyTier
    let focused: Bool
    @Environment(\.colorScheme) private var scheme
    @Environment(\.accessibilityReduceMotion) private var reduceMotion

    private var width: CGFloat {
        // Keep the English tier and a long measured run on a single line.
        let standard: CGFloat = tier.index == 6 ? 255 : 246
        guard row.person.studying, let minutes = row.person.runMinutes else { return standard }
        let extra = max(0, String(minutes).count - 2) * 7 + (tier.index == 6 ? 11 : 0)
        return min(280, standard + CGFloat(extra))
    }

    var body: some View {
        let shape = RoundedRectangle(cornerRadius:12, style:.continuous)
        HStack(spacing:9) {
            TierCrest(index:tier.index, size:36)
            VStack(alignment:.leading, spacing:1.5) {
                Text(row.displayName)
                    .font(.system(size:14, weight:.semibold))
                    .foregroundStyle(Color.sideText)
                Text(tier.name)
                    .font(.system(size:11.75, weight:.medium))
                    .foregroundStyle(Color.sideMuted)
                    .minimumScaleFactor(0.84)
                Capsule()
                    .fill(Color.meter(0xdbdce3,0x3e4048))
                    .overlay(alignment:.leading) {
                        GeometryReader { track in
                            Capsule().fill(Color.studyAccent)
                                .frame(width:track.size.width * tier.progress)
                                .animation(reduceMotion ? nil : .easeOut(duration:0.22), value:tier.progress)
                        }
                    }
                    .frame(maxWidth:tier.index == 6 ? 93 : 76)
                    .frame(height:2)
                    .padding(.top,2.5)
            }
            .frame(maxWidth:.infinity, alignment:.leading)
            VStack(alignment:.trailing, spacing:3) {
                RankDuration(row:row, compact:false)
                RankState(row:row, compact:true, showRun:true, expanded:true)
            }
            .fixedSize()
        }
        .lineLimit(1)
        .padding(.leading,10).padding(.trailing,11)
        .frame(minWidth:width, maxWidth:280, minHeight:54, maxHeight:54)
        .background(shape.fill(Color.meter(0xffffff,0x2e3034))
            .shadow(color:.black.opacity(scheme == .dark ? 0.20 : 0.08), radius:8, y:4))
        .overlay(shape.stroke(focused ? Color.studyAccent : Color.primary.opacity(0.06),
                              lineWidth:focused ? 2 : 1))
    }
}

private struct RankLine: View {
    let row: StudyRank
    let period: RankPeriod
    let compact: Bool
    let tier: StudyTier?
    @Environment(\.accessibilityReduceMotion) private var reduceMotion

    let rowHeight: CGFloat
    let gutter: CGFloat
    @State private var hovered = false
    @State private var showDetails = false
    @FocusState private var focused: Bool

    private var name: String { row.displayName }
    private var time: String { row.minutes.map(Summary.durationText) ?? "—" }
    private var hint: String {
        if row.person.state == "private" { return "공부 시간이 비공개예요." }
        if row.minutes == nil {
            if row.isMe { return "공부 기록을 확인하고 있어요." }
            return "아직 이번 주 공부 시간이 공유되지 않았어요."
        }
        if row.isMe { return "내 " + period.rawValue + " 공부 시간" }
        return row.person.updatedAt.map { "마지막 갱신 " + $0.formatted(date:.abbreviated,time:.shortened) } ?? ""
    }
    private var rankText: String {
        guard let rank = row.rank else { return "순위 없음" }
        return String(rank) + "위"
    }

    private var expanded: Bool {
        #if PREVIEW
        if ProcessInfo.processInfo.environment["STUDYMETER_PREVIEW_FRIEND"] == row.person.id { return true }
        #endif
        return showDetails || focused
    }

    private var content: some View {
        HStack(alignment: .firstTextBaseline, spacing: compact ? 14 : 18) {
            Text(row.rank.map(String.init) ?? "")
                .font(.system(size: compact ? 12 : 12.5, weight: row.isMe ? .semibold : .medium, design: .rounded))
                .foregroundStyle(row.isMe ? Color.sideAccent : Color.sideMuted)
                .monospacedDigit().frame(minWidth: compact ? 16 : 17, alignment: .center)
                .contentTransition(reduceMotion ? .identity : .numericText())
            VStack(alignment: .leading, spacing: 1) {
                HStack(alignment: .firstTextBaseline, spacing: 4) {
                    Text(name)
                        .font(.system(size: compact ? 13 : 14, weight: row.isMe ? .semibold : .medium))
                        .foregroundStyle(row.person.state == "offline" ? Color.sideMuted : Color.sideText)
                        .lineLimit(1).truncationMode(.tail)
                    if row.isMe && name != "나" {
                        Text("나").font(.system(size: 11.5, weight: .medium))
                            .foregroundStyle(Color.sideAccent).fixedSize()
                    }
                    Spacer(minLength: 0)
                    RankDuration(row:row, compact:compact)
                }
                RankState(row:row, compact:compact, showRun:expanded && tier == nil)
            }
        }
        .padding(.leading, 8).padding(.trailing, gutter + (compact ? 0 : 2))
        .frame(maxWidth: .infinity, minHeight: rowHeight, maxHeight: rowHeight)
        .background {
            if hovered && (row.person.studying || tier != nil) {
                RoundedRectangle(cornerRadius: 8, style: .continuous)
                    .fill(Color.sideText.opacity(0.035))
            }
        }
        .contentShape(Rectangle())
    }

    private var spokenTier: String {
        guard let tier else { return "" }
        return ", \(tier.name), 진행률 \(tier.percent)%"
    }

    var body: some View {
        content
        .onHover { inside in
            hovered = inside
            if !inside { showDetails = false }
        }
        .onDisappear { hovered = false; showDetails = false }
        .task(id: hovered) { @MainActor in
            showDetails = false
            guard hovered else { return }
            // Don't flash every crest when the pointer crosses a series of rows.
            do { try await Task.sleep(for: .milliseconds(200)) } catch { return }
            showDetails = true
        }
        .focusable(tier != nil || row.person.studying, interactions: .activate)
        .focused($focused)
        .anchorPreference(key: FriendPeek.self, value:.bounds) { bounds in
            guard expanded, let tier else { return nil }
            return FriendPeek.Detail(bounds:bounds, row:row, tier:tier, focused:focused)
        }
        .help(tier != nil || row.person.studying ? "" : name + "\n" + hint)
        .accessibilityElement(children: .ignore)
        .accessibilityLabel((row.isMe ? "내 순위, " : "") + name + ", " + rankText)
        .accessibilityValue(period.rawValue + " " + (row.minutes == nil ? "시간 미공유" : time)
                            + ", " + row.person.rankStatus(showRun: true) + spokenTier)
        .accessibilityHint(hint)
    }
}

private struct RankDuration: View {
    let row: StudyRank
    let compact: Bool
    private var durationColor: Color {
        if row.isMe { return .sideAccent }
        return row.person.state == "offline" || row.minutes == nil ? .sideMuted : .sideText
    }

    // Keep the digits aligned on the right and reserve space for the time before truncating names.
    var body: some View {
        HStack(alignment: .firstTextBaseline, spacing: 1.5) {
            if let minutes = row.minutes {
                if minutes >= 60 {
                    Text(String(minutes / 60))
                    Text("시간").padding(.trailing, minutes % 60 == 0 ? 0 : 2).font(unitFont).foregroundStyle(unitColor)
                }
                if minutes < 60 || minutes % 60 != 0 {
                    Text(minutes >= 60 ? String(format: "%02d", minutes % 60) : String(minutes))
                    Text("분").font(unitFont).foregroundStyle(unitColor)
                }
            } else {
                Text("—")
            }
        }
        .font(.system(size: compact ? 13 : 14, weight: .semibold, design: .rounded))
        .monospacedDigit().foregroundStyle(durationColor).fixedSize()
    }

    private var unitColor: Color {
        row.isMe || row.person.state == "offline" ? durationColor : .sideIcon
    }

    private var unitFont: Font { .system(size: compact ? 10.5 : 11.5, weight: .medium) }

}

private struct RankState: View {
    let row: StudyRank
    let compact: Bool
    let showRun: Bool
    var expanded = false
    @Environment(\.accessibilityReduceMotion) private var reduceMotion

    var body: some View {
        let studying = row.person.studying
        let label = row.person.rankStatus(showRun: showRun)
        return HStack(spacing: 4) {
            if studying { WritingPencil(alternate: row.isMe, expanded:expanded) }
            Text(label)
                .monospacedDigit().lineLimit(1)
                .contentTransition(.opacity)
                .animation(reduceMotion ? nil : .easeOut(duration: 0.14), value: label)
        }
        .font(.system(size: compact ? 11.5 : 12, weight: .medium))
        .foregroundStyle(studying ? Color.forestInk : Color.sideMuted)
        .frame(height: 16, alignment: .leading)
    }

}

private extension Color {
    static let forestInk = meter(0x137356, 0x60dbac)
}

/// The nib traces a short line, lifts and returns. One cycle takes 3.6 seconds.
/// Only the visible symbol animates; it never drives a refresh of the board or model.
struct WritingPencil: View {
    let alternate: Bool
    var expanded = false
    @Environment(\.accessibilityReduceMotion) private var reduceMotion
    @State private var visible = false

    var body: some View {
        Group {
            if reduceMotion || (!visible && !expanded) {
                drawing(0.44)
            } else {
                TimelineView(.animation(minimumInterval: 1.0 / 24)) { tick in
                    let seconds = tick.date.timeIntervalSinceReferenceDate + (alternate ? 1.5 : 0)
                    drawing(seconds.truncatingRemainder(dividingBy: 3.6) / 3.6)
                }
            }
        }
        .frame(width: 16, height: 15)
        .onScrollVisibilityChange(threshold: 0.01) { visible = $0 }
        .accessibilityHidden(true)
    }

    static let pencil = Path { p in
        p.move(to: CGPoint(x: 2, y: 11.5))
        p.addLine(to: CGPoint(x: 2.65, y: 8.5))
        p.addLine(to: CGPoint(x: 9.25, y: 1.9))
        p.addQuadCurve(to: CGPoint(x: 11.4, y: 2.15), control: CGPoint(x: 10.25, y: 0.9))
        p.addQuadCurve(to: CGPoint(x: 11.4, y: 4.05), control: CGPoint(x: 12.35, y: 3.1))
        p.addLine(to: CGPoint(x: 4.8, y: 10.65))
        p.closeSubpath()
        p.move(to: CGPoint(x: 7.8, y: 3.4))
        p.addLine(to: CGPoint(x: 9.9, y: 5.5))
    }

    private func drawing(_ phase: Double) -> some View {
        Canvas { context, size in
            let progress = min(1, max(0, (phase - 0.08) / 0.52))
            let reset = min(1, max(0, (phase - 0.72) / 0.16))
            let x = 6 * progress * (1 - reset)
            let y = phase < 0.60 ? -1.2 * pow(sin(.pi * 3 * progress), 2)
                                 : -1.1 * sin(.pi * (phase - 0.60) / 0.40)
            let pen = GraphicsContext.Shading.foreground
            let stroke = StrokeStyle(lineWidth: 1.45, lineCap: .round, lineJoin: .round)
            context.scaleBy(x: size.width / 18, y: size.height / 16)
            func underline(_ end: Double) -> Path {
                Path { p in
                    p.move(to: CGPoint(x: 1.5, y: 14))
                    p.addLine(to: CGPoint(x: end, y: 14))
                }
            }
            context.opacity = 0.25
            context.stroke(underline(16.5), with: pen, style: stroke)
            context.opacity = 1
            context.stroke(underline(2.5 + x), with: pen, style: stroke)
            context.translateBy(x: x + 2, y: y + 11.5)
            context.rotate(by: .degrees(-4 * sin(progress * 6 * .pi)))
            context.translateBy(x: -2, y: -11.5)
            context.stroke(Self.pencil, with: pen, style: stroke)
        }
    }
}
