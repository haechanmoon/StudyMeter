import SwiftUI

struct WeeklyReportPage: View {
    @ObservedObject var model: AppModel
    @Binding var selectedWeek: String?
    let openDay: (String) -> Void
    @State private var hovered: String?

    private var currentMonday: String { StudyCalendar.monday(model.today) }
    private var start: String { selectedWeek ?? currentMonday }
    private var current: Bool { start == currentMonday }

    private var period: String {
        let end = StudyDay.move(start,by:6)
        let differentYear = start.prefix(4) != model.today.prefix(4)
        let prefix = differentYear ? "\(start.prefix(4))년 " : ""
        return prefix + StudyCalendar.short(start) + " – " + StudyCalendar.short(end)
    }

    private func move(_ weeks: Int) {
        let destination = StudyDay.move(start,by:weeks*7)
        selectedWeek = destination >= currentMonday ? nil : destination
        hovered = nil
    }

    var body: some View {
        let report = model.history.week(containing:start,through:model.today)
        VStack(spacing:0) {
            ReportBar(title:"주간 통계") {
                if !current {
                    Button("이번 주로") { selectedWeek = nil; hovered = nil }
                        .buttonStyle(.link)
                }
                Text(period).monospacedDigit().fontWeight(.medium)
                PeriodArrows(label:"주",atLatest:current,previous:{ move(-1) },next:{ move(1) })
            }
            Divider()
            if !model.historyReady {
                ProgressView().frame(maxWidth:.infinity,maxHeight:.infinity)
            } else {
                ScrollView {
                    VStack(alignment:.leading, spacing:23) {
                        HStack(alignment:.center) {
                            VStack(alignment:.leading,spacing:8) {
                                HStack(alignment:.firstTextBaseline,spacing:5) {
                                    if report.study >= 60 {
                                        Text(String(report.study / 60))
                                        Text("시간").font(.system(size:19,weight:.medium)).foregroundStyle(Color.secondaryInk)
                                            .padding(.trailing, 5)
                                    }
                                    Text(String(report.study % 60))
                                    Text("분").font(.system(size:19,weight:.medium)).foregroundStyle(Color.secondaryInk)
                                }
                                .font(.system(size:40, weight:.semibold,design:.rounded)).monospacedDigit()
                                .accessibilityLabel("한 주 공부 시간 " + Summary.durationText(report.study))
                                if report.desk > 0 { comparison(report) }
                            }
                            Spacer()
                            let met = report.keys.filter { key in
                                key <= model.today && StudyGoal.required(on:key) &&
                                  (model.history.days[key]?.study ?? 0) >= StudyGoal.minutes
                            }.count
                            HStack(spacing:7) {
                                Image(systemName:"flag").foregroundStyle(Color.sideAccent)
                                Text("목표 달성").foregroundStyle(Color.secondaryInk)
                                Text("\(met)일").fontWeight(.semibold)
                            }
                            .font(.system(size:14))
                            .help("월요일부터 토요일까지 8시간 이상 공부한 날")
                        }
                        if !model.history.unreadable.isDisjoint(with:report.keys) {
                            Label("열 수 없는 날짜를 제외한 통계예요.",systemImage:"exclamationmark.circle")
                                .foregroundStyle(Color.subtleInk)
                        }
                        if report.desk == 0 {
                            let pattern = StudyPatterns(history: model.history, weekEnd: report.keys.last ?? model.today, today: model.today)
                            ContentUnavailableView("이 주에 활동 기록이 없어요", systemImage:"chart.bar",
                                description:Text(current ? "오늘 화면에서 측정을 시작하면 여기에 모여요." : "다른 주의 기록을 확인해 보세요."))
                                .padding(.vertical, 20)
                            if pattern.overall != nil {
                                Divider()
                                PatternSummary(pattern: pattern)
                            }
                        } else {
                            barChart(report)
                            Divider()
                            WeeklyDetails(model: model, week: report)
                                .id(start)
                        }
                    }.frame(maxWidth:810,alignment:.leading).padding(.horizontal,32).padding(.vertical,29)
                        .frame(maxWidth:.infinity)
                }
            }
        }.background(Color.paper)
    }

    private func barChart(_ week: WeekMetrics) -> some View {
        let maxMinutes = max(600, (week.keys.compactMap { model.history.days[$0]?.study }.max() ?? 0) + 30)
        let height: CGFloat = 116
        let goal = height * CGFloat(StudyGoal.minutes) / CGFloat(maxMinutes)
        return HStack(alignment:.bottom, spacing:5) {
            Text("8시간").font(.system(size:12.5, weight:.medium)).foregroundStyle(Color.subtleInk)
                .frame(width:59, height: 16, alignment:.leading)
                .offset(y: -goal - 23)
            ForEach(week.keys,id:\.self) { key in
                let minutes = model.history.days[key]?.study ?? 0
                let today = key == model.today
                let future = key > model.today
                let unavailable = model.history.unreadable.contains(key)
                let weekday = StudyCalendar.weekdayNames[StudyCalendar.weekday(key)]
                let recorded = (model.history.days[key]?.desk ?? 0) > 0
                let time = unavailable ? "확인 불가" : (future ? "" : (recorded ? Summary.durationText(minutes) : "—"))
                Button { openDay(key) } label: {
                    VStack(spacing:9) {
                        Text(time).font(.system(size:13,weight:.medium)).monospacedDigit()
                            .lineLimit(1).minimumScaleFactor(0.78).frame(height:16)
                            .foregroundStyle(today || hovered == key ? Color.sideAccent : Color.secondaryInk)
                        ZStack(alignment:.bottom) {
                            Rectangle().fill(Color.rule).frame(height:1)
                            if StudyGoal.required(on:key) {
                                Path { path in
                                    path.move(to:CGPoint(x:0, y:height-goal))
                                    path.addLine(to:CGPoint(x:200, y:height-goal))
                                }.stroke(Color.subtleInk.opacity(0.62), style:StrokeStyle(lineWidth:1,dash:[3,4])).clipped()
                            }
                            if minutes > 0 && !future {
                                UnevenRoundedRectangle(topLeadingRadius:5,bottomLeadingRadius:1,bottomTrailingRadius:1,topTrailingRadius:5)
                                    .fill(today || hovered == key || (minutes >= StudyGoal.minutes && StudyGoal.required(on:key)) ? Color.studyAccent : Category.study.dailyColor)
                                    .frame(width:25,height:max(3,CGFloat(minutes) / CGFloat(maxMinutes) * height))
                            }
                        }.frame(height:height, alignment:.bottom)
                        Text(weekday).font(.system(size:13,weight:today ? .bold:.medium))
                            .foregroundStyle(today ? Color.studyAccent : Color.subtleInk)
                    }.frame(maxWidth:.infinity).padding(.vertical,6)
                        .background(hovered == key ? Color.studyAccent.opacity(0.055) : Color.clear,in:RoundedRectangle(cornerRadius:10))
                        .contentShape(Rectangle())
                }.buttonStyle(.plain).disabled(future)
                    .opacity(future ? 0.45 : 1)
                    .onHover { entered in
                        if entered && !future { hovered = key }
                        else if hovered == key { hovered = nil }
                    }
                    .help(StudyCalendar.dateAndWeekday(key) + "  " + time)
                    .accessibilityLabel(StudyCalendar.dateAndWeekday(key) + " " + time)
            }
        }
    }

    @ViewBuilder private func comparison(_ week: WeekMetrics) -> some View {
        let previous = StudyDay.move(start,by:-7)
        let last = model.history.week(containing:previous, through:current ? StudyDay.move(model.today,by:-7) : model.today)
        if last.desk > 0 && model.history.unreadable.isDisjoint(with:week.keys + last.keys) {
            let difference = week.study - last.study
            let day = StudyCalendar.weekday(model.today)
            let previousPeriod = !current || day == 6 ? "직전 주" :
                (day == 0 ? "지난주 월요일" : "지난주 월~" + StudyCalendar.weekdayNames[day] + "요일")
            let change = difference == 0 ? "동일" :
                Summary.durationText(abs(difference)) + (difference > 0 ? " 증가" : " 감소")
            let text = previousPeriod + " 대비 " + change
            Label(text,systemImage:difference > 0 ? "arrow.up.right" : (difference < 0 ? "arrow.down.right" : "equal"))
                .font(.system(size:13.5)).foregroundStyle(Color.subtleInk)
        }
    }
}

private struct WeeklyDetails: View {
    @ObservedObject var model: AppModel
    let week: WeekMetrics
    @State private var detail: WeekBreakdown?

    var body: some View {
        let keys = week.keys.filter { $0 <= model.today && model.history.days[$0] != nil }
        VStack(alignment: .leading, spacing: 23) {
            if let detail {
                if !detail.failed.isEmpty {
                    Label("일부 날짜의 활동을 열 수 없어요.", systemImage: "exclamationmark.circle")
                        .foregroundStyle(Color.subtleInk)
                }
                HourGrid(model: model, keys: week.keys, data: detail, today: model.today)
                Divider()
                PatternSummary(pattern: StudyPatterns(history: model.history, weekEnd: week.keys.last ?? model.today, today: model.today))
                Divider()
                WeeklyActivities(model: model, keys: keys, items: detail.activities)
            } else {
                ProgressView().controlSize(.small).frame(maxWidth: .infinity).padding()
            }
        }
        .task(id: keys.map { DayState(key: $0, total: model.history.days[$0]) }) {
            let result = await model.breakdown(for: keys)
            if !Task.isCancelled { detail = result }
        }
    }

    private struct DayState: Equatable {
        let key: String
        let total: DayMetrics?
    }
}

private struct HourGrid: View {
    let model: AppModel
    let keys: [String]
    let data: WeekBreakdown
    let today: String
    @State private var selection: StudyCell?
    @State private var hovered: StudyCell?

    private func tint(_ minutes: Int) -> Color {
        switch minutes {
        case ..<1: return Color.meter(0xedf0f4, 0x30373f)
        case ..<45: return Color.meter(0xdee1fb, 0x373c62)
        case ..<90: return Color.meter(0xbac1f4, 0x494f89)
        case ..<135: return Color.meter(0x8e98e8, 0x6471b9)
        case ..<180: return Category.study.dailyColor
        default: return Color.studyAccent
        }
    }

    var body: some View {
        VStack(alignment: .leading, spacing: 14) {
            HStack {
                Text("시간대별 공부").font(.system(size: 17, weight: .semibold))
                Spacer()
                HStack(spacing: 4) {
                    Text("0분").padding(.trailing, 3)
                    ForEach([0,1,45,90,135,180], id: \.self) { amount in
                        RoundedRectangle(cornerRadius: 3).fill(tint(amount)).frame(width: 12, height: 12)
                    }
                    Text("3시간 이상").padding(.leading, 3)
                }.font(.system(size: 12)).foregroundStyle(Color.subtleInk).accessibilityHidden(true)
            }
            VStack(spacing: 5) {
                HStack(spacing: 5) {
                    Color.clear.frame(width: 59, height: 16)
                    ForEach(keys, id: \.self) { key in
                        Text(StudyCalendar.weekdayNames[StudyCalendar.weekday(key)])
                            .foregroundStyle(key == today ? Color.studyAccent : Color.subtleInk)
                            .frame(maxWidth: .infinity)
                    }
                }.padding(.bottom, 2)
                ForEach(StudyCell.bands, id: \.self) { band in
                    HStack(spacing: 5) {
                        Text(StudyCell.label(band)).monospacedDigit().foregroundStyle(Color.subtleInk)
                            .frame(width: 59, alignment: .leading)
                        ForEach(keys, id: \.self) { key in
                            cell(StudyCell(key: key, band: band))
                        }
                    }
                }
            }.font(.system(size: 13, weight: .regular))
            Text("시간대를 선택하면 공부한 활동을 볼 수 있어요.")
                .font(.system(size:13)).foregroundStyle(Color.subtleInk)
        }
    }

    private func cell(_ id: StudyCell) -> some View {
        let amount = data.minutes(id)
        let date = StudyCalendar.dateAndWeekday(id.key)
        let time = StudyCell.label(id.band).replacingOccurrences(of: " – ", with: "시 – ") + "시"
        let measured = data.measured.contains(id)
        let label = date + "  " + time + "  " + (measured ? Summary.durationText(amount) : "기록 없음")
        let shape = RoundedRectangle(cornerRadius: 5, style: .continuous)
        let shown = Binding(get: { selection == id }, set: { if !$0 && selection == id { selection = nil } })
        return Button { selection = id } label: {
            shape.fill(tint(amount).opacity(measured ? 1 : 0.38))
                .overlay(shape.strokeBorder(hovered == id || selection == id ? Color.ink : .clear, lineWidth: 1.5))
                .frame(maxWidth: .infinity).frame(height: 22).contentShape(Rectangle())
        }.buttonStyle(.plain).disabled(amount == 0)
            .onHover { active in
                if active && amount > 0 { hovered = id }
                else if hovered == id { hovered = nil }
            }
            .help(label).accessibilityLabel(label)
            .popover(isPresented: shown) {
                let items = data.cells[id] ?? []
                VStack(alignment: .leading, spacing: 10) {
                    Text(date).font(.headline)
                    HStack {
                        Text(time)
                        Spacer()
                        Text(Summary.durationText(amount)).fontWeight(.semibold)
                    }.foregroundStyle(Color.subtleInk)
                    Divider()
                    ScrollView {
                        VStack(spacing: 7) {
                            ForEach(items) { item in
                                let row = HStack(spacing: 8) {
                                    ActivityIcon(item: item, inList: true)
                                    Text(item.displayName).lineLimit(1).help(item.displayName)
                                    Spacer()
                                    Text(item.durationLabel).monospacedDigit()
                                }.frame(height: 25)
                                if item.isChatStudy {
                                    ChatDisclosure(model: model, range: ChatRange(days: [id.key], band: id.band),
                                                   minutes: item.minutes) { row }
                                } else { row }
                            }
                        }
                    }.frame(height: min(216, CGFloat(items.count) * 32))
                }.padding(16).frame(width: 290)
            }
    }
}

struct PatternSummary: View {
    let pattern: StudyPatterns

    var body: some View {
        VStack(alignment: .leading, spacing: 16) {
            HStack(spacing: 9) {
                Text("공부 패턴").font(.system(size: 17, weight: .semibold))
                    .accessibilityAddTraits(.isHeader)
                Spacer()
                if pattern.todayPreview != nil {
                    Text("오늘 기록").font(.callout).foregroundStyle(Color.subtleInk)
                } else {
                    Text("최근 4주")
                        .font(.system(size: 12, weight: .medium)).foregroundStyle(Color.secondaryInk)
                        .padding(.horizontal, 8).padding(.vertical, 4)
                        .background(Color.rule.opacity(0.65), in: Capsule())
                    Text(StudyCalendar.short(pattern.start) + " – " + StudyCalendar.short(pattern.end))
                        .font(.callout).monospacedDigit().foregroundStyle(Color.subtleInk)
                }
            }
            if let total = pattern.overall, let peak = pattern.peakHour {
                highlights(start: total.clock, peak: peak)
                Grid(horizontalSpacing: 14, verticalSpacing: 11) {
                    GridRow {
                        Text("공부한 날").gridColumnAlignment(.leading)
                        Text("평균 시작").gridColumnAlignment(.trailing)
                        Text("정오까지").gridColumnAlignment(.trailing)
                        Text("오후 6시까지").gridColumnAlignment(.trailing)
                    }.font(.callout).foregroundStyle(Color.subtleInk)
                    if let met = pattern.reached { row("8시간 이상", met) }
                    if let shorter = pattern.shorter { row("8시간 미만", shorter) }
                }
                .font(.system(size: 14)).monospacedDigit()
                .padding(.horizontal, 4)
                // SwiftUI applies GridRow accessibility labels to individual cells.
                // Provide one spoken summary per group, outside the visual grid.
                .accessibilityRepresentation {
                    VStack {
                        if let met = pattern.reached { spokenRow("8시간 이상", met) }
                        if let shorter = pattern.shorter { spokenRow("8시간 미만", shorter) }
                    }
                }
                if let insight = pattern.insight {
                    Label(insight, systemImage: "lightbulb")
                        .font(.system(size: 13.5, weight: .medium)).foregroundStyle(Color.sideAccent)
                        .fixedSize(horizontal: false, vertical: true)
                }
            } else if let preview = pattern.todayPreview {
                highlights(start: preview.start, peak: preview.peak, live: true)
            } else {
                Text("이 기간에 공부한 기록이 없어요.")
                    .font(.callout).foregroundStyle(Color.subtleInk)
            }
        }
    }

    private func highlights(start: String, peak: Int, live: Bool = false) -> some View {
        let range = MinuteRecord.timeText(peak * 60) + " – " + MinuteRecord.timeText((peak + 1) % 24 * 60)
        return HStack(spacing: 0) {
            metric(live ? "첫 공부 시작" : "평균 공부 시작", icon: "clock", value: start)
                .help(live ? "오늘 처음 공부한 시각이에요." : "공부한 날의 첫 시작 시각을 평균 냈어요.")
            Rectangle().fill(Color.rule).frame(width: 1, height: 40)
            metric("가장 많이 공부한 시간대", icon: "chart.bar.fill", value: range)
                .help("한 시간씩 나눠 공부 시간이 가장 많이 쌓인 구간을 표시해요.")
        }
        .padding(.vertical, 15)
        .background(Color.side, in: RoundedRectangle(cornerRadius: 12, style: .continuous))
    }

    private func metric(_ label: String, icon: String, value: String) -> some View {
        VStack(alignment: .leading, spacing: 6) {
            HStack(spacing: 6) {
                Image(systemName: icon).foregroundStyle(Color.sideAccent).accessibilityHidden(true)
                Text(label).foregroundStyle(Color.secondaryInk)
            }.font(.system(size: 13, weight: .medium))
            Text(value).font(.system(size: 22, weight: .semibold, design: .rounded))
                .monospacedDigit().foregroundStyle(Color.ink)
        }
        .lineLimit(1).minimumScaleFactor(0.88)
        .frame(maxWidth: .infinity, alignment: .leading)
        .padding(.horizontal, 19)
        .accessibilityElement(children: .combine)
    }

    private func row(_ title: String, _ average: StudyPatterns.Average) -> some View {
        GridRow {
            HStack(spacing: 7) {
                Text(title).fontWeight(.medium)
                Text("\(average.count)일").font(.callout).foregroundStyle(Color.subtleInk)
            }.frame(maxWidth: .infinity, alignment: .leading)
            Text(average.clock).frame(maxWidth: .infinity, alignment: .trailing)
            Text(Summary.durationText(average.noon)).frame(maxWidth: .infinity, alignment: .trailing)
            Text(Summary.durationText(average.evening)).frame(maxWidth: .infinity, alignment: .trailing)
        }.lineLimit(1).minimumScaleFactor(0.88)
    }

    private func spokenRow(_ title: String, _ average: StudyPatterns.Average) -> some View {
        Text("\(title) \(average.count)일, 평균 시작 \(average.clock), 정오까지 \(Summary.durationText(average.noon)), 오후 6시까지 \(Summary.durationText(average.evening))")
            .accessibilityElement(children: .combine)
    }
}

private struct WeeklyActivities: View {
    let model: AppModel
    let keys: [String]
    let items: [Activity]
    @State private var expanded = false
    var body: some View {
        VStack(alignment: .leading, spacing: 13) {
            HStack {
                Text("활동별 공부 시간").font(.system(size: 17, weight: .semibold))
                Spacer()
                if items.count > 6 {
                    Button(expanded ? "접기" : "모두 보기 (\(items.count))") { expanded.toggle() }
                        .buttonStyle(.link)
                }
            }
            if items.isEmpty {
                Text("공부로 측정한 활동이 없어요.").foregroundStyle(Color.subtleInk)
            }
            ForEach(items.prefix(expanded ? items.count : 6)) { item in
                let row = HStack(spacing: 10) {
                    ActivityIcon(item: item, inList: true)
                    HStack(spacing: 6) {
                        Text(item.displayName).fontWeight(.medium).lineLimit(1).truncationMode(.middle)
                        if item.isChatStudy {
                            Image(systemName: "chevron.right").font(.caption2).foregroundStyle(Color.subtleInk)
                        }
                    }
                        .frame(width: 126, alignment: .leading).help(item.displayName)
                    GeometryReader { geo in
                        let share = CGFloat(item.minutes) / CGFloat(max(1, items.first?.minutes ?? 1))
                        Capsule().fill(Category.study.dailyColor).frame(width:max(3, geo.size.width * share))
                    }.frame(height: 7).accessibilityHidden(true)
                    Text(item.durationLabel).monospacedDigit()
                        .frame(width: 92, alignment: .trailing)
                }.font(.system(size:14)).frame(height:25).accessibilityElement(children: .combine)
                if item.isChatStudy {
                    ChatDisclosure(model: model, range: ChatRange(days: keys), minutes: item.minutes) { row }
                } else { row }
            }
        }
    }
}
