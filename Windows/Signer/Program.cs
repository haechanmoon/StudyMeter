using System.Reflection.PortableExecutable;
using System.Security.Cryptography;
using System.Text.Json;
using StudyMeter;

static void CheckArchitecture(string path, string arch)
{
    using var file = File.OpenRead(path);
    using var pe = new PEReader(file);
    var expected = arch == "x64" ? Machine.Amd64 : Machine.Arm64;
    if (pe.PEHeaders.CoffHeader.Machine != expected)
        throw new InvalidDataException($"Unexpected architecture for {arch}.");
}

static void VerifyFiles(WindowsRelease release, string location)
{
    foreach (var arch in new[] { "x64", "arm64" })
    {
        var path = Path.Combine(location, WindowsRelease.FileName(arch));
        CheckArchitecture(path, arch);
        release.VerifyFile(path, arch);
    }
}

try
{
    if (args is ["keygen", var target, var source])
    {
        if (!Path.IsPathFullyQualified(target) || File.Exists(target))
            throw new ArgumentException("Provide a new absolute key path outside the repository.");
        var cwd = Path.GetFullPath(".") + Path.DirectorySeparatorChar;
        if (Path.GetFullPath(target).StartsWith(cwd, StringComparison.OrdinalIgnoreCase))
            throw new ArgumentException("Keep the private key outside the working directory.");
        if (File.Exists(source) && !File.ReadAllText(source).Contains("public const string PublicSpki = \"\";"))
            throw new InvalidOperationException("A public key already exists. Keep using the matching private key.");
        using var key = RSA.Create(3072);
        var options = new FileStreamOptions { Mode = FileMode.CreateNew, Access = FileAccess.Write, Share = FileShare.None };
        if (!OperatingSystem.IsWindows()) options.UnixCreateMode = UnixFileMode.UserRead | UnixFileMode.UserWrite;
        var secret = key.ExportPkcs8PrivateKey();
        try { using var output = new FileStream(target, options); output.Write(secret); }
        finally { CryptographicOperations.ZeroMemory(secret); }
        var spki = Convert.ToBase64String(key.ExportSubjectPublicKeyInfo());
        File.WriteAllText(source, $$"""
            namespace StudyMeter;

            // Public verification key for Windows beta updates only.
            public static class ReleaseKey
            {
                public const string PublicSpki = "{{spki}}";
            }

            """);
        Console.WriteLine("Created the private signing key and public verification source separately.");
        return 0;
    }
    if (args is ["sign", var keyPath, var version, var tag, var directory])
    {
        using var key = RSA.Create();
        var secret = File.ReadAllBytes(keyPath);
        try { key.ImportPkcs8PrivateKey(secret, out _); }
        finally { CryptographicOperations.ZeroMemory(secret); }
        if (Convert.ToBase64String(key.ExportSubjectPublicKeyInfo()) != ReleaseKey.PublicSpki)
            throw new CryptographicException("The provided signing key does not match the application.");
        WindowsAsset Read(string arch) => WindowsAsset.Measure(Path.Combine(directory, WindowsRelease.FileName(arch)));
        var manifest = new WindowsRelease(version, tag, Read("x64"), Read("arm64"));
        var data = JsonSerializer.SerializeToUtf8Bytes(manifest);
        var signature = key.SignData(data, HashAlgorithmName.SHA256, RSASignaturePadding.Pss);
        var envelope = JsonSerializer.SerializeToUtf8Bytes(new { Manifest = data, Signature = signature });
        var verified = WindowsRelease.Verify(envelope, ReleaseKey.PublicSpki);
        VerifyFiles(verified, directory);
        File.WriteAllBytes(Path.Combine(directory, "windows.json"), envelope);
        Console.WriteLine($"Signed and verified Windows {version}, x64 and arm64.");
        return 0;
    }
    if (args is ["verify", var folder])
    {
        var manifest = File.ReadAllBytes(Path.Combine(folder, "windows.json"));
        var release = WindowsRelease.Verify(manifest, ReleaseKey.PublicSpki);
        VerifyFiles(release, folder);
        Console.WriteLine($"Verified Windows {release.Version}, x64 and arm64.");
        return 0;
    }
    Console.Error.WriteLine("Usage: keygen ABSOLUTE_PRIVATE_PATH PUBLIC_SOURCE | sign PRIVATE_PATH VERSION TAG DIRECTORY | verify DIRECTORY");
    return 2;
}
catch (Exception ex)
{
    Console.Error.WriteLine($"Signing step failed ({ex.GetType().Name}). Verify paths, key pair, version, tag and Windows packages.");
    return 1;
}
