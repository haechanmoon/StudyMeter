using System.Security.Cryptography;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Text.RegularExpressions;

namespace StudyMeter;

// One signed envelope prevents mismatched feeds during asset replacement.
// Derive download URLs from a constrained tag and architecture. A release
// cannot redirect the client to a URL supplied in manifest data.
public sealed record WindowsAsset(long Size, string Sha256)
{
    public const long MaxSize = 400L * 1024 * 1024;

    public static WindowsAsset Measure(string file)
    {
        using var source = File.OpenRead(file);
        if (source.Length is <= 0 or > MaxSize) throw new InvalidDataException("Windows package size is invalid.");
        return new(source.Length, Convert.ToHexString(SHA256.HashData(source)));
    }
}

public sealed record WindowsRelease(string Version, string Tag, WindowsAsset X64, WindowsAsset Arm64)
{
    public const string Feed = "https://github.com/haechanmoon/StudyMeter/releases/download/windows-stable/windows.json";
    public const int MaxFeedBytes = 16384;

    private sealed record Envelope(string Manifest, string Signature);
    private static readonly JsonSerializerOptions Json = new()
    {
        UnmappedMemberHandling = JsonUnmappedMemberHandling.Disallow,
        MaxDepth = 6
    };

    public static string FileName(string arch) => arch is "x64" or "arm64"
        ? $"StudyMeter-Windows-{arch}.exe" : throw new ArgumentException("Unsupported Windows architecture.");
    public WindowsAsset Asset(string arch) => arch switch
    {
        "x64" => X64, "arm64" => Arm64, _ => throw new ArgumentException("Unsupported Windows architecture.")
    };

    public bool NewerThan(System.Version current)
    {
        Validate();
        return System.Version.Parse(Version) > current;
    }

    public static bool IsAssetRedirect(Uri uri) => uri.IsAbsoluteUri && uri.IsDefaultPort &&
        uri.Scheme == Uri.UriSchemeHttps && uri.UserInfo.Length == 0 &&
        uri.Host is "release-assets.githubusercontent.com" or "objects.githubusercontent.com" or "github-releases.githubusercontent.com";

    public Uri Download(string arch)
    {
        Validate();
        return new Uri($"https://github.com/haechanmoon/StudyMeter/releases/download/{Tag}/{FileName(arch)}");
    }

    private void Validate()
    {
        static bool Valid(WindowsAsset? entry) => entry is { Size: > 0 and <= WindowsAsset.MaxSize, Sha256: not null }
            && Regex.IsMatch(entry.Sha256, @"\A[A-F0-9]{64}\z");
        if (!System.Version.TryParse(Version, out var parsed) || parsed.Revision < 0 ||
            parsed.ToString(4) != Version || parsed.Major > 65535 || parsed.Minor > 65535 ||
            parsed.Build > 65535 || parsed.Revision > 65535 ||
            !MatchesReleaseTag(parsed) ||
            !Valid(X64) || !Valid(Arm64) || X64.Sha256 == Arm64.Sha256)
            throw new InvalidDataException("Invalid StudyMeter Windows release.");
    }

    private bool MatchesReleaseTag(Version parsed)
    {
        // The update helper in the new executable revalidates the original
        // manifest. 2.2.1.0 is also served under the old clients' required tag.
        if (parsed <= new Version(2, 2, 1, 0) && Tag == $"win-v{parsed.ToString(3)}-beta.{parsed.Revision}")
            return true;
        return parsed.Revision == 0 && parsed >= new Version(2, 2, 1, 0) && Tag == $"win-v{parsed.ToString(3)}";
    }

    public static WindowsRelease Verify(byte[] bytes, string publicSpki)
    {
        if (bytes.Length is <= 0 or > MaxFeedBytes) throw new InvalidDataException();
        var envelope = JsonSerializer.Deserialize<Envelope>(bytes, Json) ?? throw new InvalidDataException();
        if (envelope.Manifest == null || envelope.Signature == null) throw new InvalidDataException();
        var data = Convert.FromBase64String(envelope.Manifest);
        var signature = Convert.FromBase64String(envelope.Signature);
        using var rsa = RSA.Create();
        var key = Convert.FromBase64String(publicSpki);
        rsa.ImportSubjectPublicKeyInfo(key, out int length);
        if (length != key.Length || rsa.KeySize < 3072 ||
            !rsa.VerifyData(data, signature, HashAlgorithmName.SHA256, RSASignaturePadding.Pss))
            throw new CryptographicException("Invalid StudyMeter update signature.");
        var release = JsonSerializer.Deserialize<WindowsRelease>(data, Json) ?? throw new InvalidDataException();
        release.Validate();
        return release;
    }

    public void VerifyFile(string path, string arch)
    {
        if (new FileInfo(path).Length != Asset(arch).Size || WindowsAsset.Measure(path) != Asset(arch))
            throw new InvalidDataException("Invalid Windows package digest.");
    }
}
