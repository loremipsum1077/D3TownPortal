using System.Text.Json;
using System.Text.RegularExpressions;

namespace TownPortal;

internal sealed record Listing(string Id, string Title, string Category, string Author, string Version,
    string Summary, string Description, string File, string Sha256, PackNeed[]? Requires = null,
    string? MinServer = null, string? MaxServer = null, string? Changes = null)
{
    public PackVersion Receipt(string source) => new(Id, Version, MinServer, MaxServer, Requires ?? [], source, "");
    public bool Matches(string query) =>
        new[] { Id, Title, Category, Author, Summary }.Any(s => s.Contains(query.Trim(), StringComparison.OrdinalIgnoreCase));
}

// Catalog metadata lives outside Sanctuary's pack schema. Both local providers
// deliver the same bytes to the existing JSON/ZIP importer.
internal sealed class PackRepository
{
    sealed record Index(int Schema, string Name, Listing[] Packs, string? CatalogId = null);
    readonly string? folder;
    public string Name { get; }
    public string Source { get; }
    public bool Earlier { get; }
    public bool Sample => folder == null;
    public IReadOnlyList<Listing> Packs { get; }

    Stream Open(string file)
    {
        if (folder == null)
            return typeof(PackRepository).Assembly.GetManifestResourceStream("Community." + file)
                ?? throw new InvalidDataException("The sample catalog is incomplete.");
        var path = Path.Combine(folder, file);
        if ((File.GetAttributes(path) & (FileAttributes.Directory | FileAttributes.ReparsePoint)) != 0)
            throw new InvalidDataException("Use regular files in the catalog folder.");
        return File.OpenRead(path);
    }

    public PackRepository(string? folder = null, bool starter = false)
    {
        this.folder = folder;
        Earlier = starter && folder == null;
        using var stream = Open(starter && folder == null ? "starter.json" : "catalog.json");
        if (stream.Length > 1024 * 1024) throw new InvalidDataException("Catalogs must be 1 MiB or smaller.");
        Index? index;
        try
        {
            index = JsonSerializer.Deserialize<Index>(stream, new JsonSerializerOptions
            {
                PropertyNamingPolicy = JsonNamingPolicy.CamelCase, AllowDuplicateProperties = false
            });
        }
        catch (JsonException) { throw new InvalidDataException("Check the format of catalog.json."); }
        static bool Label(string? s, int limit) => !string.IsNullOrWhiteSpace(s) && s.Length <= limit && !s.Any(char.IsControl);
        if (index?.Schema != 1 || !Label(index.Name, 80) || index.Packs == null || index.Packs.Length > 1000)
            throw new InvalidDataException("Choose a schema 1 catalog with up to 1,000 packs.");
        Source = index.CatalogId ?? (folder == null ? "samples" : FolderId(folder));
        if (!PackVersion.ValidId(Source)) throw new InvalidDataException("Use a simple catalog ID.");
        var ids = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var p in index.Packs)
        {
            if (p == null || p.Changes != null && !Label(p.Changes, 500) || !PackVersion.ValidId(p.Id) ||
                !ids.Add(p.Id) || !Label(p.Title, 80) || !Label(p.Category, 32) || !Label(p.Author, 80) ||
                !Label(p.Summary, 180) || !Label(p.Description, 2000) ||
                !PackVersion.ValidNumber(p.Version) ||
                !Label(p.File, 150) || !Regex.IsMatch(p.File, @"\A[A-Za-z0-9][A-Za-z0-9_.-]*\.(json|zip)\z", RegexOptions.IgnoreCase) ||
                Regex.IsMatch(p.File, @"^(CON|PRN|AUX|NUL|COM[0-9]|LPT[0-9]|catalog)\.", RegexOptions.IgnoreCase) ||
                p.Sha256?.Length != 64 || !p.Sha256.All(Uri.IsHexDigit))
                throw new InvalidDataException("Check catalog IDs, descriptions, versions, local filenames and SHA-256 hashes.");
            p.Receipt(Source).Validate();
        }
        Name = index.Name;
        Packs = index.Packs;
    }

    static string FolderId(string path)
    {
        var folder = Path.TrimEndingDirectorySeparator(Path.GetFullPath(path));
        var bytes = System.Text.Encoding.UTF8.GetBytes(folder);
        return Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(bytes));
    }

    public void ValidateAll(CancellationToken token)
    {
        var test = Directory.CreateTempSubdirectory("TownPortalCatalogCheck");
        try
        {
            var isolated = new Setup(test.FullName);
            foreach (var pack in Packs)
            {
                token.ThrowIfCancellationRequested();
                try
                {
                    Resolve([pack], [], [], null);
                    using var preview = Stage(isolated, new Plan(), [pack], [], token, validateOnly: true);
                }
                catch (Exception e) when (e is IOException or UnauthorizedAccessException or InvalidDataException)
                {
                    throw new InvalidDataException($"{pack.Title} ({pack.File}) · {e.Message}", e);
                }
            }
        }
        finally { test.Delete(true); }
    }

    public bool Newer(Listing listing, Dictionary<string, PackVersion> current) =>
        current.TryGetValue(listing.Id, out var known) && known.Source == Source &&
        new Version(listing.Version) > new Version(known.Version);

    // Resolve first, then copy as one transaction. Roots retain their priority
    // and disabled state. A shared dependency is staged just once.
    internal (List<Listing> Packages, HashSet<string> Enable) Resolve(Listing[] roots, List<Layer> installed,
        Dictionary<string, PackVersion> current, string? server)
    {
        var catalog = Packs.ToDictionary(p => p.Id);
        var existing = installed.ToLookup(l => l.Pack.Name);
        var selected = new Dictionary<string, Listing>();
        var visiting = new HashSet<string>();
        var enable = new HashSet<string>();
        var complete = new HashSet<(string, string, bool)>();
        foreach (var root in roots)
        {
            if (!catalog.TryGetValue(root.Id, out var match) || match != root)
                throw new InvalidDataException("Refresh the catalog and try again.");
            if (current.TryGetValue(root.Id, out var old) && old.Source == Source &&
                new Version(old.Version) > new Version(root.Version))
                throw new InvalidDataException("This pack is newer than the catalog. Use Roll back packs for an earlier selection.");
            selected[root.Id] = root;
        }
        void Visit(PackVersion row, bool active)
        {
            if (complete.Contains((row.Id, row.Version, active))) return;
            if (visiting.Count >= 64 || !visiting.Add(row.Id))
                throw new InvalidDataException($"Check for a dependency cycle or excessive depth at {row.Id}.");
            if (server != null && row.Incompatible(server) is { } problem) throw new InvalidDataException(problem);
            if (active) enable.Add(row.Id);
            foreach (var need in row.Requires)
            {
                if (!selected.ContainsKey(need.Id))
                {
                    if (existing[need.Id].Any() && (!current.TryGetValue(need.Id, out var known) || known.Source != Source))
                        throw new InvalidDataException($"{row.Id} needs {need.Id}. Review that ID separately before replacing a local or unrelated pack.");
                    if (current.TryGetValue(need.Id, out var installedVersion) &&
                        new Version(installedVersion.Version) >= new Version(need.Minimum))
                    {
                        Visit(installedVersion, active);
                        continue;
                    }
                    if (!catalog.TryGetValue(need.Id, out var dependency))
                        throw new InvalidDataException($"{row.Id} requires missing pack {need.Id} v{need.Minimum} or later.");
                    selected.Add(need.Id, dependency);
                }
                var next = selected[need.Id];
                if (new Version(next.Version) < new Version(need.Minimum))
                    throw new InvalidDataException($"{row.Id} needs {need.Id} v{need.Minimum} or later. The catalog has v{next.Version}.");
                // Another root may already depend on the installed version.
                // Carry its active state into the replacement's dependencies.
                Visit(next.Receipt(Source), active || enable.Contains(need.Id) || existing[need.Id].Any(l => l.Enabled));
            }
            visiting.Remove(row.Id);
            complete.Add((row.Id, row.Version, active));
        }
        foreach (var root in roots)
            Visit(root.Receipt(Source), !existing[root.Id].Any() || existing[root.Id].Any(l => l.Enabled));
        if (selected.Count is 0 or > 64) throw new InvalidDataException("Select 1 to 64 packages including dependencies.");
        return (selected.Values.ToList(), enable);
    }

    public PackInstall Prepare(Setup setup, Plan selection, Listing listing, CancellationToken token) =>
        PrepareBatch(setup, selection, [listing], token);

    public PackInstall PrepareBatch(Setup setup, Plan selection, Listing[] roots, CancellationToken token)
    {
        var installed = Catalog.Discover(selection);
        var current = PackVersion.Read(selection, installed);
        var (packages, enable) = Resolve(roots, installed, current, selection.Version);
        return Stage(setup, selection, packages, enable, token);
    }

    PackInstall Stage(Setup setup, Plan selection, List<Listing> packages, HashSet<string> enable,
        CancellationToken token, bool validateOnly = false)
    {
        var temp = Directory.CreateTempSubdirectory("TownPortalCatalog");
        try
        {
            var paths = new List<string>();
            long remaining = 256L << 20;
            foreach (var listing in packages)
            {
                token.ThrowIfCancellationRequested();
                var path = Path.Combine(temp.FullName, paths.Count + Path.GetExtension(listing.File));
                using (var input = Open(listing.File))
                {
                    if (input.Length <= 0 || (remaining -= input.Length) < 0)
                        throw new InvalidDataException("Choose packages totaling up to 256 MiB.");
                    using var output = File.Create(path);
                    input.CopyToAsync(output, token).GetAwaiter().GetResult();
                }
                if (!Setup.Hash(path).Equals(listing.Sha256, StringComparison.OrdinalIgnoreCase))
                    throw new InvalidDataException($"{listing.Title} changed. Refresh the catalog or ask its author for a matching copy.");
                paths.Add(path);
            }
            return PackInstall.FromCatalog(setup, selection, paths.ToArray(),
                packages.Select(p => p.Receipt(Source)).ToArray(), enable, token, validateOnly);
        }
        finally { temp.Delete(true); }
    }
}
