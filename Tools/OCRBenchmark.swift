import CoreGraphics
import CoreText
import Darwin
import Dispatch
import Foundation

/// Run the two modes in separate processes. Darwin's ru_maxrss is a process
/// high-water mark in bytes, not the current resident size of a single call.
@main
struct OCRBenchmark {
    private enum Failure: Error { case rendering, usage }

    private static func page() throws -> CGImage {
        let width = 1280, height = 800
        guard let canvas = CGContext(data: nil, width: width, height: height,
                                     bitsPerComponent: 8, bytesPerRow: 0,
                                     space: CGColorSpaceCreateDeviceRGB(),
                                     bitmapInfo: CGImageAlphaInfo.premultipliedLast.rawValue)
        else { throw Failure.rendering }
        canvas.setFillColor(gray: 1, alpha: 1)
        canvas.fill(CGRect(x: 0, y: 0, width: CGFloat(width), height: CGFloat(height)))
        canvas.setFillColor(gray: 0.1, alpha: 1)
        func draw(_ text: String, top: CGFloat, size: CGFloat = 25, bold: Bool = false) {
            let name = bold ? "AppleSDGothicNeo-Bold" : "AppleSDGothicNeo-Regular"
            let font = CTFontCreateWithName(name as CFString, size, nil)
            let line = NSAttributedString(string: text, attributes: [
                NSAttributedString.Key(kCTFontAttributeName as String): font
            ])
            canvas.textPosition = CGPoint(x: 64, y: CGFloat(height) - top)
            CTLineDraw(CTLineCreateWithAttributedString(line as CFAttributedString), canvas)
        }
        draw("Java 자료구조와 알고리즘", top: 78, size: 42, bold: true)
        draw("HashMap으로 단어의 등장 횟수 세기", top: 154, size: 31, bold: true)
        draw("단어를 키로 사용하고, 지금까지 읽은 횟수를 값으로 저장한다.", top: 205)
        draw("처음 등장한 단어는 1로 시작하고, 같은 단어를 만나면 값을 1 늘린다.", top: 246)
        draw("Map<String, Integer> counts = new HashMap<>();", top: 321)
        draw("for (String word : words) {", top: 362)
        draw("      counts.merge(word, 1, Integer::sum);", top: 403)
        draw("}", top: 444)
        draw("Algorithm analysis", top: 529, size: 31, bold: true)
        draw("Average time complexity is O(n) for n words with well-distributed hashes.", top: 580)
        draw("Space complexity is O(k) for k distinct keys in the hash map.", top: 621)
        draw("복습 문제", top: 700, size: 31, bold: true)
        draw("Java HashMap과 배열의 차이를 설명하고, 이 알고리즘에 적합한 자료구조를 선택해 보자.", top: 749)
        guard let image = canvas.makeImage() else { throw Failure.rendering }
        return image
    }

    private static func usage() throws -> (cpuMS: Double, maxRSS: Int) {
        var stats = rusage()
        guard getrusage(RUSAGE_SELF, &stats) == 0 else { throw Failure.usage }
        func milliseconds(_ t: timeval) -> Double {
            Double(t.tv_sec) * 1000 + Double(t.tv_usec) / 1000
        }
        return (milliseconds(stats.ru_utime) + milliseconds(stats.ru_stime), Int(stats.ru_maxrss))
    }

    private static func ms(_ n: Double) -> String {
        String(format: "%.2f", locale: Locale(identifier: "en_US_POSIX"), n)
    }

    static func main() throws {
        let args = Array(CommandLine.arguments.dropFirst())
        guard args.isEmpty || args == ["--baseline"] else {
            print("Usage: OCRBenchmark [--baseline]")
            exit(64)
        }
        let baseline = !args.isEmpty
        let image = try autoreleasepool { try page() }
        let before = try usage()
        var times: [Double] = []
        var hits = 0
        if !baseline {
            for _ in 0..<8 {
                let start = DispatchTime.now().uptimeNanoseconds
                let study = try autoreleasepool { try StudyOCR.recognizesStudy(image) }
                let elapsed = DispatchTime.now().uptimeNanoseconds - start
                times.append(Double(elapsed) / 1_000_000)
                if study { hits += 1 }
            }
        }
        let after = try usage()
        print("mode=\(baseline ? "baseline" : "ocr") image=\(image.width)x\(image.height) calls=\(times.count)")
        if let first = times.first {
            let warm = times.dropFirst().sorted()
            print("first_ms=\(ms(first)) warm_median_ms=\(ms(warm[warm.count / 2])) study_hits=\(hits)/\(times.count)")
        }
        print("process_cpu_ms=\(ms(after.cpuMS)) ocr_loop_cpu_ms=\(ms(after.cpuMS - before.cpuMS)) max_rss_bytes=\(after.maxRSS)")
        if hits != times.count { exit(1) }
    }
}
