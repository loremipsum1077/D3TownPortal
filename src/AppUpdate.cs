using System.Diagnostics;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace TownPortal;

internal sealed record UpdateChannel(string Feed, string Key)
{
    public static UpdateChannel? Load()
    {
        using var stream = typeof(App).Assembly.GetManifestResourceStream("UpdateChannel");
        return stream == null ? null : JsonSerializer.Deserialize<UpdateChannel>(stream);
    }
}

internal sealed record AppRelease(string Version, long Bytes, string Hash, string Signature)
{
    public static readonly Version Current = new(typeof(App).Assembly.GetName().Version!.ToString(3));

    public bool Check(UpdateChannel channel, Version current)
    {
        if (!System.Version.TryParse(Version, out var version) || version.Build < 0 ||
            version.ToString(3) != Version || Bytes is <= 0 or > 536870912 ||
            Hash?.Length != 64 || !Hash.All(Uri.IsHexDigit) || string.IsNullOrEmpty(Signature))
            throw new InvalidDataException("Invalid TownPortal update.");
        using var rsa = RSA.Create();
        rsa.ImportSubjectPublicKeyInfo(Convert.FromBase64String(channel.Key), out _);
        var data = Encoding.UTF8.GetBytes(FormattableString.Invariant($"D3TownPortal/win-x64/v1|{Version}|{Bytes}|{Hash}"));
        if (!rsa.VerifyData(data, Convert.FromBase64String(Signature), HashAlgorithmName.SHA256, RSASignaturePadding.Pss))
            throw new InvalidDataException("Untrusted TownPortal update.");
        return version > current;
    }

    public void Verify(string path)
    {
        if (new FileInfo(path).Length != Bytes || Setup.Hash(path) != Hash)
            throw new InvalidDataException("The download did not match the signed update.");
    }
}

internal sealed class UpdateSource(UpdateChannel channel, string? folder = null)
{
    static readonly HttpClient Client = new(new HttpClientHandler { AllowAutoRedirect = false, UseCookies = false });

    internal static bool ReleaseRedirect(Uri source, Uri destination) =>
        source.Scheme == "https" && source.Host == "github.com" &&
        destination.Scheme == "https" && destination.IsDefaultPort && destination.UserInfo.Length == 0 &&
        destination.Host is "github.com" or "release-assets.githubusercontent.com";

    async Task<HttpResponseMessage> Get(Uri root, string name, CancellationToken token)
    {
        var url = new Uri(root, name);
        for (int hop = 0; ; hop++)
        {
            var response = await Client.GetAsync(url, HttpCompletionOption.ResponseHeadersRead, token).ConfigureAwait(false);
            if (response.IsSuccessStatusCode) return response;
            using (response)
            {
                if (hop >= 3 || (int)response.StatusCode is not (301 or 302 or 303 or 307 or 308) ||
                    response.Headers.Location is not { } location ||
                    !Uri.TryCreate(url, location, out var next) || !ReleaseRedirect(url, next))
                    throw new HttpRequestException("The update feed did not return a package.");
                url = next;
            }
        }
    }

    async Task Copy(string name, Stream output, long limit, CancellationToken token, IProgress<int>? progress = null)
    {
        async Task Transfer(Stream input)
        {
            var buffer = new byte[81920];
            long total = 0;
            int last = -1;
            while (true)
            {
                int n = await input.ReadAsync(buffer, token).ConfigureAwait(false);
                if (n == 0) break;
                total += n;
                if (total > limit) throw new InvalidDataException("Unexpected update size.");
                await output.WriteAsync(buffer.AsMemory(0, n), token).ConfigureAwait(false);
                int percent = (int)(100 * total / limit);
                if (last != percent) progress?.Report(last = percent);
            }
        }
        if (folder != null)
        {
            using var file = File.OpenRead(Path.Combine(folder, name));
            await Transfer(file).ConfigureAwait(false);
            return;
        }
        if (!Uri.TryCreate(channel.Feed, UriKind.Absolute, out var root) || root.Scheme != "https")
            throw new InvalidDataException("No HTTPS channel configured.");
        using var response = await Get(root, name, token).ConfigureAwait(false);
        await using var stream = await response.Content.ReadAsStreamAsync(token).ConfigureAwait(false);
        await Transfer(stream).ConfigureAwait(false);
    }

    public async Task<AppRelease?> Check(CancellationToken token)
    {
        using var data = new MemoryStream();
        await Copy("update.json", data, 16384, token).ConfigureAwait(false);
        var release = JsonSerializer.Deserialize<AppRelease>(data.ToArray()) ?? throw new InvalidDataException();
        return release.Check(channel, AppRelease.Current) ? release : null;
    }

    public async Task Stage(AppRelease release, string path, CancellationToken token, IProgress<int>? progress = null)
    {
        if (!release.Check(channel, AppRelease.Current)) throw new InvalidDataException();
        await using (var file = new FileStream(path, FileMode.CreateNew, FileAccess.Write, FileShare.None, 81920, true))
            await Copy("D3TownPortal.exe", file, release.Bytes, token, progress).ConfigureAwait(false);
        release.Verify(path);
        token.ThrowIfCancellationRequested();
    }
}

// A temporary copy of the current signed-feed client waits for the original
// process to exit. Its only possible destination is that same launcher.
internal static class UpdateInstaller
{
    public static string Helper(string target, string id) => target + "." + id + ".helper.exe";
    public static string Stage(string target, string id) => target + "." + id + ".new";
    public static string Backup(string target, string id) => target + "." + id + ".previous";

    internal static bool Probe(string path)
    {
        using var process = Process.Start(new ProcessStartInfo(path) { UseShellExecute = false, ArgumentList = { "--verify-package" } })!;
        if (process.WaitForExit(90000)) return process.ExitCode == 0;
        process.Kill(true);
        process.WaitForExit();
        return false;
    }

    public static void Start(string target, string id, AppRelease release)
    {
        var helper = Helper(target, id);
        using var ready = new EventWaitHandle(false, EventResetMode.ManualReset, "Local\\TownPortalUpdate." + id);
        File.Copy(target, helper);
        using var process = Process.Start(new ProcessStartInfo(helper)
        {
            UseShellExecute = false, CreateNoWindow = true,
            ArgumentList = { "--apply-update", Environment.ProcessId.ToString(), id, JsonSerializer.Serialize(release) }
        })!;
        for (int i = 0; i < 300 && !process.HasExited; i++)
            if (ready.WaitOne(100)) return;
        throw new IOException("The updater could not start.");
    }

    internal static bool Replace(string target, string id, AppRelease release, Func<string, bool> check, Action launch)
    {
        var stage = Stage(target, id);
        var backup = Backup(target, id);
        release.Verify(stage);
        File.Replace(stage, target, backup);
        try
        {
            release.Verify(target);
            if (!check(target)) throw new InvalidDataException();
            launch();
            return true;
        }
        catch
        {
            File.Replace(backup, target, null);
            return false;
        }
    }

    public static int Apply(string pid, string id, string json, UpdateChannel channel)
    {
        try
        {
            if (!OperatingSystem.IsWindows() || !Guid.TryParseExact(id, "N", out _) || !int.TryParse(pid, out var parentId)) return 1;
            using var parent = Process.GetProcessById(parentId);
            var target = parent.MainModule!.FileName;
            var self = Environment.ProcessPath!;
            if (!string.Equals(self, Helper(target, id), StringComparison.OrdinalIgnoreCase) ||
                Setup.Hash(target) != Setup.Hash(self)) return 1;
            var release = JsonSerializer.Deserialize<AppRelease>(json)!;
            if (!release.Check(channel, AppRelease.Current)) return 1;
            release.Verify(Stage(target, id));
            using var ready = EventWaitHandle.OpenExisting("Local\\TownPortalUpdate." + id);
            ready.Set();
            if (!parent.WaitForExit(60000)) return 1;
            if (Setup.Hash(target) != Setup.Hash(self)) return 1;
            var success = false;
            try
            {
                success = Replace(target, id, release, Probe, () => Launch(target, id, true));
            }
            finally
            {
                if (!success && File.Exists(target) && Setup.Hash(target) == Setup.Hash(self))
                    Launch(target, id, false);
            }
            return success ? 0 : 1;
        }
        catch { return 1; }
    }

    static void Launch(string target, string id, bool success)
    {
        using var opened = new EventWaitHandle(false, EventResetMode.ManualReset, "Local\\TownPortalOpened." + id);
        using var app = Process.Start(new ProcessStartInfo(target)
        {
            UseShellExecute = false, ArgumentList = { success ? "--updated" : "--update-failed", id }
        }) ?? throw new IOException();
        if (!success) return;
        for (int i = 0; i < 300; i++)
        {
            if (opened.WaitOne(100)) return;
            if (app.HasExited) throw new IOException();
        }
        // Do not terminate a live instance that may already have user edits.
    }

    public static void ReportOpened(string id)
    {
        if (!OperatingSystem.IsWindows()) return;
        try
        {
            using var opened = EventWaitHandle.OpenExisting("Local\\TownPortalOpened." + id);
            opened.Set();
        }
        catch (WaitHandleCannotBeOpenedException) { }
    }

    public static async Task CleanHelper(string id, bool success)
    {
        var target = Environment.ProcessPath!;
        var helper = Helper(target, id);
        try
        {
            await Task.Delay(5000).ConfigureAwait(false);
            if (File.Exists(helper) && Setup.Hash(helper) == Setup.Hash(success ? Backup(target, id) : target))
                File.Delete(helper);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
    }
}
