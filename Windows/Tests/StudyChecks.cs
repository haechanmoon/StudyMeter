using System.Text;

namespace StudyMeter;

public static class StudyChecks
{
    private static readonly DateOnly Monday = new(2024,1,1);
    private static readonly StudySample Code = new("Visual Studio Code");
    private static readonly StudySample Slack = new("Slack");
    private static readonly StudySample Unknown = new("LocalViewer");
    private static int checks;
    private static void Verify(bool ok,string name)
    {
        if (!ok) throw new InvalidOperationException("Study rule failed: "+name);
        checks++;
    }

    private static void ExpectArgument(Action action,string name)
    {
        try { action(); }
        catch (ArgumentException) { checks++; return; }
        throw new InvalidOperationException("Expected invalid argument: "+name);
    }

    private static DateTimeOffset At(DateOnly day,int minute = 0,int ms = 0) =>
        new DateTimeOffset(day.ToDateTime(new TimeOnly(5,0)),TimeSpan.FromHours(9))
            .AddMinutes(minute).AddMilliseconds(ms);

    private static void Capture(StudyStore store,DateOnly day,int minute,int ms,StudySample sample,int offset = 0)
    {
        DateTimeOffset start = At(day,minute,offset);
        for (int t=0;t<ms;t+=15_000) store.Tick(sample,start.AddMilliseconds(t),t);
        store.Tick(null,start.AddMilliseconds(ms),ms);
    }

    public static void Run()
    {
        checks = 0;
        var root = Path.Combine(Path.GetTempPath(),"StudyMeter.Tests."+Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(root);
        try
        {
            Signals(Path.Combine(root,"signals"));
            RuleEditing(Path.Combine(root,"rules"));
            BrowserLessons(Path.Combine(root,"lessons"));
            Timing(Path.Combine(root,"timing"));
            LectureAndHandwriting(Path.Combine(root,"lecture"));
            Conversations(Path.Combine(root,"titles"));
            ForegroundTitles(Path.Combine(root,"foreground-titles"));
            RetryTitles(Path.Combine(root,"title-retry"));
            Corrections(Path.Combine(root,"corrections"));
            Statistics(Path.Combine(root,"stats"));
            FirstDayPreview(Path.Combine(root,"first"));
            Promotions(Path.Combine(root,"promotions"));
            Faults(Path.Combine(root,"faults"));
            Replays(Path.Combine(root,"replay"));
            TransactionRecovery(Path.Combine(root,"transaction"));
            MixedCorrections(Path.Combine(root,"mixed"));
            Console.WriteLine($"PASS {checks} study tracking, classification, privacy, timing, analytics and tier assertions");
        }
        finally { Directory.Delete(root,true); }
    }

    private static void BrowserLessons(string path)
    {
        const string host = "player.school.example";
        using (var setup = new StudyStore(path))
        {
            var draft = setup.EditRules();
            draft.SetSite("https://www.school.example/login",StudyKind.Study);
            draft.SetSite("discuss.school.example",StudyKind.Distract);
            draft.SetSite("www.co.kr",StudyKind.Study);
            draft.SetSite("www.github.io",StudyKind.Study);
            draft.Save();
        }
        using var store = new StudyStore(path);
        foreach (var ok in new[]{host,"school.example","www.school.example","video.player.school.example",
            "inflearn.com","www.uricpa.com"})
            Verify(store.SiteKind(ok)==StudyKind.Study && store.LectureSite(ok),"lesson "+ok);
        foreach (var no in new[]{"school.example.bad.org","otherschool.example","x.co.kr","user.github.io",
            "www.youtube.com","discuss.school.example","chatgpt.com","github.com",""})
            Verify(!store.LectureSite(no),"not a lesson "+no);
        Verify(store.SiteKind("other.co.kr")==StudyKind.Unclear && store.SiteKind("some.github.io")==StudyKind.Unclear,"shared suffix");
        Verify(store.SiteKind("media.discuss.school.example")==StudyKind.Distract,"explicit exclusion first");

        var ticket = new BrowserContinuity();
        var start = At(Monday);
        for(int second=0; second<3600; second+=2)
        {
            long stamp = 42, time = second*1000;
            if(second == 0) ticket.Visible(host, stamp, time, store.LectureSite(host));
            var actual = second == 0 ? host : ticket.Confirm(stamp,time,true);
            Verify(actual == host,"verified playback");
            store.Tick(new("Google Chrome",actual,IdleSeconds:second, Video:true), start.AddSeconds(second),time);
        }
        store.Tick(null,start.AddHours(1),3600000);
        Verify(store.Day(Monday).StudyMs==3600000,"full hour of verified lecture");
        Verify(ticket.Confirm(42,3600000,false)=="" && ticket.Confirm(42,3600900,true)==host,"short dropout");
        Verify(ticket.Confirm(43,3602900,true)=="" && ticket.Confirm(42,3604900,true)=="","tab invalidation");
        ticket.Visible(host,42,0,true);
        Verify(ticket.Confirm(42,6501,true)=="","timeout");
        ticket.Visible(host,42,0,true);
        ticket.Visible("youtube.com",42,1000,false);
        Verify(ticket.Confirm(42,1100,true)=="","no stale lecture");
        ticket.Visible(host,42,0,true);
        ticket.Clear();
        Verify(ticket.Confirm(42,40,true)=="","app switched or suspended");
        ticket.Visible(host,42,0,true);
        ticket.Visible("",0,1200,false);
        Verify(ticket.Confirm(42,1800,true)=="","protected or editing address");
        Verify(store.BrowserReason(new("Google Chrome","",StudyKind.Unclear,10))=="사이트 주소 미확인" &&
               store.BrowserReason(new("Microsoft Edge","other.example",StudyKind.Unclear,10))=="미등록 사이트" &&
               store.BrowserReason(new("Google Chrome",host,StudyKind.Unclear,10))=="이전에 분류되지 않은 기록" &&
               store.BrowserReason(new("local","",StudyKind.Unclear,10))==null,"address reasons");
        foreach(var app in new[]{"Google Chrome","Microsoft Edge"})
        foreach(int idle in new[]{0,59,60,179,180,181,3600})
        foreach(bool camera in new[]{true,false})
        foreach(bool playing in new[]{true,false})
        foreach(bool? seated in new bool?[]{true,false,null})
        {
            var sample=new StudySample(app,host,IdleSeconds:idle,Present:seated,Video:playing,CameraEnabled:camera);
            var credited = seated==true || idle<(seated==false?60:180) || playing && !camera;
            Verify(store.Classify(sample)==(credited?StudyKind.Study:StudyKind.Away),"idle precedence");
            foreach(var other in new[]{"","youtube.com","discuss.school.example","school.example.invalid"})
                Verify(store.Classify(sample with {Domain=other})!=StudyKind.Study,"no false credit");
        }
        store.SetSite("www.school.example",null);
        Verify(!store.LectureSite(host) && store.SiteKind(host)==StudyKind.Unclear,"forget www alias");
    }

    private static void Signals(string path)
    {
        using var store = new StudyStore(path);
        foreach (string app in new[]{"ChatGPT","Codex","터미널","Terminal","Windows Terminal","Code","Anki","IntelliJ IDEA","Goodnotes","굿노트","PyCharm"})
            Verify(store.Classify(new(app)) == StudyKind.Study,app);
        foreach (string app in new[]{"Slack","YouTube","KakaoTalk","Messages","Discord","Steam"})
            Verify(store.Classify(new(app,StudyText:true)) == StudyKind.Distract,app);
        foreach (var domain in new[]{"zoom.codetree.ai","www.acmicpc.net","leetcode.com","github.com","chat.openai.com","chatgpt.com","lectures.uricpa.com"})
        foreach (var browser in new[]{"Google Chrome","Microsoft Edge"})
            Verify(store.Classify(new(browser,domain)) == StudyKind.Study,browser+" "+domain);
        foreach (var domain in new[]{"youtube.com","youtu.be","music.youtube.com","slack.com","app.slack.com","www.reddit.com"})
            Verify(store.Classify(new("Chrome",domain,StudyText:true)) == StudyKind.Distract,domain);
        foreach (string host in new[]{"","github.com.fake.org","xgithub.com","unlisted.test","localhost"})
            Verify(store.Classify(new("Chrome",host,StudyText:true)) == StudyKind.Unclear,"No browser OCR "+host);
        Verify(store.Classify(Unknown with { StudyText=true }) == StudyKind.Study,"Unknown OCR");
        Verify(store.Classify(new("1Password",StudyText:true)) == StudyKind.Unclear,"No sensitive OCR");
        foreach (string value in new[]{""," ", "foo","ftp://github.com","https://","about:blank","127.0.0.1","[::1]","http://test.net:0",
                    "wrong..com","x.net:-1","a.test:","a.com:65536","a_b.com","user@test.com","https://codetree.ai@evil.com","http://x.net\\foo",
                    "https://test.com\n/secret","https://-bad.example","https://test-.example","data:text/html,hello","test.123"})
            Verify(StudyStore.Host(value) == null,"Unsafe host "+value);
        Verify(StudyStore.Host(" https://TEST.com.:443/path?x=5#foo ") == "test.com","domain normalization");
        Verify(StudyStore.Host("https://한글.kr")?.StartsWith("xn--") == true,"IDN");
        store.SetSite("https://docs.example.com/blog/v1",StudyKind.Study);
        Verify(store.SiteKind("blog.docs.example.com") == StudyKind.Study,"subdomain counts");
        store.SetSite("example.com",StudyKind.Distract);
        Verify(store.SiteKind("docs.example.com") == StudyKind.Distract,"exclusion wins");
        ExpectArgument(() => store.SetSite("docs.example.com",StudyKind.Study),"denied parent");
        store.SetSite("example.com",null);
        Verify(store.SiteKind("docs.example.com") == StudyKind.Study,"parent removal");
        ExpectArgument(() => store.SetSite("javascript:alert(1)", StudyKind.Study),"reject invalid site");
        ExpectArgument(() => store.SetApp("Google Chrome", StudyKind.Study),"reject global browser study");
        ExpectArgument(() => store.SetApp("Slack", StudyKind.Study),"protected app");
        store.SetSite("uricpa.com",StudyKind.Distract);
        Verify(store.Classify(new("Chrome","uricpa.com",IdleSeconds:190,Video:true)) == StudyKind.Away,"excluded lecture");
        store.ResetSites();
        Verify(store.Classify(new("Chrome","class.uricpa.com",IdleSeconds:600,Video:true)) == StudyKind.Study,"lecture playing");
        Verify(store.Classify(new("Chrome","class.uricpa.com",IdleSeconds:600,Video:true,CameraEnabled:true)) == StudyKind.Away,"camera priority");
        Verify(store.Classify(new("Chrome","class.uricpa.com",IdleSeconds:600)) == StudyKind.Away,"lecture inactive");
        Verify(store.Classify(new("Chrome","uricpa.com.fake.com",IdleSeconds:600,Video:true)) == StudyKind.Away,"lecture spoof");
        foreach (bool? present in new bool?[]{null,false,true})
        foreach (double idle in new[]{0,1,59.99,60,179.9,180,181,3600})
        {
            var actual = store.Classify(Code with { IdleSeconds=idle,Present=present });
            bool active = present == true || idle < (present == false ? 60 : 180);
            Verify(actual == (active ? StudyKind.Study : StudyKind.Away),"camera idle boundary");
        }
        foreach (string text in new[]{"Spring Boot\n@Transactional","JPA의 영속성 컨텍스트","Hibernate와 Spring","JVM heap",
                    "자바 가상 머신 가비지 컬렉션","데이터베이스 동시성","MVCC in PostgreSQL","운영체제 프로세스","mutex와 deadlock",
                    "TCP와 UDP","HTTP 프로토콜","네트워크 소켓","HashMap 자료구조".Normalize(NormalizationForm.FormD)})
            Verify(StudyStore.IsStudyText(text),"study OCR "+text);
        foreach (string text in new[]{"Spring sale","색상 설계 강의","강의 lecture tutorial","JavaScript tutorial","자바스크립트 강의",
                    "JAVA Java java","네트워크 설정 최적화","https://example.com/java/jpa","MySQL","MySQL mysql SQLclient",
                    "algorithm algorithms 알고리즘","Redis 레디스","Java virtual machine","코딩 테스트 코딩테스트","Spring Boot"})
            Verify(!StudyStore.IsStudyText(text),"false positive OCR "+text);
    }

    private static void RuleEditing(string path)
    {
        using (var store = new StudyStore(path))
        {
            foreach (string app in new[]{"Command Prompt","PowerShell","Code - Insiders","굿노트 5","굿노트 6","Goodnotesapp"})
                Verify(store.Classify(new(app))==StudyKind.Study,"Windows app "+app);
            foreach (string app in new[]{"Firefox","Brave Browser","Opera GX","Microsoft Edge","WebView2","msedgewebview2",
                         "Windows Security","파일 탐색기","ApplicationFrameHost","1Password","Outlook","AnyDesk"})
            {
                ExpectArgument(()=>store.SetApp(app,StudyKind.Study),"protect "+app);
                Verify(store.Classify(new(app,StudyText:true))==StudyKind.Unclear,"no OCR "+app);
            }
            Verify(store.Classify(new("Microsoft Edge","web.goodnotes.com"))==StudyKind.Study,"Goodnotes PWA");
            Verify(store.Classify(new("Microsoft Edge","goodnotes.com"))==StudyKind.Unclear,"marketing site not study");
            store.SetApp("Goodnotes",StudyKind.Distract);
            Verify(store.Classify(new("Goodnotes",StudyText:true))==StudyKind.Distract,"Goodnotes user exclusion");
            Capture(store,Monday,0,60_000,new("Goodnotes"));
            var appRow=store.Day(Monday).Activities.Single();
            store.Correct(Monday,appRow,StudyKind.Unclear,true);
            Verify(store.Day(Monday).Unclear==1 && store.Classify(new("Goodnotes"))==StudyKind.Study,"forget saved app");
            store.SetApp(Unknown.App,StudyKind.Distract);
            var draft=store.EditRules();
            draft.SetSite("https://www.tutorials.example/a?k=x",StudyKind.Study);
            draft.SetSite("github.com",null);
            draft.ForgetApp(Unknown.App);
            Verify(store.SiteKind("github.com")==StudyKind.Study && store.Apps.Count==1 &&
                store.SiteKind("www.tutorials.example")==StudyKind.Unclear,"draft isolated");
            store.SetSite("active.example",StudyKind.Study);
            ExpectArgument(draft.Save,"stale dialog safe");
            var final=store.EditRules();
            final.ResetSites();
            final.SetSite("api.example",StudyKind.Study);
            final.ForgetApp(Unknown.App);
            final.Save();
            final.SetSite("api.example",null);
            Verify(store.SiteKind("api.example")==StudyKind.Study && store.Apps.Count==0,"committed rule snapshot");
        }
        using var reopened = new StudyStore(path);
        Verify(reopened.SiteKind("api.example")==StudyKind.Study && reopened.SiteKind("active.example")==StudyKind.Unclear,"rules saved");
        Verify(reopened.SiteKind("github.com")==StudyKind.Study && reopened.Apps.Count==0,"built-ins restored");
    }

    // Model one hour of idle lecture playback across the 05:00 boundary,
    // then handwriting, a missed presence check, an empty seat and a lock.
    // These are simulated timestamps, not a hardware camera or sleep test.
    private static void LectureAndHandwriting(string path)
    {
        DateTimeOffset start = At(Monday,1410);
        var next = Monday.AddDays(1);
        using (var store = new StudyStore(path))
        {
            var lecture = new StudySample("Google Chrome","class.uricpa.com",Video:true);
            var note = new StudySample("Goodnotes", CameraEnabled:true, Present:true);
            for (int sec=0; sec<3600; sec+=2)
                store.Tick(lecture with { IdleSeconds=sec },start.AddSeconds(sec),sec*1000);
            for (int sec=3600; sec<4200; sec+=2)
                store.Tick(note with { IdleSeconds=sec },start.AddSeconds(sec),sec*1000);
            for (int sec=4200; sec<4320; sec+=2)
                store.Tick(lecture with { CameraEnabled=true, Present=sec<4260 ? null : false, IdleSeconds=sec },
                    start.AddSeconds(sec),sec*1000);
            store.Tick(null,start.AddSeconds(4320),4320000);
            store.Tick(note,start.AddSeconds(4920),4920000);
            store.Tick(null,start.AddSeconds(4930),4930000);
        }
        using var restored = new StudyStore(path);
        Verify(restored.Complete && restored.Day(Monday).StudyMs==1800000, "first half before 05:00");
        Verify(restored.Day(next).StudyMs==2410000, "lecture, writing and ten seconds after lock");
        Verify(restored.Day(next).Away==2, "camera on, unattended lecture is not study");
        Verify(restored.Day(next).Minutes==40 && restored.Day(next).Distract==0, "unmonitored interval excluded");
    }

    private static void Timing(string path)
    {
        using var store = new StudyStore(path);
        for (int day = 0;day<365;day++)
        {
            var when = At(Monday.AddDays(day));
            Verify(StudyStore.Key(when) == Monday.AddDays(day),"05:00 reset");
            Verify(StudyStore.Key(when.AddMilliseconds(-1).ToUniversalTime()) == Monday.AddDays(day-1),"04:59 rollover");
            Verify(StudyStore.Monday(Monday.AddDays(day)).DayOfWeek == DayOfWeek.Monday,"week boundary");
        }
        Verify(StudyStore.Clock(0) == "05:00" && StudyStore.Clock(1140) == "00:00" && StudyStore.Clock(1440) == "05:00","clock labels");
        Capture(store,Monday,1139,120_000,Code);
        var stats = store.Day(Monday);
        Verify(stats.Minutes==2 && stats.Hours[18]==1 && stats.Hours[19]==1 && stats.Start==1139,"calendar midnight");
        Capture(store,Monday,1439,120_000,Code);
        Verify(store.Day(Monday).Minutes==3 && store.Day(Monday.AddDays(1)).Minutes==1,"05:00 exact rollover");
        Capture(store,Monday.AddDays(1),1439,8_000,Code,57_000);
        Verify(store.Day(Monday.AddDays(1)).StudyMs==63_000 && store.Day(Monday.AddDays(2)).StudyMs==5_000,"partial rollover");
        var start = At(Monday.AddDays(3));
        store.Tick(Code,start,1000);
        store.Tick(Code,start.AddMilliseconds(15_001),16_001);
        store.Tick(Code,start.AddSeconds(300),301_000);
        store.Tick(Code,start.AddSeconds(305),301_100);
        store.Tick(Code,start.AddSeconds(304),302_100);
        store.Tick(null,start.AddSeconds(310),308_100);
        Verify(store.Day(Monday.AddDays(3)).StudyMs==6_000,"discontinuity or unsampled sleep");
        store.Tick(Code,start.AddSeconds(311),309_100);
        store.Tick(new StudySample("StudyMeter"),start.AddSeconds(315),313_100);
        store.Tick(null,start.AddSeconds(319),317_100);
        Verify(store.Day(Monday.AddDays(3)).StudyMs==10_000,"own windows ignored");
        for (int i=0; i<10; i++) store.Tick(i<4 ? Code : new("Anki"),start.AddMinutes(20).AddSeconds(10*i),350_000+10_000*i);
        Verify(store.RunMinutes==1,"uninterrupted app change");
        store.Tick(null,start.AddMinutes(21.5),440_000);
        Verify(store.RunMinutes==0,"locking resets run");
        store.Tick(Code,start.AddHours(3),445_000);
        store.Tick(null,start.AddHours(3).AddSeconds(1),446_000);
        Verify(store.Day(Monday.AddDays(3)).StudyMs==101_000,"no lock time");
    }

    private static void Conversations(string path)
    {
        // Reversible fixture only. The production host supplies DPAPI.
        static byte[] Transform(byte[] bytes) => bytes.Select(x => (byte)(x ^ 0xA5)).ToArray();
        const string title = "Conversation private A";
        const string other = "Conversation private B";
        using (var store = new StudyStore(path,Transform,Transform))
        {
            Capture(store,Monday,0,35_000,new("ChatGPT",ChatTitle:title));
            Capture(store,Monday,0,25_000,new("Google Chrome","https://chatgpt.com/c/secret",title+" - ChatGPT - Google Chrome"),35_000);
            Capture(store,Monday,1,28_000,new("ChatGPT",ChatTitle:other));
            Capture(store,Monday,1,15_000,new("ChatGPT",ChatTitle:"새 채팅"),28_000);
            Capture(store,Monday,2,45_000,new("Windows Terminal",ChatTitle:"private command"));
            Capture(store,Monday,3,45_000,new("Google Chrome","example.org","private page"));
            Verify(store.Day(Monday).Chats.Single(x => x.Title==title).Ms==60_000,"title split grouping");
            Verify(store.Day(Monday).Activities.Count(x => x.IsChat)==1,"web+app grouped");
            Verify(store.Day(Monday).Chats.Single(x => x.Title=="제목 미확인").Ms==15_000,"title fallback");
            Verify(store.Week(Monday).Chats.Count==3,"weekly chats");
        }
        var text = File.ReadAllText(Directory.GetFiles(Path.Combine(path,"Days")).Single());
        Verify(!text.Contains("private") && !text.Contains("secret") && !text.Contains("https://"),"no plaintext or paths");
        using (var store = new StudyStore(path,Transform,Transform))
        {
            Verify(store.Day(Monday).Chats.Single(x => x.Title==other).Ms==28_000,"protected titles reloaded");
            Verify(store.Day(Monday).Sources.Count(a=>a.IsChat)==2,"ungrouped sources");
        }
        int calls=0;
        using (var local = new StudyStore(path,Transform,bytes=>{calls++;return Transform(bytes);}))
        {
            Verify(local.Day(Monday).Minutes==2 && local.WeekMinutes(Monday)==2 && calls==0,"room and heatmap never open titles");
            var row=local.Day(Monday).Sources.Single(a=>a.IsChat && a.Domain!="");
            local.Correct(Monday,row,StudyKind.Distract,false);
            Verify(local.Day(Monday).Chats.Single(c=>c.Title==title).Ms==35_000 && calls==1,"edit one ChatGPT source");
            local.Correct(Monday,row with {Kind=StudyKind.Distract},StudyKind.Study,false);
            Verify(local.Day(Monday).Chats.Single(c=>c.Title==title).Ms==60_000,"undo web correction");
        }
        using (var wrong = new StudyStore(path,Transform,_=>throw new IOException()))
        {
            Verify(wrong.Day(Monday).Chats.Single().Title=="제목 미확인" && wrong.Error != null,"private index unavailable");
            Capture(wrong,Monday,4,10_000,new("ChatGPT",ChatTitle:"unknown"));
        }
        using var restored = new StudyStore(path,Transform,Transform);
        Verify(restored.Day(Monday).Chats.Single(x => x.Title==other).Ms==28_000,"protected map preserved");
        foreach (string secret in new[]{@"C:\Users\test\private","/Users/me/f","https://chatgpt.com/c/secret",
            "ChatGPT","새 채팅","(1) Settings","temporary chat (1)","임시 채팅",new string('x',5000)})
            Verify(StudyStore.CleanChatTitle(secret)==null,"discard sensitive or generic title");
        Verify(StudyStore.CleanChatTitle("(2+) ChatGPT - 인덱스\n정리")=="인덱스 정리","title cleanup");
    }

    private static void ForegroundTitles(string path)
    {
        const string route = "https://chatgpt.com/c/abc-private?query=secret#fragment";
        const string first = "인덱스 설계", second = "Private threading notes";
        int reads = 0;
        string ReadTitle() { reads++; return first; }
        foreach (string address in new[]{"http://chatgpt.com/c/abc","https://chatgpt.com:8443/c/abc",
            "https://chatgpt.com.example.org/c/abc","https://chatgpt.com@evil.org/c/abc","https://chatgpt.com",
            "chatgpt.com/?url=/c/abc","chatgpt.com/share/abc","chatgpt.com/g/g-room","chatgpt.com/g/../c/abc",
            "chatgpt.com/%63/abc","chatgpt.com/c/a%2Fb","chatgpt.com/c/abc/other","chatgpt.com/#/c/abc"})
            Verify(ConversationTitle.Browser(address,"ChatGPT - Google Chrome",ReadTitle)==null,
                "web title requires exact conversation route");
        foreach (string ignored in new[]{"InPrivate","시크릿 모드","새 채팅","임시 채팅","Settings","Log in",
            "chatgpt.com/c/abc","https://example.org/secret",""})
        {
            Verify(ConversationTitle.Browser(route,ignored,ReadTitle)==null,"private or placeholder browser caption");
            Verify(ConversationTitle.Desktop("ChatGPT","ChatGPT",ignored)==null,"private or placeholder document");
            if (ignored.Length > 0)
                Verify(ConversationTitle.Desktop(ignored,"ChatGPT",first)==null,"blocked window overrides document");
        }
        Verify(reads==0,"no document fallback outside a confirmed conversation");
        string? edge = ConversationTitle.Browser("chat.openai.com/g/g-topic/c/id?url=https://example.org",
            second+" — 프로필 — Microsoft\u200b Edge", ReadTitle);
        Verify(edge==second && reads==0,"Edge profile stripped without document probe");
        string? chrome = ConversationTitle.Browser(route,"ChatGPT - Google Chrome",ReadTitle);
        Verify(chrome==first && reads==1,"generic Chrome caption uses document title");
        Verify(ConversationTitle.Browser(route,"ChatGPT — 프로필 — Microsoft Edge",ReadTitle)==first && reads==2,
            "generic Edge caption uses document title");
        string? app = ConversationTitle.Desktop("ChatGPT","ChatGPT","(1) ChatGPT - "+first);
        Verify(app==first,"desktop webview title");
        Verify(ConversationTitle.Desktop("ChatGPT",second+" - ChatGPT",null)==second,"accessible window name");
        Verify(ConversationTitle.Desktop(first+" - ChatGPT","ChatGPT",null)==first,"native caption without UIA focus");
        foreach (string generic in new[]{"ChatGPT - ChatGPT","ChatGPT — ChatGPT","ChatGPT 4o","ChatGPT 5.2 Thinking"})
            Verify(ConversationTitle.Desktop(generic,"ChatGPT",first)==first &&
                ConversationTitle.Desktop("ChatGPT",generic,null)==null,"ignore generic shell decoration");
        foreach (string dialog in new[]{"Sign in","로그인하기","Sign in - Google Accounts","파일 열기","Open","다른 이름으로 저장",
            "Save As","(1) (2) (3) Settings"})
        {
            Verify(ConversationTitle.Desktop("ChatGPT","ChatGPT",dialog,()=>first)==null,"no dialog in place of a document title");
            Verify(ConversationTitle.Desktop(dialog+" - ChatGPT","ChatGPT",null,()=>first)==null,"dialog blocks selection fallback");
        }
        Verify(ConversationTitle.Desktop("(1) (2) (3) "+first,"ChatGPT",null)==first,"badge cleanup stable before saving");
        Verify(StudyStore.CleanChatTitle("Sign in")=="Sign in","existing encrypted title maps retain their prior validation");
        Verify(ConversationTitle.Desktop(first+" - ChatGPT","ChatGPT",first)==first,"matching native and web title");
        Verify(ConversationTitle.Desktop(first,"ChatGPT",second)==null,"conflicting title transition");
        Verify(ConversationTitle.Desktop("ChatGPT","ChatGPT","ChatGPT")==null,"no invented title");
        int selected = 0;
        string ReadSelection() { selected++; return first; }
        Verify(ConversationTitle.Desktop("ChatGPT","ChatGPT","ChatGPT",ReadSelection)==first && selected==1,
            "selected history item can resolve a generic app shell");
        Verify(ConversationTitle.Desktop("ChatGPT","ChatGPT",second,ReadSelection)==second && selected==1,
            "no history query when document title is available");
        foreach (string ignored in new[]{"새 채팅","임시 채팅","temporary chat","Settings","설정","로그인","InPrivate",
            "https://chatgpt.com/c/id"})
        {
            Verify(ConversationTitle.Desktop("ChatGPT","ChatGPT",ignored,ReadSelection)==null && selected==1,
                "no history query from a non-conversation surface");
            Verify(ConversationTitle.Desktop("ChatGPT","ChatGPT",null,()=>ignored)==null,
                "selected name must also pass the privacy filter");
        }
        Verify(ConversationTitle.Desktop("","",null,ReadSelection)==null && selected==1,
            "missing app labels cannot trigger history inspection");

        // Reversible fixture, distinct from the Windows account protection used in production.
        static byte[] Fixture(byte[] input) => input.Select(x => (byte)(x ^ 0xA5)).ToArray();
        using (var store = new StudyStore(path,Fixture,Fixture))
        {
            Capture(store,Monday,0,10_000,new("ChatGPT",AppId:"chatgpt"));
            Capture(store,Monday,0,20_000,new("ChatGPT",ChatTitle:app,AppId:"chatgpt"),10_000);
            Capture(store,Monday,0,30_000,new("Google Chrome",route,chrome,AppId:"chrome"),30_000);
            Capture(store,Monday,1,30_000,new("Microsoft Edge","chat.openai.com",edge,AppId:"msedge"));
            Capture(store,Monday,1,30_000,new("Codex",ChatTitle:"private filename",AppId:"codex"),30_000);
        }
        var text = File.ReadAllText(Directory.GetFiles(Path.Combine(path,"Days")).Single());
        Verify(!text.Contains("private",StringComparison.OrdinalIgnoreCase) && !text.Contains("secret") &&
            !text.Contains("https://") && !text.Contains(first),"foreground labels and URLs stay out of the ledger");
        using var reopened = new StudyStore(path,Fixture,Fixture);
        var day = reopened.Day(Monday);
        Verify(day.Chats.Single(x => x.Title==first).Ms==50_000 && day.Chats.Single(x => x.Title==second).Ms==30_000,
            "web and app titles survive local restart");
        Verify(day.Chats.Single(x => x.Title=="제목 미확인").Ms==10_000,"never backfill a missing title");
        Verify(day.Activities.Single(x => x.App=="Codex" && x.Kind==StudyKind.Study).Ms==30_000 &&
            day.Activities.Single(x => x.IsChat).Ms==90_000 && day.Minutes==2,"Codex remains separate study time");
        Verify(day.Chats.SequenceEqual(reopened.Week(Monday).Chats),"week preserves local title grouping");
    }

    private static void RetryTitles(string path)
    {
        // A transient failure in the injected provider, never a real Windows account.
        static byte[] Fixture(byte[] input) => input.Select(x => (byte)(x ^ 0xA5)).ToArray();
        bool locked = false;
        int calls = 0;
        byte[] Protect(byte[] input)
        {
            calls++;
            if (locked) throw new System.Security.Cryptography.CryptographicException();
            return Fixture(input);
        }
        const string first = "Private first conversation", second = "Private second conversation";
        string Disk() => File.ReadAllText(Directory.GetFiles(Path.Combine(path,"Days")).Single());
        string? Index() => System.Text.Json.JsonSerializer.Deserialize<System.Text.Json.JsonElement>(Disk())
            .GetProperty("Titles").GetString();
        using (var store = new StudyStore(path,Protect,Fixture))
        {
            Capture(store,Monday,0,10_000,new("ChatGPT",ChatTitle:first));
            string? original = Index();
            locked = true;
            Capture(store,Monday,1,10_000,new("ChatGPT",ChatTitle:second));
            Verify(store.Complete && store.Error != null && store.Day(Monday).StudyMs == 20_000,"time succeeds despite title failure");
            Verify(original != null && Index()==original && !Disk().Contains("Private"),"failed write preserves ciphertext");
            using (var temporary = new StudyStore(path,Fixture,Fixture))
            {
                var chats = temporary.Day(Monday).Chats;
                Verify(chats.Single(c => c.Title == first).Ms==10_000 && chats.Single(c => c.Title=="제목 미확인").Ms==10_000,
                    "unprotected title is never written or assigned to a previous conversation");
            }
            int before = calls;
            store.Flush();
            Verify(calls==before+1 && Index()==original && store.Error != null,"repeat failure still pending");
            locked = false;
            store.Flush();
            Verify(calls==before+2 && Index()!=original && store.Error==null,"title retry succeeds without new samples");
            store.Flush();
            Verify(calls==before+2,"successful retry retires pending title");
        }
        locked = true;
        using var reopened = new StudyStore(path,Fixture,b=>locked ? throw new IOException() : Fixture(b));
        Verify(reopened.Day(Monday).Chats.Single().Title=="제목 미확인" && reopened.Error!=null,"transient read failure");
        locked = false;
        reopened.Flush();
        var recovered = reopened.Day(Monday);
        Verify(recovered.Chats.Single(c=>c.Title==first).Ms==10_000 &&
            recovered.Chats.Single(c=>c.Title==second).Ms==10_000 && reopened.Error==null,
            "reopened protected titles recover without new samples");
    }

    private static void Corrections(string path)
    {
        var site = new StudySample("Google Chrome","docs.sample.org");
        using (var store = new StudyStore(path))
        {
            Capture(store,Monday,0,90_000,site);
            Capture(store,Monday,1,30_000,Slack,30_000);
            Capture(store,Monday,2,60_000,Unknown);
            Capture(store,Monday,4,60_000,Code with { IdleSeconds=300 });
            var entry = store.Day(Monday).Activities.Single(a => a.Domain=="docs.sample.org");
            Verify(store.CanRemember(entry),"unknown site can be registered");
            store.Correct(Monday,entry,StudyKind.Study);
            Verify(store.Day(Monday).StudyMs==90_000 && store.Classify(site)==StudyKind.Study,"immediate site registration");
            store.Correct(Monday,store.Day(Monday).Activities.Single(a => a.App==Unknown.App),StudyKind.Distract);
            Verify(store.Classify(Unknown)==StudyKind.Distract,"rule correction");
            var slices = store.Slices(Monday);
            Verify(slices.Count==5 && slices.Count(r=>r.Position==1)==2,"split mixed minute");
            store.CorrectSlice(Monday,slices.Single(r=>r.Position==1 && r.App==Slack.App),StudyKind.Study);
            Verify(store.Day(Monday).Minutes==2 && store.Day(Monday).Distract==1,"single slice changed");
            store.CorrectMinutes(Monday,1,4,StudyKind.Study);
            Verify(store.Day(Monday).Minutes==4 && store.Day(Monday).Away==0,"no fabricated gaps");
            store.CorrectMinutes(Monday,1,1,StudyKind.Distract);
            Verify(store.Day(Monday).Minutes==3 && store.Day(Monday).Distract==1,"edges split");
            ExpectArgument(()=>store.CorrectMinutes(Monday,1439,2,StudyKind.Study),"no rollover corrections");
            ExpectArgument(()=>store.CorrectMinutes(Monday,-1,1,StudyKind.Study),"no negative range");
        }
        using var reload = new StudyStore(path);
        Verify(reload.Classify(site)==StudyKind.Study && reload.Classify(Unknown)==StudyKind.Distract,"rules survive restart");
        Verify(reload.Day(Monday).Minutes==3 && reload.Day(Monday).Distract==1,"correction survives restart");
        reload.SetApp(Unknown.App,null);
        Verify(reload.Classify(Unknown)==StudyKind.Unclear,"remove app rule");
    }

    private static string Fixture(string path, int day, int start, int minutes)
    {
        Directory.CreateDirectory(Path.Combine(path,"Days"));
        string key = Monday.AddDays(day).ToString("yyyy-MM-dd",System.Globalization.CultureInfo.InvariantCulture);
        string file = Path.Combine(path,"Days",key+".json");
        var rows = new[]{new {Start=start*60_000,Ms=minutes*60_000,Kind=0,App="Anki",Domain="",TitleId=0}};
        File.WriteAllText(file,System.Text.Json.JsonSerializer.Serialize(new { Rows=rows }));
        return file;
    }

    private static void FirstDayPreview(string path)
    {
        // A minute can span multiple hour buckets, none individually a whole minute.
        for (int hour = 1; hour < 24; ++hour)
        foreach (int left in new[] { 1, 30, 59 })
        {
            using var meter = new StudyStore(Path.Combine(path, $"{hour}-{left}"));
            Capture(meter, Monday, hour * 60 - 1, 60_000, Code, 60_000 - left * 1000);
            var first = meter.Week(Monday, At(Monday, hour * 60 + 1));
            Verify(first.TodayPreview && first.Days[0].Minutes == 1, "first minute across two hours");
            Verify(Math.Abs(first.PatternHours.Sum() - 1) < 1e-8, "preview preserves subminute columns");
        }
    }

    private static void Statistics(string path)
    {
        Fixture(path,0,60,480);
        Fixture(path,1,90,480);
        Fixture(path,2,120,60);
        Fixture(path,6,180,60);
        using var store = new StudyStore(path);
        var week = store.Week(Monday,At(Monday.AddDays(8)));
        Verify(store.WeekMinutes(Monday.AddDays(6))==1080 && store.WeekMinutes(Monday.AddDays(7))==0,"weekly published minutes");
        Verify(week.Minutes==1080 && week.Average==170 && week.AverageDays==6,"weekly Sunday excluded from average");
        Verify(week.LongDays==2 && week.ShortDays==2 && week.LongStart==75 && week.ShortStart==150 && week.StartDifference==75,"28-day pattern");
        Verify(week.Activities.Single().Minutes==1080 && week.PatternHours.Sum()==1080,"weekly activities and distribution");
        Verify(week.Days[0].GoalAt==540 && week.Days[6].GoalAt==null,"study goal completion time");
        Verify(store.Streak(Monday.AddDays(1))==2 && store.Tier.Points==210,"streak and score");
        var next = Monday.AddDays(7);
        Capture(store,next,0,120*60_000,Code);
        var partial = store.Week(next,At(next,120));
        Verify(partial.Average==120 && partial.AverageDays==1 && partial.Delta==60,"matching prior interval");
        Verify(!partial.TodayPreview && partial.LongDays==2 && partial.ShortDays==2,"partial today excluded from pattern");
        var empty = store.Week(next.AddDays(56),At(next,120));
        Verify(empty.AverageDays==0 && empty.Delta==null && empty.Minutes==0,"future week");
    }

    private static void Promotions(string path)
    {
        int[] boundaries = [0,600,2400,6000,13200,22800,25200];
        for (int i=0;i<boundaries.Length;i++)
        {
            long exact = (long)boundaries[i]*StudyTier.PerPoint;
            var rank = new StudyTier(exact);
            Verify(rank.Index==i && rank.Progress==0 && rank.Points==boundaries[i],"tier thresholds");
            if (i>0)
            {
                var before = new StudyTier(exact-1);
                Verify(before.Index==i-1 && before.Remaining==1 && before.Percent==99,"just before promotion");
            }
        }
        for (int i=0;i<26000;i+=11)
        {
            var tier = new StudyTier((long)StudyTier.PerPoint*i);
            Verify(tier.Progress is >=0 and <1 && tier.Remaining>0 && tier.Points==i,"tier bounds");
        }
        Verify(new StudyTier(1320L*StudyTier.PerPoint).Name=="Silver III","English division");
        Verify(new StudyTier(22824L*StudyTier.PerPoint).Name=="Master 1 LP","Master LP");
        Verify(new StudyTier(25200L*StudyTier.PerPoint).Name=="Challenger 100 LP","Challenger LP");
        Verify(StudyTier.Credit(Monday,28_799_999)==28_799_999 && StudyTier.Credit(Monday,28_800_000)==36_000_000,"8h bonus");
        Verify(StudyTier.Credit(Monday,32_000_000)==36_000_000 && StudyTier.Credit(Monday.AddDays(6),30_000_000)==0,"daily cap and Sunday");
        for (int i=0;i<6;i++) Fixture(path,i,0,i==5 ? 479 : 480);
        var sat = Monday.AddDays(5);
        using (var store = new StudyStore(path))
        {
            int count=0;
            store.Promoted += _ => count++;
            Capture(store,sat,479,60_000,Code);
            Verify(store.Promotions.Single().Day==sat && store.Tier.Name=="Silver V" && count==1,"live promotion");
            Capture(store,Monday.AddDays(7),60,60_000,Code);
            Verify(store.Streak(Monday.AddDays(7))==7,"Sunday streak grace");
            store.CorrectMinutes(sat,479,1,StudyKind.Distract);
            Verify(store.Promotions.Count==0 && store.Tier.Index==0,"promotion correction");
            store.CorrectMinutes(sat,479,1,StudyKind.Study);
            Verify(store.Promotions.Count==1 && count==1,"no duplicate notifications");
        }
        using var reopened = new StudyStore(path);
        Verify(reopened.Promotions.Single().Day==sat && reopened.Tier.Points==600,"promotion history on restart");
    }

    private static void Faults(string path)
    {
        var file = Fixture(path,0,0,5);
        const string corrupt = "{corrupt";
        File.WriteAllText(file,corrupt);
        Fixture(path,1,1400,80);
        Fixture(path,2,-1,10);
        Fixture(path,3,0,-10);
        using (var store = new StudyStore(path))
        {
            Verify(store.WeekMinutes(Monday)==null,"incomplete week withheld");
            Verify(!store.Complete && store.Error!=null,"corrupt data warning");
            for (int day=0;day<4;day++)
                Verify(store.Day(Monday.AddDays(day)).Unreadable && store.DayTotal(Monday.AddDays(day))==(0L,true),"invalid dates isolated");
            Capture(store,Monday,600,8000,Code);
            Verify(File.ReadAllText(file)==corrupt,"original bytes preserved");
            Capture(store,Monday.AddDays(4),600,8000,Code);
        }
        using var reloaded = new StudyStore(path);
        Verify(reloaded.Day(Monday.AddDays(4)).StudyMs==8000,"healthy dates unaffected");
    }

    private static void TransactionRecovery(string path)
    {
        var blocked=Path.Combine(path,"Days","2024-01-01.json");
        // A directory in place of the day file simulates an interrupted save.
        Directory.CreateDirectory(blocked);
        using(var store=new StudyStore(path))
        {
            Capture(store,Monday,120,17_000,Code);
            Verify(!store.Complete && store.Error!=null && store.Day(Monday).StudyMs==17_000,"write failure preserves memory");
            Verify(Directory.GetFiles(Path.GetDirectoryName(blocked)!,"*.tmp").Length==0,"no stale temp files");
            Directory.Delete(blocked);
            store.Flush();
            Verify(store.Complete && store.Error==null,"pending ledger recovered");
            Capture(store,Monday,121,35_000,Unknown);
        }
        var rules=Path.Combine(path,"classification.json");
        File.WriteAllText(rules,"{}");
        using(var store=new StudyStore(path))
        {
            Verify(store.Error!=null && store.Day(Monday).StudyMs==17_000,"history readable if settings broken");
            var item=store.Day(Monday).Sources.Single(a=>a.App==Unknown.App);
            bool rejected=false;
            try { store.Correct(Monday,item,StudyKind.Study,true); }
            catch(IOException) { rejected=true; }
            Verify(rejected && store.Day(Monday).StudyMs==17_000,"automatic rule failure rolls back edit");
            Verify(File.ReadAllText(rules)=="{}","faulty settings preserved");
        }
        using(var store=new StudyStore(path))
        {
            Verify(store.Day(Monday).StudyMs==17_000,"rollback survives restart");
            var item=store.Day(Monday).Sources.Single(a=>a.App==Unknown.App);
            store.Correct(Monday,item,StudyKind.Study,false);
            Verify(store.Day(Monday).StudyMs==52_000,"one day edit unaffected by settings");
        }
    }

    private static void MixedCorrections(string path)
    {
        var random=new Random(53456);
        var slots=new StudyKind?[240];
        StudySample[] sources=[Code,Slack,Unknown,Code with {Away=true}];
        using(var store=new StudyStore(path))
        {
            for(int i=0;i<slots.Length;i++)
            {
                int chosen=random.Next(sources.Length+1);
                if(chosen==sources.Length)continue;
                slots[i]=(StudyKind)chosen;
                Capture(store,Monday,i/4,15_000,sources[chosen],i%4*15_000);
            }
            int ms=slots.Count(k=>k.HasValue)*15_000;
            for(int round=0;round<125;round++)
            {
                int start=random.Next(60);
                int length=random.Next(1,61-start);
                StudyKind kind=(StudyKind)random.Next(4);
                store.CorrectMinutes(Monday,start,length,kind);
                for(int j=start*4;j<(start+length)*4;j++)
                    if(slots[j].HasValue)slots[j]=kind;
                var items=store.Slices(Monday);
                foreach(StudyKind k in Enum.GetValues<StudyKind>())
                    Verify(items.Where(r=>r.Kind==k).Sum(r=>r.Ms)==slots.Count(v=>v==k)*15_000,"mixed duration by category");
                Verify(items.Sum(r=>r.Ms)==ms && items.All(r=>r.Ms+r.OffsetMs<=60_000),"preserve gaps and minute boundaries");
                Verify(store.Day(Monday).StudyMs==slots.Count(k=>k==StudyKind.Study)*15_000L,"day total tracks edits");
                Verify(store.DayTotal(Monday)==(store.Day(Monday).StudyMs,false),"calendar tracks edits");
                Verify(store.WeekMinutes(Monday)==slots.Count(k=>k==StudyKind.Study)/4,"room total tracks edits");
            }
        }
        using var loaded=new StudyStore(path);
        Verify(loaded.Complete && loaded.Day(Monday).StudyMs==slots.Count(k=>k==StudyKind.Study)*15_000L,"mixed edits survive restart");
    }

    private static void Replays(string path)
    {
        var random = new Random(722);
        var mask = new bool[600000];
        int expected = 0;
        using (var store = new StudyStore(path))
        {
            for (int i=0;i<300;i++)
            {
                int start = random.Next(0,mask.Length-15_000), length = random.Next(1,15_001);
                Capture(store,Monday,0,length,Code,start);
                for(int j=start;j<start+length;j++)
                {
                    if (!mask[j]) expected++;
                    mask[j] = true;
                }
                Verify(store.Day(Monday).StudyMs==expected,"random rollback deduplication");
                Verify(store.Slices(Monday).Sum(r=>r.Ms)==expected,"random slice conservation");
            }
        }
        using var reloaded = new StudyStore(path);
        Verify(reloaded.Day(Monday).StudyMs==expected,"all random reads survive restart");
    }
}
