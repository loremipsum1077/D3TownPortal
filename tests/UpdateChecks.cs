using System.Diagnostics;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using TownPortal;

static class UpdateChecks
{
    // A renamed copy of the test apphost substitutes for the single-file app.
    // Keep the test channel and launch receipts separate from the user's profile.
    public static int? Child(string[] args)
    {
        var exe = Environment.ProcessPath!;
        if (!Path.GetFileName(exe).StartsWith("UpdateFixture-")) return null;
        switch (args)
        {
            case ["--start", var id, var json]:
                UpdateInstaller.Start(exe, id, JsonSerializer.Deserialize<AppRelease>(json)!);
                return 0;
            case ["--apply-update", var pid, var id, var json]:
                var target = exe[..^($".{id}.helper.exe".Length)];
                return UpdateInstaller.Apply(pid, id, json, new UpdateChannel("", File.ReadAllText(target + ".key")));
            case ["--verify-package"]:
                return File.Exists(exe + ".fail") ? 1 : 0;
            case [var result, var id] when result is "--updated" or "--update-failed":
                UpdateInstaller.ReportOpened(id);
                // The parent polls for the receipt. Publish only after closing the writer.
                File.WriteAllText(exe + ".result.tmp", result);
                File.Move(exe + ".result.tmp", exe + ".result");
                return 0;
            default: return 1;
        }
    }

    public static void Run(string directory, Action<bool, string> expect)
    {
        var feed = new Uri("https://github.com/example/app/releases/latest/download/update.json");
        expect(UpdateSource.ReleaseRedirect(feed, new Uri("https://release-assets.githubusercontent.com/asset")) &&
            UpdateSource.ReleaseRedirect(feed, new Uri("https://github.com/example/app/releases/download/v1/update.json")) &&
            !UpdateSource.ReleaseRedirect(feed, new Uri("http://github.com/asset")) &&
            !UpdateSource.ReleaseRedirect(feed, new Uri("https://github.com.example.org/asset")) &&
            !UpdateSource.ReleaseRedirect(new Uri("https://example.org/"), feed), "limit GitHub update redirects to HTTPS release hosts");
        Directory.CreateDirectory(directory);
        using var rsa = RSA.Create(3072);
        var channel = new UpdateChannel("", Convert.ToBase64String(rsa.ExportSubjectPublicKeyInfo()));
        var file = Path.Combine(directory, "D3TownPortal.exe");
        File.Copy(Environment.ProcessPath!, file);
        var hash = Setup.Hash(file);
        var size = new FileInfo(file).Length;
        AppRelease Sign(string version)
        {
            var message = Encoding.UTF8.GetBytes($"D3TownPortal/win-x64/v1|{version}|{size}|{hash}");
            return new AppRelease(version, size, hash, Convert.ToBase64String(
                rsa.SignData(message, HashAlgorithmName.SHA256, RSASignaturePadding.Pss)));
        }
        var release = Sign("65535.0.1");
        var json = JsonSerializer.Serialize(release);
        File.WriteAllText(Path.Combine(directory, "update.json"), json);
        var source = new UpdateSource(channel, directory);
        expect(source.Check(default).Result == release, "signed app update discovered offline");
        expect(!Sign("0.0.0").Check(channel, AppRelease.Current) &&
            !Sign(AppRelease.Current.ToString()).Check(channel, AppRelease.Current), "ignore older or identical app versions");
        try { (release with { Version = "65535.0.2" }).Check(channel, AppRelease.Current); throw new Exception("Unsigned version"); }
        catch (InvalidDataException) { expect(true, "reject edited app manifest"); }
        var download = Path.Combine(directory, "download");
        source.Stage(release, download, default).GetAwaiter().GetResult();
        expect(Setup.Hash(download) == hash, "staging validates release bytes");
        File.WriteAllBytes(file, new byte[size]);
        try { source.Stage(release, download + ".bad", default).GetAwaiter().GetResult(); throw new Exception("Bad bytes"); }
        catch (InvalidDataException) { expect(true, "reject altered application bytes"); }
        try { source.Stage(release, download + ".cancel", new CancellationToken(true)).GetAwaiter().GetResult(); throw new Exception("Cancellation"); }
        catch (OperationCanceledException) { expect(true, "cancel application download"); }
        if (!OperatingSystem.IsWindows()) return;
        foreach (bool fail in new[] { false, true })
        {
            var id = Guid.NewGuid().ToString("N");
            var target = Path.Combine(AppContext.BaseDirectory, "UpdateFixture-" + id + ".exe");
            var helper = UpdateInstaller.Helper(target, id);
            try
            {
                File.Copy(download, target);
                using (var stream = File.Open(target, FileMode.Append)) stream.WriteByte(1);
                var original = Setup.Hash(target);
                File.Copy(download, UpdateInstaller.Stage(target, id));
                File.WriteAllText(target + ".key", channel.Key);
                if (fail) File.WriteAllText(target + ".fail", "");
                using var parent = Process.Start(new ProcessStartInfo(target)
                    { UseShellExecute = false, ArgumentList = { "--start", id, json } })!;
                expect(parent.WaitForExit(35000) && parent.ExitCode == 0, "Windows app updater handoff");
                expect(SpinWait.SpinUntil(() => File.Exists(target + ".result"), 20000), "app updater relaunched");
                expect(File.ReadAllText(target + ".result") == (fail ? "--update-failed" : "--updated") &&
                    Setup.Hash(target) == (fail ? original : hash) && (fail || Setup.Hash(UpdateInstaller.Backup(target, id)) == original),
                    fail ? "failed verification restores and reopens previous app" : "replace app and retain previous executable");
            }
            finally
            {
                foreach (var path in new[] { target, helper, target + ".fail", target + ".result.tmp", target + ".result", target + ".key",
                    UpdateInstaller.Stage(target, id), UpdateInstaller.Backup(target, id) })
                {
                    for (int i = 0; i < 50; i++)
                        try { File.Delete(path); break; } catch (IOException) { Thread.Sleep(100); }
                        catch (UnauthorizedAccessException) { Thread.Sleep(100); }
                }
            }
        }
    }
}
