using System.IO.Compression;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace TownPortal;

// Sanctuary reads one folder. Build a separate complete selection so a canceled
// install, another workspace and a restored backup all keep their original files.
public sealed partial class PackInstall : IDisposable
{
    readonly string folder;
    bool saved, clearsFolder;
    string? versionDigest;
    public Plan Draft { get; }
    public HashSet<string> Added { get; } = new(StringComparer.Ordinal);
    public HashSet<string> Replacements { get; } = new(StringComparer.Ordinal);
    internal List<string> Changes { get; } = [];
    public int Omitted { get; private set; }
    const long MaxBytes = 256L << 20;
    const long MaxManifest = 16L << 20;
    long remaining = MaxBytes;
    int remainingFiles = 4096;

    PackInstall(Setup setup, Plan selection)
    {
        folder = Path.Combine(setup.Home, "packs", Guid.NewGuid().ToString("N"));
        Draft = selection.Copy();
        Draft.Packs = folder;
    }

    public static PackInstall Prepare(Setup setup, Plan selection, string[] paths, CancellationToken token)
    {
        if (paths.Length is 0 or > 64) throw new InvalidDataException("Choose 1 to 64 JSON or ZIP files.");
        return Stage(setup, selection, paths, null, token);
    }

    public static PackInstall Without(Setup setup, Plan selection, string name, CancellationToken token) =>
        Stage(setup, selection, [], name, token);

    internal static PackInstall FromCatalog(Setup setup, Plan selection, string[] paths, PackVersion[] incoming,
        HashSet<string> enable, CancellationToken token, bool validateOnly) =>
        Stage(setup, selection, paths, null, token, incoming, enable, validateOnly);

    static PackInstall Stage(Setup setup, Plan selection, string[] paths, string? remove, CancellationToken token,
        PackVersion[]? incoming = null, HashSet<string>? enable = null, bool validateOnly = false)
    {
        var install = new PackInstall(setup, selection);
        try
        {
            Directory.CreateDirectory(install.folder);
            var choices = new List<PackChoice>();
            var installed = Catalog.Discover(selection);
            var versions = PackVersion.Read(selection, installed);
            var replacements = new Dictionary<string, PackChoice>();
            for (int i = 0; i < paths.Length; i++)
            {
                token.ThrowIfCancellationRequested();
                var temp = Directory.CreateTempSubdirectory("TownPortalImport");
                try
                {
                    var root = install.Unpack(paths[i], temp.FullName, token);
                    var layers = Catalog.Discover(new Plan { Packs = root });
                    if (incoming != null && (layers.Count != 1 || layers[0].Pack.Name != incoming[i].Id))
                        throw new InvalidDataException($"Expected exactly one pack named {incoming[i].Id}.");
                    foreach (var layer in layers)
                    {
                        var pack = layer.Pack;
                        if (pack.Error != null)
                            throw new InvalidDataException(pack.Error + " For packs with resource files, use a ZIP containing the JSON and its resources.");
                        if (!install.Added.Add(pack.Name))
                            throw new InvalidDataException($"Choose just one new copy of {pack.Name}.");
                        versions.Remove(pack.Name, out var prior);
                        var choice = install.CopyPack(pack, enable == null || enable.Contains(pack.Name), install.Added.Count - 1, token);
                        if (incoming != null)
                        {
                            var next = incoming[i];
                            versions.Add(pack.Name, next);
                            var before = prior != null ? $"v{prior.Version} → " : "";
                            install.Changes.Add($"{pack.Name}  ·  {before}v{next.Version}" + (choice.Enabled ? "" : " (disabled)"));
                            if (installed.Any(l => l.Pack.Name == pack.Name))
                            {
                                replacements.Add(pack.Name, choice);
                                continue;
                            }
                        }
                        choices.Add(choice);
                    }
                }
                finally { temp.Delete(true); }
            }
            bool removed = false;
            foreach (var layer in installed)
            {
                token.ThrowIfCancellationRequested();
                if (layer.Pack.Error != null)
                {
                    if (remove != null || incoming != null) throw new InvalidDataException(layer.Pack.Error + " Fix this pack before removing others.");
                    if (layer.Enabled) throw new InvalidDataException(layer.Pack.Error + " Disable or fix this pack first.");
                    install.Omitted++;
                    continue;
                }
                if (layer.Pack.Name == remove) { versions.Remove(remove); removed = true; continue; }
                if (install.Added.Contains(layer.Pack.Name))
                {
                    install.Replacements.Add(layer.Pack.Name);
                    if (replacements.Remove(layer.Pack.Name, out var replacement)) choices.Add(replacement);
                    continue;
                }
                var activate = !layer.Enabled && enable?.Contains(layer.Pack.Name) == true;
                if (activate) install.Changes.Add($"Enable {layer.Pack.Name} (required)");
                choices.Add(install.CopyPack(layer.Pack, layer.Enabled || activate, choices.Count + replacements.Count, token));
            }
            if (remove != null && !removed) throw new InvalidDataException("This pack has already been removed. Refresh My Packs.");
            if (choices.Count == 0)
            {
                Directory.Delete(install.folder);
                install.clearsFolder = true;
                install.Draft.Packs = "";
            }
            install.Draft.PackOrder = choices.ToArray();
            var result = Catalog.Resolve(install.Draft);
            if (!validateOnly) PackVersion.Check(install.Draft, result.Layers, versions);
            install.versionDigest = PackVersion.Write(install.Draft, versions);
            token.ThrowIfCancellationRequested();
            return install;
        }
        catch { install.Dispose(); throw; }
    }

    string Unpack(string path, string root, CancellationToken token)
    {
        var input = new FileInfo(path);
        if (!input.Exists || input.Length > MaxBytes) throw new InvalidDataException("Choose a local file up to 256 MiB.");
        if (input.Extension.Equals(".json", StringComparison.OrdinalIgnoreCase))
        {
            if (input.Length > MaxManifest) throw new InvalidDataException("Pack JSON must be at most 16 MiB.");
            using var source = input.OpenRead();
            Copy(source, Path.Combine(root, "pack.json"), input.Length, token);
            return root;
        }
        if (!input.Extension.Equals(".zip", StringComparison.OrdinalIgnoreCase))
            throw new InvalidDataException("Drop JSON packs or ZIP files here.");
        using var zip = ZipFile.OpenRead(path);
        foreach (var entry in zip.Entries)
        {
            token.ThrowIfCancellationRequested();
            var name = entry.FullName;
            var parts = name.TrimEnd('/').Split('/');
            if (--remainingFiles < 0 || parts.Length > 24 || parts.Any(p =>
                !Regex.IsMatch(p, @"\A[A-Za-z0-9_ -][A-Za-z0-9_. -]{0,149}\z") || p.EndsWith('.') || p.EndsWith(' ') ||
                Regex.IsMatch(p, @"^(CON|PRN|AUX|NUL|COM[0-9]|LPT[0-9])(\.|$)", RegexOptions.IgnoreCase)) ||
                ((entry.ExternalAttributes >> 16) & 0xf000) == 0xa000 ||
                (entry.ExternalAttributes & (int)FileAttributes.ReparsePoint) != 0)
                throw new InvalidDataException("Choose a ZIP with simple relative filenames, no links and at most 4,096 entries.");
            if (name.EndsWith('/')) continue;
            var target = Path.Combine(root, name);
            if (entry.Length > MaxManifest && target.EndsWith(".json", StringComparison.OrdinalIgnoreCase))
                throw new InvalidDataException("Pack JSON must be at most 16 MiB.");
            Directory.CreateDirectory(Path.GetDirectoryName(target)!);
            using var stream = entry.Open();
            Copy(stream, target, entry.Length, token);
        }
        while (!Directory.EnumerateFiles(root, "*.json").Any())
        {
            var dirs = Directory.GetDirectories(root);
            if (dirs.Length != 1) throw new InvalidDataException("Place the pack JSON files together at the top of the ZIP or in a single folder.");
            root = dirs[0];
        }
        return root;
    }

    void Copy(Stream source, string target, long length, CancellationToken token, bool importing = true)
    {
        if (length < 0 || (importing && length > remaining)) throw new InvalidDataException("Import up to 256 MiB of unpacked data at a time.");
        if (importing) remaining -= length;
        using var output = new FileStream(target, FileMode.CreateNew, FileAccess.Write);
        var buffer = new byte[65536];
        int read;
        while ((read = source.Read(buffer)) > 0)
        {
            token.ThrowIfCancellationRequested();
            if ((length -= read) < 0) throw new InvalidDataException("Incorrect file length in pack.");
            output.Write(buffer, 0, read);
        }
        if (length != 0) throw new InvalidDataException("Incomplete pack file.");
    }

    // Give every pack its own resource namespace, including when two ZIPs
    // both use e.g. resources/table.dat. Copy only declared resources.
    PackChoice CopyPack(Pack pack, bool enabled, int index, CancellationToken token, bool bounded = false)
    {
        var id = $"p{index:D4}";
        var file = $"{id}-{pack.Name}.json";
        var resources = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        using var output = new FileStream(Path.Combine(folder, file), FileMode.CreateNew, FileAccess.Write);
        using var writer = new Utf8JsonWriter(output);
        writer.WriteStartObject();
        writer.WriteNumber("schema", 1);
        writer.WriteString("pack", pack.Name);
        writer.WriteStartObject("datasets");
        foreach (var group in pack.Entries.GroupBy(e => e.Key.Split('/')[0]))
        {
            writer.WriteStartObject(group.Key);
            foreach (var entry in group)
            {
                token.ThrowIfCancellationRequested();
                writer.WriteStartObject(entry.Key.Split('/')[1]);
                if (entry.Replaces != null) writer.WriteString("replaces", entry.Replaces);
                if (entry.Resource is { } path)
                {
                    if (!resources.TryGetValue(path, out var relative))
                    {
                        Directory.CreateDirectory(Path.Combine(folder, id));
                        relative = $"{id}/{resources.Count}.dat";
                        using var input = File.OpenRead(path);
                        Copy(input, Path.Combine(folder, relative), input.Length, token, importing: bounded);
                        resources.Add(path, relative);
                    }
                    writer.WriteString("file", relative);
                }
                else
                {
                    writer.WritePropertyName("value");
                    writer.WriteRawValue(entry.Preview);
                }
                writer.WriteEndObject();
            }
            writer.WriteEndObject();
        }
        writer.WriteEndObject();
        writer.WriteEndObject();
        return new(file, enabled);
    }

    public void Commit(Setup setup, CancellationToken token)
    {
        if (saved || Draft.Packs != (clearsFolder ? "" : folder)) throw new InvalidOperationException("Review the pack selection again.");
        // Review allows reordering and toggling packs, but changing the version
        // file must not silently turn a catalog update into a local import.
        if (!clearsFolder)
        {
            var path = Path.Combine(folder, PackVersion.FileName);
            if (File.Exists(path) != (versionDigest != null) ||
                versionDigest != null && (File.GetAttributes(path).HasFlag(FileAttributes.ReparsePoint) ||
                Setup.Hash(path) != versionDigest))
                throw new InvalidDataException("Pack versions changed during review. Cancel and preview the installation again.");
        }
        var result = Catalog.Resolve(Draft);
        PackVersion.Check(Draft, result.Layers, PackVersion.Read(Draft, result.Layers));
        token.ThrowIfCancellationRequested();
        setup.Save(Draft);
        saved = true;
    }

    public void Dispose()
    {
        if (saved) return;
        try { if (Directory.Exists(folder)) Directory.Delete(folder, true); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
    }
}
