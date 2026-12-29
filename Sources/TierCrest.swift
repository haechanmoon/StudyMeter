import SwiftUI

/// The seven transparent emblems already share one optical size, including Challenger.
struct TierCrest: View {
    let index: Int
    let size: CGFloat
    @Environment(\.colorScheme) private var scheme

    private static let emblems: [NSImage] = {
        let folder: URL
        if Bundle.main.bundleURL.pathExtension == "app", let root = Bundle.main.resourceURL {
            folder = root.appendingPathComponent("TierCrests", isDirectory: true)
        } else {
            // The standalone preview tool runs from the project root.
            folder = URL(fileURLWithPath: FileManager.default.currentDirectoryPath)
                .appendingPathComponent("Resources/TierCrests", isDirectory: true)
        }
        return ["bronze", "silver", "gold", "platinum", "diamond", "master", "challenger"].map { name in
            NSImage(contentsOf: folder.appendingPathComponent(name + ".png"))
                ?? NSImage(systemSymbolName: "shield", accessibilityDescription: nil)!
        }
    }()

    var body: some View {
        let rim = scheme == .dark && (index == 0 || index == 1 || index == 5)
        Image(nsImage: Self.emblems[Self.emblems.indices.contains(index) ? index : 0])
            .renderingMode(.original)
            .resizable()
            .interpolation(.high)
            .scaledToFit()
            .frame(width: size, height: size)
            .shadow(color: rim ? .white.opacity(0.65) : .clear, radius: 0.65)
            .accessibilityHidden(true)
    }
}
