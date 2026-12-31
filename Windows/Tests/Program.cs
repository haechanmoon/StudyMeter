using StudyMeter;

if (args is ["--live",var config]) {
    using var xml = System.Xml.XmlReader.Create(config,new(){DtdProcessing=System.Xml.DtdProcessing.Ignore,XmlResolver=null});
    var pairs=System.Xml.Linq.XDocument.Load(xml).Descendants("dict").Single().Elements().Chunk(2).ToDictionary(p=>p[0].Value,p=>p[1].Value);
    await RoomChecks.Live(pairs["URL"],pairs["PublishableKey"]);
    return;
}
if(args.Length!=0)throw new ArgumentException("Expected no arguments for offline tests");
StudyChecks.Run();
UpdaterChecks.Run();
await RoomChecks.Run();
Console.WriteLine("PASS offline core");
