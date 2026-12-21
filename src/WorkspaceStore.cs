using System.Text.Json;
using System.Text.Json.Serialization;

namespace TownPortal;

public record WorkspaceInfo(string Id, string Name, bool Removed = false);
public record BackupInfo(string File, DateTime Created, string Reason, string Summary, bool Valid, string Description = "", long Bytes = 0, bool Automatic = false, bool HasPacks = false);
public record WorkspaceExport(int Schema, string Name, string Pc, DataConfig Sources);

public sealed partial class Setup
{
    record DirectoryIndex(int Schema, string Active, WorkspaceInfo[] Entries);
    record SnapshotFile(int Schema, string Workspace, string Reason, Plan Settings, string Description = "", bool? Automatic = null,
        DateTime? Created = null);
    DirectoryIndex? directory;
    string IndexPath => Path.Combine(Home, "workspaces-v1.json");
    string InstanceOf(string id) => Path.Combine(Home, "instances", id);
    string StateOf(string id) => Path.Combine(id == "default" ? Home : InstanceOf(id), "setup-v1.json");
    string BackupFolder => Path.Combine(Home, "backups", Current.Id);
    DirectoryIndex Index => directory ??= ReadIndex();
    public WorkspaceInfo Current => Index.Entries.Single(w => w.Id == Index.Active);
    public IReadOnlyList<WorkspaceInfo> Workspaces => Index.Entries;

    static void Atomic(string file, string contents)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(file)!);
        var tmp = file + "." + Guid.NewGuid().ToString("N") + ".tmp";
        try
        {
            File.WriteAllText(tmp, contents);
            File.Move(tmp, file, true);
        }
        finally { File.Delete(tmp); }
    }

    static T Read<T>(string file) where T : class
    {
        try
        {
            return JsonSerializer.Deserialize<T>(File.ReadAllText(file), Json) ?? throw new JsonException();
        }
        catch (JsonException) { throw new InvalidDataException("Invalid or incompatible workspace file."); }
    }

    DirectoryIndex ReadIndex()
    {
        var initial = new DirectoryIndex(1, "default", [new("default", "Default")]);
        if (!File.Exists(IndexPath)) return initial;
        try
        {
            var index = Read<DirectoryIndex>(IndexPath);
            if (index.Schema != 1 || index.Entries == null ||
                index.Entries.Any(w => w == null || string.IsNullOrWhiteSpace(w.Name) ||
                    (w.Id != "default" && !Guid.TryParseExact(w.Id, "N", out _))) ||
                index.Entries.Select(w => w.Id).Distinct(StringComparer.OrdinalIgnoreCase).Count() != index.Entries.Length ||
                !index.Entries.Any(w => w.Id == "default" && !w.Removed) ||
                !index.Entries.Any(w => w.Id == index.Active && !w.Removed)) throw new InvalidDataException();
            return index;
        }
        catch (InvalidDataException)
        {
            File.Copy(IndexPath, IndexPath + "." + Guid.NewGuid().ToString("N") + ".bak");
            Warning = "The workspace list was damaged. A copy was kept. Opening Default.";
            return initial;
        }
    }

    void Commit(DirectoryIndex next)
    {
        Atomic(IndexPath, JsonSerializer.Serialize(next, Json));
        directory = next;
    }

    static void ValidateSources(DataConfig? config)
    {
        if (config == null || config.Platform is not ("Switch" or "PS4" or "Loose" or "None") ||
            config.Base == null || config.Update == null || config.Packs == null || config.ConsoleIndex == null ||
            config.PackOrder == null || config.PackOrder.Any(c => c == null || string.IsNullOrWhiteSpace(c.File)) ||
            config.PackOrder.Select(c => c.File).Distinct().Count() != config.PackOrder.Length)
            throw new InvalidDataException("Invalid source or pack selection.");
    }

    static Plan ValidatePlan(Plan? plan)
    {
        if (plan == null || typeof(Plan).GetProperties().Any(p => p.GetValue(plan) == null))
            throw new InvalidDataException("Invalid workspace settings.");
        ValidateSources(plan);
        return plan;
    }

    static Plan ReadPlan(string file) => ValidatePlan(Read<Plan>(file));

    static void ApplySources(Plan plan, DataConfig sources)
    {
        plan.Base = sources.Base;
        plan.Update = sources.Update;
        plan.Platform = sources.Platform;
        plan.ConsoleIndex = sources.ConsoleIndex;
        plan.Packs = sources.Packs;
        plan.PackOrder = [.. sources.PackOrder];
    }

    void WritePlan(string id, Plan plan, bool saveData)
    {
        var file = StateOf(id);
        var instance = InstanceOf(id);
        bool writeSources = plan.Complete && (saveData || !File.Exists(Path.Combine(instance, DataConfig.Filename)));
        var previous = writeSources && File.Exists(file) ? File.ReadAllText(file) : null;
        Atomic(file, JsonSerializer.Serialize(plan, Json));
        if (!writeSources) return;
        try { plan.SaveSources(instance); }
        catch
        {
            if (previous != null) Atomic(file, previous);
            else File.Delete(file);
            throw;
        }
    }

    string Unique(string name, string? except = null)
    {
        name = name.Trim();
        if (name.Length is 0 or > 40 || name.Any(char.IsControl))
            throw new InvalidDataException("Enter a name of 1 to 40 characters.");
        if (Workspaces.Any(w => w.Id != except && w.Name.Equals(name, StringComparison.OrdinalIgnoreCase)))
            throw new InvalidDataException("That name is already used. Check removed workspaces too.");
        return name;
    }

    WorkspaceInfo Find(string id) => Workspaces.SingleOrDefault(w => w.Id == id)
        ?? throw new InvalidDataException("Workspace not found.");

    // Sanctuary holds instance.lock exclusively for the running process.
    void CheckStopped(string id)
    {
        var file = Path.Combine(InstanceOf(id), "instance.lock");
        if (!File.Exists(file)) return;
        try { using var probe = File.Open(file, FileMode.Open, FileAccess.Read, FileShare.None); }
        catch (IOException) { throw new InvalidDataException($"Stop Sanctuary in {Find(id).Name} before continuing."); }
    }

    public void Rename(string id, string name)
    {
        var item = Find(id);
        var renamed = item with { Name = Unique(name, id) };
        Commit(Index with { Entries = Workspaces.Select(w => w.Id == id ? renamed : w).ToArray() });
    }

    public void SetRemoved(string id, bool removed)
    {
        Find(id);
        if (id == "default" || id == Current.Id)
            throw new InvalidDataException("Keep Default and the open workspace. Switch first to remove another workspace.");
        CheckStopped(id);
        Commit(Index with { Entries = Workspaces.Select(w => w.Id == id ? w with { Removed = removed } : w).ToArray() });
    }

    public void Switch(string id)
    {
        if (Find(id).Removed) throw new InvalidDataException("Recover this workspace first.");
        CheckStopped(Current.Id);
        CheckStopped(id);
        if (!ReadPlan(StateOf(id)).Complete) throw new InvalidDataException("This workspace has not completed setup.");
        Commit(Index with { Active = id });
    }

    public async Task Create(string name, bool duplicate, CancellationToken token, WorkspaceExport? import = null)
    {
        var item = new WorkspaceInfo(Guid.NewGuid().ToString("N"), Unique(name));
        CheckStopped(Current.Id);
        var next = Load();
        if (!next.Complete) throw new InvalidDataException("Finish setup before creating a workspace.");
        CheckExecutable(next);
        if (!duplicate || import != null)
        {
            next.Pc = import?.Pc ?? "";
            ApplySources(next, import?.Sources ?? new DataConfig());
        }
        next.Page = Step.Home;
        token.ThrowIfCancellationRequested();
        await Processes.Cli(next.Installed, InstanceOf(item.Id), "setup", token);
        token.ThrowIfCancellationRequested();
        WritePlan(item.Id, next, true);
        Commit(new(1, item.Id, [.. Workspaces, item]));
    }

    void Snapshot(Plan plan, string reason, string description = "", bool automatic = true)
    {
        var file = Path.Combine(BackupFolder, Guid.NewGuid().ToString("N") + ".json");
        Atomic(file, JsonSerializer.Serialize(new SnapshotFile(1, Current.Id, reason, plan, description, automatic, DateTime.UtcNow), Json));
        if (automatic)
        {
            try { TrimHistory(file); }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException or InvalidDataException)
            { Warning = "Some old backups could not be cleared. Review Backups."; }
        }
    }

    public void Backup(string name = "", string description = "")
    {
        name = name.Trim();
        if (name.Length > 60 || description.Length > 300 || name.Any(char.IsControl))
            throw new InvalidDataException("Use up to 60 characters for the name and 300 for notes.");
        Snapshot(ValidatePlan(Load()), name == "" ? "Manual backup" : name, description.Trim(), false);
    }

    public int BackupCount => Directory.Exists(BackupFolder)
        ? Directory.EnumerateFiles(BackupFolder, "*.json").Count() : 0;

    SnapshotFile ReadSnapshot(string path, string? workspace = null)
    {
        var saved = Read<SnapshotFile>(path);
        if (saved.Schema != 1 || saved.Workspace != (workspace ?? Current.Id) || string.IsNullOrWhiteSpace(saved.Reason) ||
            !ValidatePlan(saved.Settings).Complete)
            throw new InvalidDataException("Choose a complete backup from this workspace.");
        return saved;
    }

    public BackupInfo[] Backups()
    {
        if (!Directory.Exists(BackupFolder)) return [];
        return Directory.EnumerateFiles(BackupFolder, "*.json").Select(file =>
        {
            var name = Path.GetFileName(file);
            // File write times have a coarse resolution, so snapshots taken in quick
            // succession can tie. Prefer the precise time recorded in the snapshot.
            var created = File.GetLastWriteTime(file);
            try
            {
                var saved = ReadSnapshot(file);
                if (saved.Created is DateTime recorded) created = recorded.ToLocalTime();
                var s = saved.Settings;
                var source = s.Platform == "None" ? "No console data" : s.Platform;
                var packs = s.Packs == "" ? "No packs" : s.PackOrder.Length == 0
                    ? "Folder order" : $"{s.PackOrder.Count(c => c.Enabled)} of {s.PackOrder.Length} packs enabled";
                return new BackupInfo(name, created, saved.Reason, $"{s.Mode}  ·  {source}  ·  {packs}", true,
                    saved.Description ?? "", new FileInfo(file).Length, saved.Automatic ?? saved.Reason.StartsWith("Before "), s.Packs != "");
            }
            catch (InvalidDataException)
            {
                return new BackupInfo(name, created, "Unreadable backup", "Choose another backup to restore.", false, "", new FileInfo(file).Length);
            }
        }).OrderByDescending(b => b.Created).ThenBy(b => b.File, StringComparer.Ordinal).ToArray();
    }

    public void Restore(BackupInfo backup)
    {
        CheckStopped(Current.Id);
        var restored = RestoreSelection(backup);
        restored.Page = Step.Home;
        Snapshot(Load(), "Before restore");
        WritePlan(Current.Id, restored, true);
    }

    // Portable exports deliberately omit executable paths, digests and developer commands.
    public string Export()
    {
        var plan = Load();
        return JsonSerializer.Serialize(new WorkspaceExport(1, Current.Name, plan.Pc, plan), Json);
    }

    public static WorkspaceExport Import(string json)
    {
        try
        {
            var options = new JsonSerializerOptions(Json) { UnmappedMemberHandling = JsonUnmappedMemberHandling.Disallow };
            var value = JsonSerializer.Deserialize<WorkspaceExport>(json, options);
            if (value?.Schema != 1 || string.IsNullOrWhiteSpace(value.Name) || value.Pc == null)
                throw new JsonException();
            ValidateSources(value.Sources);
            var s = value.Sources;
            foreach (var path in new[] { value.Pc, s.Base, s.Update, s.Packs, s.ConsoleIndex })
                if (path.Length > 0 && (!Path.IsPathFullyQualified(path) || path.StartsWith(@"\\") ||
                    path.StartsWith("//") || path.Any(char.IsControl))) throw new JsonException();
            if (s.PackOrder.Any(c => c.File != Path.GetFileName(c.File))) throw new JsonException();
            return value;
        }
        catch (JsonException) { throw new InvalidDataException("Choose a TownPortal workspace export with local folder paths."); }
    }
}
