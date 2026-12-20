using System.IO.Compression;
using System.Text.Json;

namespace TownPortal;

public sealed partial class PackInstall
{
    // Rebuild only the manifests and resources Sanctuary recognizes. Never
    // include neighboring files or promote arbitrary ZIP contents to storage.
    internal static PackInstall CopySelection(Setup setup, Plan selection, CancellationToken token)
    {
        var copy = new PackInstall(setup, selection);
        try
        {
            Directory.CreateDirectory(copy.folder);
            var choices = new List<PackChoice>();
            var installed = Catalog.Discover(selection);
            foreach (var layer in installed)
            {
                token.ThrowIfCancellationRequested();
                if (layer.Pack.Error != null) throw new InvalidDataException(layer.Pack.Error);
                choices.Add(copy.CopyPack(layer.Pack, layer.Enabled, choices.Count, token, bounded: true));
            }
            copy.Draft.PackOrder = choices.ToArray();
            Catalog.Resolve(copy.Draft);
            copy.versionDigest = PackVersion.Write(copy.Draft, PackVersion.Read(selection, installed));
            return copy;
        }
        catch { copy.Dispose(); throw; }
    }

    internal static void ExpandBackup(string path, string root, Setup setup, CancellationToken token)
    {
        using var reader = new PackInstall(setup, new());
        reader.Unpack(path, root, token);
    }

    internal void KeepFiles() => saved = true;
}

public sealed partial class Setup
{
    record Portable(int Schema, string Name, string Notes, bool IncludesPacks, WorkspaceExport Workspace);

    public void ExportBackup(BackupInfo backup, string path, bool includePacks, CancellationToken token)
    {
        path = Path.GetFullPath(path);
        if (!path.EndsWith(".zip", StringComparison.OrdinalIgnoreCase) ||
            path.StartsWith(Path.GetFullPath(Home) + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase))
            throw new InvalidDataException("Save a ZIP outside TownPortal settings.");
        var plan = BackupPlan(backup);
        includePacks &= plan.Packs != "";
        using var copy = includePacks ? PackInstall.CopySelection(this, plan, token) : null;
        if (copy != null)
        {
            plan.Packs = "";
            plan.PackOrder = copy.Draft.PackOrder;
        }
        var doc = new Portable(1, backup.Reason, backup.Description, includePacks, new(1, Current.Name, plan.Pc, plan));
        Import(JsonSerializer.Serialize(doc.Workspace, Json));
        var tmp = path + "." + Guid.NewGuid().ToString("N") + ".tmp";
        try
        {
            using (var zip = ZipFile.Open(tmp, ZipArchiveMode.Create))
            {
                var metadata = JsonSerializer.SerializeToUtf8Bytes(doc, Json);
                if (metadata.Length > 16L << 20) throw new InvalidDataException("Settings exceed the portable ZIP limit.");
                using (var output = zip.CreateEntry("backup.json").Open()) output.Write(metadata);
                long remaining = (256L << 20) - metadata.Length;
                int count = 1;
                if (copy != null)
                {
                    var root = copy.Draft.Packs;
                    foreach (var file in Directory.EnumerateFiles(root, "*", SearchOption.AllDirectories))
                    {
                        token.ThrowIfCancellationRequested();
                        var length = new FileInfo(file).Length;
                        if (++count > 4096 || (remaining -= length) < 0 || (file.EndsWith(".json") && length > 16L << 20))
                            throw new InvalidDataException("The packs exceed the portable ZIP limits. Export settings only.");
                        zip.CreateEntryFromFile(file, "packs/" + Path.GetRelativePath(root, file).Replace('\\', '/'));
                    }
                }
            }
            token.ThrowIfCancellationRequested();
            if (new FileInfo(tmp).Length > 256L << 20) throw new InvalidDataException("The ZIP exceeds 256 MiB.");
            File.Move(tmp, path, true);
        }
        finally { File.Delete(tmp); }
    }

    public void ImportBackup(string path, CancellationToken token)
    {
        if (!path.EndsWith(".zip", StringComparison.OrdinalIgnoreCase)) throw new InvalidDataException("Choose a backup ZIP.");
        var temp = Directory.CreateTempSubdirectory("TownPortalBackup");
        try
        {
            PackInstall.ExpandBackup(path, temp.FullName, this, token);
            var metadata = Path.Combine(temp.FullName, "backup.json");
            if (!File.Exists(metadata)) throw new InvalidDataException("Choose a TownPortal backup ZIP.");
            var doc = Read<Portable>(metadata);
            if (doc.Schema != 1 || string.IsNullOrWhiteSpace(doc.Name) || doc.Name.Length > 60 ||
                doc.Name.Any(char.IsControl) || doc.Notes == null || doc.Notes.Length > 300)
                throw new InvalidDataException("Choose a valid TownPortal backup.");
            // Validate the original document, including unknown fields, before accepting paths.
            using var raw = JsonDocument.Parse(File.ReadAllBytes(metadata));
            if (!raw.RootElement.TryGetProperty("Workspace", out var settings))
                throw new InvalidDataException("Missing portable workspace settings.");
            var workspace = Import(settings.GetRawText());
            var plan = ReadPlan(State);
            plan.Pc = workspace.Pc;
            ApplySources(plan, workspace.Sources);
            var packed = Path.Combine(temp.FullName, "packs");
            // Older exports could request embedded packs for an empty selection.
            bool embedded = doc.IncludesPacks && (plan.PackOrder.Length != 0 || Directory.Exists(packed));
            if (doc.IncludesPacks) plan.Packs = embedded ? packed : "";
            using var copy = embedded ? PackInstall.CopySelection(this, plan, token) : null;
            token.ThrowIfCancellationRequested();
            Snapshot(copy?.Draft ?? plan, doc.Name, doc.Notes, false);
            copy?.KeepFiles();
        }
        finally { temp.Delete(true); }
    }
}
