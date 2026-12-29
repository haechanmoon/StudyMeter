import AppKit

func testStudyOCR() {
    func mayRead(_ name: String, _ bundle: String?) -> Bool {
        let decision = Classifier.application(app: name, bundleID: bundle, rules: .standard)
        return WindowStudy.eligible(app: decision.2.app, bundleID: bundle, classification:decision.0)
    }
    check("Unknown document viewers can use OCR",mayRead("미리보기","com.apple.Preview"))
    check("Never OCR a site in Chrome, including unknown and incognito",
          !mayRead("Google Chrome", "com.google.Chrome") &&
          !mayRead("Chrome", "com.google.Chrome.beta") &&
          !mayRead("Chrome", nil))
    check("Do not inspect local study apps", !mayRead("Terminal","com.apple.Terminal") &&
          !mayRead("ChatGPT","com.openai.chat") && !mayRead("Codex","com.openai.codex") &&
          !mayRead("IntelliJ IDEA","com.jetbrains.intellij"))
    check("Do not inspect excluded apps", !mayRead("Slack","com.tinyspeck.slackmacgap") &&
          !mayRead("YouTube","example.video") && !mayRead("카카오톡","com.kakao.KakaoTalk"))
    check("No scanning own windows, passwords, email or unknown owners",
          !mayRead("암호","com.apple.Passwords") && !mayRead("1Password","com.1password.1password") &&
          !mayRead("Mail","com.apple.mail") && !mayRead("StudyMeter","local.studymeter") &&
          !mayRead("Unidentified", nil) && !mayRead("", "com.example.app"))
    check("No study matches with repeated single keyword",!StudyOCR.matches("JAVA Java java"))
    check("Two different keywords signal study",StudyOCR.matches("HashMap 자료구조".decomposedStringWithCanonicalMapping))
    check("Unrelated page is not study",!StudyOCR.matches("내일 오후 약속 정리"))
    check("Spring, data mapping and JVM topics", [
        "Spring Boot\n@Transactional", "JPA의 영속성 컨텍스트", "Hibernate와 Spring",
        "JVM heap", "자바 가상 머신 가비지 컬렉션", "Spring 트랜잭션 전파"
    ].allSatisfy(StudyOCR.matches))
    check("Database and distributed systems topics", [
        "MySQL의 인덱스 최적화", "Redis 캐시 전략", "Kafka replication", "분산 시스템 설계",
        "transaction\nisolation\t level", "데이터베이스 동시성", "분산락과 레디스", "MVCC in PostgreSQL"
    ].allSatisfy(StudyOCR.matches))
    check("OS, concurrency and networking topics", [
        "운영체제 프로세스", "mutex와 deadlock", "TCP와 UDP", "HTTP 프로토콜", "네트워크 소켓"
    ].allSatisfy(StudyOCR.matches))
    check("Single subjects, plurals, aliases and overlaps are insufficient", [
        "MySQL", "PostgreSQL", "JAVA 자바", "알고리즘 Algorithms", "distributed lock",
        "Redis 레디스", "Java virtual machine", "코딩 테스트 코딩테스트", "Spring Boot"
    ].allSatisfy { !StudyOCR.matches($0) })
    check("Reject incidental terms, substrings and web addresses", [
        "Spring sale", "색상 설계 강의", "강의 lecture tutorial", "JavaScript tutorial", "자바스크립트 강의",
        "Threaded design", "cassandra rediscover mysqlclient", "네트워크 설정 최적화", "https://example.com/java/jpa"
    ].allSatisfy { !StudyOCR.matches($0) })
    let size = WindowStudy.captureSize(CGSize(width:3840,height:2160))
    let tall = WindowStudy.captureSize(CGSize(width:1200,height:2400))
    check("Limit dimensions for landscape and portrait",size?.width == 1280 && size?.height == 720 &&
          tall?.height == 1280 && tall?.width == 640)
    check("Avoid tiny windows",WindowStudy.captureSize(CGSize(width:100,height:1300)) == nil)
    do {
        let picture = NSImage(size:NSSize(width:960,height:250), flipped:false) { rect in
            NSColor.white.setFill(); rect.fill()
            ("알고리즘 자료구조 Java HashMap" as NSString).draw(at:NSPoint(x:35,y:110),
                 withAttributes:[.font:NSFont.systemFont(ofSize:38),.foregroundColor:NSColor.black])
            return true
        }
        let study = try StudyOCR.recognizesStudy(picture.cgImage(forProposedRect:nil,context:nil,hints:nil)!)
        check("Mixed Korean/English study page recognized in memory",study)
        check("Blank image remains unclear",try !StudyOCR.recognizesStudy(blankImage()))
    } catch { check("Synthetic OCR error \(error)",false) }
}
