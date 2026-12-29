import SwiftUI

/// Shown inside the existing main window. Never activate the app over the user's work.
struct TierCelebration: View {
    let event: TierPromotion
    let dismiss: () -> Void
    @Environment(\.accessibilityReduceMotion) private var reduceMotion
    @Environment(\.appearsActive) private var active
    @State private var revealed = false
    @State private var burst = false

    private var tint: Color {
        let palette: [Color] = [.brown, Color.meter(0x748495, 0xcbd6e5),
            Color.meter(0xb77d24, 0xe8be62), .teal, .indigo, .purple, Color.meter(0x3375b6, 0x84bff8)]
        return palette[event.index]
    }

    private var emblem: some View {
        ZStack {
            Circle().fill(RadialGradient(colors: [tint.opacity(0.17), .clear], center: .center, startRadius: 28, endRadius: 90))
                .frame(width: 180, height: 180)
            if !reduceMotion {
                ForEach(0..<12, id: \.self) { i in
                    Capsule().fill(tint)
                        .frame(width: 2, height: i.isMultiple(of: 2) ? 9 : 5)
                        .offset(y: burst ? -93 : -55)
                        .rotationEffect(.degrees(Double(i * 30)))
                }
                .opacity(burst ? 0 : (revealed ? 0.95 : 0))
                TierCrest(index: event.index - 1, size: 96)
                    .opacity(revealed ? 0 : 1)
                    .scaleEffect(revealed ? 0.70 : 1)
            }
            TierCrest(index: event.index, size: event.index == 6 ? 130 : 118)
                .scaleEffect(revealed || reduceMotion ? 1 : 0.62)
                .opacity(revealed ? 1 : 0)
        }
        .frame(height: 154)
        .accessibilityHidden(true)
    }

    var body: some View {
        ZStack {
            Color.black.opacity(0.16).ignoresSafeArea().onTapGesture(perform: dismiss)
            VStack(spacing: 0) {
                emblem
                Text("\(event.name) 승격")
                    .font(.system(size: 24, weight: .bold)).foregroundStyle(Color.ink)
                    .accessibilityAddTraits(.isHeader)
                Text("\(event.day.prefix(4))년 \(StudyCalendar.short(event.day))")
                    .font(.system(size: 13)).foregroundStyle(Color.subtleInk)
                    .padding(.top, 8)
                Button("확인", action: dismiss)
                    .keyboardShortcut(.defaultAction)
                    .controlSize(.large).buttonStyle(.borderedProminent)
                    .tint(Color.meter(0x504ee3, 0x5755d7)).padding(.top, 26)
            }
            .padding(.top, 12).padding(.bottom, 28).frame(width: 312)
            .background {
                RoundedRectangle(cornerRadius: 24, style: .continuous)
                    .fill(Color.paper)
                    .shadow(color: .black.opacity(0.15), radius: 22, y: 7)
            }
        }
        .onExitCommand(perform: dismiss)
        .task(id: active) {
            guard active, !revealed else { return }
            if reduceMotion { revealed = true; return }
            do { try await Task.sleep(for: .milliseconds(400)) } catch { return }
            withAnimation(.spring(duration: 0.55, bounce: 0.23)) { revealed = true }
            withAnimation(.easeOut(duration: 0.82).delay(0.12)) { burst = true }
        }
    }
}
