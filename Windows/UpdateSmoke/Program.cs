global using ReleaseKey = StudyMeter.Testing.ReleaseKey;
// These aliases are local to this test project's compilation. A CI runner
// may have an elevated token, while the product only runs updates unelevated.
global using HttpClientHandler = StudyMeter.Testing.OfflineFeed;
global using WindowsPrincipal = StudyMeter.Testing.StandardUser;
using System.Diagnostics;
using System.Net;
using System.Reflection;
using System.Security.Cryptography;
using System.Security.Principal;
using System.Text.Json;

namespace StudyMeter.Testing;

internal sealed class StandardUser
{
    public StandardUser(WindowsIdentity _) { }
    public bool IsInRole(WindowsBuiltInRole role) => role != WindowsBuiltInRole.Administrator;
}

// Only an ephemeral public key is inherited by the child processes. No key
// file, artifact from a real release or real network connection is used.
internal static class ReleaseKey
{
    public static string PublicSpki => Environment.GetEnvironmentVariable("SM_SMOKE_SPKI") ?? "";
}

internal sealed class OfflineFeed : HttpMessageHandler
{
    public bool AllowAutoRedirect { get; init; }
    public bool UseCookies { get; init; }
    private WindowsRelease? expected;
    public static int Count;

    protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage message, CancellationToken ct)
    {
        if (AllowAutoRedirect || UseCookies || message.Method != HttpMethod.Get ||
            message.RequestUri == null || message.RequestUri.Scheme != "https") throw new InvalidDataException();
        Count++;
        var payload = Path.Combine(Test.DirectoryPath, "candidate.exe");
        if (message.RequestUri == new Uri(WindowsRelease.Feed) && Count == 1)
        {
            using var key = RSA.Create(3072);
            Environment.SetEnvironmentVariable("SM_SMOKE_SPKI", Convert.ToBase64String(key.ExportSubjectPublicKeyInfo()));
            var sample = WindowsAsset.Measure(payload);
            var other = new WindowsAsset(1, Convert.ToHexString(SHA256.HashData([1])));
            string tag = Test.Mode == "bridge" ? "win-v2.2.1-beta.0" : "win-v2.2.3";
            expected = new(Test.Mode == "bridge" ? "2.2.1.0" : "2.2.3.0", tag, Test.Cpu == "x64" ? sample : other,
                Test.Cpu == "arm64" ? sample : other);
            var manifest = JsonSerializer.SerializeToUtf8Bytes(expected);
            var signature = key.SignData(manifest, HashAlgorithmName.SHA256, RSASignaturePadding.Pss);
            var data = JsonSerializer.SerializeToUtf8Bytes(new { Manifest = manifest, Signature = signature });
            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK) { Content = new ByteArrayContent(data) });
        }
        if (message.RequestUri != expected?.Download(Test.Cpu) || Count != 2) throw new InvalidDataException();
        HttpContent content;
        if (Test.Mode == "tamper")
        {
            var bytes = File.ReadAllBytes(payload);
            bytes[^1] ^= 1;
            content = new ByteArrayContent(bytes);
        }
        else content = new StreamContent(File.OpenRead(payload));
        return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK) { Content = content });
    }
}

internal static class Test
{
    public static string Cpu => System.Runtime.InteropServices.RuntimeInformation.ProcessArchitecture.ToString().ToLowerInvariant();
    public static string Mode => Environment.GetEnvironmentVariable("SM_SMOKE_MODE") ?? "";
    public static string DirectoryPath => Path.Combine(Environment.GetEnvironmentVariable("RUNNER_TEMP") ?? Path.GetTempPath(),
        "StudyMeter-smoke-" + Environment.GetEnvironmentVariable("SM_SMOKE_ID"), Mode);
    private static readonly Version Version = Assembly.GetExecutingAssembly().GetName().Version!;

    public static async Task<int> Main(string[] args)
    {
        if (Mode is not ("success" or "stable" or "bridge" or "rollback" or "tamper") ||
            !Guid.TryParseExact(Environment.GetEnvironmentVariable("SM_SMOKE_ID"), "N", out _)) return 90;
        var executable = Path.Combine(DirectoryPath, "StudyMeter.exe");
        var isWorker = args is ["--apply-meter-update", _, _];
        var expectedPath = isWorker ? Path.Combine(DirectoryPath, ".StudyMeter-update-" + args[2],
            WindowsRelease.FileName(Cpu)) : executable;
        if (!string.Equals(expectedPath, Environment.ProcessPath, StringComparison.OrdinalIgnoreCase) ||
            FileVersionInfo.GetVersionInfo(executable).FileDescription != "StudyMeter disposable update fixture")
            return 91;
        if (Updater.TryApply(args)) return 0;

        var result = Path.Combine(DirectoryPath, "result.txt");
        if (args is ["--meter-updated", var id] && Guid.TryParseExact(id, "N", out _))
        {
            if (Mode == "rollback" && Version == new Version(2, 2, 3, 0))
            {
                // Reproduce a startup failure after the old 5 s observation window.
                await Task.Delay(5500);
                File.WriteAllText(Path.Combine(DirectoryPath, "failed-start.txt"), "intentional launch failure");
                return 9; // The worker must put the original executable back.
            }
            var stage = Path.Combine(DirectoryPath, ".StudyMeter-update-" + id);
            for (int tick = 0; tick < 280 && Directory.Exists(stage); tick++) await Task.Delay(125);
            if (Directory.Exists(stage)) return 92;
            File.WriteAllText(result, Version.ToString());
            return 0;
        }
        if (args is not ["--test"] || Version != (Mode == "bridge" ? new Version(2, 2, 0, 6) : Mode == "stable" ? new Version(2, 2, 2, 0) : new Version(2, 2, 1, 0))) return 93;
        bool shutdown = false;
        string status = await Updater.CheckAsync(true, () => { shutdown = true; return Task.CompletedTask; });
        if (OfflineFeed.Count != 2 || shutdown != (Mode != "tamper"))
        {
            Console.Error.WriteLine($"Updater failed in {Mode}. Requests: {OfflineFeed.Count}. {status}");
            return 94;
        }
        if (Mode == "tamper") File.WriteAllText(result, Version.ToString());
        return 0;
    }
}
