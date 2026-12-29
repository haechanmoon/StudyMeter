import SwiftUI

/// Only the background of a custom title row receives these mouse events.
struct WindowDragArea: NSViewRepresentable {
    var singleClick: (() -> Void)?
    func makeNSView(context: Context) -> DragSurface { DragSurface() }
    func updateNSView(_ nsView: DragSurface, context: Context) {
        nsView.singleClick = singleClick
    }

    final class DragSurface: NSView {
        private var press: NSEvent?
        var singleClick: (() -> Void)?
        private var pending: DispatchWorkItem?
        override var mouseDownCanMoveWindow: Bool { false }
        override func acceptsFirstMouse(for event: NSEvent?) -> Bool { true }

        override func mouseDown(with event: NSEvent) {
            pending?.cancel()
            press = nil
            if event.clickCount == 2, let window {
                MeterZoom.toggle(window)
            } else if event.clickCount == 1 {
                press = event
            }
        }

        override func mouseDragged(with event: NSEvent) {
            guard let press else { return }
            self.press = nil
            window?.performDrag(with: press)
        }

        override func mouseUp(with event: NSEvent) {
            defer { press = nil }
            guard press != nil, singleClick != nil else { return }
            // Wait for a possible double click before opening the date picker.
            let action = DispatchWorkItem { [weak self] in
                guard let self, self.window != nil else { return }
                self.singleClick?()
            }
            pending = action
            DispatchQueue.main.asyncAfter(deadline: .now() + NSEvent.doubleClickInterval, execute: action)
        }
    }
}

@MainActor
private enum MeterZoom {
    // Keep one restore frame per window across page changes and sidebar toggles.
    private static let restored = NSMapTable<NSWindow, NSValue>.weakToStrongObjects()

    static func toggle(_ window: NSWindow) {
        guard window.styleMask.contains(.resizable), !window.styleMask.contains(.fullScreen),
              window.attachedSheet == nil, let area = window.screen?.visibleFrame else { return }
        let frame = window.frame
        let maxed = abs(frame.minX - area.minX) < 1 && abs(frame.minY - area.minY) < 1 &&
            abs(frame.width - area.width) < 1 && abs(frame.height - area.height) < 1
        var target = area
        if maxed {
            let prior = restored.object(forKey: window)?.rectValue
            restored.removeObject(forKey: window)
            target.size.width = min(area.width, prior?.width ?? 1060)
            target.size.height = min(area.height, prior?.height ?? 746)
            target.origin.x += min(max(0, prior?.minX ?? (area.width - target.width) / 2), area.width - target.width)
            target.origin.y += min(max(0, prior?.minY ?? (area.height - target.height) / 2), area.height - target.height)
        } else {
            let relative = frame.offsetBy(dx: -area.minX, dy: -area.minY)
            restored.setObject(NSValue(rect: relative), forKey: window)
        }
        window.setFrame(target, display: true, animate: !NSWorkspace.shared.accessibilityDisplayShouldReduceMotion)
    }
}
