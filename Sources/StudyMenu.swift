import AppKit
import Combine
import SwiftUI

// Only this scene observes the animation clock. Keep the main window and
// the data used by the friend list independent of the menu's refresh rate.
struct StudyMenu: Scene {
    let model: AppModel
    let minutes: Int
    let running: Bool
    let count: Int
    @StateObject private var motion = FriendMenuMotion()

    var body: some Scene {
        MenuBarExtra {
            MeterPopup(model: model)
        } label: {
            if count > 0 {
                Image(nsImage: motion.image(minutes: minutes, running: running, count: count))
                    .renderingMode(.template)
                    .accessibilityLabel("\(Summary.durationText(minutes)), 멤버 \(count)명 공부 중")
            } else {
                Image(systemName: running ? "book.fill" : "book")
                Text(Summary.durationText(minutes))
            }
        }
        .menuBarExtraStyle(.window)
        .onChange(of: count > 0, initial: true) { _, visible in
            motion.setVisible(visible)
        }
    }
}

@MainActor
final class FriendMenuMotion: ObservableObject {
    @Published private(set) var frame = 0
    private var visible = false
    private var sleeping = false
    private var clock: AnyCancellable?
    private var observations = Set<AnyCancellable>()
    private let reduceMotion: () -> Bool
    private var label: FriendMenuLabel?

    init(reduceMotion: @escaping () -> Bool = { NSWorkspace.shared.accessibilityDisplayShouldReduceMotion }) {
        self.reduceMotion = reduceMotion
        let center = NSWorkspace.shared.notificationCenter
        for name in [NSWorkspace.accessibilityDisplayOptionsDidChangeNotification,
                     NSWorkspace.screensDidSleepNotification, NSWorkspace.screensDidWakeNotification] {
            center.publisher(for: name)
                .receive(on: RunLoop.main)
                .sink { [weak self] event in
                    if event.name == NSWorkspace.screensDidSleepNotification { self?.sleeping = true }
                    if event.name == NSWorkspace.screensDidWakeNotification { self?.sleeping = false }
                    self?.updateClock()
                }
                .store(in: &observations)
        }
    }

    func setVisible(_ visible: Bool) {
        self.visible = visible
        if !visible { label = nil }
        updateClock()
    }

    private func updateClock() {
        guard visible, !sleeping, !reduceMotion() else {
            clock = nil
            if frame != 0 { frame = 0 }
            return
        }
        guard clock == nil else { return }
        clock = Timer.publish(every: 0.05, tolerance: 0.005, on: .main, in: .common)
            .autoconnect()
            .sink { [weak self] _ in
                guard let self else { return }
                frame = (frame + 1) % FriendMenuLabel.frameCount
            }
    }

    func image(minutes: Int, running: Bool, count: Int) -> NSImage {
        let key = FriendMenuLabel.Key(minutes: minutes, running: running, count: count)
        if let label, label.key == key { return label.image(frame: frame) }
        let next = FriendMenuLabel(key)
        label = next
        return next.image(frame: frame)
    }
}

// MenuBarExtra needs one image. Cache just one loop for the current duration,
// book state and count. The system tints all parts for the menu background.
private final class FriendMenuLabel {
    static let frameCount = 72
    struct Key: Equatable {
        let minutes: Int
        let running: Bool
        let count: Int
    }

    let key: Key
    private let base: NSImage
    private let writerX: CGFloat
    private var frames: [Int: NSImage] = [:]

    init(_ key: Key) {
        self.key = key
        let duration = Summary.durationText(key.minutes) as NSString
        let digits = String(key.count) as NSString
        let mainFont = NSFont.monospacedDigitSystemFont(ofSize: 13, weight: .regular)
        let countFont = NSFont.monospacedDigitSystemFont(ofSize: 12.5, weight: .semibold)
        let x = 21 + ceil(duration.size(withAttributes: [.font: mainFont]).width) + 9
        writerX = x
        let width = x + 16 + ceil(digits.size(withAttributes: [.font: countFont]).width)
        let config = NSImage.SymbolConfiguration(pointSize: 13, weight: .medium)
            .applying(.init(paletteColors: [.black]))
        let book = NSImage(systemSymbolName: key.running ? "book.fill" : "book", accessibilityDescription: nil)?
            .withSymbolConfiguration(config)
        base = NSImage(size: NSSize(width: width, height: 18), flipped: false) { _ in
            book?.draw(in: NSRect(x: 0, y: 1.5, width: 17, height: 15))
            duration.draw(at: NSPoint(x: 21, y: 1), withAttributes: [.font: mainFont, .foregroundColor: NSColor.black])
            digits.draw(at: NSPoint(x: x + 16, y: 1.5), withAttributes: [.font: countFont, .foregroundColor: NSColor.black])
            return true
        }
        base.accessibilityDescription = "\(duration), 멤버 \(key.count)명 공부 중"
    }

    func image(frame: Int) -> NSImage {
        if let cached = frames[frame] { return cached }
        let image = NSImage(size: base.size, flipped: false) { [base, writerX] rect in
            base.draw(in: rect)
            guard let context = NSGraphicsContext.current?.cgContext else { return false }
            context.saveGState()
            defer { context.restoreGState() }
            context.translateBy(x: writerX, y: 18)
            context.scaleBy(x: 1, y: -1)
            drawWriter(context, phase: Double(frame) / Double(FriendMenuLabel.frameCount))
            return true
        }
        image.isTemplate = true
        image.accessibilityDescription = base.accessibilityDescription
        frames[frame] = image
        return image
    }
}
// The desk and elbow stay anchored as the pen advances, lifts and returns.
private func drawWriter(_ c: CGContext, phase t: Double) {
    c.setLineCap(.round)
    c.setLineJoin(.round)
    c.setFillColor(gray: 0, alpha: 1)
    c.setStrokeColor(gray: 0, alpha: 1)
    let pi = Double.pi
    func smooth(_ x: Double, _ a: Double, _ b: Double) -> Double {
        let r = max(0, min(1, (x - a) / (b - a)))
        return r * r * (3 - 2 * r)
    }
    func wave(_ x: Double, _ start: Double, _ end: Double) -> Double {
        let t = min(1, max(0, (x - start) / (end - start)))
        return pow(sin(Double.pi * t), 2)
    }
    func m(_ x: Double, _ y: Double) { c.move(to: .init(x: x, y: y)) }
    func l(_ x: Double, _ y: Double) { c.addLine(to: .init(x: x, y: y)) }
    func q(_ a: Double, _ b: Double, _ x: Double, _ y: Double) {
        c.addQuadCurve(to: .init(x: x, y: y), control: .init(x: a, y: b))
    }
    func b(_ a: Double, _ d: Double, _ e: Double, _ f: Double, _ x: Double, _ y: Double) {
        c.addCurve(to: .init(x: x, y: y), control1: .init(x: a, y: d), control2: .init(x: e, y: f))
    }
    func stroke(_ w: Double) {
        c.setLineWidth(w)
        c.strokePath()
    }
    func fill() {
        c.closePath()
        c.fillPath()
    }
    func dot(_ x: Double, _ y: Double, _ r: Double) {
        c.fillEllipse(in: CGRect(x: x - r, y: y - r, width: 2 * r, height: 2 * r))
    }
    // Handwriting. The elbow stays rooted while the pencil traces a line, then lifts to restart.
    let r = t * 2 - floor(t * 2)
    let move = smooth(r, 0.06, 0.68) - smooth(r, 0.74, 0.978)
    let lift = wave(r, 0.69, 1.0)
    let active = smooth(r, 0, 0.10) * (1 - smooth(r, 0.61, 0.72))
    let beat = sin(2 * pi * 3 * r / 0.70) * active
    let lean = wave(t, 0.09, 0.52) + 0.66 * wave(t, 0.54, 0.95)
    dot(6.24 + 0.54 * lean, 4.19 + 0.85 * lean, 2.50)
    m(0.3, 13.03)
    b(0.36, 10.74, 1.87, 7.14, 3.05, 7.19)
    q(3.87, 7.21, 4.49, 8.38)
    l(5.65, 10.55)
    let palm = 7.71 + 1.92 * move + 0.14 * beat
    let wrist = 11.34 - 0.88 * lift - 0.58 * (beat + 1) * active * 0.5
    l(palm, wrist - 0.98)
    b(palm + 1.42, wrist - 1.04, palm + 1.48, wrist + 0.98, palm, wrist + 1.0)
    l(5.34, 12.61)
    q(4.78, 12.63, 4.35, 11.91)
    l(3.1, 9.93)
    l(2.56, 11.18)
    l(3.50, 12.94)
    q(3.76, 13.36, 3.28, 13.36)
    l(0.71, 13.36)
    q(0.3, 13.36, 0.3, 13.03)
    fill()
    let tipX = palm - 0.73
    let tipY = 13.53 - 1.04 * lift - 0.88 * (beat + 1) * active * 0.5
    let topX = tipX + 4.43 + 0.38 * beat - 0.48 * lift
    let topY = tipY - 5.54
    m(tipX - 0.20, tipY + 0.57)
    q(tipX - 0.39, tipY + 0.68, tipX - 0.39, tipY + 0.43)
    l(tipX - 0.12, tipY - 1.06)
    l(topX - 0.92, topY - 0.31)
    q(topX, topY - 1.14, topX + 0.62, topY - 0.57)
    q(topX + 1.20, topY + 0.06, topX + 0.57, topY + 0.8)
    l(tipX + 1.35, tipY - 0.02)
    fill()
    m(0.92, 15.60)
    l(13.32, 15.60)
    stroke(1.44)
}
