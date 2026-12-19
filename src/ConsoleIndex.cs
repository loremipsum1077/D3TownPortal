using System.Buffers.Binary;
using System.Text;

namespace TownPortal;

public record Archive(string File, string Source);
public record ConsoleInventory(string Platform, string Root, string Update, List<Archive> Files)
{
    public string Summary => $"{Platform} layout  ·  {Files.Count(f => f.Source != "Patch")} base and {Files.Count(f => f.Source == "Patch")} patch archives";

    public string FindIndex() => new[] { Update, Root }
        .SelectMany(folder => new[] { Path.Combine(folder, "coretoc.dat"), Path.Combine(folder, "metadata", "coretoc.dat") })
        .FirstOrDefault(File.Exists) ?? "";
}

// Only read the external 2.7.7 table of contents. An ID in the index does not
// establish that the corresponding definition was loaded by the server.
public static class ConsoleIndex
{
    static string Category(int group) => group switch
    {
        1 => "Actor", 3 => "AI behavior", 4 => "AI state", 15 => "Encounter",
        20 => "Game balance", 22 => "Level area", 24 => "Marker set", 25 => "Monster",
        29 => "Power", 31 => "Quest", 33 => "Scene", 39 => "Skill kit", 48 => "World",
        49 => "Recipe", 52 => "Treasure class", 64 => "Boss encounter", _ => $"Group {group}"
    };

    public static Dictionary<string, string> Read(string path)
    {
        const int groups = 70, header = groups * 12 + 4;
        const string bad = "Invalid console index. Select a matching 2.7.7 coretoc.dat.";
        if (!Path.IsPathFullyQualified(path) || !File.Exists(path))
            throw new InvalidDataException("Console index missing. Choose coretoc.dat again or clear the index.");
        using var stream = File.OpenRead(path);
        if (stream.Length is < header or > 64 * 1024 * 1024) throw new InvalidDataException(bad);
        var bytes = new byte[stream.Length];
        stream.ReadExactly(bytes);
        int Int(int at) => BinaryPrimitives.ReadInt32LittleEndian(bytes.AsSpan(at, 4));
        var entries = new Dictionary<string, string>();
        var ranges = new List<(int Group, int Start, int Count)>();
        for (int group = 0; group < groups; group++)
        {
            var count = Int(group * 4);
            if (count == 0) continue;
            var offset = Int(4 * (groups + group));
            if (count < 0 || offset < 0 || offset > bytes.Length - header) throw new InvalidDataException(bad);
            ranges.Add((group, header + offset, count));
        }
        ranges.Sort((a, b) => a.Start.CompareTo(b.Start));
        for (var i = 0; i < ranges.Count; i++)
        {
            var (group, start, count) = ranges[i];
            var category = Category(group);
            var end = i + 1 < ranges.Count ? ranges[i + 1].Start : bytes.Length;
            if (count > (end - start) / 12 || entries.Count + count > 1_000_000) throw new InvalidDataException(bad);
            var names = start + 12 * count;
            for (var at = start; at < names; at += 12)
            {
                var id = Int(at + 4);
                var offset = Int(at + 8);
                if (Int(at) != group || id < 0 || offset < 0 || offset >= end - names) throw new InvalidDataException(bad);
                var name = bytes.AsSpan(names + offset, Math.Min(512, end - names - offset));
                var length = name.IndexOf((byte)0);
                if (length <= 0 || !entries.TryAdd($"sno.{group}/{id}", $"{category}  ·  {Encoding.UTF8.GetString(name[..length])}"))
                    throw new InvalidDataException(bad);
            }
        }
        if (entries.Count == 0) throw new InvalidDataException(bad);
        return entries;
    }
}

public record SourceRecord(string Key, string Provider, string Label, string Detail, bool Custom, bool Overrides);

public sealed record SourceView(Resolution Custom, ConsoleInventory? Console, Dictionary<string, string> Index, string Notice)
{
    public static SourceView Inspect(Plan plan, Resolution resolution)
    {
        ConsoleInventory? inventory = null;
        if (plan.Platform == "None") return new(resolution, null, [], "No console source selected.");
        try
        {
            inventory = Sources.InspectConsole(plan);
            var path = plan.ConsoleIndex == "" ? inventory.FindIndex() : plan.ConsoleIndex;
            if (path == "") return new(resolution, inventory, [], "Archive names only. Select coretoc.dat in Data Sources to compare individual records.");
            var index = ConsoleIndex.Read(path);
            var overlaps = resolution.Winners.Keys.Count(index.ContainsKey);
            return new(resolution, inventory, index, $"{plan.Platform} index  ·  Console {index.Count - overlaps:N0}  /  " +
                $"Custom {resolution.Winners.Count:N0}  /  Console IDs overridden {overlaps:N0}");
        }
        catch (Exception ex) when (ex is IOException or InvalidDataException or UnauthorizedAccessException or ArgumentException)
        {
            return new(resolution, inventory, [], ex.Message);
        }
    }

    public IEnumerable<SourceRecord> Records(bool includeCustom, bool includeConsole, bool overridesOnly, string term = "")
    {
        bool Matches(string value) => value.Contains(term, StringComparison.OrdinalIgnoreCase);
        if (includeCustom)
            foreach (var (key, chain) in Custom.Providers)
            {
                var match = Index.TryGetValue(key, out var label);
                if (overridesOnly && !match && chain.Count < 2) continue;
                if (term != "" && !Matches(key) && !Matches(label ?? "") && !chain.Any(e => Matches(e.Owner))) continue;
                var winner = chain[0];
                var sources = chain.Select(e => e.Owner).ToList();
                if (match) sources.Add($"{Console!.Platform} index");
                var detail = "Priority  ·  " + string.Join("  >  ", sources);
                if (!match && Console != null) detail += Index.Count == 0 ? "\nConsole match unknown." : "\nNo matching console ID.";
                yield return new(key, "Pack  ·  " + winner.Owner, label ?? "", detail + "\n" + winner.Preview,
                    true, match || chain.Count > 1);
            }
        if (!includeConsole || overridesOnly) yield break;
        if (Console == null) yield break;
        var provider = $"{Console.Platform} index";
        var showAll = term == "" || Matches(provider);
        foreach (var (key, name) in Index)
            if ((showAll || Matches(key) || Matches(name)) && !Custom.Winners.ContainsKey(key))
                yield return new(key, provider, name, "Indexed console record. No enabled custom pack supplies this ID.", false, false);
    }
}
