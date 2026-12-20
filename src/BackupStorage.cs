namespace TownPortal;

public record BuildCopy(string Folder, long Bytes, bool Paired);
public record StorageReport(long History, long Packs, long Builds, List<BuildCopy> Unused);

public sealed partial class Setup
{
    string BackupPath(BackupInfo backup)
    {
        if (backup.File != Path.GetFileName(backup.File) || Path.GetExtension(backup.File) != ".json" ||
            !Guid.TryParseExact(Path.GetFileNameWithoutExtension(backup.File), "N", out _))
            throw new InvalidDataException("Invalid backup name.");
        return Path.Combine(BackupFolder, backup.File);
    }

    public Plan BackupPlan(BackupInfo backup) => ReadSnapshot(BackupPath(backup)).Settings;
    public void DeleteBackup(BackupInfo backup)
    {
        var file = BackupPath(backup);
        CheckLocal(BackupFolder);
        File.Delete(file);
    }

    string Policy => Path.Combine(BackupFolder, "retention.txt");
    public int Retention => !File.Exists(Policy) ? 0 :
        int.TryParse(File.ReadAllText(Policy), out int n) && n is >= 0 and <= 1000 ? n :
        throw new InvalidDataException("Check the backup limit for this workspace.");

    public void SetRetention(int count)
    {
        if (count is < 0 or > 1000) throw new InvalidDataException("Choose a limit between 0 and 1,000.");
        Atomic(Policy, count.ToString());
        TrimHistory(null);
    }

    void TrimHistory(string? newest)
    {
        int keep = Retention;
        if (keep == 0) return;
        // Keep server rollback points indefinitely, and always keep the latest undo.
        var history = Backups().Where(b => b.Automatic && b.Reason is "Before settings change" or "Before restore")
            .OrderByDescending(b => b.File == Path.GetFileName(newest)).ThenByDescending(b => b.Created).ToArray();
        var undo = history.FirstOrDefault(b => b.Reason == "Before restore");
        foreach (var item in history.Skip(keep))
            if (item != undo) DeleteBackup(item);
    }

    static void CheckLocal(string path)
    {
        for (DirectoryInfo? dir = new(path); dir != null; dir = dir.Parent)
            if (dir.Attributes.HasFlag(FileAttributes.ReparsePoint))
                throw new InvalidDataException("Storage cleanup requires regular local folders without links.");
    }

    public StorageReport Storage(CancellationToken token)
    {
        var index = ReadIndex();
        if (Warning != null || !index.Entries.SequenceEqual(Workspaces))
            throw new InvalidDataException("Review workspace settings before cleanup.");
        var roots = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { DefaultFolder };
        var references = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        // A saved executable can be reached through an alias or junction. A
        // plain base installation with the same bytes should not pin a copy.
        var pinned = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        void Protect(DataConfig config)
        {
            void Add(string path)
            {
                if (path != "") references.Add(Path.GetFullPath(path));
            }
            Add(config.Base); Add(config.Update); Add(config.ConsoleIndex); Add(config.Packs);
            if (config is Plan p)
            {
                Add(p.Installed); Add(p.Existing); Add(p.Pc); Add(p.Source); Add(p.Folder);
                if (p.Mode == Route.Custom && Path.IsPathFullyQualified(p.Folder))
                    roots.Add(Path.TrimEndingDirectorySeparator(Path.GetFullPath(p.Folder)));
                if (p.Mode is not (Route.Custom or Route.Express) ||
                    !p.Installed.Equals(Path.Combine(ManagedFolder(p), "d3sanctuary.exe"), StringComparison.OrdinalIgnoreCase))
                    pinned.Add(p.Digest + ":" + p.ToolDigest);
            }
        }

        long history = 0, builds = 0, packs = 0;
        foreach (var parent in new[] { "instances", "backups" })
        {
            var path = Path.Combine(Home, parent);
            if (Directory.Exists(path) && Directory.EnumerateDirectories(path).Any(d =>
                !index.Entries.Any(w => w.Id == Path.GetFileName(d))))
                throw new InvalidDataException("Unrecognized workspace folders. Cleanup paused to protect their files.");
        }
        foreach (var w in index.Entries)
        {
            token.ThrowIfCancellationRequested();
            CheckStopped(w.Id);
            Protect(ReadPlan(StateOf(w.Id)));
            Protect(DataConfig.Read(InstanceOf(w.Id)));
            var folder = Path.Combine(Home, "backups", w.Id);
            if (!Directory.Exists(folder)) continue;
            foreach (var file in Directory.EnumerateFiles(folder, "*.json"))
            {
                history += new FileInfo(file).Length;
                try { Protect(ReadSnapshot(file, w.Id).Settings); }
                catch (InvalidDataException)
                {
                    throw new InvalidDataException($"Cleanup paused. Review unreadable backups in {w.Name} first.");
                }
            }
        }
        var packRoot = Path.Combine(Home, "packs");
        if (Directory.Exists(packRoot))
        {
            CheckLocal(packRoot);
            foreach (var file in new DirectoryInfo(packRoot).EnumerateFiles("*", new EnumerationOptions
                { RecurseSubdirectories = true, AttributesToSkip = FileAttributes.ReparsePoint, IgnoreInaccessible = false }))
            {
                token.ThrowIfCancellationRequested();
                packs += file.Length;
            }
        }

        var unused = new List<BuildCopy>();
        foreach (var root in roots)
        {
            var parent = Path.Combine(root, "TownPortal-builds");
            if (!Directory.Exists(parent)) continue;
            CheckLocal(parent);
            foreach (var dir in Directory.EnumerateDirectories(parent))
            {
                token.ThrowIfCancellationRequested();
                if (!Guid.TryParseExact(Path.GetFileName(dir), "N", out _)) continue;
                CheckLocal(dir);
                var server = Path.Combine(dir, "d3sanctuary.exe");
                var tool = Tool(server);
                var paired = File.Exists(tool);
                if (!File.Exists(server) || Directory.GetFileSystemEntries(dir).Length != (paired ? 2 : 1) ||
                    File.GetAttributes(server).HasFlag(FileAttributes.ReparsePoint) ||
                    (paired && File.GetAttributes(tool).HasFlag(FileAttributes.ReparsePoint))) continue;
                long bytes = new FileInfo(server).Length + (paired ? new FileInfo(tool).Length : 0);
                builds += bytes;
                if (references.Any(path => path.Equals(dir, StringComparison.OrdinalIgnoreCase) ||
                    path.StartsWith(dir + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase))) continue;
                var digest = Hash(server);
                var toolHash = paired ? Hash(tool) : "";
                if (pinned.Contains(digest + ":" + toolHash) ||
                    !dir.Equals(BuildFolder(root, digest, toolHash), StringComparison.OrdinalIgnoreCase)) continue;
                unused.Add(new(dir, bytes, paired));
            }
        }
        return new(history, packs, builds, unused);
    }

    public void CleanBuilds(StorageReport preview, CancellationToken token)
    {
        var current = Storage(token);
        if (preview.Unused.Except(current.Unused).Any())
            throw new InvalidDataException("Storage changed. Review unused builds again.");
        foreach (var build in preview.Unused)
        {
            token.ThrowIfCancellationRequested();
            var dir = current.Unused.Single(b => b == build).Folder;
            CheckLocal(dir);
            if (build.Paired) File.Delete(Path.Combine(dir, "d3data.exe"));
            File.Delete(Path.Combine(dir, "d3sanctuary.exe"));
            Directory.Delete(dir);
        }
    }
}
