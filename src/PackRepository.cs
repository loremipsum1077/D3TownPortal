using System.Text.Json;
using System.Text.RegularExpressions;

namespace TownPortal;

internal sealed record Listing(string Id, string Title, string Category, string Author, string Version,
    string Summary, string Description, string File, string Sha256)
{
    public bool Matches(string query) =>
        new[] { Id, Title, Category, Author, Summary }.Any(s => s.Contains(query.Trim(), StringComparison.OrdinalIgnoreCase));
}

// Catalog metadata lives outside Sanctuary's pack schema. Both local providers
// deliver the same bytes to the existing JSON/ZIP importer.
internal sealed class PackRepository
{
    sealed record Index(int Schema, string Name, Listing[] Packs);
    readonly string? folder;
    public string Name { get; }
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

    public PackRepository(string? folder = null)
    {
        this.folder = folder;
        using var stream = Open("catalog.json");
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
        var ids = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var p in index.Packs)
        {
            if (p == null || !Label(p.Id, 128) || !Regex.IsMatch(p.Id, @"\A[A-Za-z0-9][A-Za-z0-9._-]*\z") ||
                !ids.Add(p.Id) || !Label(p.Title, 80) || !Label(p.Category, 32) || !Label(p.Author, 80) ||
                !Label(p.Summary, 180) || !Label(p.Description, 2000) ||
                !Version.TryParse(p.Version, out var v) || v.Build < 0 || v.ToString(3) != p.Version ||
                !Label(p.File, 150) || !Regex.IsMatch(p.File, @"\A[A-Za-z0-9][A-Za-z0-9_.-]*\.(json|zip)\z", RegexOptions.IgnoreCase) ||
                Regex.IsMatch(p.File, @"^(CON|PRN|AUX|NUL|COM[0-9]|LPT[0-9]|catalog)\.", RegexOptions.IgnoreCase) ||
                p.Sha256?.Length != 64 || !p.Sha256.All(Uri.IsHexDigit))
                throw new InvalidDataException("Check catalog IDs, descriptions, versions, local filenames and SHA-256 hashes.");
        }
        Name = index.Name;
        Packs = index.Packs;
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
                try { using var preview = Prepare(isolated, new Plan(), pack, token); }
                catch (Exception e) when (e is IOException or UnauthorizedAccessException or InvalidDataException)
                {
                    throw new InvalidDataException($"{pack.Title} ({pack.File}) · {e.Message}", e);
                }
            }
        }
        finally { test.Delete(true); }
    }

    public PackInstall Prepare(Setup setup, Plan selection, Listing listing, CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        if (!Packs.Contains(listing)) throw new InvalidDataException("Refresh the catalog and try again.");
        var temp = Directory.CreateTempSubdirectory("TownPortalCatalog");
        try
        {
            var path = Path.Combine(temp.FullName, listing.File);
            using (var input = Open(listing.File))
            {
                if (input.Length is <= 0 or > 268435456) throw new InvalidDataException("Choose a package up to 256 MiB.");
                using var output = File.Create(path);
                input.CopyToAsync(output, token).GetAwaiter().GetResult();
            }
            token.ThrowIfCancellationRequested();
            if (!Setup.Hash(path).Equals(listing.Sha256, StringComparison.OrdinalIgnoreCase))
                throw new InvalidDataException("The file changed since the catalog was made. Refresh the catalog or ask its author for a matching copy.");
            var staged = PackInstall.Prepare(setup, selection, [path], token);
            if (staged.Added.SetEquals([listing.Id])) return staged;
            staged.Dispose();
            throw new InvalidDataException("The package must contain exactly the pack named in the catalog.");
        }
        finally { temp.Delete(true); }
    }
}
