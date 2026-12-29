import SwiftUI

// Sends local AppKit events to an invisible test window only, on each connected display.
@main @MainActor enum TitlebarChecks {
    private final class TestWindow: NSWindow {
        var drags = 0
        override func performDrag(with event: NSEvent) {
            precondition(event.type == .leftMouseDown)
            drags += 1
        }
    }

    static func main() {
        _ = NSApplication.shared
        NSApp.setActivationPolicy(.prohibited)
        var screens = 0
        for screen in NSScreen.screens {
            let box = screen.visibleFrame
            guard box.width > 660, box.height > 510 else { continue }
            let window = TestWindow(contentRect: NSRect(x: 0, y: 0, width: 640, height: 480),
                                    styleMask: [.titled, .resizable, .fullSizeContentView],
                                    backing: .buffered, defer: false, screen: screen)
            window.titleVisibility = .hidden
            window.titlebarAppearsTransparent = true
            window.isReleasedWhenClosed = false
            let expected = NSRect(x: box.minX + 14, y: box.minY + 21, width: 640, height: 480)
            window.setFrame(expected, display: false)
            var taps = 0
            var calendarTaps = 0
            let title = VStack(spacing: 0) {
                HStack {
                    Text("오늘").allowsHitTesting(false)
                    Spacer()
                    Button {
                        taps += 1
                    } label: {
                        Text("Controls").frame(width: 96, height: 44).contentShape(Rectangle())
                    }.buttonStyle(.plain)
                }
                .frame(height: 64)
                .background(WindowDragArea())
                .overlay {
                    Text("12월 1일").allowsHitTesting(false).background(WindowDragArea(singleClick: { calendarTaps += 1 }))
                }
                Spacer()
            }.frame(maxWidth: .infinity, maxHeight: .infinity)
                .ignoresSafeArea(.container, edges: .top)
            window.contentView = NSHostingView(rootView: title)
            window.alphaValue = 0
            window.orderFrontRegardless()

            func render() {
                window.contentView?.layoutSubtreeIfNeeded()
                window.displayIfNeeded()
                RunLoop.main.run(until: Date(timeIntervalSinceNow: 0.07))
            }
            func click(_ count: Int, x: CGFloat, fromTop: CGFloat, drag: Bool = false) {
                let point = NSPoint(x: x, y: window.frame.height - fromTop)
                let kinds: [NSEvent.EventType] = drag ? [.leftMouseDown, .leftMouseDragged, .leftMouseUp]
                                                      : [.leftMouseDown, .leftMouseUp]
                for kind in kinds {
                    let location = kind == .leftMouseDragged ? NSPoint(x: point.x + 9, y: point.y) : point
                    let event = NSEvent.mouseEvent(with: kind, location: location, modifierFlags: [],
                        timestamp: ProcessInfo.processInfo.systemUptime, windowNumber: window.windowNumber,
                        context: nil, eventNumber: 1, clickCount: count, pressure: 1)!
                    window.sendEvent(event)
                }
                render()
            }
            render()
            precondition(window.frame == expected)
            click(1, x: 150, fromTop: 15)
            precondition(window.frame == expected, "Single click must not resize")
            click(2, x: 150, fromTop: 15)
            precondition(window.frame == box, "Not maximized")
            click(1, x: box.width / 2, fromTop: 32)
            click(2, x: box.width / 2, fromTop: 32)
            precondition(window.frame == expected, "Not restored")
            RunLoop.main.run(until: Date(timeIntervalSinceNow: NSEvent.doubleClickInterval + 0.06))
            precondition(calendarTaps == 0, "Double click must not open the calendar")
            click(1, x: expected.width / 2, fromTop: 32)
            RunLoop.main.run(until: Date(timeIntervalSinceNow: NSEvent.doubleClickInterval + 0.06))
            precondition(calendarTaps == 1, "Single date click should open the calendar")
            click(1, x: 200, fromTop: 200)
            click(2, x: 200, fromTop: 200)
            precondition(window.frame == expected, "Double click in the body")
            click(1, x: 600, fromTop: 32)
            click(2, x: 600, fromTop: 32)
            precondition(window.frame == expected && taps == 2, "Title controls must receive both clicks")
            click(1, x: 145, fromTop: 32, drag: true)
            precondition(window.drags == 1, "Drag should forward to the native window")
            window.orderOut(nil)
            window.close()
            screens += 1
        }
        precondition(screens > 0)
        print("Titlebar zoom, restore, body, controls, drag passed on", screens, "displays")
    }
}
