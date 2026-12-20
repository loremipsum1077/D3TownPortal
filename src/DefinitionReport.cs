using System.Text.Json;

namespace TownPortal;

public record DefinitionIssue(string Record, string Owner, bool Custom, string Status,
    string Dependency, string Reason)
{
    public string Source => Custom ? $"Pack {Owner}" : "Console data";

    static string Label(string key)
    {
        var parts = key.Split('/');
        if (parts.Length == 2 && parts[0].StartsWith("sno.") && int.TryParse(parts[0][4..], out int group))
            return $"{ConsoleIndex.Category(group)} {parts[1]}";
        return key.StartsWith("gbid/") ? "Item " + key[5..] : key;
    }

    public string Title => $"{Label(Record)}  ·  {Source}";
    public string Advice => Status switch
    {
        "invalid" or "unreadable" when Custom =>
            $"Check the file or value for {Record} in {Owner}. Disable the pack or move another provider above it.",
        "invalid" or "unreadable" =>
            $"Check that {Record} is readable and matches your export. Select a working folder or supply a replacement pack.",
        _ => Reason switch
        {
            "item" => $"{Label(Dependency)} needs a unique ID. Check for missing or duplicate items in the enabled tables.",
            "unsupported" => $"{Label(Dependency)} is present in a format Sanctuary cannot read yet. A typed pack can replace it.",
            "unresolved" => $"{Label(Dependency)} also needs another record. Check its references for missing links or a loop.",
            "inactive" => $"{Label(Dependency)} has no active entries. Choose a replacement with active rows.",
            "invalid" or "unreadable" => $"{Label(Dependency)} could not be read. Check its source or replace it with a pack.",
            _ => $"Needs {Label(Dependency)}. Add a loose export or enable a pack that supplies {Dependency}."
        }
    };
}

public record DefinitionReport(int Indexed, int Missing, int Loose, int Custom, int Checked,
    int Available, int Parsed, int Usable, int Invalid, int Blocked, int Unsupported, int Inactive,
    DefinitionIssue[] Issues)
{
    public int Problems => Invalid + Blocked;
    public string Summary => Problems > 0
        ? Problems == 1 ? "1 record needs attention" : $"{Problems:N0} records need attention"
        : Checked == 0 ? "No records to check"
        : Usable == 0 ? "No usable definitions yet"
        : $"{Usable:N0} of {Checked:N0} records usable";

    public static DefinitionReport Read(JsonElement root)
    {
        int Count(string name)
        {
            int n = root.GetProperty(name).GetInt32();
            return n >= 0 ? n : throw new JsonException();
        }
        var issues = root.TryGetProperty("issues", out var list)
            ? list.EnumerateArray().Take(12).Select(i => new DefinitionIssue(
                i.GetProperty("record").GetString() ?? "", i.GetProperty("owner").GetString() ?? "",
                i.GetProperty("custom").GetBoolean(), i.GetProperty("status").GetString() ?? "",
                i.GetProperty("dependency").GetString() ?? "", i.GetProperty("reason").GetString() ?? "")).ToArray()
            : [];
        var report = new DefinitionReport(Count("indexed"), Count("missing"), Count("loose"), Count("custom"),
            Count("checked"), Count("available"), Count("parsed"), Count("usable"), Count("invalid"),
            Count("blocked"), Count("unsupported"), Count("inactive"), issues);
        if (report.Checked != (long)report.Loose + report.Custom || report.Available > report.Checked ||
            report.Parsed > report.Available || report.Missing > report.Indexed ||
            report.Parsed != (long)report.Usable + report.Blocked + report.Inactive ||
            report.Checked != (long)report.Parsed + report.Invalid + report.Unsupported)
            throw new JsonException();
        return report;
    }
}
