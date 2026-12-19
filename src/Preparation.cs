using System.Security.Cryptography;
using System.Text.Json;

namespace TownPortal;

// Each source can be repaired independently. The inputs stay in place.
public sealed class Preparation(string home)
{
    public string Folder => Path.Combine(home, "prepared");
    public bool Current(string name, byte[] bytes)
    {
        var file = Path.Combine(Folder, name);
        return File.Exists(file) && new FileInfo(file).Length == bytes.Length &&
            Setup.Hash(file) == Convert.ToHexString(SHA256.HashData(bytes));
    }

    static object Stamp(string path)
    {
        var file = new FileInfo(path);
        return new { file.FullName, file.Length, Modified = file.LastWriteTimeUtc.Ticks };
    }

    public static byte[] ConsoleData(Plan plan, out string detail)
    {
        var inventory = plan.Platform == "None" ? null : Sources.InspectConsole(plan);
        var path = plan.ConsoleIndex != "" ? plan.ConsoleIndex : inventory?.FindIndex() ?? "";
        Dictionary<int, int> unlisted = [];
        Dictionary<string, string> records = path == "" ? [] : ConsoleIndex.Read(path, out unlisted);
        var archives = inventory?.Files.Select(a => new
        {
            a.Source,
            File = Stamp(Path.Combine(a.Source == "Base" ? inventory.Root : inventory.Update,
                a.Source == "Patch" ? "Update/CPKs" : "CPKs", a.File))
        }).ToArray();
        detail = inventory == null ? "Reference only" : $"{inventory.Platform}  ·  {archives!.Length} archives";
        detail += records.Count == 0 ? "  ·  No index found" : $"  ·  {records.Count:N0} indexed records";
        return JsonSerializer.SerializeToUtf8Bytes(new { Schema = 1, plan.Platform, Archives = archives,
            Index = path, Records = records, Unlisted = unlisted });
    }

    public static byte[] Packs(Plan plan, out string detail)
    {
        var data = Catalog.Resolve(plan);
        detail = $"{data.Enabled} of {data.Layers.Count} enabled  ·  {data.Winners.Count} records";
        var records = data.Winners.Values.Select(r => new
        {
            r.Key, r.Owner,
            Value = r.Resource == null ? JsonSerializer.Deserialize<JsonElement>(r.Preview) : (JsonElement?)null,
            File = r.Resource == null ? null : Stamp(r.Resource)
        });
        return JsonSerializer.SerializeToUtf8Bytes(new { Schema = 1, plan.Packs,
            Priority = data.Layers.Where(l => l.Enabled).Select(l => l.Pack.Name), Records = records });
    }

    public const string ConsoleFile = "console.json", PackFile = "packs.json";
    public void Run(Plan plan, IProgress<string> progress, CancellationToken token,
        bool console = true, bool packs = true)
    {
        token.ThrowIfCancellationRequested();
        if (console && (plan.Platform != "None" || plan.ConsoleIndex != ""))
        {
            progress.Report("Finding archives and indexing console records…");
            Publish(ConsoleFile, ConsoleData(plan, out _), token);
        }
        token.ThrowIfCancellationRequested();
        if (packs && plan.Packs != "")
        {
            progress.Report("Resolving enabled packs and verifying custom records…");
            Publish(PackFile, Packs(plan, out _), token);
        }
    }

    void Publish(string name, byte[] bytes, CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        if (Current(name, bytes)) return;
        Directory.CreateDirectory(Folder);
        var drive = new DriveInfo(Path.GetPathRoot(Path.GetFullPath(Folder))!);
        if (drive.AvailableFreeSpace < bytes.Length)
            throw new IOException($"Free at least {Math.Ceiling(bytes.Length / 1048576d):N0} MB on {drive.Name} and retry.");
        var path = Path.Combine(Folder, name);
        var temp = path + "." + Guid.NewGuid().ToString("N") + ".tmp";
        try
        {
            File.WriteAllBytes(temp, bytes);
            token.ThrowIfCancellationRequested();
            if (Setup.Hash(temp) != Convert.ToHexString(SHA256.HashData(bytes)))
                throw new IOException("The prepared data failed verification. Check your drive and retry.");
            token.ThrowIfCancellationRequested();
            File.Move(temp, path, true);
        }
        finally { File.Delete(temp); }
    }
}
