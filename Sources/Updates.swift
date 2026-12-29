#if canImport(Sparkle) && !PREVIEW
import SwiftUI
import Sparkle

@MainActor
final class StudyUpdates: ObservableObject {
    private let controller = SPUStandardUpdaterController(startingUpdater: true, updaterDelegate: nil, userDriverDelegate: nil)
    @Published private(set) var enabled = false
    @Published private(set) var canCheck = false

    init() {
        let updater = controller.updater
        enabled = updater.automaticallyChecksForUpdates && updater.automaticallyDownloadsUpdates
        updater.publisher(for: \.canCheckForUpdates)
            .receive(on: RunLoop.main)
            .assign(to: &$canCheck)
    }

    func check() { controller.checkForUpdates(nil) }

    func setAutomatic(_ on: Bool) {
        controller.updater.automaticallyChecksForUpdates = on
        controller.updater.automaticallyDownloadsUpdates = on
        enabled = on
    }
}

struct UpdateCommands: Commands {
    @ObservedObject var updates: StudyUpdates
    var body: some Commands {
        CommandGroup(after: .appInfo) {
            Button("업데이트 확인…") { updates.check() }
                .disabled(!updates.canCheck)
            Toggle("자동 업데이트", isOn: Binding(get: { updates.enabled }, set: updates.setAutomatic))
        }
    }
}
#endif
