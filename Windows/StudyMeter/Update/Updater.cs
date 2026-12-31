using System.Diagnostics;
using System.Net;
using System.Reflection;
using System.Reflection.PortableExecutable;
using System.Runtime.InteropServices;
using System.Security.Principal;

namespace StudyMeter;

// The Windows release feed is separate from the Mac update channel. Only the
// signed, single-file Windows packages are eligible for in-place replacement.
public static class Updater
{
    private const string Apply = "--apply-meter-update";
    private const string Clean = "--meter-updated";
    // A self-contained executable may still be starting after five seconds,
    // especially on a cold ARM64 host. Keep the backup past this window.
    private const int StartupWindowMs = 15_000;
    private static readonly HttpClient Client = new(new HttpClientHandler { AllowAutoRedirect = false, UseCookies = false })
    {
        Timeout = TimeSpan.FromSeconds(25),
        DefaultRequestHeaders = { { "User-Agent", "StudyMeter-Windows" } }
    };
    private static int checking;
    private static string Arch => RuntimeInformation.ProcessArchitecture switch
    {
        Architecture.Arm64 => "arm64",
        Architecture.X64 => "x64",
        _ => throw new PlatformNotSupportedException()
    };
    private static string Exe => Environment.ProcessPath ?? throw new InvalidDataException();
    private static Version Current => Assembly.GetEntryAssembly()?.GetName().Version ?? throw new InvalidDataException();
    private static string Stage(string root, string id) => Path.Combine(root, ".StudyMeter-update-" + id);
    private static string Signal(string id) => @"Local\StudyMeter.apply." + id;

    private static bool LocalDirectory(string root)
    {
        if (Path.GetPathRoot(root) is not { Length: 3 } drive || new DriveInfo(drive).DriveType != DriveType.Fixed)
            return false;
        for (DirectoryInfo? directory = new(root); directory != null; directory = directory.Parent)
            if ((directory.Attributes & FileAttributes.ReparsePoint) != 0) return false;
        return true;
    }

    private static Version CheckPackage(string path)
    {
        string file = Path.GetFileName(path);
        var info = new FileInfo(path);
        if (!(file.Equals("StudyMeter.exe", StringComparison.OrdinalIgnoreCase) ||
              file.Equals(WindowsRelease.FileName(Arch), StringComparison.OrdinalIgnoreCase)) ||
            !info.Exists || (info.Attributes & FileAttributes.ReparsePoint) != 0 ||
            info.Length is < 12_000_000 or > WindowsAsset.MaxSize || !LocalDirectory(info.DirectoryName!))
            throw new InvalidDataException();
        using var input = File.OpenRead(path);
        using var pe = new PEReader(input);
        if (pe.PEHeaders.CoffHeader.Machine != (Arch == "x64" ? Machine.Amd64 : Machine.Arm64))
            throw new InvalidDataException();
        var v = FileVersionInfo.GetVersionInfo(path);
        if (v.ProductName != "StudyMeter") throw new InvalidDataException();
        return new(v.FileMajorPart, v.FileMinorPart, v.FileBuildPart, v.FilePrivatePart);
    }

    private static bool Eligible()
    {
        using var identity = WindowsIdentity.GetCurrent();
        return !new WindowsPrincipal(identity).IsInRole(WindowsBuiltInRole.Administrator)
            && CheckPackage(Exe) == Current;
    }

    private static async Task Download(Uri source, Stream destination, long limit, CancellationToken ct)
    {
        // No cookies, credentials, arbitrary hosts or unbounded response bodies.
        for (int hop = 0; hop < 4; hop++)
        {
            using var response = await Client.GetAsync(source, HttpCompletionOption.ResponseHeadersRead, ct);
            if ((int)response.StatusCode is >= 300 and <= 399 &&
                response.Headers.Location is { } next && WindowsRelease.IsAssetRedirect(next))
            {
                source = next;
                continue;
            }
            if (response.StatusCode != HttpStatusCode.OK || response.Content.Headers.ContentLength > limit)
                throw new InvalidDataException();
            await using var stream = await response.Content.ReadAsStreamAsync(ct);
            byte[] block = new byte[81920];
            while (true)
            {
                int count = await stream.ReadAsync(block, ct);
                if (count == 0) return;
                if (destination.Length + count > limit) throw new InvalidDataException();
                await destination.WriteAsync(block.AsMemory(0, count), ct);
            }
        }
        throw new InvalidDataException();
    }

    public static async Task<string> CheckAsync(bool manual, Func<Task> shutdown)
    {
        string Result(string text) => manual ? text : "";
        if (Interlocked.Exchange(ref checking, 1) != 0) return Result("업데이트를 확인하고 있어요.");
        try
        {
            if (!Eligible()) return Result("내 PC에 저장한 정식 Windows 실행 파일에서 업데이트할 수 있어요.");
            bool scheduled = await Task.Run(Prepare);
            if (!scheduled) return Result("최신 버전을 사용하고 있어요.");
            await shutdown();
            return Result("새 버전으로 다시 열고 있어요.");
        }
        catch (UnauthorizedAccessException) { return Result("이 폴더에 저장할 수 없어요. 쓰기 가능한 폴더에서 실행해 주세요."); }
        catch (Exception e) when (e is InvalidDataException or System.Security.Cryptography.CryptographicException)
        { return Result("업데이트 파일을 확인할 수 없어 기존 버전을 유지했어요."); }
        catch (Exception) { return Result("업데이트를 확인할 수 없어요. 잠시 후 다시 시도해 주세요."); }
        finally { Interlocked.Exchange(ref checking, 0); }
    }

    private static async Task<bool> Prepare()
    {
        using var timeout = new CancellationTokenSource(TimeSpan.FromMinutes(12));
        using var bytes = new MemoryStream();
        await Download(new Uri(WindowsRelease.Feed), bytes, WindowsRelease.MaxFeedBytes, timeout.Token);
        var envelope = bytes.ToArray();
        var release = WindowsRelease.Verify(envelope, ReleaseKey.PublicSpki);
        if (!release.NewerThan(Current)) return false;
        var id = Guid.NewGuid().ToString("N");
        var dir = Stage(Path.GetDirectoryName(Exe)!, id);
        if (Directory.Exists(dir)) throw new InvalidDataException();
        Directory.CreateDirectory(dir);
        var path = Path.Combine(dir, WindowsRelease.FileName(Arch));
        try
        {
            if (!LocalDirectory(dir)) throw new InvalidDataException();
            using (var file = new FileStream(Path.Combine(dir, "windows.json"), FileMode.CreateNew, FileAccess.Write))
                file.Write(envelope);
            await using (var file = new FileStream(path, FileMode.CreateNew, FileAccess.Write, FileShare.None,
                             81920, FileOptions.Asynchronous))
                await Download(release.Download(Arch), file, release.Asset(Arch).Size, timeout.Token);

            using var pin = File.OpenRead(path);
            release.VerifyFile(path, Arch);
            if (CheckPackage(path) != Version.Parse(release.Version)) throw new InvalidDataException();
            using var ready = new EventWaitHandle(false, EventResetMode.AutoReset, Signal(id), out bool created);
            if (!created) throw new InvalidDataException();
            using var helper = Launch(path, Apply, Environment.ProcessId.ToString(System.Globalization.CultureInfo.InvariantCulture), id);
            for (int tick = 0; tick < 120; tick++)
            {
                if (ready.WaitOne(250)) return true;
                if (helper.HasExited) break;
            }
            throw new InvalidDataException();
        }
        catch { Cleanup(dir); throw; }
    }

    private static Process Launch(string path, params string[] args)
    {
        var start = new ProcessStartInfo(path) { UseShellExecute = false, WorkingDirectory = Path.GetDirectoryName(path)! };
        foreach (var arg in args) start.ArgumentList.Add(arg);
        return Process.Start(start) ?? throw new InvalidOperationException();
    }

    // Run before the application mutex. Neither the target nor an arbitrary
    // executable path is accepted as a command-line parameter.
    public static bool TryApply(string[] args)
    {
        if (args is [Clean, var previous] && Guid.TryParseExact(previous, "N", out _))
        {
            _ = Task.Run(async () =>
            {
                await Task.Delay(StartupWindowMs + 5_000);
                Cleanup(Stage(Path.GetDirectoryName(Exe)!, previous));
            });
        }
        if (args.FirstOrDefault() != Apply) return false;
        try
        {
            if (args is [Apply, var pid, var id] && int.TryParse(pid, out var oldPid) &&
                Guid.TryParseExact(id, "N", out _) && Eligible()) Replace(oldPid, id);
        }
        catch (Exception) { /* Never start a second measurement process in helper mode. */ }
        return true;
    }

    private static void Replace(int oldPid, string id)
    {
        using var old = Process.GetProcessById(oldPid);
        var target = old.MainModule?.FileName ?? throw new InvalidDataException();
        var dir = Stage(Path.GetDirectoryName(target)!, id);
        if (!string.Equals(Exe, Path.Combine(dir, WindowsRelease.FileName(Arch)), StringComparison.OrdinalIgnoreCase))
            throw new InvalidDataException();
        var manifest = new FileInfo(Path.Combine(dir, "windows.json"));
        if (manifest.Length is <= 0 or > WindowsRelease.MaxFeedBytes) throw new InvalidDataException();
        var release = WindowsRelease.Verify(File.ReadAllBytes(manifest.FullName), ReleaseKey.PublicSpki);
        if (Current != Version.Parse(release.Version) || !release.NewerThan(CheckPackage(target))) throw new InvalidDataException();
        var oldAsset = WindowsAsset.Measure(target);
        var next = Path.Combine(dir, "new.bin");
        var backup = Path.Combine(dir, "previous.bin");
        File.Copy(Exe, next);
        release.VerifyFile(next, Arch);
        using var ready = EventWaitHandle.OpenExisting(Signal(id));
        ready.Set();
        if (!old.WaitForExit(60000)) return;

        // Keep a same-volume backup until the replacement has actually started.
        bool installed = false;
        try
        {
            if (!LocalDirectory(dir) || WindowsAsset.Measure(target) != oldAsset) return;
            release.VerifyFile(next, Arch);
            File.Replace(next, target, backup);
            installed = true;
            using var updated = Launch(target, Clean, id);
            if (!updated.WaitForExit(StartupWindowMs) || updated.ExitCode == 0) return;
        }
        catch (Exception) { /* Roll back or relaunch the unchanged executable. */ }
        if (installed)
        {
            // A terminated process may briefly retain an image/file lock.
            // Retry only a sharing/lock violation, validating both files each time.
            for (int attempt = 0; ; attempt++)
            {
                try
                {
                    if (!LocalDirectory(dir) || WindowsAsset.Measure(backup) != oldAsset) return;
                    release.VerifyFile(target, Arch);
                    File.Replace(backup, target, null);
                    break;
                }
                catch (IOException ex) when ((ex.HResult & 0xffff) is 32 or 33 && attempt < 10)
                {
                    Thread.Sleep(150);
                }
            }
        }
        if (WindowsAsset.Measure(target) == oldAsset)
            Launch(target, Clean, id).Dispose();
    }

    private static void Cleanup(string dir)
    {
        try
        {
            if (!LocalDirectory(dir)) return;
            foreach (var name in new[] { WindowsRelease.FileName(Arch), "windows.json", "new.bin", "previous.bin" })
                File.Delete(Path.Combine(dir, name));
            Directory.Delete(dir, false);
        }
        catch (Exception) { /* A leftover package is harmless. Never recursively remove files. */ }
    }
}
