import AppKit
import SwiftUI

private struct MeterSummary: View {
    @ObservedObject var model: AppModel
    @Environment(\.accessibilityReduceMotion) private var reduceMotion
    private var total: Int { model.todayStudy }
    private var sunday: Bool { !StudyGoal.required(on: model.today) }
    private var targetLabel: String {
        if sunday { return "일요일 자유 학습" }
        if total >= StudyGoal.minutes { return Summary.durationText(StudyGoal.minutes) + " 목표 달성" }
        return Summary.durationText(StudyGoal.minutes - total) + " 남음"
    }

    var body: some View {
        VStack(alignment: .leading, spacing: 12) {
            HStack(spacing: 5) {
                if total >= 60 {
                    number(total / 60)
                    Text("시간").padding(.trailing, 2)
                }
                number(total % 60)
                Text("분")
                Spacer()
                Button { model.running ? model.stop() : model.start() } label: {
                    Image(systemName: model.running ? "pause.fill" : "play.fill")
                        .font(.system(size: 15, weight: .semibold))
                        .foregroundStyle(model.running ? Color.primary : .white)
                        .frame(width: 38, height: 38)
                        .background(model.running ? Color.primary.opacity(0.09) : Color.meter(0x504ee3,0x5755d7), in: Circle())
                }.buttonStyle(.plain)
                    .accessibilityLabel(model.running ? "측정 정지" : "측정 시작")
                    .help(model.running ? "측정 정지" : "측정 시작")
            }
            .font(.system(size: 17, weight: .medium))
            if !sunday {
                GeometryReader { frame in
                    Capsule().fill(.primary.opacity(0.10))
                        .overlay(alignment: .leading) {
                            Capsule().fill(Color.studyAccent)
                                .frame(width: frame.size.width * min(1, CGFloat(total) / CGFloat(StudyGoal.minutes)))
                                .animation(reduceMotion ? nil : .easeOut(duration: 0.24), value: total)
                        }
                }.frame(height: 5).accessibilityHidden(true)
            }
            HStack {
                Text(targetLabel).monospacedDigit()
                Spacer()
                if !sunday && total < StudyGoal.minutes {
                    StudyForecastLabel(minutes: total, compact: true)
                }
            }.font(.system(size: 12.5)).foregroundStyle(Color.secondaryInk)
        }
    }

    private func number(_ n: Int) -> some View {
        Text(String(n)).font(.system(size: 39, weight: .semibold, design: .rounded))
            .monospacedDigit()
    }
}

private struct SampleLabel: View {
    @ObservedObject var model: AppModel
    private var details: String {
        guard model.running else { return "측정 대기 중" }
        guard let category = model.lastCategory else { return model.status }
        let body = model.status.replacingOccurrences(of: #"^\d{2}:\d{2}\s+"#, with: "", options: .regularExpression)
        guard body.hasPrefix(category.label) else { return body }
        let app = String(body.dropFirst(category.label.count)).trimmingCharacters(in: .whitespaces)
        return [app, category == .study ? "공부 중" : category.label].filter { !$0.isEmpty }.joined(separator: " ")
    }
    private var tint: Color {
        guard model.running else { return .secondary }
        switch model.lastCategory {
        case .study: return Color.live
        case .distract: return .orange
        case .unclear: return .purple
        default: return .secondary
        }
    }

    var body: some View {
        HStack(spacing: 6) {
            Circle().fill(tint).frame(width: 7, height: 7)
            Text(details)
                .lineLimit(1).truncationMode(.tail)
        }
        .font(.system(size: 12.5, weight: .medium))
        .foregroundStyle(model.running && model.lastCategory == .study ? Color.live : Color.subtleInk)
        .help(model.running ? model.status : details)
    }
}

/// Presented by MenuBarExtra with .menuBarExtraStyle(.window).
struct MeterPopup: View {
    @ObservedObject var model: AppModel
    @Environment(\.openWindow) private var openWindow

    var body: some View {
        VStack(alignment: .leading, spacing: 12) {
            HStack {
                Text("오늘 공부").font(.system(size: 15, weight: .semibold))
                Spacer()
                SampleLabel(model: model)
            }
            MeterSummary(model: model)
            FriendBoard(model:model, friends:model.friends, compact:true)
            Divider()
            HStack(spacing: 14) {
                Button {
                    openWindow(id: "main")
                    NSApp.activate()
                } label: { Label("전체 기록", systemImage: "macwindow") }
                Spacer()
                Button { NSApp.terminate(nil) } label: { Image(systemName: "power").frame(width: 25, height: 24) }
                    .accessibilityLabel("StudyMeter 종료").help("StudyMeter 종료")
            }.buttonStyle(.plain).foregroundStyle(Color.primary.opacity(0.72)).font(.callout)
        }
        .frame(width: 280)
        .foregroundStyle(Color.sideText)
        .padding(20)
        .onAppear { model.followToday() }
    }
}
