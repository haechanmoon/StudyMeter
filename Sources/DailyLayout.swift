import SwiftUI

/// Keep the dial and the first six activities above the entire 05:00–05:00 chart.
struct DailyLayout {
    let compact: Bool
    let rail: CGFloat
    let bodyWidth: CGFloat
    let inset: CGFloat
    let summaryHeight: CGFloat
    let plotHeight: CGFloat
    var radius: CGFloat { min(dialWidth * 0.327, summaryHeight * (compact ? 0.35 : 0.34)).rounded() }
    var dialWidth: CGFloat { (bodyWidth * 0.528).rounded() }
    var dialY: CGFloat { (summaryHeight * 0.433).rounded() }
    var controlY: CGFloat { summaryHeight - (compact ? 29 : 48) }
    // Anchor the heading to the dial, independent of the number of visible rows.
    var activityTop: CGFloat { min(compact ? 28 : 48, dialY - radius + (compact ? 0 : 8)) }

    init(_ size: CGSize, showingSidebar: Bool, showingScreenNotice: Bool = false, additionalNotice: Bool = false) {
        let width = max(size.width, 820)
        let height = max(size.height, 540) - (showingSidebar ? 0 : 40)
        rail = showingSidebar ? min(223, 188 + (width - 820) * 0.15).rounded() : 0
        bodyWidth = min(1080, width - rail)
        compact = bodyWidth < 733 || height < 676
        inset = compact ? 26 : 34
        let available = height - (compact ? 56 : 65) - (showingScreenNotice ? 46 : 0) - (additionalNotice ? 46 : 0)
        summaryHeight = min(494, max(compact ? 274 : 364, (available * 0.60).rounded()))
        plotHeight = min(190, max(54, available - summaryHeight - (compact ? 113 : 146)))
    }
}

extension View {
    /// The same hairline surrounds charts, lists and comparison tables in both appearances.
    func meterOutline(compact: Bool) -> some View {
        overlay {
            RoundedRectangle(cornerRadius: compact ? 12 : 15, style: .continuous)
                .strokeBorder(Color.meter(0xdfdfe1, 0x3b3c40), lineWidth: 1)
                .allowsHitTesting(false)
                .accessibilityHidden(true)
        }
    }
}

struct StudyDurationLabel: View {
    let minutes: Int
    let size: CGFloat
    @Environment(\.accessibilityReduceMotion) private var reduceMotion

    var body: some View {
        HStack(alignment: .firstTextBaseline, spacing: size * 0.1) {
            if minutes >= 60 {
                Text(String(minutes / 60))
                unit("시간").padding(.trailing, size * 0.13)
            }
            Text(String(minutes % 60))
            unit("분")
        }
        .lineLimit(1).minimumScaleFactor(0.78)
        .font(.system(size: size, weight: .semibold, design: .rounded)).monospacedDigit()
        .foregroundStyle(Color.ink)
        .contentTransition(reduceMotion ? .identity : .numericText())
        .animation(reduceMotion ? nil : .easeOut(duration: 0.22), value: minutes)
        .accessibilityElement(children: .ignore)
        .accessibilityLabel(Summary.durationText(minutes))
    }

    private func unit(_ name: String) -> some View {
        Text(name).font(.system(size: size * 0.41, weight: .medium)).foregroundStyle(Color.secondaryInk)
    }
}
