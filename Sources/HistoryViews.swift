import SwiftUI

struct StudyForecastLabel: View {
    let minutes: Int
    var compact = false

    var body: some View {
        TimelineView(.everyMinute) { clock in
            switch StudyGoal.forecast(minutes:minutes, at:clock.date) {
            case .attainable(let time):
                Text(time + (compact ? " 예상" : " 달성 예상"))
                    .monospacedDigit().foregroundStyle(compact ? Color.blueInk : Color.subtleInk)
                    .help("지금부터 쉬지 않고 공부하면 목표를 채우는 시각이에요.")
            case .beyondDay:
                Text(compact ? "새벽 5시 초기화" : "새벽 5시 전 달성 어려움")
                    .help("남은 공부 시간이 다음 학습일까지 남은 시간보다 길어요.")
            case .reached, .free:
                EmptyView()
            }
        }
    }
}

struct StreakLabel: View {
    let days: Int
    var body: some View {
        HStack(spacing:5) {
            Image(systemName:"flame.fill").foregroundStyle(Color.meter(0xef7834,0xff9e55))
            Text("\(days)일 연속").monospacedDigit().fontWeight(.semibold)
        }.font(.system(size:13)).accessibilityElement(children:.combine)
        .accessibilityLabel("\(days)일 연속 학습")
    }
}

struct ReportBar<Controls: View>: View {
    let title: String
    @ViewBuilder let controls: () -> Controls
    var body: some View {
        HStack(spacing:14) {
            Text(title).font(.system(size:20,weight:.semibold)).accessibilityAddTraits(.isHeader)
                .allowsHitTesting(false)
            Spacer()
            controls().font(.system(size: 14)).foregroundStyle(Color.secondaryInk)
        }.padding(.horizontal,32).frame(height:64)
        .background(WindowDragArea())
    }
}

struct PeriodArrows: View {
    let label: String
    let atLatest: Bool
    let previous: () -> Void
    let next: () -> Void
    var body: some View {
        HStack(spacing:4) {
            Button(action:previous) { Image(systemName:"chevron.left").frame(width:30,height:30).contentShape(Rectangle()) }
                .accessibilityLabel("이전 " + label).keyboardShortcut("[",modifiers:.command)
            Button(action:next) { Image(systemName:"chevron.right").frame(width:30,height:30).contentShape(Rectangle()) }
                .accessibilityLabel("다음 " + label).disabled(atLatest).keyboardShortcut("]",modifiers:.command)
        }.buttonStyle(.plain).font(.system(size:12,weight:.medium)).foregroundStyle(Color.secondaryInk)
    }
}

struct StudyHistoryPage: View {
    @ObservedObject var model: AppModel
    @Binding var offset: Int
    let openDay: (String) -> Void
    @State private var pick = false
    @State private var selectedDate = Date()
    @State private var hovered: String?
    private let columns = 20

    private var keys: [String] {
        let start = StudyDay.move(StudyCalendar.monday(model.today), by: (offset - columns + 1)*7)
        return (0..<(columns*7)).map { StudyDay.move(start, by:$0) }
    }

    var body: some View {
        let range = keys
        let today = model.today
        let available = range.filter { $0 <= today }
        let active = available.filter { (model.history.days[$0]?.study ?? 0) > 0 }
        let last = available.last ?? today
        let first = available.first ?? last
        let period = "\(first.prefix(4))년 " + StudyCalendar.short(first) + " – " +
            (first.prefix(4) == last.prefix(4) ? "" : "\(last.prefix(4))년 ") + StudyCalendar.short(last)
        VStack(spacing:0) {
            ReportBar(title:"지난 기록") {
                Button {
                    selectedDate = StudyCalendar.date(last) ?? Date()
                    pick.toggle()
                } label: { Label("날짜 찾기", systemImage:"calendar") }
                    .buttonStyle(.plain).foregroundStyle(Color.secondaryInk)
                    .popover(isPresented:$pick) {
                        VStack(alignment:.trailing,spacing:10) {
                            DatePicker("공부한 날", selection:$selectedDate,
                                       in: ...(StudyCalendar.date(today) ?? Date()).addingTimeInterval(43199),
                                       displayedComponents:.date)
                                .datePickerStyle(.graphical).labelsHidden()
                                .environment(\.locale,Locale(identifier:"ko_KR"))
                                .environment(\.timeZone,StudyDay.seoul.timeZone)
                            Button("기록 보기") {
                                pick = false
                                openDay(StudyDay.calendarKey(selectedDate,calendar:StudyDay.seoul))
                            }.keyboardShortcut(.defaultAction)
                        }.padding(14)
                    }
            }
            Divider()
            if !model.historyReady {
                ProgressView().frame(maxWidth:.infinity,maxHeight:.infinity)
            } else {
                ScrollView {
                    VStack(alignment:.leading,spacing:19) {
                        HStack(spacing: 10) {
                            if model.streak > 0 {
                                Image(systemName: "flame.fill")
                                    .font(.system(size: 20)).foregroundStyle(Color.studyAccent)
                                    .accessibilityHidden(true)
                                Text("\(model.streak)일 연속 공부")
                                    .font(.system(size: 23, weight: .semibold)).monospacedDigit()
                            } else {
                                Text("공부한 날").font(.system(size: 23, weight: .semibold))
                            }
                            Spacer(minLength: 8)
                            if offset != 0 {
                                Button("최근 기록") { offset = 0; hovered = nil }.buttonStyle(.link)
                            }
                            Text(period).font(.system(size: 13, weight: .medium))
                                .monospacedDigit().foregroundStyle(Color.secondaryInk)
                                .lineLimit(1).minimumScaleFactor(0.84)
                            PeriodArrows(label: "20주", atLatest: offset == 0,
                                         previous: { offset -= columns; hovered = nil },
                                         next: { offset = min(offset + columns, 0); hovered = nil })
                        }
                        StudyLawn(keys: range, today: today, history: model.history, hovered: $hovered, openDay: openDay)
                        HStack(spacing: 8) {
                            if let hovered, hovered <= today {
                                Text(StudyCalendar.dateAndWeekday(hovered))
                                Text(model.history.unreadable.contains(hovered) ? "확인 불가" : Summary.durationText(model.history.days[hovered]?.study ?? 0))
                                    .fontWeight(.semibold).monospacedDigit().foregroundStyle(Color.ink)
                            } else {
                                Text("일요일은 쉬어도 연속 기록이 이어져요.")
                            }
                            Spacer(minLength: 4)
                            HStack(spacing: 4) {
                                Text("0분").padding(.trailing, 2)
                                ForEach([0,1,120,240,360,480],id: \.self) { value in
                                    RoundedRectangle(cornerRadius: 3).fill(StudyLawn.tint(value))
                                        .frame(width: 12, height: 12)
                                }
                                Text("8시간 이상").padding(.leading, 2)
                                Image(systemName: "checkmark").font(.system(size: 10, weight: .bold))
                                    .foregroundStyle(Color.studyAccent).padding(.leading, 10)
                                Text("목표 달성")
                            }
                        }
                        .font(.system(size: 12)).foregroundStyle(Color.subtleInk)
                        .padding(.top, -6)
                        if !model.history.unreadable.isDisjoint(with:available) {
                            Label("읽지 못한 날짜는 집계에서 빠졌어요.",systemImage:"exclamationmark.circle").foregroundStyle(Color.subtleInk)
                        }
                        Rectangle().fill(Color.rule).frame(height: 1).padding(.vertical, 4)
                        if offset == 0 {
                            StudyTrendSection(history: model.history, today: today).equatable()
                            Rectangle().fill(Color.rule).frame(height: 1).padding(.vertical, 4)
                        }
                        HStack {
                            Text("공부 기록").font(.system(size:17,weight:.semibold)).accessibilityAddTraits(.isHeader)
                            Spacer()
                            Text("총 \(active.count)일").font(.system(size: 13)).foregroundStyle(Color.subtleInk)
                        }
                        if active.isEmpty {
                            Text("이 기간에 공부한 기록이 없어요.").foregroundStyle(Color.subtleInk)
                        }
                        LazyVStack(spacing:0) {
                            ForEach(Array(active.reversed()),id:\.self) { day in
                                Button { openDay(day) } label: {
                                    HStack(spacing:12) {
                                        let minutes = model.history.days[day]?.study ?? 0
                                        Text(StudyCalendar.short(day)).font(.system(size: 14.5, weight: .medium))
                                        Text(StudyCalendar.weekdayNames[StudyCalendar.weekday(day)] + "요일")
                                            .font(.system(size: 13)).foregroundStyle(Color.subtleInk)
                                        Spacer()
                                        if minutes >= StudyGoal.minutes && StudyGoal.required(on:day) {
                                            Image(systemName:"checkmark.circle.fill").foregroundStyle(Color.studyAccent).accessibilityLabel("목표 달성")
                                        }
                                        Text(Summary.durationText(minutes)).font(.system(size: 14.5, weight: .medium)).monospacedDigit()
                                        Image(systemName:"chevron.right").font(.caption).foregroundStyle(Color.subtleInk)
                                    }.frame(height:46).contentShape(Rectangle())
                                }.buttonStyle(.plain)
                                Rectangle().fill(Color.rule).frame(height: 1)
                            }
                        }.padding(.top,-9)
                    }.frame(maxWidth:810, alignment:.leading)
                        .padding(.horizontal,32).padding(.vertical,28).frame(maxWidth:.infinity)
                }
            }
        }.background(Color.paper)
    }
}

private struct StudyLawn: View {
    let keys: [String]
    let today: String
    let history: StudyHistory
    @Binding var hovered: String?
    let openDay: (String) -> Void
    static func tint(_ minutes: Int) -> Color {
        switch minutes {
        case ..<1: return Color.meter(0xf0f0f3,0x303036)
        case ..<120: return Color.meter(0xe3e4f9,0x3b3c5c)
        case ..<240: return Color.meter(0xc8ccf7,0x4b5087)
        case ..<360: return Color.meter(0xa1a8ed,0x646cb3)
        case ..<480: return Color.meter(0x858ce3,0x8289de)
        default: return Color.meter(0x6261da,0xa2a4ff)
        }
    }
    private let gap: CGFloat = 5
    var body: some View {
        HStack(alignment:.top, spacing:gap) {
            VStack(spacing:gap) {
                Color.clear.frame(height:18)
                ForEach(0..<7,id:\.self) { index in
                    Text(StudyCalendar.weekdayNames[index])
                        .font(.system(size: 12, weight: .medium)).foregroundStyle(Color.subtleInk)
                        .frame(maxWidth:.infinity).frame(height: 21)
                }
            }.frame(width:22)
            ForEach(0..<(keys.count/7),id:\.self) { column in
                VStack(spacing:gap) {
                    let monday = keys[column*7]
                    let label = Int(monday.suffix(2)) ?? 0
                    let month = Int(monday.dropFirst(5).prefix(2)) ?? 0
                    Color.clear.frame(height:18).overlay(alignment:.leading) {
                        if label <= 7 && monday <= today {
                            Text("\(month)월").font(.system(size: 12, weight: .medium)).foregroundStyle(Color.subtleInk).fixedSize()
                        }
                    }
                    ForEach(0..<7,id:\.self) { index in
                        let key = keys[7*column+index]
                        let n = history.days[key]?.study ?? 0
                        let broken = history.unreadable.contains(key)
                        let future = key > today
                        let achieved = n >= StudyGoal.minutes && index != 6
                        Button { openDay(key) } label: {
                            RoundedRectangle(cornerRadius:5,style:.continuous)
                                .fill(future ? Color.clear : Self.tint(n))
                                .overlay {
                                    if broken || achieved {
                                        Image(systemName:broken ? "exclamationmark" : "checkmark")
                                            .font(.system(size: broken ? 10 : 7.5, weight: .semibold))
                                            .foregroundStyle(broken ? Color.subtleInk : Color.meter(0xffffff,0x1c2025))
                                    }
                                }
                                .overlay {
                                    if hovered == key || key == today {
                                        RoundedRectangle(cornerRadius:6).strokeBorder(Color.studyAccent,lineWidth:1.5).padding(-2)
                                    }
                                }
                                .frame(height: 21)
                                .contentShape(Rectangle())
                        }.buttonStyle(.plain).disabled(future)
                            .accessibilityHidden(future)
                            .accessibilityLabel(StudyCalendar.dateAndWeekday(key) + " " + (broken ? "확인 불가" : Summary.durationText(n)) + (achieved ? " 목표 달성" : ""))
                            .onHover { active in
                                if active && !future { hovered = key }
                                else if hovered == key { hovered = nil }
                            }
                    }
                }
            }
        }
    }
}

private struct StudyTrendSection: View, Equatable {
    let history: StudyHistory
    let today: String

    var body: some View {
        TrendChart(report: StudyTrends(history: history, today: today))
    }
}

private struct TrendChart: View {
    let report: StudyTrends
    @State private var hovered: String?

    private func range(_ week: StudyTrends.Week) -> String {
        let start = week.monday
        let end = StudyDay.move(start, by: 6)
        let year = start.prefix(4) == end.prefix(4) ? "" : String(end.prefix(4)) + "년 "
        return String(start.prefix(4)) + "년 " + StudyCalendar.short(start) + " – " + year + StudyCalendar.short(end)
    }

    private func description(_ week: StudyTrends.Week) -> String {
        guard week.available else { return week.unreadable ? "확인 불가" : "측정 기록 없음" }
        return Summary.durationText(week.minutes) + ", 8시간 달성 \(week.goalDays)일"
    }

    private var comparison: String? {
        guard let current = report.average, let previous = report.priorAverage else { return nil }
        if current == previous { return "직전 4주와 같아요" }
        return "직전 4주보다 " + Summary.durationText(abs(current - previous)) +
            (current > previous ? " 증가" : " 감소")
    }

    var body: some View {
        VStack(alignment: .leading, spacing: 17) {
            HStack {
                Text("최근 8주").font(.system(size: 17, weight: .semibold)).accessibilityAddTraits(.isHeader)
                Spacer()
                if let week = report.weeks.first(where: { $0.monday == hovered }) {
                    Text(range(week)).monospacedDigit().foregroundStyle(Color.subtleInk)
                    Text(week.available ? "8시간 달성 \(week.goalDays)일" : description(week))
                        .foregroundStyle(Color.secondaryInk).fontWeight(.medium)
                } else {
                    Text("지난주까지").foregroundStyle(Color.subtleInk)
                }
            }.font(.callout)
            if report.average != nil || report.best != nil {
                HStack(alignment: .top, spacing: 24) {
                    if let average = report.average {
                        summary("4주 평균", minutes: average, note: comparison ?? "지난 4주간 주당 공부 시간")
                    }
                    if let best = report.best {
                        summary("역대 최고", minutes: best.minutes, note: range(best))
                    }
                }
            }
            if report.weeks.contains(where: { $0.measured || $0.unreadable }) {
                let peak = max(1, report.weeks.filter { $0.available }.map { $0.minutes }.max() ?? 0)
                HStack(alignment: .bottom, spacing: 3) {
                    ForEach(report.weeks, id: \.monday) { week in
                        column(week, peak: peak)
                    }
                }.font(.system(size: 12, weight: .medium)).monospacedDigit()
            } else {
                Text("지난주까지 측정한 기록이 없어요.").foregroundStyle(Color.subtleInk)
            }
        }
    }

    private func summary(_ name: String, minutes: Int, note: String) -> some View {
        VStack(alignment: .leading, spacing: 5) {
            HStack(alignment: .firstTextBaseline, spacing: 10) {
                Text(name).font(.system(size: 13, weight: .medium)).foregroundStyle(Color.secondaryInk)
                Text(Summary.durationText(minutes))
                    .font(.system(size: 20, weight: .semibold, design: .rounded)).monospacedDigit()
            }
            Text(note).font(.system(size: 12)).foregroundStyle(Color.subtleInk)
        }
        .frame(maxWidth: .infinity, alignment: .leading)
        .accessibilityElement(children: .combine)
    }

    private func column(_ week: StudyTrends.Week, peak: Int) -> some View {
        let month = Int(week.monday.dropFirst(5).prefix(2)) ?? 0
        let day = Int(week.monday.suffix(2)) ?? 0
        let selected = hovered == week.monday
        let accent = selected || week.monday == report.best?.monday
        return VStack(spacing: 8) {
            ViewThatFits(in: .horizontal) {
                Text(week.available ? Summary.durationText(week.minutes) : (week.unreadable ? "!" : "—"))
                    .fixedSize().padding(.horizontal,7)
                Text(week.available ? String(format:"%d:%02d",week.minutes / 60, week.minutes % 60) : (week.unreadable ? "!" : "—"))
                    .fixedSize()
            }
            .foregroundStyle(accent ? Color.sideAccent : Color.secondaryInk)
            .fontWeight(accent ? .semibold : .medium)
            ZStack(alignment: .bottom) {
                if week.available && week.minutes > 0 {
                    RoundedRectangle(cornerRadius: 4)
                        .fill(accent ? Color.studyAccent : Color.meter(0xb1b7ee, 0x6e76be))
                        .frame(width: 24, height: max(3, 58 * CGFloat(week.minutes) / CGFloat(peak)))
                } else {
                    Capsule().fill(Color.rule).frame(width: 22, height: 2)
                }
            }.frame(height: 58, alignment: .bottom)
            Text("\(month)/\(day)").foregroundStyle(Color.subtleInk)
        }
        .frame(maxWidth: .infinity)
        .lineLimit(1).minimumScaleFactor(0.85)
        .contentShape(Rectangle())
        .onHover { inside in
            if inside { hovered = week.monday }
            else if selected { hovered = nil }
        }
        .help(range(week) + "\n" + description(week))
        .accessibilityElement(children: .ignore)
        .accessibilityLabel(range(week) + ", " + description(week))
    }
}
