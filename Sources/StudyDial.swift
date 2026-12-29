import SwiftUI

struct StudyDial<Status: View>: View {
    let minutes: Int
    let day: String
    let viewingToday: Bool
    let compact: Bool
    let radius: CGFloat
    @ViewBuilder let status: () -> Status

    @Environment(\.accessibilityReduceMotion) private var reduceMotion
    @State private var appeared = false
    private var hasGoal: Bool { StudyGoal.required(on: day) }
    private var remaining: Int { max(0, StudyGoal.minutes - minutes) }

    var body: some View {
        ZStack {
            StudyArc(progress: appeared || reduceMotion ? min(1, Double(minutes) / Double(StudyGoal.minutes)) : 0,
                     hasGoal: hasGoal, compact: compact)
                .animation(reduceMotion ? nil : .easeOut(duration: 0.32), value: minutes)
                .animation(reduceMotion ? nil : .easeOut(duration: 0.62), value: appeared)
                .onAppear { appeared = true }
                .id(day)
                .accessibilityHidden(true)

            if viewingToday {
                status()
                    .frame(maxWidth: radius * 1.4)
                    .offset(y: -radius * 0.49)
            }
            elapsed.offset(y: -radius * 0.073)
            if hasGoal {
                remainingLabel
                    .font(.system(size: compact ? 13.5 : 15, weight: .regular))
                    .monospacedDigit()
                    .offset(y: radius * 0.275)
                HStack(spacing: 6) {
                    Image(systemName: "flag").font(.system(size: compact ? 11.5 : 12, weight: .semibold))
                        .foregroundStyle(Color.studyAccent).accessibilityHidden(true)
                    Text("목표 " + Summary.durationText(StudyGoal.minutes))
                        .font(.system(size: compact ? 12 : 13, weight: .medium))
                        .foregroundStyle(Color.secondaryInk)
                }.offset(y: radius * 0.56)
            } else {
                Text("일요일은 자유롭게 공부해요")
                    .font(.system(size: compact ? 12.5 : 15, weight: .medium))
                    .foregroundStyle(Color.secondaryInk)
                    .offset(y: radius * 0.275)
            }
        }
        .frame(width: radius * 2, height: radius * 2)
    }

    private var elapsed: some View {
        let size: CGFloat = compact ? 42 : 56
        let gap = size * 0.092
        return HStack(spacing: gap) {
            if minutes >= 60 {
                Text(String(minutes / 60))
                Text("시간").font(.system(size: size * 0.342, weight: .medium))
                    .foregroundStyle(Color.secondaryInk).offset(y: size * 0.185)
                    .padding(.trailing, gap * 1.1)
            }
            Text(String(minutes % 60))
            Text("분").font(.system(size: size * 0.342, weight: .medium))
                .foregroundStyle(Color.secondaryInk).offset(y: size * 0.185)
        }
        .font(.system(size: size, weight: .semibold, design: .rounded))
        .monospacedDigit()
        .foregroundStyle(Color.ink)
        .lineLimit(1).minimumScaleFactor(0.75)
        .frame(maxWidth: radius * 1.6)
        .accessibilityElement(children: .ignore)
        .accessibilityLabel("공부 시간 " + Summary.durationText(minutes))
    }

    @ViewBuilder private var remainingLabel: some View {
        if remaining == 0 {
            Label("목표 달성", systemImage: "checkmark.circle.fill").foregroundStyle(Color.live)
        } else if viewingToday {
            TimelineView(.everyMinute) { clock in
                let forecast = forecastText(at: clock.date)
                Text(Summary.durationText(remaining) + " 남음")
                    .foregroundStyle(Color.secondaryInk)
                    .help(forecast).accessibilityHint(forecast)
            }
        } else {
            Text(Summary.durationText(remaining) + " 부족").foregroundStyle(Color.secondaryInk)
        }
    }

    private func forecastText(at date: Date) -> String {
        switch StudyGoal.forecast(minutes: minutes, at: date) {
        case .attainable(let time): return "지금부터 계속 공부하면 " + time + "에 목표를 달성해요."
        case .beyondDay: return "새벽 5시까지 남은 시간이 목표를 채우기에 부족해요."
        case .free, .reached: return ""
        }
    }
}

private struct StudyArc: View, Animatable {
    var progress: Double
    let hasGoal: Bool
    let compact: Bool
    var animatableData: Double {
        get { progress }
        set { progress = newValue }
    }

    var body: some View {
        // Leave room for the stroke and marker outside the dial's nominal radius.
        Canvas { context, size in
            let center = CGPoint(x: size.width / 2, y: size.height / 2)
            let radius = min(center.x, center.y) - 12
            let width: CGFloat = compact ? 7 : 9.5
            let start = -90.0, sweep = 360.0
            let gap = 1.45
            let filled = start + progress * sweep
            let track = Color.meter(0xededf2, 0x393940)

            func point(_ degrees: Double, _ distance: CGFloat) -> CGPoint {
                let angle = degrees * .pi / 180
                return CGPoint(x: center.x + cos(angle) * distance, y: center.y + sin(angle) * distance)
            }
            func arc(_ from: Double, _ to: Double) -> Path {
                var path = Path()
                path.addArc(center: center, radius: radius, startAngle: .degrees(from),
                            endAngle: .degrees(to), clockwise: false)
                return path
            }

            guard hasGoal else {
                context.stroke(arc(start, start + sweep), with: .color(track), lineWidth: width)
                return
            }
            let hours = StudyGoal.minutes / 60
            for hour in 0..<hours {
                let a = start + Double(hour) * sweep / Double(hours) + gap / 2
                let b = start + Double(hour + 1) * sweep / Double(hours) - gap / 2
                context.stroke(arc(a, b), with: .color(track), lineWidth: width)
                if filled > a {
                    context.stroke(arc(a, min(filled, b)), with: .color(.studyAccent), lineWidth: width)
                }
            }
            let outer = radius - width / 2 - (compact ? 5 : 7)
            let divisions = hours * 6
            for tick in 0..<divisions {
                let major = tick.isMultiple(of: 6)
                let angle = start + Double(tick) * sweep / Double(divisions)
                let length: CGFloat = major ? (compact ? 5 : 7) : 3
                var mark = Path()
                mark.move(to: point(angle, outer))
                mark.addLine(to: point(angle, outer - length))
                context.stroke(mark, with: .color(.subtleInk.opacity(major ? 0.75 : 0.30)),
                               lineWidth: major ? 1.2 : 0.9)
            }
            if progress > 0 {
                let p = point(filled, radius)
                let marker: CGFloat = compact ? 7 : 8
                func dot(_ r: CGFloat) -> Path {
                    Path(ellipseIn: CGRect(x: p.x - r, y: p.y - r, width: 2 * r, height: 2 * r))
                }
                context.fill(dot(marker + 2), with: .color(.paper))
                context.fill(dot(marker), with: .color(.studyAccent))
                context.fill(dot(marker * 0.42), with: .color(.paper))
            }
        }.padding(-12)
    }
}
