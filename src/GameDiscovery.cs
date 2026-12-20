using System.Text.RegularExpressions;

namespace TownPortal;

public record FoundGame(string Platform, string Folder, string Update, string Detail, bool Ready)
{
    public bool Pc => Platform == "PC";

    public void Apply(Plan selection)
    {
        if (!Ready) throw new InvalidDataException(Detail);
        if (Pc) selection.Pc = Folder;
        else
        {
            if (selection.Platform != Platform || !GameDiscovery.Same(selection.Base, Folder))
                selection.ConsoleIndex = "";
            selection.Platform = Platform;
            selection.Base = Folder;
            selection.Update = Update;
        }
    }
}

public record GameSearch(FoundGame[] Games, int Visited, int Skipped, bool Limited);

public static class GameDiscovery
{
    public static bool Same(string a, string b) => Path.TrimEndingDirectorySeparator(a)
        .Equals(Path.TrimEndingDirectorySeparator(b), StringComparison.OrdinalIgnoreCase);

    public static GameSearch Scan(string folder, bool includeStandardPc, CancellationToken token, IProgress<int>? progress = null)
    {
        const int maxFolders = 20000, maxDepth = 24, maxResults = 100;
        token.ThrowIfCancellationRequested();
        if (!Path.IsPathFullyQualified(folder) || !Directory.Exists(folder))
            throw new InvalidDataException("Choose an existing games folder you can read.");
        var root = Path.TrimEndingDirectorySeparator(Path.GetFullPath(folder));
        var queue = new Queue<(string Path, int Depth)>();
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var results = new List<FoundGame>();
        int visited = 0, skipped = 0;
        bool limited = false;

        void Check(string platform, string path, string update = "")
        {
            try
            {
                string detail;
                if (platform == "PC") detail = Sources.CheckPc(path);
                else
                {
                    var source = new Plan { Platform = platform, Base = path, Update = update };
                    var inventory = Sources.InspectConsole(source);
                    detail = $"2.7.7 layout  ·  {inventory.Files.Count} archives";
                    if (update != "") detail += "  ·  Separate update found";
                    if (inventory.FindIndex() != "") detail += "  ·  Index found";
                }
                results.Add(new(platform, path, update, detail, true));
            }
            catch (Exception e) when (e is InvalidDataException or IOException or UnauthorizedAccessException or ArgumentException)
            {
                results.Add(new(platform, path, update, e is InvalidDataException ? e.Message :
                    "Could not verify these files. Check access and try again.", false));
            }
        }

        bool PcCandidate(string path) => new[] { "Diablo III.exe", "Diablo III64.exe", "x64/Diablo III64.exe" }
            .Any(file => File.Exists(Path.Combine(path, file))) ||
            (File.Exists(Path.Combine(path, ".build.info")) && Same(Path.GetFileName(path), "Diablo III"));

        if (includeStandardPc)
        {
            foreach (var location in new[] { Environment.SpecialFolder.ProgramFilesX86, Environment.SpecialFolder.ProgramFiles })
            {
                var standard = Path.Combine(Environment.GetFolderPath(location), "Diablo III");
                if (Path.IsPathFullyQualified(standard) && PcCandidate(standard) && seen.Add(standard))
                    Check("PC", standard);
            }
        }

        if (seen.Add(root)) queue.Enqueue((root, 0));
        while (queue.TryDequeue(out var item))
        {
            token.ThrowIfCancellationRequested();
            if (results.Count >= maxResults) { limited = true; break; }
            var path = item.Path;
            if (++visited % 100 == 0) progress?.Report(visited);
            try
            {
                if (PcCandidate(path))
                {
                    Check("PC", path);
                    continue;
                }
                var name = Path.GetFileName(path);
                var archives = Path.Combine(path, "CPKs");
                if (Directory.Exists(archives) && !File.GetAttributes(archives).HasFlag(FileAttributes.ReparsePoint))
                {
                    if (name.EndsWith("-patch", StringComparison.OrdinalIgnoreCase) ||
                        name.EndsWith("-UPDATE", StringComparison.OrdinalIgnoreCase) || Same(name, "Update")) continue;
                    var update = Sources.SuggestUpdate(path);
                    var ps4 = Regex.IsMatch(name, @"^CUSA[0-9]{5}$", RegexOptions.IgnoreCase) ||
                        File.Exists(Path.Combine(path, "eboot.bin")) || Directory.Exists(Path.Combine(path, "sce_sys")) || update != "";
                    var nx = Same(name, "romfs") || Directory.Exists(Path.Combine(path, "exefs")) ||
                        File.Exists(Path.Combine(path, "DiabloIIINX64r.nss"));
                    if (ps4 || nx)
                    {
                        if (!File.Exists(Path.Combine(archives, "Common.cpk")))
                            results.Add(new(ps4 ? "PS4" : "Switch", path, update, "Base game is missing CPKs/Common.cpk.", false));
                        else Check(ps4 ? "PS4" : "Switch", path, update);
                        continue;
                    }
                    if (File.Exists(Path.Combine(archives, "Common.cpk")))
                    {
                        results.Add(new("Unknown console", path, "", "Choose Switch or PS4 manually in the console settings.", false));
                        continue;
                    }
                }

                foreach (var child in Directory.EnumerateDirectories(path))
                {
                    token.ThrowIfCancellationRequested();
                    if (item.Depth >= maxDepth || seen.Count >= maxFolders) { limited = true; break; }
                    try
                    {
                        if (File.GetAttributes(child).HasFlag(FileAttributes.ReparsePoint)) { skipped++; continue; }
                        if (seen.Add(child)) queue.Enqueue((child, item.Depth + 1));
                    }
                    catch (Exception e) when (e is IOException or UnauthorizedAccessException) { skipped++; }
                }
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException) { skipped++; }
        }
        // Put one result for each platform first, ahead of extra working copies.
        var ordered = results.OrderByDescending(g => g.Ready).ThenBy(g => g.Platform, StringComparer.Ordinal)
            .ThenByDescending(g => g.Folder.Split(Path.DirectorySeparatorChar).Contains(g.Platform, StringComparer.OrdinalIgnoreCase))
            .ThenBy(g => g.Folder.Count(c => c == Path.DirectorySeparatorChar))
            .ThenBy(g => g.Folder, StringComparer.OrdinalIgnoreCase).ToArray();
        var first = ordered.Where(g => g.Ready).DistinctBy(g => g.Platform);
        return new(first.Union(ordered).ToArray(), visited, skipped, limited);
    }
}
