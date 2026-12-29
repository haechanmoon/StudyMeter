import SwiftUI

@MainActor
final class TierPresentation: ObservableObject {
    enum Mode { case closed, hovering, pinned, history }
    @Published private(set) var mode: Mode = .closed
    private var delay: Task<Void, Never>?
    var pinned: Bool { mode == .pinned || mode == .history }

    func show(_ next: Mode) {
        delay?.cancel()
        mode = next
    }
    func hover(_ inside: Bool) {
        delay?.cancel()
        guard !pinned else { return }
        delay = Task { [weak self] in
            do { try await Task.sleep(for: .milliseconds(inside ? 200 : 155)) }
            catch { return }
            guard let self, !self.pinned else { return }
            self.mode = inside ? .hovering : .closed
        }
    }
}

private struct TierTrack: View {
    let tier: StudyTier
    let height: CGFloat
    @Environment(\.accessibilityReduceMotion) private var reduceMotion

    var body: some View {
        GeometryReader { area in
            Capsule().fill(Color.meter(0xdbdce3, 0x3e4048))
                .overlay(alignment: .leading) {
                    Capsule().fill(Color.studyAccent)
                        .frame(width: area.size.width * tier.progress)
                        .animation(reduceMotion ? nil : .easeOut(duration: 0.38), value: tier.units)
                        .id(tier.name)
                }
        }
        .frame(height: height)
        .accessibilityHidden(true)
    }
}

private extension Friends {
    // A local display name must never set the network nickname.
    var localProfileName: String {
        nickname.isEmpty ? (UserDefaults.standard.string(forKey: "localProfileName") ?? "나") : nickname
    }
}

struct TierProfileButton: View {
    @ObservedObject var model: AppModel
    @ObservedObject var friends: Friends
    @ObservedObject var panel: TierPresentation
    let collapsed: Bool
    @Environment(\.accessibilityReduceMotion) private var reduceMotion
    @State private var highlighted = false
    @State private var pulse: Task<Void, Never>?

    var body: some View {
        let tier = model.studyTier
        let ready = model.tierLedger.complete
        let label = ready ? tier.name : (model.historyReady ? "기록 확인 필요" : "계산 중…")
        Button { panel.show(panel.pinned ? .closed : .pinned) } label: {
            HStack(spacing: 8) {
                if ready {
                    TierCrest(index: tier.index, size: collapsed ? 32 : 38)
                        .scaleEffect(highlighted && !reduceMotion ? 1.12 : 1)
                        .animation(.easeInOut(duration: 0.3), value: highlighted)
                } else {
                    Image(systemName: "shield").foregroundStyle(Color.sideMuted).frame(width: 34)
                }
                VStack(alignment: .leading, spacing: 3) {
                    if !collapsed {
                        Text(friends.localProfileName)
                            .font(.system(size: 14, weight: .semibold))
                            .foregroundStyle(Color.sideText)
                            .lineLimit(1)
                    }
                    Text(label)
                        .font(.system(size: 12.25, weight: .medium))
                        .lineLimit(1).minimumScaleFactor(0.76).allowsTightening(true)
                        .foregroundStyle(highlighted ? Color.sideAccent : Color.sideMuted)
                        .contentTransition(reduceMotion ? .identity : .numericText())
                        .animation(reduceMotion ? nil : .easeInOut(duration: 0.3), value: label)
                    if ready {
                        TierTrack(tier: tier, height: 3)
                            .frame(maxWidth: 104).padding(.top, 2)
                    }
                }
                .frame(maxWidth: .infinity, alignment: .leading)
            }
            .padding(.horizontal, 4)
            .frame(height: collapsed ? 38 : 62)
            .contentShape(Rectangle())
        }
        .buttonStyle(.plain)
        .onHover { panel.hover($0) }
        .accessibilityLabel("내 티어, \(label)")
        .accessibilityValue(ready ? "\(tier.goal), \(tier.percent)%" : "")
        .onChange(of: model.tierLedger) { old, new in
            guard old.complete, new.complete, new.tier.units > old.tier.units,
                  new.tier.name != old.tier.name else { return }
            pulse?.cancel()
            highlighted = true
            pulse = Task { @MainActor in
                do { try await Task.sleep(for: .seconds(1.15)) } catch { return }
                highlighted = false
            }
        }
    }
}

struct TierProfileLayer: View {
    @ObservedObject var model: AppModel
    @ObservedObject var friends: Friends
    @ObservedObject var panel: TierPresentation
    let collapsed: Bool
    let openStreak: () -> Void
    @Environment(\.accessibilityReduceMotion) private var reduceMotion

    var body: some View {
        ZStack(alignment: collapsed ? .topTrailing : .bottomLeading) {
            if panel.pinned {
                Color.clear.contentShape(Rectangle()).onTapGesture { panel.show(.closed) }
            } else {
                Color.clear.allowsHitTesting(false)
            }
            if panel.mode != .closed {
                Group {
                    if panel.mode == .history {
                        history
                    } else {
                        detail
                    }
                }
                .padding(14)
                .frame(width: panel.mode == .history ? 247 : 212, alignment: .leading)
                .background {
                    RoundedRectangle(cornerRadius: 15, style: .continuous)
                        .fill(Color.meter(0xffffff, 0x2d2e32))
                        .shadow(color: .black.opacity(0.12), radius: 12, y: 5)
                }
                .overlay {
                    RoundedRectangle(cornerRadius: 15, style: .continuous)
                        .strokeBorder(Color.meter(0xddddE2, 0x42434a), lineWidth: 0.7)
                        .allowsHitTesting(false)
                }
                .foregroundStyle(Color.ink)
                .buttonStyle(.plain)
                .contentShape(Rectangle())
                .onHover { panel.hover($0) }
                .padding(.bottom, collapsed ? 0 : 72)
                .padding(.top, collapsed ? 42 : 0)
                .padding(.horizontal, 9)
                .transition(.opacity)
            }
        }
        .animation(reduceMotion ? nil : .easeOut(duration: 0.15), value: panel.mode != .closed)
    }

    private var closeButton: some View {
        Button { panel.show(.closed) } label: {
            Image(systemName: "xmark").font(.system(size: 11, weight: .medium))
                .foregroundStyle(Color.subtleInk).frame(width: 22, height: 22)
                .contentShape(Rectangle())
        }
        .accessibilityLabel("닫기").keyboardShortcut(.cancelAction)
        .padding(.trailing, -6).padding(.top, -5)
    }

    private var detail: some View {
        let tier = model.studyTier
        return VStack(alignment: .leading, spacing: 0) {
            if model.tierLedger.complete {
                HStack(alignment: .top, spacing: 7) {
                    TierCrest(index: tier.index, size: 42)
                    VStack(alignment: .leading, spacing: 5) {
                        Text(friends.localProfileName)
                            .foregroundStyle(Color.subtleInk).font(.system(size: 12))
                        Text(tier.name).font(.system(size: 14, weight: .semibold))
                            .minimumScaleFactor(0.8)
                    }
                    .lineLimit(1).padding(.top, 3).frame(maxWidth: .infinity, alignment: .leading)
                    closeButton
                }
                HStack(spacing: 3) {
                    Text(tier.goal).fontWeight(.medium).minimumScaleFactor(0.85)
                    Spacer(minLength: 0)
                    Text("\(tier.percent)%").foregroundStyle(Color.subtleInk).fixedSize()
                }
                .font(.system(size: 12)).monospacedDigit().lineLimit(1)
                .padding(.top, 15).padding(.bottom, 8)
                TierTrack(tier: tier, height: 5)
                Divider().padding(.top, 17).padding(.bottom, 6)
                Button {
                    panel.show(.closed)
                    openStreak()
                } label: {
                    row("flame", "연속 학습", "\(model.streak)일")
                }
                .help("일별 기록 보기")
                Button { panel.show(.history) } label: {
                    row("medal", "승격 기록", nil)
                }
                .padding(.bottom, -5)
            } else {
                HStack(alignment: .top) {
                    Text(model.historyReady ? "공부 기록을 모두 읽지 못했어요." : "기록을 확인하고 있어요.")
                        .font(.callout).fixedSize(horizontal: false, vertical: true)
                    Spacer()
                    closeButton
                }
            }
        }
    }

    private func row(_ icon: String, _ label: String, _ value: String?) -> some View {
        HStack(spacing: 7) {
            Image(systemName: icon).frame(width: 16).accessibilityHidden(true)
            Text(label)
            Spacer()
            if let value { Text(value).fontWeight(.semibold).monospacedDigit() }
            else { Image(systemName: "chevron.right").font(.system(size: 10, weight: .semibold)) }
        }
        .font(.system(size: 13)).foregroundStyle(Color.secondaryInk)
        .frame(height: 30).contentShape(Rectangle())
    }

    private var history: some View {
        VStack(alignment: .leading, spacing: 12) {
            HStack {
                Button { panel.show(.pinned) } label: {
                    Label("승격 기록", systemImage: "chevron.left")
                        .font(.system(size: 14, weight: .semibold))
                }.accessibilityLabel("내 티어로 돌아가기")
                Spacer()
                closeButton
            }
            Divider()
            if model.tierLedger.promotions.isEmpty {
                Text(model.tierLedger.importedGrade == nil ? "Silver로 승격하면 첫 기록이 남아요." : "이전 티어를 이어받았어요. 다음 승격부터 기록이 남아요.")
                    .font(.system(size: 12.5)).foregroundStyle(Color.subtleInk)
                    .fixedSize(horizontal: false, vertical: true)
                    .padding(.vertical, 7)
            } else {
                ForEach(model.tierLedger.promotions.reversed()) { item in
                    Button {
                        panel.show(.closed)
                        model.celebration = item
                    } label: {
                        HStack(spacing: 9) {
                            TierCrest(index: item.index, size: 34)
                            VStack(alignment: .leading, spacing: 3) {
                                Text(item.name).font(.system(size: 13, weight: .semibold))
                                Text(item.day.replacingOccurrences(of: "-", with: ". "))
                                    .font(.system(size: 11.5)).monospacedDigit().foregroundStyle(Color.subtleInk)
                            }
                            Spacer()
                            Image(systemName: "play.circle").font(.system(size: 16))
                                .foregroundStyle(Color.sideMuted)
                        }
                        .contentShape(Rectangle())
                    }
                    .help("승격 다시 보기")
                    .accessibilityLabel("\(item.day), \(item.name) 승격 다시 보기")
                }
            }
        }
    }
}
