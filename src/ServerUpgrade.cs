using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace TownPortal;

public sealed record ServerBundle(string Version, long Revision, string Server, string Tool)
{
    public string Label => $"{Version}  ·  {new DateTime(Revision, DateTimeKind.Utc):yyyy-MM-dd HH:mm} UTC";
    public bool IsNewerThan(Plan plan)
    {
        if (!System.Version.TryParse(Version, out var next) ||
            !System.Version.TryParse(plan.Version, out var current) ||
            (Server == plan.Digest && Tool == plan.ToolDigest)) return false;
        return next > current || (next == current && Revision > plan.BundleRevision);
    }
}

public sealed partial class Setup
{
    static readonly Lazy<ServerBundle?> Metadata = new(() =>
    {
        using var stream = typeof(Setup).Assembly.GetManifestResourceStream("SanctuaryBundle");
        if (stream == null) return null;
        using var reader = new StreamReader(stream);
        var bundle = JsonSerializer.Deserialize<ServerBundle>(reader.ReadToEnd());
        if (bundle == null || bundle.Revision <= 0 || bundle.Revision > DateTime.MaxValue.Ticks ||
            bundle.Server?.Length != 64 || bundle.Tool?.Length != 64 || !Version.TryParse(bundle.Version, out _))
            throw new InvalidDataException("The included server build information is incomplete.");
        return bundle;
    });

    public static ServerBundle? Bundle => Metadata.Value;

    string ManagedFolder(Plan p) => p.Mode == Route.Express ? DefaultFolder : p.Folder;
    static string BuildFolder(string root, string server, string tool)
    {
        var identity = Convert.ToHexString(SHA256.HashData(Encoding.ASCII.GetBytes(server + ":" + tool)));
        return Path.Combine(root, "TownPortal-builds", identity[..32]);
    }

    string ManagedTarget(Plan p)
    {
        var root = ManagedFolder(p);
        var versioned = Path.Combine(BuildFolder(root, p.Digest, p.ToolDigest), "d3sanctuary.exe");
        return string.Equals(versioned, p.Installed, StringComparison.OrdinalIgnoreCase)
            ? versioned : Path.Combine(root, "d3sanctuary.exe");
    }

    public ServerBundle? AvailableUpgrade(Plan p)
    {
        if (!p.Complete || p.Mode is not (Route.Express or Route.Custom) ||
            !Path.IsPathFullyQualified(p.Installed) ||
            !string.Equals(ManagedTarget(p), p.Installed, StringComparison.OrdinalIgnoreCase))
            return null;
        return Bundle is { } candidate && candidate.IsNewerThan(p) ? candidate : null;
    }

    static async Task Extract(string resource, string path, string expected, CancellationToken token)
    {
        using var source = Payload(resource);
        await using (var dest = new FileStream(path, FileMode.CreateNew, FileAccess.Write, FileShare.None))
            await source.CopyToAsync(dest, token);
        if (Hash(path) != expected) throw new InvalidDataException("The included files failed verification.");
    }

    static void DiscardCandidate(string folder)
    {
        // Only clean files created by this operation. Never delete a previous
        // installation or a shared build that was already on disk.
        try
        {
            File.Delete(Path.Combine(folder, "d3sanctuary.exe"));
            File.Delete(Path.Combine(folder, "d3data.exe"));
            Directory.Delete(folder, false);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
    }

    public async Task Upgrade(IProgress<string> progress, CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        var previous = ReadPlan(State);
        var bundle = AvailableUpgrade(previous) ?? throw new InvalidDataException("No bundled upgrade is available for this installation.");
        CheckStopped(Current.Id);
        // Older managed installations predate the separate data tool.
        // Only the recorded server is trusted in that case.
        if (previous.ToolDigest.Length == 0)
        {
            if (!File.Exists(previous.Installed) || Hash(previous.Installed) != previous.Digest)
                throw new InvalidDataException("The installed server has changed. Review it in Setup before upgrading.");
        }
        else CheckExecutable(previous);
        var oldState = Hash(State);
        var sources = Path.Combine(Instance, DataConfig.Filename);
        if (!File.Exists(sources)) throw new InvalidDataException("Save your data sources before upgrading.");
        var oldSources = Hash(sources);
        var folder = BuildFolder(ManagedFolder(previous), bundle.Server, bundle.Tool);
        var candidate = previous.Copy();
        candidate.Installed = Path.Combine(folder, "d3sanctuary.exe");
        candidate.Digest = bundle.Server;
        candidate.ToolDigest = bundle.Tool;
        candidate.Version = bundle.Version;
        candidate.BundleRevision = bundle.Revision;
        string? owned = null;
        try
        {
            progress.Report("Backing up workspace settings…");
            ApplySources(previous, DataConfig.Read(Instance));
            ApplySources(candidate, previous);
            Snapshot(previous, "Before server upgrade");
            if (!Directory.Exists(folder))
            {
                progress.Report("Installing and verifying the bundled server and data tool…");
                var staging = folder + "." + Guid.NewGuid().ToString("N") + ".tmp";
                Directory.CreateDirectory(staging);
                owned = staging;
                await Extract("Sanctuary", Path.Combine(staging, "d3sanctuary.exe"), bundle.Server, token);
                await Extract("DataTool", Path.Combine(staging, "d3data.exe"), bundle.Tool, token);
                token.ThrowIfCancellationRequested();
                Directory.Move(staging, folder);
                owned = folder;
            }

            // Validate the final paths before making them visible to this
            // workspace. Other workspaces may already use this exact pair.
            CheckExecutable(candidate);
            progress.Report("Checking the server and running the offline test…");
            token.ThrowIfCancellationRequested();
            var doctor = await Command(candidate.Installed, "doctor", token);
            if (doctor.Code != "stopped" || doctor.Version != bundle.Version)
                throw new InvalidDataException("The server version or workspace health check failed.");
            await Command(candidate.Installed, "simulate", token);
            progress.Report("Checking the saved sources with the new data tool…");
            try
            {
                await Processes.CheckData(candidate.Installed, Instance, "", token);
                Log.Write(Operation.SanctuaryData, Outcome.Passed);
            }
            catch (Exception error) when (error is not OperationCanceledException)
            {
                Log.Write(Operation.SanctuaryData, Outcome.Failed, Cause.SourceLoad);
                throw;
            }
            CheckExecutable(candidate);

            // The only commit is an atomic replacement of the launcher's
            // settings. Keep the old server pair and instance data untouched.
            using var lease = File.Open(Path.Combine(Instance, "instance.lock"),
                FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None);
            if (Hash(State) != oldState || (File.Exists(sources) ? Hash(sources) : null) != oldSources)
                throw new InvalidDataException("Workspace settings changed during the upgrade. Recheck and retry.");
            token.ThrowIfCancellationRequested();
            Atomic(State, JsonSerializer.Serialize(candidate, Json));
            owned = null;
        }
        catch (Exception error) when (error is not OperationCanceledException)
        {
            throw new IOException($"Upgrade failed. The previous server is still selected. {error.Message}", error);
        }
        finally
        {
            if (owned != null) DiscardCandidate(owned);
        }
    }
}
