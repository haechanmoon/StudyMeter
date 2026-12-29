import SwiftUI

/// Keep the icons and text aligned across navigation, friend entry and settings.
struct SidebarLabel: View {
    let title: String
    let icon: String
    let compact: Bool
    var active = false
    var secondary = false

    var body: some View {
        HStack(spacing: compact ? 15 : 16) {
            Image(systemName: icon)
                .font(.system(size: compact ? 14.5 : 15.5, weight: active ? .medium : .regular))
                .frame(width: 20)
                .foregroundStyle(active ? Color.sideAccent : secondary ? Color.sideMuted : Color.sideIcon)
                .accessibilityHidden(true)
            Text(title)
                .font(.system(size: compact ? 13.5 : 14.5, weight: active ? .semibold : .regular))
                .kerning(-0.13)
                .foregroundStyle(secondary ? Color.sideIcon : Color.sideText)
        }
        .padding(.horizontal, compact ? 8 : 7)
        .frame(maxWidth: .infinity, alignment: .leading)
        .frame(height: compact ? 34 : 38)
        .background(active ? Color.sideSelected : .clear, in: RoundedRectangle(cornerRadius: compact ? 8 : 9))
        .contentShape(Rectangle())
        .padding(.horizontal, compact ? 8 : 13)
    }
}

struct StudyChart: View {
    let records: [MinuteRecord]
    let day: String
    let compact: Bool
    let plotHeight: CGFloat
    @Binding var expanded: Bool
    @Binding var showMinutes: Bool

    var body: some View {
        let bins = Summary.hourly(records)
        VStack(alignment: .leading, spacing: 0) {
            HStack {
                Text(expanded ? "시간대별 활동" : "시간대별 공부")
                    .font(.system(size: compact ? 14 : 16, weight: .semibold))
                    .accessibilityAddTraits(.isHeader)
                Spacer()
                Button {
                    expanded.toggle()
                    if !expanded { showMinutes = false }
                } label: {
                    HStack(spacing: 4) {
                        Text(expanded ? "접기" : "상세 보기")
                        Image(systemName: expanded ? "chevron.up" : "chevron.right")
                            .font(.system(size: 10, weight: .medium))
                    }.frame(height: 26).contentShape(Rectangle())
                }
                .font(.system(size: compact ? 12 : 13, weight: .medium)).foregroundStyle(Color.subtleInk)
                .buttonStyle(.plain).accessibilityValue(expanded ? "펼쳐짐" : "접힘")
            }.frame(height: compact ? 22 : 27)

            TimelineView(.everyMinute) { context in
                HourlyPlot(bins: bins, currentHour: hourIndex(at: context.date),
                           expanded: expanded, compact: compact, height: plotHeight)
            }
            .padding(.top, compact ? 21 : 30)
            .padding(.horizontal, compact ? 15 : 21)
            .padding(.bottom, compact ? 10 : 16)
            .meterOutline(compact: compact)
            .padding(.top, compact ? 6 : 9)

            if expanded {
                let total = Summary(records)
                ViewThatFits(in: .horizontal) {
                    HStack(spacing: 10) {
                        legend(total)
                        Spacer(minLength: 0)
                        minutesButton
                    }
                    VStack(alignment: .trailing, spacing: 8) {
                        legend(total)
                        minutesButton
                    }.frame(maxWidth: .infinity, alignment: .leading)
                }.padding(.top, 14)
            }
        }
    }

    // Index zero is the start of the Seoul study day, not midnight.
    private func hourIndex(at now: Date) -> Int {
        let today = StudyDay.key(now)
        guard day == today else { return day < today ? 24 : -1 }
        return (StudyDay.seoul.component(.hour, from: now) + 24 - StudyDay.startHour) % 24
    }

    private func legend(_ totals: Summary) -> some View {
        HStack(spacing: compact ? 11 : 14) {
            ForEach(Category.allCases.filter { totals.minutes($0) > 0 }, id: \.self) { category in
                HStack(spacing: 5) {
                    Circle().fill(category.dailyColor).frame(width: 7, height: 7)
                    Text((category == .unclear ? "미분류" : category.label) + " " + Summary.durationText(totals.minutes(category)))
                }
            }
        }.font(.system(size: compact ? 12 : 13, weight: .regular)).monospacedDigit().fixedSize()
    }

    private var minutesButton: some View {
        Button { showMinutes.toggle() } label: {
            HStack(spacing: 4) {
                Text(showMinutes ? "분 단위 접기" : "분 단위 보기")
                Image(systemName: showMinutes ? "chevron.up" : "chevron.right")
                    .font(.system(size: 10, weight: .medium))
            }
            .font(.system(size: 12, weight: .medium)).fixedSize()
            .frame(height: 26).contentShape(Rectangle())
        }.buttonStyle(.plain).foregroundStyle(Color.blueInk).frame(height: 15)
            .disabled(records.isEmpty)
    }
}

struct HourlyPlot: View {
    let bins: [Summary]
    let currentHour: Int
    let expanded: Bool
    let compact: Bool
    @Environment(\.colorScheme) private var scheme
    @Environment(\.accessibilityReduceMotion) private var reduceMotion
    @State private var appeared = false
    @State private var hover: Int?
    @State private var tapped: Int?
    private var highlighted: Int? { hover ?? tapped }

    private var categories: [Category] { expanded ? Category.allCases : [.study] }
    let height: CGFloat
    private func hour(_ index: Int) -> Int { (StudyDay.startHour + index) % 24 }

    var body: some View {
        VStack(spacing: compact ? 6 : 8) {
            GeometryReader { geo in
                let span = max(0, geo.size.width)
                let unit = span / 24
                ZStack(alignment: .topLeading) {
                    Canvas { context, size in
                        for y in [0.5, size.height / 2] {
                            var guide = Path()
                            guide.move(to: CGPoint(x: 0, y: y))
                            guide.addLine(to: CGPoint(x: span, y: y))
                            context.stroke(guide, with: .color(.rule), style: StrokeStyle(lineWidth: 1, dash: [2, 3]))
                        }
                        let baseline = CGRect(x: 0, y: size.height - 1, width: span, height: 1)
                        context.fill(Path(baseline), with: .color(.rule))
                    }.accessibilityHidden(true)
                    HStack(spacing: 0) {
                        ForEach(0..<24, id: \.self) { index in
                            column(index, width: unit)
                        }
                    }
                }
                .overlay(alignment: .topLeading) {
                    if let hover = highlighted {
                        Text(description(hover, separator: "\n"))
                            .font(.system(size: 12, weight: .medium)).monospacedDigit()
                            .multilineTextAlignment(.center).fixedSize()
                            .foregroundStyle(Color.paper).padding(.vertical, 7).frame(width: 126)
                            .background(Color.ink, in: RoundedRectangle(cornerRadius: 9))
                            .alignmentGuide(.top) { $0[.bottom] + 6 }
                            .offset(x: min(span - 126, max(0, unit * (CGFloat(hover) + 0.5) - 63)))
                            .accessibilityHidden(true).allowsHitTesting(false)
                    }
                }
            }.frame(height: height)

            GeometryReader { geo in
                let span = max(0, geo.size.width)
                ForEach(0...6, id: \.self) { i in
                    Text(String(format: "%02d시", hour(i * 4)))
                        .font(.system(size: compact ? 11 : 12, weight: .regular)).monospacedDigit().foregroundStyle(Color.subtleInk)
                        .frame(width: 34, alignment: i == 0 ? .leading : i == 6 ? .trailing : .center)
                        .position(x: min(span - 17, max(17, span * CGFloat(i) / 6)), y: 7)
                }
            }.frame(height: 14).accessibilityHidden(true)
        }
        .onAppear { appeared = true }
        .task(id: tapped) {
            guard tapped != nil else { return }
            do {
                try await Task.sleep(for: .seconds(2.5))
                tapped = nil
            } catch { /* The pointer moved to another hour. */ }
        }
    }

    private func column(_ index: Int, width: CGFloat) -> some View {
        let summary = bins[index]
        let filled = categories.contains { summary.minutes($0) > 0 }
        let future = index > currentHour && summary.counts.isEmpty
        let isCurrent = index == currentHour
        return ZStack(alignment: .bottom) {
            if isCurrent {
                RoundedRectangle(cornerRadius: 3)
                    .fill(Color.studyAccent.opacity(scheme == .dark ? 0.14 : 0.095))
                    .frame(width: width * 0.76, height: height)
            }
            if filled {
                VStack(spacing: 0) {
                    ForEach(categories.reversed(), id: \.self) { category in
                        Rectangle().fill(isCurrent && category == .study ? Color.studyAccent : category.dailyColor)
                            .frame(height: height * CGFloat(summary.minutes(category)) / 60)
                    }
                }
                .frame(width: min(26, width * 0.64))
                .clipShape(UnevenRoundedRectangle(topLeadingRadius: 3, bottomLeadingRadius: 1,
                                                  bottomTrailingRadius: 1, topTrailingRadius: 3))
                .scaleEffect(x: 1, y: appeared || reduceMotion ? 1 : 0, anchor: .bottom)
                .animation(reduceMotion ? nil : .easeOut(duration: 0.32).delay(Double(index) * 0.005), value: appeared)
                .animation(reduceMotion ? nil : .easeOut(duration: 0.24), value: summary.minutes(.study))
            }
        }
        .frame(width: width, height: height, alignment: .bottom)
        .overlay(alignment: .bottom) {
            if isCurrent {
                Text("지금").font(.system(size: compact ? 11 : 12, weight: .semibold))
                    .foregroundStyle(Color.sideAccent).fixedSize()
                    .offset(y: -height - 3)
                    .allowsHitTesting(false).accessibilityHidden(true)
            }
        }
        .background(Color.studyAccent.opacity(highlighted == index ? 0.12 : 0), in: RoundedRectangle(cornerRadius: 3))
        .contentShape(Rectangle())
        .onHover { inside in
            if inside {
                tapped = nil
                hover = future ? nil : index
            } else if hover == index {
                hover = nil
            }
        }
        .onTapGesture {
            if !future { tapped = index }
        }
        .accessibilityElement(children: .ignore)
        .accessibilityLabel((isCurrent ? "현재 시간대, " : "") + description(index, separator: ", "))
        .accessibilityHidden(future)
    }

    private func description(_ index: Int, separator: String) -> String {
        let range = String(format: "%02d:00 – %02d:00", hour(index), hour(index + 1))
        let values = categories.filter { !expanded || bins[index].minutes($0) > 0 }.map { ($0 == .unclear ? "미분류" : $0.label) + " \(bins[index].minutes($0))분" }
        return ([range] + values).joined(separator: separator)
    }
}
