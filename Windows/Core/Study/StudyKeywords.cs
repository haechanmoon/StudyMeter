using System.Text;
using System.Text.RegularExpressions;

namespace StudyMeter;

public sealed partial class StudyStore
{
    // Keep the synonym groups aligned with Sources/StudyOCR.swift. Repeating
    // one concept or matching generic UI words alone is not a study signal.
    private static readonly string[][] subjects = [
        ["codetree", "코드트리"], ["leetcode", "리트코드"], ["neetcode"], ["baekjoon", "백준"],
        ["programmers", "프로그래머스"], ["hackerrank"], ["solved.ac"], ["algorithm", "algorithms", "알고리즘"],
        ["자료구조", "자료 구조", "data structure", "data structures"], ["코딩테스트", "코딩 테스트", "coding interview", "live coding"],
        ["time complexity", "시간 복잡도"], ["binary tree", "이진 트리"], ["linked list", "연결 리스트"],
        ["dynamic programming", "동적 계획법"], ["sliding window", "슬라이딩 윈도우"],
        ["two pointers", "two pointer", "투 포인터"], ["hashmap", "hash map", "해시맵"],

        // Backend frameworks and JVM
        ["java", "자바"], ["spring boot", "springboot", "spring mvc", "spring framework", "스프링 부트", "스프링부트"],
        ["jpa"], ["hibernate", "하이버네이트"], ["entitymanager"], ["영속성 컨텍스트", "persistence context"],
        ["dependency injection", "의존성 주입"], ["rest api", "restful", "restcontroller"],
        ["transactional", "트랜잭션", "transaction", "transactions"],
        ["jvm", "자바 가상 머신", "java virtual machine"], ["garbage collection", "가비지 컬렉션", "gc"],

        // Storage, concurrency and distributed systems
        ["mysql"], ["postgres", "postgresql"], ["sql"], ["database", "데이터베이스", "db"],
        ["redis", "레디스"], ["kafka", "카프카"], ["mvcc"], ["isolation level", "격리 수준"],
        ["b+tree", "b-tree", "btree"], ["동시성", "concurrency"], ["deadlock", "교착 상태"],
        ["mutex", "뮤텍스"], ["race condition", "경쟁 상태"], ["semaphore", "세마포어"],
        ["distributed systems", "distributed system", "분산 시스템", "분산시스템"],
        ["분산 락", "분산락", "distributed lock", "distributed locks"], ["replication", "레플리케이션"],
        ["sharding", "샤딩"], ["로드 밸런서", "로드 밸런싱", "load balancer", "load balancing"],

        // Systems and networking
        ["운영체제", "운영 체제", "operating system", "operating systems", "os"], ["가상 메모리", "virtual memory"],
        ["문맥 교환", "context switch", "context switching"], ["thread", "threads", "스레드", "쓰레드"],
        ["tcp"], ["udp"], ["dns"], ["http", "https"], ["소켓", "socket", "sockets"]
    ];
    private static readonly string[][] context = [
        ["강의", "lecture", "lectures", "tutorial", "tutorials"], ["spring", "스프링"],
        ["indexes", "indices", "index", "인덱스"], ["queries", "query", "쿼리"], ["join", "joins", "조인"],
        ["cache", "caching", "캐시"], ["ttl"], ["heap", "힙 메모리"], ["lock", "locks", "잠금"],
        ["process", "processes", "프로세스"], ["scheduling", "scheduler", "스케줄링", "스케줄러"],
        ["network", "networks", "네트워크"], ["protocol", "protocols", "프로토콜"], ["설계", "design"],
        ["최적화", "optimization"], ["전파", "propagation"], ["일관성", "consistency"], ["동기화", "synchronization"]
    ];

    private static readonly Dictionary<string,int> concept = subjects.Concat(context)
        .SelectMany((group,id) => group.Select(word => (word,id))).ToDictionary(x => x.word, x => x.id);
    private static readonly Regex concepts = new(
        @"https?://\S+|java ?script|자바 ?스크립트|(?<![a-z0-9_])(?:" +
        string.Join("|",concept.Keys.OrderByDescending(k => k.Length).Select(Regex.Escape)) + @")(?![a-z0-9_])",
        RegexOptions.CultureInvariant,TimeSpan.FromMilliseconds(150));

    public static bool IsStudyText(string text)
    {
        if (string.IsNullOrWhiteSpace(text) || text.Length > 100_000) return false;
        try
        {
            string normalized = Regex.Replace(text.Normalize(NormalizationForm.FormKC).ToLowerInvariant(), @"\s+", " ");
            int first = -1;
            foreach (Match match in concepts.Matches(normalized))
            {
                if (!concept.TryGetValue(match.Value,out int id)) continue;
                if (first == -1) first = id;
                if (first != id && Math.Min(first,id) < subjects.Length) return true;
            }
        }
        catch (Exception ex) when (ex is RegexMatchTimeoutException or ArgumentException) { }
        return false;
    }
}
