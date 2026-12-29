import SwiftUI

struct WeeklyReportPage: View {
    @ObservedObject var model: AppModel
    @Binding var selectedWeek: String?
    let openDay: (String) -> Void
    @State private var partialDay: PreviousStudyIntervals?
    @State private var hovered: String?
    @Environment(\.accessibilityReduceMotion) private var reduceMotion

    private var currentMonday: String { StudyCalendar.monday(model.today) }
    private var start: String { selectedWeek ?? currentMonday }
    private var current: Bool { start == currentMonday }

    private func move(_ weeks: Int) {
        let destination = StudyDay.move(start, by: weeks * 7)
        selectedWeek = destination >= currentMonday ? nil : destination
        hovered = nil
    }

    var body: some View {
        let today = model.today
        let report = model.history.week(containing: start, through: today)
        let comparisonDay = current ? StudyDay.move(today, by: -7) : nil
        GeometryReader { viewport in
            let compact = viewport.size.width < 733 || viewport.size.height < 676
            let inset: CGFloat = compact ? 25 : 33
            let width = max(0, min(900, viewport.size.width - 2 * inset))
            VStack(spacing: 0) {
                ReportBar(title: "주간 통계", compact: compact) {
                    if !current {
                        Button("이번 주로") { selectedWeek = nil; hovered = nil }
                            .buttonStyle(.plain).foregroundStyle(Color.sideAccent)
                    }
                    weekButton(-1)
                    Text(weekSpan(start, StudyDay.move(start, by: 6), today: today))
                        .font(.system(size: compact ? 13 : 14, weight: .semibold)).monospacedDigit()
                        .foregroundStyle(Color.ink)
                    weekButton(1)
                }
                Rectangle().fill(Color.rule).frame(height: 1)
                if !model.historyReady {
                    ProgressView().frame(maxWidth: .infinity, maxHeight: .infinity)
                } else {
                    ScrollView {
                        VStack(alignment: .leading, spacing: compact ? 17 : 26) {
                            VStack(spacing: compact ? 12 : 21) {
                                summary(report, compact: compact)
                                barChart(report, compact: compact)
                            }
                            .padding(.horizontal, compact ? 16 : 22)
                            .padding(.top, compact ? 14 : 19)
                            .padding(.bottom, compact ? 15 : 19)
                            .meterOutline(compact: compact)

                            if !model.history.unreadable.isDisjoint(with: report.keys) {
                                Label("열 수 없는 날짜를 제외한 통계예요.", systemImage: "exclamationmark.circle")
                                    .foregroundStyle(Color.subtleInk)
                            }
                            HStack(alignment: .top, spacing: compact ? 26 : 46) {
                                WeeklyActivities(model: model, week: report, compact: compact)
                                    .frame(width: (width * 0.417).rounded())
                                    .id(start)
                                PatternSummary(pattern: StudyPatterns(history: model.history,
                                    weekEnd: report.keys.last ?? today, today: today), today: today, compact: compact)
                                    .frame(maxWidth: .infinity)
                            }
                        }
                        .frame(width: width, alignment: .leading)
                        .padding(.top, compact ? 15 : 24)
                        .padding(.bottom, compact ? 7 : 23)
                        .frame(maxWidth: .infinity)
                    }
                    .scrollBounceBehavior(.basedOnSize)
                }
            }
        }
        .task(id: comparisonDay) {
            partialDay = nil
            guard let comparisonDay else { return }
            let intervals = await model.previousStudyIntervals(day: comparisonDay)
            if !Task.isCancelled { partialDay = intervals }
        }
        .background(Color.paper)
    }

    private func weekButton(_ step: Int) -> some View {
        Button { move(step) } label: {
            Image(systemName: step == -1 ? "chevron.left" : "chevron.right")
                .font(.system(size: 12)).frame(width: 24, height: 30).contentShape(Rectangle())
        }.buttonStyle(.plain)
            .disabled(step == 1 && current)
            .keyboardShortcut(step == -1 ? "[" : "]", modifiers: .command)
            .accessibilityLabel(step == -1 ? "이전 주" : "다음 주")
    }

    private func summary(_ week: WeekMetrics, compact: Bool) -> some View {
        HStack {
            VStack(alignment: .leading, spacing: compact ? 5 : 10) {
                HStack(alignment: .firstTextBaseline, spacing: 6) {
                    Text("하루 평균").font(.system(size: compact ? 13 : 14, weight: .semibold))
                    Text("(일요일 제외)").font(.system(size: 12)).foregroundStyle(Color.subtleInk)
                }
                if let average = week.dailyAverage(history: model.history, through: model.today) {
                    StudyDurationLabel(minutes: average, size: compact ? 33 : 41)
                } else {
                    Text("—").font(.system(size: compact ? 33 : 41))
                }
            }.accessibilityElement(children: .combine)
            Spacer()
            VStack(alignment: .trailing, spacing: compact ? 5 : 8) {
                HStack(alignment: .firstTextBaseline, spacing: 10) {
                    Text("주간 합계").font(.system(size: compact ? 13 : 14))
                        .foregroundStyle(Color.secondaryInk)
                    Text(Summary.durationText(week.study))
                        .font(.system(size: compact ? 18 : 21, weight: .semibold, design: .rounded))
                        .monospacedDigit()
                }.accessibilityElement(children: .combine)
                TimelineView(.everyMinute) { _ in
                    comparison(week, compact: compact)
                }
            }
        }
    }

    private func comparison(_ week: WeekMetrics, compact: Bool) -> some View {
        HStack(spacing: 5) {
            if let gap = week.difference(history: model.history, at: Date(), partialDay: partialDay) {
                if gap == 0 {
                    Text(current ? "지난주 같은 시각과 동일" : "직전 주와 같아요")
                } else {
                    Image(systemName: gap > 0 ? "arrow.up.right" : "arrow.down.right")
                        .foregroundStyle(Color.sideAccent).accessibilityHidden(true)
                    Text((current ? "지난주 같은 시각보다 " : "직전 주보다 ") +
                         Summary.durationText(abs(gap)) + (gap > 0 ? " 증가" : " 감소"))
                }
            } else {
                Text("비교할 기록 없음")
            }
        }
        .font(.system(size: compact ? 12 : 13)).foregroundStyle(Color.secondaryInk)
        .monospacedDigit().lineLimit(1).minimumScaleFactor(0.85)
    }

    private func barChart(_ week: WeekMetrics, compact: Bool) -> some View {
        let values = week.keys.map { model.history.days[$0]?.study ?? 0 }
        let maximum = max(600, (values.max() ?? 0) + 30)
        let height: CGFloat = compact ? 68 : 105
        let goal = height * CGFloat(StudyGoal.minutes) / CGFloat(maximum)
        let cap: CGFloat = compact ? 20 : 26
        return HStack(alignment: .top, spacing: 0) {
            Text("8시간").font(.system(size: compact ? 11 : 11.5, weight: .medium))
                .foregroundStyle(Color.subtleInk).frame(width: compact ? 36 : 41, height: 16, alignment: .leading)
                .offset(y: cap + height - goal - 8)
            ForEach(week.keys.indices, id: \.self) { index in
                let key = week.keys[index]
                let today = key == model.today
                let future = key > model.today
                let unreadable = model.history.unreadable.contains(key)
                let minutes = values[index]
                let time = unreadable ? "확인 불가" : (future ? "" : (minutes > 0 ? Summary.durationText(minutes) : "—"))
                let caption = compact && minutes > 0 && !unreadable ? String(format: "%d:%02d", minutes / 60, minutes % 60) : time
                let active = hovered == key || today
                let required = StudyGoal.required(on: key)
                Button { openDay(key) } label: {
                    VStack(spacing: 0) {
                        Text(caption)
                            .font(.system(size: compact ? 11 : 12.25, weight: .medium)).monospacedDigit()
                            .lineLimit(1).minimumScaleFactor(0.8).frame(height: cap, alignment: .top)
                            .foregroundStyle(active ? Color.sideAccent : Color.secondaryInk)
                        ZStack(alignment: .bottom) {
                            Color.rule.frame(height: 1)
                            if required {
                                GeometryReader { geo in
                                    Path { path in
                                        path.move(to: CGPoint(x: 0, y: height - goal))
                                        path.addLine(to: CGPoint(x: geo.size.width, y: height - goal))
                                    }.stroke(Color.subtleInk.opacity(0.37), style: StrokeStyle(lineWidth: 1, dash: [3, 2]))
                                }
                            }
                            UnevenRoundedRectangle(topLeadingRadius: 6, bottomLeadingRadius: 1,
                                                   bottomTrailingRadius: 1, topTrailingRadius: 6)
                                .fill(active || (minutes >= StudyGoal.minutes && required) ? Color.studyAccent : Category.study.dailyColor)
                                .frame(width: compact ? 21 : 27,
                                       height: minutes > 0 && !future ? max(2, CGFloat(minutes) / CGFloat(maximum) * height) : 0)
                                .animation(reduceMotion ? nil : .easeOut(duration: 0.27), value: values)
                        }.frame(height: height, alignment: .bottom)
                        Text(StudyCalendar.weekdayNames[index])
                            .font(.system(size: compact ? 12 : 13, weight: today ? .semibold : .medium))
                            .foregroundStyle(today ? Color.studyAccent : Color.subtleInk)
                            .padding(.top, compact ? 6 : 9)
                    }.frame(maxWidth: .infinity)
                        .background(hovered == key ? Color.studyAccent.opacity(0.055) : Color.clear, in: RoundedRectangle(cornerRadius: 8))
                        .contentShape(Rectangle())
                }
                .buttonStyle(.plain).disabled(future)
                .onHover { entered in
                    if entered && !future { hovered = key }
                    else if hovered == key { hovered = nil }
                }
                .help(StudyCalendar.dateAndWeekday(key) + "  " + time)
                .accessibilityLabel(StudyCalendar.dateAndWeekday(key) + " " + time)
            }
        }
    }
}

private func weekSpan(_ start: String, _ end: String, today: String) -> String {
    let firstYear = start.prefix(4) == today.prefix(4) ? "" : "\(start.prefix(4))년 "
    let nextYear = start.prefix(4) == end.prefix(4) ? "" : "\(end.prefix(4))년 "
    let last = start.prefix(7) == end.prefix(7) ? "\(Int(end.suffix(2)) ?? 0)일" : StudyCalendar.short(end)
    return firstYear + StudyCalendar.short(start) + " – " + nextYear + last
}

private struct WeeklyActivities: View {
    @ObservedObject var model: AppModel
    let week: WeekMetrics
    let compact: Bool
    @State private var detail: WeekBreakdown?

    private struct DayState: Equatable {
        let key: String
        let total: DayMetrics?
    }

    var body: some View {
        let keys = week.keys.filter { $0 <= model.today && model.history.days[$0] != nil }
        VStack(alignment: .leading, spacing: compact ? 11 : 16) {
            Text("공부 내역").font(.system(size: compact ? 14.5 : 16, weight: .semibold))
                .frame(height: compact ? 19 : 22).accessibilityAddTraits(.isHeader)
            if let detail {
                if !detail.failed.isEmpty {
                    Label("일부 날짜를 열 수 없어요.", systemImage: "exclamationmark.circle")
                        .font(.callout).foregroundStyle(Color.subtleInk)
                }
                if detail.activities.isEmpty {
                    Text("이 주에 공부한 기록이 없어요.")
                        .foregroundStyle(Color.subtleInk).frame(maxWidth: .infinity).padding(.vertical, 30)
                        .meterOutline(compact: compact)
                } else {
                    ScrollView {
                        LazyVStack(spacing: 0) {
                            ForEach(detail.activities) { item in
                                if item.isChatStudy {
                                    ChatDisclosure(model: model, range: ChatRange(days: keys), minutes: item.minutes) {
                                        row(item)
                                    }
                                } else { row(item) }
                            }
                        }.padding(.horizontal, compact ? 10 : 15)
                    }
                    .frame(height: CGFloat(min(6, detail.activities.count)) * (compact ? 33 : 44))
                    .scrollBounceBehavior(.basedOnSize)
                    .scrollIndicatorsFlash(trigger: detail.activities.count > 6)
                    .clipShape(RoundedRectangle(cornerRadius: compact ? 12 : 15))
                    .meterOutline(compact: compact)
                }
            } else {
                ProgressView().controlSize(.small).frame(maxWidth: .infinity).padding()
            }
        }
        .frame(maxWidth: .infinity, alignment: .leading)
        .task(id: keys.map { DayState(key: $0, total: model.history.days[$0]) }) {
            let result = await model.breakdown(for: keys)
            if !Task.isCancelled { detail = result }
        }
    }

    private func row(_ item: Activity) -> some View {
        HStack(spacing: compact ? 5 : 9) {
            ActivityIcon(item: item, compact: compact, inList: true)
            Text(item.displayName).lineLimit(1).truncationMode(.middle).help(item.displayName)
            if item.isChatStudy {
                Image(systemName: "chevron.right").font(.system(size: 10)).foregroundStyle(Color.subtleInk)
            }
            Spacer(minLength: 3)
            ActivityDurationLabel(item: item, compact: compact)
        }
        .font(.system(size: compact ? 13 : 14.5)).frame(height: compact ? 33 : 44)
        .overlay(alignment: .bottom) {
            if item.id != detail?.activities.last?.id {
                Color.rule.frame(height: 1).padding(.leading, compact ? 24 : 30)
            }
        }
        .accessibilityElement(children: .combine)
    }
}

private struct PatternSummary: View {
    let pattern: StudyPatterns
    let today: String
    let compact: Bool
    @Environment(\.accessibilityReduceMotion) private var reduceMotion
    @State private var hovered: Int?

    var body: some View {
        VStack(alignment: .leading, spacing: 0) {
            HStack(spacing: 5) {
                Text("공부 패턴").font(.system(size: compact ? 14.5 : 16, weight: .semibold))
                    .accessibilityAddTraits(.isHeader)
                Spacer(minLength: 1)
                Text(pattern.todayPreview != nil ? "오늘 기록" :
                     "최근 4주   " + weekSpan(pattern.start, pattern.end, today: today))
                    .font(.system(size: compact ? 11 : 12)).foregroundStyle(Color.subtleInk)
                    .lineLimit(1).minimumScaleFactor(0.84)
            }.frame(height: compact ? 19 : 22)
            hourlyProfile.padding(.top, compact ? 11 : 19)
            insight
                .font(.system(size: compact ? 12 : 14))
                .lineSpacing(compact ? 2 : 4)
                .fixedSize(horizontal: false, vertical: true)
                .frame(minHeight: compact ? 32 : 42, alignment: .leading)
                .padding(.vertical, compact ? 11 : 18)
            VStack(spacing: 0) {
                HStack {
                    Text("하루 공부 시간")
                    Spacer()
                    Text("평균 시작 시각")
                }.font(.system(size: compact ? 11 : 12, weight: .medium))
                    .foregroundStyle(Color.secondaryInk).frame(height: compact ? 26 : 32)
                    .accessibilityHidden(true)
                startRow("8시간 이상", pattern.reached, accent: true)
                startRow("8시간 미만", pattern.shorter, accent: false)
            }
            .padding(.horizontal, compact ? 10 : 14)
            .meterOutline(compact: compact)
        }
    }

    private var hourlyProfile: some View {
        let peak = max(1, pattern.hourlyMS.max() ?? 0)
        let height: CGFloat = compact ? 34 : 53
        return VStack(spacing: 3) {
            HStack(alignment: .bottom, spacing: compact ? 2 : 3) {
                ForEach(0..<24, id: \.self) { index in
                    let amount = pattern.hourlyMS[index]
                    let ratio = Double(amount) / Double(peak)
                    let hour = (StudyDay.startHour + index) % 24
                    let time = amount > 0 && amount < 60_000 ? "1분 미만" : Summary.durationText(amount / 60_000)
                    let label = "\(hour)시  총 " + time
                    UnevenRoundedRectangle(topLeadingRadius: 3, bottomLeadingRadius: 1,
                                           bottomTrailingRadius: 1, topTrailingRadius: 3)
                        .fill(hovered == index ? Color.studyAccent : amount > 0 ?
                              Color.studyAccent.opacity(0.38 + 0.62 * ratio) : Color.rule)
                        .frame(height: max(2, height * ratio))
                        .frame(height: height, alignment: .bottom)
                        .contentShape(Rectangle())
                        .onHover { entered in
                            if entered { hovered = index }
                            else if hovered == index { hovered = nil }
                        }
                        .accessibilityElement().accessibilityLabel(label).help(label)
                }
            }.animation(reduceMotion ? nil : .easeOut(duration: 0.27), value: pattern.hourlyMS)
            GeometryReader { bounds in
                ForEach([0, 4, 7, 10, 13, 16, 19, 24], id: \.self) { index in
                    let x = bounds.size.width * CGFloat(index) / 24
                    Text(String(format: "%02d", (StudyDay.startHour + index) % 24))
                        .font(.system(size: compact ? 10 : 11)).foregroundStyle(Color.subtleInk)
                        .monospacedDigit().position(x: max(7, min(bounds.size.width - 7, x)), y: 7)
                }
            }.frame(height: 14).accessibilityHidden(true)
        }
    }

    @ViewBuilder private var insight: some View {
        if let first = pattern.todayPreview {
            Text("오늘은 \(first.start)에 공부를 시작했어요.")
        } else if let delta = pattern.startDifference {
            if delta == 0 {
                Text("8시간 이상 공부한 날과 미만인 날의 평균 시작 시각이 같아요.")
            } else {
                let difference = Summary.durationText(abs(delta)) + (delta > 0 ? " 일찍" : " 늦게")
                let emphasis = Text(difference).fontWeight(.semibold).foregroundColor(Color.sideAccent)
                Text("8시간을 채운 날에는 다른 날보다\n평균 \(emphasis) 공부를 시작했어요.")
            }
        } else if pattern.overall == nil {
            Text("공부 기록이 쌓이면 시작 시각을 비교할 수 있어요.")
        } else if let met = pattern.reached, pattern.shorter == nil {
            Text(met.count == 1 ? "하루에 8시간 이상 공부했어요." : "공부한 \(met.count)일 모두 8시간을 채웠어요.")
        } else if pattern.reached == nil {
            Text("아직 8시간을 채운 날이 없어요.")
        } else {
            Text("8시간 이상 공부한 날과 미만인 날이 각각 이틀 이상이면 시작 시각을 비교해요.")
        }
    }

    private func startRow(_ label: String, _ group: StudyPatterns.Average?, accent: Bool) -> some View {
        let sample = "\(label) 공부한 날은 \(group?.count ?? 0)일이에요."
        return HStack(alignment: .firstTextBaseline, spacing: 6) {
            Text(label).font(.system(size: compact ? 12.5 : 14, weight: .medium))
            Spacer()
            if let group {
                let minutes = (group.start + StudyDay.startHour * 60) % 1440
                Text(minutes < 720 ? "오전" : "오후").foregroundStyle(Color.subtleInk)
                    .font(.system(size: compact ? 11 : 12))
                Text(String(format: "%d:%02d", (minutes / 60 + 11) % 12 + 1, minutes % 60))
                    .font(.system(size: compact ? 17 : 20, weight: .semibold, design: .rounded))
                    .monospacedDigit().foregroundStyle(accent ? Color.sideAccent : Color.ink)
            } else {
                Text("—").foregroundStyle(Color.subtleInk)
            }
        }
        .frame(height: compact ? 33 : 40)
        .overlay(alignment: .top) {
            Color.rule.frame(height: 1).padding(.horizontal, compact ? -10 : -14)
        }
        .contentShape(Rectangle())
        .help(sample)
        .accessibilityElement(children: .ignore)
        .accessibilityLabel(sample + " 평균 시작 시각 " + (group?.clock ?? "기록 없음"))
    }
}
