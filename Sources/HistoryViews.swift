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
    var compact = false
    @ViewBuilder let controls: () -> Controls
    var body: some View {
        HStack(spacing:14) {
            Text(title).font(.system(size: compact ? 18 : 20,weight:.semibold)).accessibilityAddTraits(.isHeader)
                .allowsHitTesting(false)
            Spacer()
            controls().font(.system(size: compact ? 13 : 14)).foregroundStyle(Color.secondaryInk)
        }.padding(.horizontal, compact ? 25 : 33).frame(height: compact ? 56 : 64)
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

private struct JournalLayout {
    let compact: Bool
    let width: CGFloat
    let gap: CGFloat
    let columns: Int
    let tile: CGFloat
    let panelHeight: CGFloat

    init(_ size: CGSize) {
        compact = size.width < 735 || size.height < 680
        width = min(920, max(1, size.width - (compact ? 50 : 66)))
        gap = compact ? 4 : 5
        let usable = width - 24
        columns = min(52, max(9, Int((usable / (compact ? 20 : 27)).rounded())))
        tile = max(8, usable / CGFloat(columns) - gap)
        // Keep the two cards level and use any extra height for the plot and more rows.
        let fixed = compact ? 242.0 : 320.0
        panelHeight = min(385, max(compact ? 164 : 215, size.height - fixed - 7 * tile))
    }

    var paneGap: CGFloat { compact ? 12 : 19 }
    var chartWidth: CGFloat { (width - paneGap) * (compact ? 1.23 / 2.23 : 1.45 / 2.45) }
}

struct StudyHistoryPage: View {
    @ObservedObject var model: AppModel
    @Binding var selection: String?
    let returnToWeek: Bool
    let backToWeek: () -> Void
    let openDay: (String) -> Void
    @State private var pick = false
    @State private var selectedDate = Date()
    @State private var anchor: String?
    @Environment(\.accessibilityReduceMotion) private var reduceMotion

    private var day: String { min(selection ?? model.today, model.today) }

    var body: some View {
        GeometryReader { proxy in
            let layout = JournalLayout(proxy.size)
            let small = layout.compact
            VStack(spacing: 0) {
                ReportBar(title: "일별 기록", compact: small) {
                    if returnToWeek {
                        Button(action: backToWeek) {
                            Label("주간 통계로", systemImage: "chevron.backward")
                        }.buttonStyle(.plain).foregroundStyle(Color.sideAccent)
                    }
                    calendarButton
                }
                Rectangle().fill(Color.rule).frame(height: 1)
                if model.historyReady {
                    ScrollView {
                        VStack(alignment: .leading, spacing: 0) {
                            StudyLawn(layout: layout, first: startWeek(layout.columns), selected: day,
                                      today: model.today, history: model.history, streak: model.streak) {
                                select($0, columns: layout.columns)
                            }
                            .padding(.top, small ? 13 : 21)
                            .padding(.bottom, small ? 15 : 23)
                            Rectangle().fill(Color.rule).frame(height: 1)
                            navigation(layout)
                            if model.day != day {
                                ProgressView().frame(maxWidth: .infinity).frame(height: layout.panelHeight)
                            } else if let metrics = model.history.days[day], metrics.studyMS > 0 {
                                panels(layout, metrics: metrics)
                            } else {
                                empty(layout)
                            }
                        }
                        .frame(width: layout.width)
                        .padding(.bottom, small ? 14 : 27)
                        .frame(maxWidth: .infinity)
                    }.scrollBounceBehavior(.basedOnSize)
                } else {
                    ProgressView().frame(maxWidth: .infinity, maxHeight: .infinity)
                }
            }
        }
        .background(Color.paper)
        .onChange(of: day, initial: true) { _, key in
            if model.day != key { model.showDay(key) }
        }
        .onChange(of: model.day) { _, key in
            // Starting measurement from the menu bar may switch the model back to today.
            if key == model.today && key != day { selection = nil; anchor = nil }
        }
    }

    private var calendarButton: some View {
        Button {
            selectedDate = StudyCalendar.date(day) ?? Date()
            pick.toggle()
        } label: {
            Label("날짜 찾기", systemImage: "calendar")
        }
        .buttonStyle(.plain).foregroundStyle(Color.secondaryInk)
        .popover(isPresented: $pick) {
            VStack(alignment: .trailing, spacing: 10) {
                DatePicker("공부한 날", selection: $selectedDate,
                           in: ...(StudyCalendar.date(model.today) ?? Date()).addingTimeInterval(43199),
                           displayedComponents: .date)
                    .datePickerStyle(.graphical).labelsHidden()
                    .environment(\.locale, Locale(identifier: "ko_KR"))
                    .environment(\.timeZone, StudyDay.seoul.timeZone)
                Button("기록 보기") {
                    pick = false
                    anchor = nil
                    let date = StudyDay.calendarKey(selectedDate, calendar: StudyDay.seoul)
                    selection = date < model.today ? date : nil
                }.keyboardShortcut(.defaultAction)
            }.padding(14)
        }
    }

    // Keep a clicked tile in place. Recenter only when paging beyond the visible weeks.
    private func startWeek(_ count: Int) -> String {
        let latest = StudyDay.move(StudyCalendar.monday(model.today), by: -(count - 1) * 7)
        if let anchor, day >= anchor, day < StudyDay.move(anchor, by: count * 7) {
            return min(latest, anchor)
        }
        return day >= latest ? latest : StudyDay.move(StudyCalendar.monday(day), by: -(count * 3 / 5) * 7)
    }

    private func select(_ date: String, columns: Int) {
        guard date <= model.today else { return }
        anchor = date == model.today ? nil : startWeek(columns)
        if date != model.day { model.showDay(date) }
        selection = date == model.today ? nil : date
    }

    private func navigation(_ layout: JournalLayout) -> some View {
        let today = model.today
        let year = day.prefix(4) == today.prefix(4) ? "" : String(day.prefix(4)) + "년 "
        return HStack(spacing: 10) {
            Button { select(StudyDay.move(day, by: -1), columns: layout.columns) } label: {
                Image(systemName: "chevron.left").frame(width: 20, height: 30).contentShape(Rectangle())
            }.accessibilityLabel("이전 날").keyboardShortcut("[", modifiers: .command)
            Text(year + StudyCalendar.dateAndWeekday(day))
                .font(.system(size: layout.compact ? 15 : 16.5, weight: .semibold))
                .monospacedDigit().foregroundStyle(Color.ink)
                .accessibilityAddTraits(.isHeader)
            Button { select(StudyDay.move(day, by: 1), columns: layout.columns) } label: {
                Image(systemName: "chevron.right").frame(width: 20, height: 30).contentShape(Rectangle())
            }.accessibilityLabel("다음 날").keyboardShortcut("]", modifiers: .command).disabled(day == today)
            Spacer()
            Button("오늘로") { select(today, columns: layout.columns) }
                .font(.system(size: layout.compact ? 12 : 13, weight: .medium))
                .foregroundStyle(Color.sideAccent).disabled(day == today)
        }
        .font(.system(size: 12, weight: .medium)).foregroundStyle(Color.secondaryInk)
        .buttonStyle(.plain).frame(height: layout.compact ? 45 : 65)
    }

    private func panels(_ layout: JournalLayout, metrics: DayMetrics) -> some View {
        let small = layout.compact
        let titleHeight: CGFloat = small ? 25 : 32
        return HStack(alignment: .top, spacing: layout.paneGap) {
            VStack(alignment: .leading, spacing: 0) {
                Button { openDay(day) } label: {
                    HStack(spacing: 6) {
                        Text("공부 시간")
                        Image(systemName: "chevron.right").font(.system(size: 10, weight: .medium))
                            .foregroundStyle(Color.subtleInk)
                    }
                    .frame(height: titleHeight, alignment: .top).contentShape(Rectangle())
                }
                .buttonStyle(.plain)
                .help("상세 기록을 보고 분류를 수정해요.")
                .accessibilityLabel("공부 시간 상세 보기")
                DayChart(day: day, records: model.records, metrics: metrics, layout: layout)
                    .frame(height: layout.panelHeight).meterOutline(compact: small)
            }.frame(width: layout.chartWidth)
            VStack(alignment: .leading, spacing: 0) {
                Text("공부 내역").accessibilityAddTraits(.isHeader)
                    .frame(height: titleHeight, alignment: .top)
                HistoricalActivities(model: model, day: day, records: model.records, compact: small)
                    .id(day)
                    .padding(.horizontal, small ? 12 : 18).padding(.vertical, small ? 7 : 10)
                    .frame(maxWidth: .infinity).frame(height: layout.panelHeight)
                    .meterOutline(compact: small)
                    .transition(.opacity)
                    .animation(reduceMotion ? nil : .easeOut(duration: 0.16), value: day)
            }
        }
        .font(.system(size: small ? 14 : 15.5, weight: .semibold))
    }

    private func nearestRecord() -> String? {
        guard let reference = StudyCalendar.date(day) else { return nil }
        let today = model.today
        var result: String?
        var distance = TimeInterval.infinity
        for (key, metrics) in model.history.days where metrics.studyMS > 0 && key <= today {
            guard let date = StudyCalendar.date(key) else { continue }
            let difference = abs(date.timeIntervalSince(reference))
            if difference < distance || (difference == distance && key > (result ?? "")) {
                result = key
                distance = difference
            }
        }
        return result
    }

    private func empty(_ layout: JournalLayout) -> some View {
        let failed = model.history.unreadable.contains(day)
        return VStack(spacing: 13) {
            Image(systemName: failed ? "exclamationmark.circle" : "calendar")
                .font(.system(size: 21)).foregroundStyle(Color.subtleInk)
            Text(failed ? "이날의 기록을 읽지 못했어요." : "이날은 공부 기록이 없어요.")
                .font(.system(size: 15, weight: .medium))
            HStack(spacing: 14) {
                if failed {
                    Button("다시 불러오기") { model.showDay(day) }
                } else if !model.records.isEmpty {
                    Button("전체 활동 보기") { openDay(day) }
                }
                if let nearby = nearestRecord() {
                    Button("가장 가까운 기록 보기") { select(nearby, columns: layout.columns) }
                }
            }.buttonStyle(.plain).foregroundStyle(Color.sideAccent)
        }
        .frame(maxWidth: .infinity).frame(height: layout.panelHeight)
        .meterOutline(compact: layout.compact)
    }
}

private struct DayChart: View {
    let day: String
    let records: [MinuteRecord]
    let metrics: DayMetrics
    let layout: JournalLayout
    @Environment(\.accessibilityReduceMotion) private var reduceMotion

    // Use the exact end of the slice that crossed eight hours, including partial minutes.
    private var goalTime: String? {
        guard metrics.study >= StudyGoal.minutes, StudyGoal.required(on: day) else { return nil }
        var remaining = StudyGoal.minutes * 60_000
        for row in MinuteRecord.validated(records).sorted(by: { $0.startMS < $1.startMS }) where row.category == .study {
            if row.elapsed >= remaining {
                return MinuteRecord.timeText(position: (row.startMS + remaining) / 60_000)
            }
            remaining -= row.elapsed
        }
        return nil
    }

    private func stamp(_ title: String, value: String, icon: String) -> some View {
        HStack(spacing: 5) {
            Image(systemName: icon).font(.system(size: layout.compact ? 10 : 11))
                .foregroundStyle(icon == "clock" ? Color.subtleInk : Color.sideAccent)
                .accessibilityHidden(true)
            Text(title).foregroundStyle(Color.subtleInk)
            Text(value).fontWeight(.semibold).monospacedDigit()
        }
        .font(.system(size: layout.compact ? 12 : 13))
        .fixedSize().accessibilityElement(children: .combine)
    }

    var body: some View {
        let small = layout.compact
        let plotHeight = layout.panelHeight - (small ? 117 : 157)
        VStack(spacing: 0) {
            HStack(spacing: 5) {
                if metrics.study == 0 {
                    Text("1분 미만").font(.system(size: small ? 22 : 28, weight: .semibold))
                } else {
                    StudyDurationLabel(minutes: metrics.study, size: small ? 35 : 44)
                        .minimumScaleFactor(0.78)
                }
                Spacer(minLength: 0)
                VStack(alignment: .leading, spacing: small ? 3 : 5) {
                    if let first = metrics.firstStudy {
                        stamp("첫 공부", value: MinuteRecord.timeText(position: first), icon: "clock")
                    }
                    if let goalTime { stamp("목표 달성", value: goalTime, icon: "checkmark.circle") }
                }
            }
            .frame(height: small ? 41 : 51)
            Spacer(minLength: 16)
            TimelineView(.everyMinute) { clock in
                let now = StudyDay.seoul.component(.hour, from: clock.date)
                let hour = day == StudyDay.key(clock.date) ? (now + 24 - StudyDay.startHour) % 24 : 24
                HourlyPlot(bins: Summary.hourly(records), currentHour: hour,
                           expanded: false, compact: small, height: plotHeight)
            }
        }
        .padding(.horizontal, small ? 15 : 21)
        .padding(.top, small ? 13 : 20).padding(.bottom, small ? 20 : 27)
        .animation(reduceMotion ? nil : .easeOut(duration: 0.24), value: day)
    }
}

private struct StudyLawn: View {
    let layout: JournalLayout
    let first: String
    let selected: String
    let today: String
    let history: StudyHistory
    let streak: Int
    let select: (String) -> Void
    @State private var hovered: String?
    @Environment(\.accessibilityReduceMotion) private var reduceMotion

    private static let colors = [
        Color.meter(0xeeeef2, 0x33343b), Color.meter(0xd9dafa, 0x41446a),
        Color.meter(0xb3b6f4, 0x595a91), Color.meter(0x878be9, 0x7174bc),
        Color.meter(0x7070e2, 0x8a8ce2), Color.meter(0x5653d8, 0xa5a6ff)
    ]

    private func tint(_ metrics: DayMetrics?) -> Color {
        guard let metrics, metrics.studyMS > 0 else { return Self.colors[0] }
        switch metrics.study {
        case ..<180: return Self.colors[1]
        case ..<300: return Self.colors[2]
        case ..<420: return Self.colors[3]
        case ..<480: return Self.colors[4]
        default: return Self.colors[5]
        }
    }

    private func description(_ day: String) -> String {
        let amount: String
        if history.unreadable.contains(day) { amount = "확인 불가" }
        else if let stats = history.days[day], stats.studyMS > 0 {
            amount = stats.study > 0 ? Summary.durationText(stats.study) : "1분 미만"
        } else { amount = "기록 없음" }
        return StudyCalendar.dateAndWeekday(day) + "  " + amount
    }

    private var headline: some View {
        let small = layout.compact
        let dot: CGFloat = small ? 8.5 : 10
        return HStack(spacing: 6) {
            Image(systemName: "flame.fill").foregroundStyle(Color.studyAccent).accessibilityHidden(true)
            Text("\(streak)일 연속").fontWeight(.semibold)
                .accessibilityLabel("\(streak)일 연속 학습")
                .help("일요일은 쉬어도 연속 기록이 이어져요.")
            Spacer()
            if let hovered {
                Text(description(hovered))
                    .foregroundStyle(Color.secondaryInk).font(.system(size: small ? 12 : 13))
                    .monospacedDigit().lineLimit(1)
            }
            Spacer()
            HStack(spacing: 3.5) {
                Text("0분")
                ForEach(Self.colors.indices, id: \.self) { i in
                    RoundedRectangle(cornerRadius: 2.7).fill(Self.colors[i]).frame(width: dot, height: dot)
                }
                Text("8시간 이상")
            }
            .font(.system(size: small ? 11 : 11.5)).foregroundStyle(Color.subtleInk)
            .accessibilityElement(children: .ignore).accessibilityLabel("0분부터 8시간 이상까지 6단계")
        }.font(.system(size: small ? 13 : 14)).frame(height: small ? 19 : 20)
    }

    private func monthTitle(_ date: String, index: Int) -> String {
        let month = Int(date.dropFirst(5).prefix(2)) ?? 0
        if index == 0 {
            let next = StudyDay.move(date, by: 7)
            return "\(Int(next.dropFirst(5).prefix(2)) ?? month)월"
        }
        let number = Int(date.suffix(2)) ?? 0
        return index >= 2 && index + 1 < layout.columns && number <= 7 ? "\(month)월" : ""
    }

    var body: some View {
        let small = layout.compact
        let height: CGFloat = small ? 14 : 17
        VStack(spacing: small ? 7 : 13) {
            headline
            HStack(alignment: .top, spacing: layout.gap) {
                VStack(alignment: .leading, spacing: layout.gap) {
                    Color.clear.frame(height: height)
                    ForEach(0..<7, id: \.self) { i in
                        Text(i.isMultiple(of: 2) ? StudyCalendar.weekdayNames[i] : "")
                            .frame(height: layout.tile)
                    }
                }.frame(width: 20, alignment: .leading).accessibilityHidden(true)
                ForEach(0..<layout.columns, id: \.self) { index in
                    let week = StudyDay.move(first, by: 7 * index)
                    VStack(alignment: .leading, spacing: layout.gap) {
                        Color.clear.frame(height: height).overlay(alignment: .leading) {
                            Text(monthTitle(week, index: index)).fixedSize().accessibilityHidden(true)
                        }
                        ForEach(0..<7, id: \.self) { i in
                            let key = StudyDay.move(week, by: i)
                            if key > today {
                                Color.clear.frame(width: layout.tile, height: layout.tile)
                            } else {
                                tile(key)
                            }
                        }
                    }.frame(width: layout.tile)
                }
            }
            .font(.system(size: small ? 10.5 : 11.5)).foregroundStyle(Color.subtleInk)
            .onChange(of: first) { hovered = nil }
        }
    }

    private func tile(_ key: String) -> some View {
        let edge = layout.tile
        let radius = edge * 0.245
        let active = key == selected
        let highlight = key == hovered
        return Button { select(key) } label: {
            RoundedRectangle(cornerRadius: radius)
                .fill(tint(history.days[key]))
                .frame(width: edge, height: edge)
                .overlay {
                    if history.unreadable.contains(key) {
                        Image(systemName: "exclamationmark").font(.system(size: 10, weight: .semibold))
                    }
                    if active || highlight {
                        RoundedRectangle(cornerRadius: radius + 2)
                            .strokeBorder(active ? Color.ink : Color.secondaryInk, lineWidth: active ? 1.5 : 1)
                            .padding(-2)
                    }
                }
                .contentShape(Rectangle())
                .offset(y: highlight && !active && !reduceMotion ? -1 : 0)
                .animation(reduceMotion ? nil : .easeOut(duration: 0.13), value: highlight)
        }
        .buttonStyle(.plain)
        .accessibilityLabel(description(key))
        .accessibilityAddTraits(active ? .isSelected : [])
        .onHover { entered in
            if entered { hovered = key }
            else if hovered == key { hovered = nil }
        }
    }
}
