using System.Text.Json;
using System.Text.RegularExpressions;

namespace TownPortal;

public static class Sources
{
    public static string FindPc() => new[] { Environment.SpecialFolder.ProgramFilesX86, Environment.SpecialFolder.ProgramFiles }
        .Select(dir => Path.Combine(Environment.GetFolderPath(dir), "Diablo III"))
        .FirstOrDefault(path => File.Exists(Path.Combine(path, ".build.info"))) ?? "";

    public static string CheckPc(string root)
    {
        if (root.Length == 0) return "PC client skipped";
        var manifest = Path.Combine(root, ".build.info");
        if (!Path.IsPathFullyQualified(root) || !File.Exists(manifest)
            || !new[] { "Diablo III.exe", "Diablo III64.exe", "x64/Diablo III64.exe" }.Any(f => File.Exists(Path.Combine(root, f))))
            throw new InvalidDataException("Select the folder with .build.info and the game, or skip this step.");
        var rows = File.ReadLines(manifest).Where(l => l.Length > 0).Select(l => l.Split('|')).ToArray();
        var fields = rows.FirstOrDefault()?.Select(s => s.Split('!')[0]).ToList() ?? [];
        var active = fields.IndexOf("Active");
        var build = fields.IndexOf("Build Key");
        var version = fields.IndexOf("Version");
        if (Math.Min(active, Math.Min(build, version)) < 0 || fields.Distinct().Count() != fields.Count
            || rows.Skip(1).Any(r => r.Length != fields.Count || r[active] is not ("0" or "1")))
            throw new InvalidDataException("The client manifest is incomplete. Repair the client or skip this step.");
        var live = rows.Skip(1).Where(r => r[active] == "1").Select(r => (Key: r[build], Version: r[version])).Distinct().ToArray();
        if (live.Length != 1 || !Regex.IsMatch(live[0].Key, @"\A[0-9a-fA-F]{32}\z") || live[0].Version != "2.8.0.99920")
            throw new InvalidDataException("Expected one active Windows build 2.8.0.99920. Choose another installation or skip.");
        var key = live[0].Key;
        var config = Path.Combine(root, "Data", "config", key[..2], key[2..4], key);
        var data = Path.Combine(root, "Data", "data");
        var meta = new Dictionary<string, string>();
        if (File.Exists(config))
            foreach (var line in File.ReadLines(config))
            {
                var pair = line.Split('=', 2, StringSplitOptions.TrimEntries);
                if (pair.Length == 2 && pair[0] is "build-name" or "build-uid" or "root" or "encoding"
                    && !meta.TryAdd(pair[0], pair[1])) throw new InvalidDataException("Duplicate storage metadata.");
            }
        if (meta.GetValueOrDefault("build-uid") != "d3" || meta.GetValueOrDefault("build-name") != "99920_Win32_2_8_0_RC"
            || !Regex.IsMatch(meta.GetValueOrDefault("root", ""), @"^[a-fA-F0-9]{32}$")
            || !Regex.IsMatch(meta.GetValueOrDefault("encoding", ""), @"^[a-fA-F0-9]{32}\s+[a-fA-F0-9]{32}$")
            || !Directory.Exists(data) || !Directory.EnumerateFiles(data, "*.idx").Any(Nonempty)
            || !Directory.EnumerateFiles(data, "data.???").Any(f => Regex.IsMatch(f, @"data\.[0-9]{3}$") && Nonempty(f)))
            throw new InvalidDataException("Client storage is incomplete. Repair it or skip this step.");
        return "Windows 2.8.0.99920  ·  Storage verified";
    }

    static bool Nonempty(string file) => new FileInfo(file).Length > 0;

    public static string SuggestUpdate(string path)
    {
        if (File.Exists(Path.Combine(path, "Update/CPKs/Patch2_7_7.cpk"))) return "";
        return new[] { path + "-patch", path + "-UPDATE" }
            .FirstOrDefault(p => File.Exists(Path.Combine(p, "Update/CPKs/Patch2_7_7.cpk"))) ?? "";
    }

    static Dictionary<string, string> Archives(string path)
    {
        if (!Directory.Exists(path)) throw new InvalidDataException("Missing CPKs folder. Select its parent directory.");
        var files = Directory.EnumerateFiles(path, "*.cpk").ToDictionary(f => Path.GetFileName(f), StringComparer.OrdinalIgnoreCase);
        if (files.Count == 0 || files.Values.Any(f => !Nonempty(f)))
            throw new InvalidDataException("Missing or empty archive. Check the selected game and update folders.");
        return files;
    }

    public static string CheckData(Plan p)
    {
        var result = new List<string>();
        if (p.Platform != "None")
        {
            if (!Path.IsPathFullyQualified(p.Base) || !Directory.Exists(p.Base))
                throw new InvalidDataException("Select a console folder, or choose None to continue without one.");
            var root = Directory.Exists(Path.Combine(p.Base, "CPKs")) ? p.Base : Path.Combine(p.Base, "romfs");
            var files = Archives(Path.Combine(root, "CPKs"));
            if (!files.ContainsKey("Common.cpk")) throw new InvalidDataException("Select the base folder containing CPKs/Common.cpk.");
            var update = root;
            if (p.Platform == "PS4" && p.Update != "")
            {
                update = p.Update;
                if (!Path.IsPathFullyQualified(update) || Path.GetFullPath(update).Equals(Path.GetFullPath(root), StringComparison.OrdinalIgnoreCase))
                    throw new InvalidDataException("Clear the update field for an already merged folder.");
                static string Id(string folder) => Regex.Match(new DirectoryInfo(folder).Name.ToUpperInvariant(), @"CUSA\d{5}").Value;
                if (Id(root) != "" && Id(update) != "" && Id(root) != Id(update))
                    throw new InvalidDataException("Choose the matching PS4 update. The folder title IDs differ.");
                foreach (var file in Archives(Path.Combine(update, "CPKs"))) files[file.Key] = file.Value;
            }
            var patches = Archives(Path.Combine(update, "Update/CPKs"));
            if (!patches.ContainsKey("Patch2_7_7.cpk")) throw new InvalidDataException("Missing Update/CPKs/Patch2_7_7.cpk. Choose the 2.7.7 update.");
            result.Add($"{p.Platform} layout  ·  {files.Count} base and {patches.Count} patch archives");
        }
        if (p.Packs != "") result.Add($"{Catalog.Load(p.Packs).Count} custom records");
        return result.Count == 0 ? "No optional data selected" : string.Join("   /   ", result);
    }
}

public record Entry(string Key, string Owner, string Preview);

public static class Catalog
{
    static string Name(string? text) => text != null && Regex.IsMatch(text, @"\A[a-zA-Z0-9][a-zA-Z0-9_.-]{0,127}\z")
        ? text : throw new InvalidDataException("Use simple letters, digits, underscores, dots and hyphens for pack names and IDs.");

    static void Unique(JsonElement element)
    {
        if (element.ValueKind == JsonValueKind.Object)
        {
            var seen = new HashSet<string>();
            foreach (var prop in element.EnumerateObject())
            {
                if (!seen.Add(prop.Name)) throw new InvalidDataException("Duplicate JSON key in a pack.");
                Unique(prop.Value);
            }
        }
        if (element.ValueKind == JsonValueKind.Array)
            foreach (var item in element.EnumerateArray()) Unique(item);
        if (element.ValueKind == JsonValueKind.Number && !double.IsFinite(element.GetDouble()))
            throw new InvalidDataException("Pack numbers must be finite.");
    }

    public static List<Entry> Load(string folder)
    {
        if (!Path.IsPathFullyQualified(folder) || !Directory.Exists(folder))
            throw new InvalidDataException("Choose the folder of JSON packs or clear the field.");
        var records = new Dictionary<string, Entry>();
        var owners = new HashSet<string>();
        foreach (var path in Directory.EnumerateFiles(folder, "*.json").Order(StringComparer.Ordinal))
        {
            try
            {
                using var doc = JsonDocument.Parse(File.ReadAllText(path));
                var root = doc.RootElement;
                Unique(root);
                var owner = Name(root.GetProperty("pack").GetString());
                var datasets = root.GetProperty("datasets").EnumerateObject();
                if (!owners.Add(owner) || root.GetProperty("schema").GetInt32() != 1
                    || root.EnumerateObject().Count() != 3 || !datasets.Any()) throw new JsonException();
                foreach (var category in datasets)
                {
                    if (!category.Value.EnumerateObject().Any()) throw new JsonException();
                    foreach (var pair in category.Value.EnumerateObject())
                    {
                        var key = Name(category.Name) + "/" + Name(pair.Name);
                        var entry = pair.Value;
                        var replaces = entry.TryGetProperty("replaces", out var prior);
                        if (records.TryGetValue(key, out var last) ? !replaces || prior.GetString() != last.Owner : replaces)
                            throw new InvalidDataException($"Conflict in {owner} for {key}. Check the replaces field and file order.");
                        if (entry.EnumerateObject().Count() != (replaces ? 2 : 1)) throw new JsonException();
                        string preview;
                        if (entry.TryGetProperty("value", out var value)) preview = value.GetRawText();
                        else
                        {
                            var relative = entry.GetProperty("file").GetString() ?? "";
                            var resource = folder;
                            foreach (var part in relative.Split('/'))
                            {
                                resource = Path.Combine(resource, Name(part));
                                if (File.GetAttributes(resource).HasFlag(FileAttributes.ReparsePoint)) throw new JsonException();
                            }
                            if (!File.Exists(resource) || new FileInfo(resource).Length == 0) throw new JsonException();
                            preview = "File  ·  " + relative;
                        }
                        records[key] = new(key, owner, preview);
                    }
                }
            }
            catch (Exception e) when (e is JsonException or InvalidOperationException or KeyNotFoundException or FormatException or IOException)
            {
                throw new InvalidDataException($"Check {Path.GetFileName(path)}. Expected a schema 1 pack with unique names and valid resources.");
            }
        }
        if (records.Count == 0) throw new InvalidDataException("No packs found. Select a folder of JSON packs or clear it.");
        return records.Values.OrderBy(r => r.Key).ToList();
    }
}
