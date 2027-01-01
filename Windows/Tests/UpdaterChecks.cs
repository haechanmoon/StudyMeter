using System.Security.Cryptography;
using System.Text.Json;

namespace StudyMeter;

public static class UpdaterChecks
{
    public static void Run()
    {
        int checks = 0;
        void Check(bool value)
        {
            if (!value) throw new InvalidOperationException("Unexpected Windows update test result.");
            checks++;
        }
        void Reject(Action action)
        {
            try { action(); }
            catch (Exception e) when (e is InvalidDataException or ArgumentException or CryptographicException or FormatException or JsonException)
            { checks++; return; }
            throw new InvalidOperationException("Unexpected Windows update accepted.");
        }

        // Use an in-memory throwaway key only. This test never touches a release key or the network.
        using var key = RSA.Create(3072);
        string spki = Convert.ToBase64String(key.ExportSubjectPublicKeyInfo());
        static byte[] Pack(byte[] content, byte[] proof) =>
            JsonSerializer.SerializeToUtf8Bytes(new { Manifest = content, Signature = proof });
        var folder = Directory.CreateTempSubdirectory("sm-verify-");
        string x64 = Path.Combine(folder.FullName, "x"), arm64 = Path.Combine(folder.FullName, "a");
        try
        {
            File.WriteAllBytes(x64, [12, 34, 55]);
            File.WriteAllBytes(arm64, [10, 99, 24]);
            var expected = new WindowsRelease("2.2.0.2", "win-v2.2.0-beta.2",
                WindowsAsset.Measure(x64), WindowsAsset.Measure(arm64));
            byte[] contents = JsonSerializer.SerializeToUtf8Bytes(expected);
            byte[] proof = key.SignData(contents, HashAlgorithmName.SHA256, RSASignaturePadding.Pss);
            byte[] envelope = Pack(contents, proof);
            var release = WindowsRelease.Verify(envelope, spki);
            Check(release == expected);
            release.VerifyFile(x64, "x64");
            release.VerifyFile(arm64, "arm64");
            Check(release.Download("x64").AbsoluteUri ==
                "https://github.com/haechanmoon/StudyMeter/releases/download/win-v2.2.0-beta.2/StudyMeter-Windows-x64.exe");
            Check(release.Download("arm64").AbsoluteUri.EndsWith("-arm64.exe", StringComparison.Ordinal));
            Check(release.NewerThan(new Version(2, 2, 0, 1)));
            Check(!release.NewerThan(new Version(2, 2, 0, 2)));
            Check(!release.NewerThan(new Version(2, 2, 1, 0)));
            var stable = release with { Version = "2.2.1.0", Tag = "win-v2.2.1" };
            var bridge = stable with { Tag = "win-v2.2.1-beta.0" };
            Check(WindowsRelease.Feed.EndsWith("/windows-stable/windows.json", StringComparison.Ordinal));
            foreach (var build in new[] { bridge, stable })
            {
                var bytes = JsonSerializer.SerializeToUtf8Bytes(build);
                var signed = Pack(bytes, key.SignData(bytes, HashAlgorithmName.SHA256, RSASignaturePadding.Pss));
                var verified = WindowsRelease.Verify(signed, spki);
                for (int beta = 1; beta <= 6; beta++) Check(verified.NewerThan(new Version(2,2,0,beta)));
                Check(!verified.NewerThan(new Version(2,2,1,0)));
                Check(verified.Download("x64").AbsolutePath.EndsWith($"/{build.Tag}/StudyMeter-Windows-x64.exe"));
            }
            Check((stable with { Version = "2.2.2.0", Tag = "win-v2.2.2" }).NewerThan(new Version(2,2,1,0)));
            Check((stable with { Version = "2.2.4.0", Tag = "win-v2.2.4" }).NewerThan(new Version(2,2,3,0)));
            Check((stable with { Version = "2.2.3.0", Tag = "win-v2.2.3" }).NewerThan(new Version(2,2,2,0)));
            Reject(() => (stable with { Version = "2.2.2.0", Tag = "win-v2.2.2-beta.0" }).Download("x64"));
            Reject(() => (stable with { Version = "2.2.1.1" }).Download("x64"));
            Reject(() => (stable with { Tag = "win-v2.2.2" }).Download("x64"));
            Reject(() => release.Download("../arm64"));
            Reject(() => release.VerifyFile(x64, "arm64"));
            Reject(() => release.VerifyFile(arm64, "x64"));
            File.WriteAllBytes(x64, [12, 34, 54]);
            Reject(() => release.VerifyFile(x64, "x64"));
            File.WriteAllBytes(x64, [12, 34, 55, 0]);
            Reject(() => release.VerifyFile(x64, "x64"));
            Reject(() => WindowsRelease.Verify([], spki));
            Reject(() => WindowsRelease.Verify(new byte[WindowsRelease.MaxFeedBytes + 1], spki));
            Reject(() => WindowsRelease.Verify("{}"u8.ToArray(), spki));
            Reject(() => WindowsRelease.Verify(envelope, "invalid"));
            Reject(() => WindowsRelease.Verify(Pack(contents, []), spki));
            for (int i = 0; i < contents.Length; i++)
            {
                contents[i] ^= 1;
                Reject(() => WindowsRelease.Verify(Pack(contents, proof), spki));
                contents[i] ^= 1;
            }
            proof[0] ^= 1;
            Reject(() => WindowsRelease.Verify(Pack(contents, proof), spki));
            Reject(() => (release with { Tag = "win-v2.2.0-beta.3" }).Download("x64"));
            Reject(() => (release with { Tag = "../../beta" }).Download("x64"));
            Reject(() => (release with { Version = "2.2.0" }).Download("x64"));
            Reject(() => (release with { Version = "2.2.0.02" }).Download("arm64"));
            Reject(() => (release with { X64 = release.Arm64 }).Download("arm64"));
            Reject(() => (release with { Arm64 = release.Arm64 with { Size = WindowsAsset.MaxSize + 1 } }).Download("arm64"));
            Reject(() => (release with { Arm64 = release.Arm64 with { Size = 0 } }).Download("arm64"));
            Reject(() => (release with { X64 = release.X64 with { Sha256 = "x" } }).Download("arm64"));
            Check(WindowsRelease.IsAssetRedirect(new Uri("https://release-assets.githubusercontent.com/github-production-release-asset/1")));
            Check(!WindowsRelease.IsAssetRedirect(new Uri("http://release-assets.githubusercontent.com/")));
            Check(!WindowsRelease.IsAssetRedirect(new Uri("https://release-assets.githubusercontent.com.example.com/")));
            Check(!WindowsRelease.IsAssetRedirect(new Uri("https://identity@release-assets.githubusercontent.com/")));
            Check(!WindowsRelease.IsAssetRedirect(new Uri("https://objects.githubusercontent.com:8010/")));
            Check(!WindowsRelease.IsAssetRedirect(new Uri("/elsewhere", UriKind.Relative)));
        }
        finally
        {
            File.Delete(x64);
            File.Delete(arm64);
            folder.Delete();
        }
        Console.WriteLine($"Windows update checks passed ({checks}).");
    }
}
