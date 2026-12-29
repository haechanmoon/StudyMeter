import SwiftUI

/// Share the window's available space between the dial, activity list and hourly plot.
/// Never shrink the controls below the compact 820 × 540 layout.
struct DailyLayout {
    let compact: Bool
    let rail: CGFloat
    let bodyWidth: CGFloat
    let inset: CGFloat
    let summaryHeight: CGFloat
    let plotHeight: CGFloat
    var radius: CGFloat { min(dialWidth * 0.36, summaryHeight * (compact ? 0.36 : 0.366)).rounded() }
    var dialWidth: CGFloat { (bodyWidth * 0.58).rounded() }
    var dialY: CGFloat { summaryHeight * (compact ? 0.455 : 0.447) }
    var controlY: CGFloat { summaryHeight - (compact ? 44 : 60) }

    init(_ size: CGSize, showingSidebar: Bool) {
        let width = max(size.width, 820)
        let height = max(size.height, 540) - (showingSidebar ? 0 : 40)
        rail = showingSidebar ? min(223, 188 + (width - 820) * 0.15).rounded() : 0
        bodyWidth = min(1080, width - rail)
        compact = bodyWidth < 733 || height < 676
        inset = compact ? 25 : 32
        let area = height - (compact ? 51 : 65)
        summaryHeight = min(494, max(296, (area * 0.63).rounded()))
        plotHeight = min(180, max(51, area - summaryHeight - (compact ? 110 : 141)))
    }
}
