using System.Security.Cryptography;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace TownPortal;

internal sealed record PackNeed(string Id, string Minimum);
internal sealed record PackVersion(string Id, string Version, string? MinServer, string? MaxServer,
    PackNeed[] Requires, string Source, string Fingerprint)
{
    public static bool ValidId(string? id) => id is { Length: <= 128 } && Regex.IsMatch(id, @"\A[A-Za-z0-9][A-Za-z0-9._-]*\z");
    public static bool ValidNumber(string? number) => System.Version.TryParse(number, out var v) &&
        v.Build >= 0 && v.ToString(3) == number;

    public void Validate()
    {
        if (!ValidId(Id) || !ValidNumber(Version) || !ValidId(Source) ||
            MinServer != null && !ValidNumber(MinServer) || MaxServer != null && !ValidNumber(MaxServer) ||
            MinServer != null && MaxServer != null && new Version(MinServer) > new Version(MaxServer) ||
            Requires == null || Requires.Length > 64 ||
            Requires.Any(r => r == null || !ValidId(r.Id) || !ValidNumber(r.Minimum)) ||
            Requires.Select(r => r.Id).Distinct().Count() != Requires.Length)
            throw new InvalidDataException("Check pack versions, Sanctuary bounds and dependency IDs.");
    }

    public string? Incompatible(string server)
    {
        if (MinServer == null && MaxServer == null) return null;
        if (!System.Version.TryParse(server, out var current)) return $"Check the Sanctuary version before installing {Id}.";
        if (MinServer != null && current < new Version(MinServer)) return $"{Id} requires Sanctuary {MinServer} or later. Installed: {server}.";
        if (MaxServer != null && current > new Version(MaxServer)) return $"{Id} supports Sanctuary up to {MaxServer}. Installed: {server}.";
        return null;
    }

    // File names change when the manager stages a new selection. Bind versions
    // to the actual records and resource contents instead of the generated path.
    static string Digest(Pack pack)
    {
        using var digest = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        foreach (var entry in pack.Entries.OrderBy(e => e.Key, StringComparer.Ordinal))
            digest.AppendData(JsonSerializer.SerializeToUtf8Bytes(new[] { entry.Key, entry.Replaces,
                entry.Resource == null ? entry.Preview : null, entry.Resource == null ? null : Setup.Hash(entry.Resource) }));
        return Convert.ToHexString(digest.GetHashAndReset());
    }

    internal const string FileName = "versions.townportal";

    public static Dictionary<string, PackVersion> Read(Plan plan, List<Layer> layers)
    {
        var result = new Dictionary<string, PackVersion>(StringComparer.Ordinal);
        var path = Path.Combine(plan.Packs, FileName);
        if (plan.Packs == "" || !File.Exists(path)) return result;
        var file = new FileInfo(path);
        if (file.Length > 4194304 || file.Attributes.HasFlag(FileAttributes.ReparsePoint))
            throw new InvalidDataException("Invalid pack version file.");
        try
        {
            var records = JsonSerializer.Deserialize<PackVersion[]>(File.ReadAllBytes(path),
                new JsonSerializerOptions { AllowDuplicateProperties = false }) ?? throw new JsonException();
            var index = layers.ToLookup(l => l.Pack.Name);
            foreach (var row in records)
            {
                if (row == null) throw new JsonException();
                row.Validate();
                var matches = index[row.Id];
                if (matches.Count() != 1 || matches.First().Pack.Error != null ||
                    Digest(matches.First().Pack) != row.Fingerprint || !result.TryAdd(row.Id, row))
                    throw new InvalidDataException($"The managed copy of {row.Id} changed. Restore a backup or choose a different pack folder.");
            }
        }
        catch (JsonException) { throw new InvalidDataException("Invalid pack metadata. Restore a backup or select another folder."); }
        return result;
    }

    public static string? Write(Plan draft, Dictionary<string, PackVersion> versions)
    {
        if (versions.Count == 0) return null;
        var layers = Catalog.Discover(draft);
        var records = layers.Where(l => versions.ContainsKey(l.Pack.Name))
            .Select(l => versions[l.Pack.Name] with { Fingerprint = Digest(l.Pack) }).ToArray();
        var bytes = JsonSerializer.SerializeToUtf8Bytes(records);
        if (bytes.Length > 4194304) throw new InvalidDataException("Too many catalog packs in this selection.");
        File.WriteAllBytes(Path.Combine(draft.Packs, FileName), bytes);
        return Convert.ToHexString(SHA256.HashData(bytes));
    }

    public static void Check(Plan plan, List<Layer> layers, Dictionary<string, PackVersion> versions)
    {
        var enabled = layers.Where(l => l.Enabled).Select(l => l.Pack.Name).ToHashSet();
        var visiting = new HashSet<string>();
        var checkedPacks = new HashSet<string>();
        void Visit(PackVersion pack)
        {
            if (checkedPacks.Contains(pack.Id)) return;
            if (visiting.Count >= 64 || !visiting.Add(pack.Id))
                throw new InvalidDataException($"Invalid dependency chain at {pack.Id}. Check for cycles or excessive depth.");
            if (enabled.Contains(pack.Id) && pack.Incompatible(plan.Version) is { } error)
                throw new InvalidDataException(error);
            foreach (var need in pack.Requires)
            {
                if (!versions.TryGetValue(need.Id, out var other) || other.Source != pack.Source ||
                    new Version(other.Version) < new Version(need.Minimum))
                    throw new InvalidDataException($"{pack.Id} requires {need.Id} v{need.Minimum} or later. Keep it installed or remove {pack.Id} first.");
                if (enabled.Contains(pack.Id) && !enabled.Contains(need.Id))
                    throw new InvalidDataException($"Enable {need.Id} or disable {pack.Id} first.");
                Visit(other);
            }
            visiting.Remove(pack.Id);
            checkedPacks.Add(pack.Id);
        }
        foreach (var pack in versions.Values) Visit(pack);
    }

    public static void Check(Plan plan)
    {
        if (plan.Packs == "" || !File.Exists(Path.Combine(plan.Packs, FileName))) return;
        var layers = Catalog.Discover(plan);
        Check(plan, layers, Read(plan, layers));
    }
}
