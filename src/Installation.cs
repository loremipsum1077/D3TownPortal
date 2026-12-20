using System.Text.Json;

namespace TownPortal;

internal enum InstallAction { Locate, Move, Repair, Uninstall }

public sealed partial class Setup
{
    static bool SameFile(string a, string b) => Path.IsPathFullyQualified(a) && Path.IsPathFullyQualified(b) &&
        string.Equals(Path.GetFullPath(a), Path.GetFullPath(b), StringComparison.OrdinalIgnoreCase);

    static void RegularFiles(string exe, Plan plan)
    {
        CheckLocal(Path.GetDirectoryName(exe)!);
        foreach (var file in plan.ToolDigest == "" ? new[] { exe } : new[] { exe, Tool(exe) })
            if (!File.Exists(file) || File.GetAttributes(file).HasFlag(FileAttributes.ReparsePoint))
                throw new InvalidDataException("Select a regular folder containing the saved Sanctuary build, without links.");
    }

    // Deleting files requires positive ownership. A workspace can always
    // disconnect from an unknown, shared or missing installation.
    internal string? KeepReason(Plan previous)
    {
        if (!previous.OwnsFiles || previous.Detached || previous.Mode is not (Route.Custom or Route.Express) ||
            !SameFile(ManagedTarget(previous), previous.Installed))
            return "TownPortal cannot confirm ownership. The original files will stay in place.";
        try
        {
            RegularFiles(previous.Installed, previous);
            CheckExecutable(previous);
            var index = ReadIndex();
            if (Warning != null || !index.Entries.SequenceEqual(Workspaces))
                return "Workspace settings need review. The original files will stay in place.";
            bool UsesBuild(Plan p)
            {
                if (p.Detached) return false;
                if (SameFile(p.Installed, previous.Installed)) return true;
                if (File.Exists(p.Installed)) RegularFiles(p.Installed, p);
                return false;
            }
            foreach (var other in index.Entries.Where(w => w.Id != Current.Id))
            {
                if (UsesBuild(ReadPlan(StateOf(other.Id))))
                    return $"Shared with {other.Name}. The original files will stay in place.";
                var history = Path.Combine(Home, "backups", other.Id);
                if (Directory.Exists(history) && Directory.EnumerateFiles(history, "*.json")
                    .Any(f => UsesBuild(ReadSnapshot(f, other.Id).Settings)))
                    return $"A backup in {other.Name} uses this copy. The original files will stay in place.";
            }
            return null;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or InvalidDataException or ArgumentException)
        {
            return "The original files or their references could not be verified. Files will stay in place.";
        }
    }

    // Old settings backups still point to the old drive after a move. Keep
    // the exact same verified build at its new location when the old build is gone.
    internal Plan RestoreSelection(BackupInfo backup)
    {
        var old = BackupPlan(backup);
        var current = Load();
        if (old.Detached || current.Detached || old.Digest != current.Digest || old.ToolDigest != current.ToolDigest ||
            SameFile(current.Installed, old.Installed) || (File.Exists(old.Installed) && (old.ToolDigest == "" || File.Exists(Tool(old.Installed)))))
            return old;
        try { CheckExecutable(current); }
        catch (InvalidDataException) { return old; }
        old.Mode = current.Mode;
        old.Installed = current.Installed;
        old.Folder = current.Folder;
        old.Existing = current.Existing;
        old.Source = current.Source;
        old.OwnsFiles = current.OwnsFiles;
        old.BundleRevision = current.BundleRevision;
        return old;
    }

    static async Task CopyFileAsync(string from, string to, CancellationToken token)
    {
        using var source = File.OpenRead(from);
        await using var target = new FileStream(to, FileMode.CreateNew, FileAccess.Write, FileShare.None);
        await source.CopyToAsync(target, token);
    }

    internal string LocateBuild(Plan previous, string folder)
    {
        if (!Path.IsPathFullyQualified(folder) || !Directory.Exists(folder))
            throw new InvalidDataException("Choose the folder where Sanctuary is installed.");
        var root = Path.GetFullPath(folder);
        foreach (var dir in new[] { root, BuildFolder(root, previous.Digest, previous.ToolDigest) })
        {
            var path = Path.Combine(dir, "d3sanctuary.exe");
            if (!File.Exists(path) || (previous.ToolDigest != "" && !File.Exists(Tool(path)))) continue;
            RegularFiles(path, previous);
            if (Hash(path) == previous.Digest && (previous.ToolDigest == "" || Hash(Tool(path)) == previous.ToolDigest)) return path;
        }
        throw new InvalidDataException("No matching server found. Choose the original build, or use Repair for a fresh copy.");
    }

    internal async Task<string> ChangeInstallation(InstallAction action, string folder, bool removeOriginal,
        CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        var stateHash = Hash(State);
        var previous = ReadPlan(State);
        if (!previous.Complete || !Enum.IsDefined(action)) throw new InvalidDataException("Finish workspace setup first.");
        CheckStopped(Current.Id);
        var sources = Path.Combine(Instance, DataConfig.Filename);
        var sourceHash = File.Exists(sources) ? Hash(sources) : null;
        // Changing the executable must also work when optional sources need
        // repair. Keep the original configuration file untouched.
        if (sourceHash != null)
        {
            try { ApplySources(previous, DataConfig.Read(Instance)); }
            catch (Exception e) when (e is JsonException or InvalidDataException)
            {
                Warning = "Review your data sources and save them again to repair the configuration.";
            }
        }
        var next = previous.Copy();
        next.Detached = action == InstallAction.Uninstall;
        next.OwnsFiles = false;
        var id = Guid.NewGuid().ToString("N");
        string? owned = null;
        try
        {
            switch (action)
            {
                case InstallAction.Uninstall:
                    if (previous.Detached) throw new InvalidDataException("Already uninstalled.");
                    break;
                case InstallAction.Locate:
                    next.Installed = LocateBuild(previous, folder);
                    if (!previous.Detached && SameFile(next.Installed, previous.Installed))
                        return "This workspace already uses the selected copy.";
                    next.Mode = Route.Existing;
                    next.Existing = next.Installed;
                    break;
                case InstallAction.Move:
                case InstallAction.Repair:
                    bool moving = action == InstallAction.Move;
                    if (moving)
                    {
                        CheckExecutable(previous);
                        RegularFiles(previous.Installed, previous);
                        if (!Path.IsPathFullyQualified(folder) || !Directory.Exists(folder))
                            throw new InvalidDataException("Choose an existing destination folder.");
                        folder = Path.GetFullPath(folder);
                        CheckLocal(folder);
                    }
                    else
                    {
                        var bundle = Bundle ?? throw new InvalidDataException("Open a packaged build to reinstall Sanctuary.");
                        next.Digest = bundle.Server;
                        next.ToolDigest = "";
                        next.Version = bundle.Version;
                        next.BundleRevision = bundle.Revision;
                        folder = Path.Combine(Home, "installations");
                        Directory.CreateDirectory(folder);
                        CheckLocal(folder);
                        PackVersion.Check(next);
                    }
                    next.Mode = Route.Custom;
                    next.Folder = Path.Combine(folder, moving ? "Sanctuary" : id);
                    next.Installed = Path.Combine(next.Folder, "d3sanctuary.exe");
                    next.OwnsFiles = true;
                    if (Path.Exists(next.Folder))
                        throw new InvalidDataException("A Sanctuary folder already exists here. Select another destination.");
                    var bytes = moving ? new FileInfo(previous.Installed).Length +
                        (previous.ToolDigest == "" ? 0 : new FileInfo(Tool(previous.Installed)).Length)
                        : PayloadSize("Sanctuary");
                    if (new DriveInfo(Path.GetPathRoot(folder)!).AvailableFreeSpace < bytes + 1048576)
                        throw new InvalidDataException("Free some disk space or choose a different drive.");
                    var stage = Path.Combine(folder, ".TownPortal-" + id);
                    if (Path.Exists(stage)) throw new IOException("Choose another destination.");
                    Directory.CreateDirectory(stage);
                    owned = stage;
                    var server = Path.Combine(stage, "d3sanctuary.exe");
                    if (moving)
                    {
                        await CopyFileAsync(previous.Installed, server, token);
                        if (previous.ToolDigest != "") await CopyFileAsync(Tool(previous.Installed), Tool(server), token);
                    }
                    else
                    {
                        await Extract("Sanctuary", server, next.Digest, token);
                    }
                    Directory.Move(stage, next.Folder);
                    owned = next.Folder;
                    break;
            }
            if (!next.Detached)
            {
                RegularFiles(next.Installed, next);
                CheckExecutable(next);
                var doctor = await Command(next.Installed, "doctor", token);
                if (doctor.Version != next.Version || doctor.Code is not ("stopped" or "setup_required"))
                    throw new InvalidDataException("Sanctuary could not verify the workspace. Stop the server and try again.");
                if (action == InstallAction.Repair && !doctor.NativeData)
                    throw new InvalidDataException("The bundled server lacks built-in data support.");
                await Command(next.Installed, "simulate", token);
                CheckExecutable(next);
            }

            Directory.CreateDirectory(Instance);
            using var lease = File.Open(Path.Combine(Instance, "instance.lock"), FileMode.OpenOrCreate,
                FileAccess.ReadWrite, FileShare.None);
            if (Hash(State) != stateHash || sourceHash != (File.Exists(sources) ? Hash(sources) : null))
                throw new InvalidDataException("Workspace settings changed. Review the installation again.");
            token.ThrowIfCancellationRequested();
            Snapshot(previous, "Before server " + action.ToString().ToLowerInvariant());
            Atomic(State, JsonSerializer.Serialize(next, Json));
            owned = null;
        }
        catch (IOException error) when (error is not ServerFailure)
        {
            throw new IOException("Couldn’t change the installation. Check folder access and stop Sanctuary before retrying.", error);
        }
        finally { if (owned != null) DiscardCandidate(owned, next.ToolDigest != ""); }

        if (action == InstallAction.Locate) return "Sanctuary reconnected. Your settings are unchanged.";
        if (action == InstallAction.Repair) return "The bundled server is installed. Previous files were kept.";
        var result = next.Detached ? "Sanctuary uninstalled from this workspace." : "Sanctuary moved.";
        if (!removeOriginal) return result + " Original files kept.";
        if (KeepReason(previous) != null) return result + " Original files kept for safety.";
        try
        {
            // Only retire recorded binaries, never the enclosing directory.
            if (previous.ToolDigest != "") File.Delete(Tool(previous.Installed));
            File.Delete(previous.Installed);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        { return result + " Some original files are still in use and were kept."; }
        return result + " Settings and data kept.";
    }

    static long PayloadSize(string name)
    {
        using var stream = Payload(name);
        return stream.Length;
    }
}
