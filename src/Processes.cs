using System.Diagnostics;
using System.Text.Json;

namespace TownPortal;

public sealed class ServerFailure(Cause cause, string message) : IOException(message)
{
    public Cause Reason => cause;
}

public static class Processes
{
    public static Process Start(string exe, IEnumerable<string> args, bool input = false)
    {
        var start = new ProcessStartInfo(exe)
        {
            CreateNoWindow = true, UseShellExecute = false, RedirectStandardOutput = true,
            RedirectStandardError = true, RedirectStandardInput = input, WorkingDirectory = Path.GetDirectoryName(exe)!
        };
        foreach (var arg in args) start.ArgumentList.Add(arg);
        return Process.Start(start) ?? throw new IOException("Could not start the selected tool.");
    }

    static async Task<(int Exit, string Output, string Error)> Run(
        string exe, string[] args, int seconds, CancellationToken token, string? input = null)
    {
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(token);
        timeout.CancelAfter(TimeSpan.FromSeconds(seconds));
        using var child = Start(exe, args, input != null);
        if (input != null)
        {
            // Secrets go over standard input, never the command line.
            await child.StandardInput.WriteLineAsync(input);
            child.StandardInput.Close();
        }
        var output = child.StandardOutput.ReadToEndAsync();
        var errors = child.StandardError.ReadToEndAsync();
        try { await child.WaitForExitAsync(timeout.Token); }
        catch (OperationCanceledException)
        {
            if (!child.HasExited) child.Kill(true);
            await child.WaitForExitAsync();
            token.ThrowIfCancellationRequested();
            throw new TimeoutException("The operation took too long. Check the selected program and retry.");
        }
        return (child.ExitCode, await output, await errors);
    }

    public static async Task Build(string cmake, string[] args, string home, CancellationToken token)
    {
        var result = await Run(cmake, args, 900, token);
        if (result.Exit != 0)
        {
            File.WriteAllText(Path.Combine(home, "build.log"), result.Output + result.Error);
            throw new IOException("Build failed. Check Visual Studio C++ tools and see build.log in the local settings folder.");
        }
    }

    public record Reply(string Code, string Version, string? Sources = null, bool NativeData = false);
    public static Reply Decode(string output, string command, int exit)
    {
        try
        {
            using var doc = JsonDocument.Parse(output);
            var root = doc.RootElement;
            var code = root.GetProperty("code").GetString();
            var version = root.GetProperty("version").GetString();
            if (root.GetProperty("schema").GetInt32() != 1 || root.GetProperty("command").GetString() != command
                || root.GetProperty("playable").GetBoolean() || string.IsNullOrWhiteSpace(version))
                throw new JsonException();
            bool nativeData = root.TryGetProperty("nativeData", out var native) && native.ValueKind == JsonValueKind.True;
            if (!root.GetProperty("ok").GetBoolean())
            {
                if (command == "doctor" && code == "setup_required" && exit == 3) return new(code, version, NativeData: nativeData);
                throw new ServerFailure(code switch
                {
                    "busy" or "already_running" => Cause.Busy,
                    "data_setup_failed" => Cause.SourceLoad,
                    "storage_error" => Cause.Storage,
                    _ => Cause.None
                }, code switch
                {
                    "busy" or "already_running" => "Another operation is in progress. Wait a moment and retry.",
                    "data_setup_failed" => "Sanctuary could not load saved sources. Check the game folder and enabled packs.",
                    "storage_error" => "Check your local storage permissions and free space.",
                    _ => $"Sanctuary reported {code}. Check the installation and retry."
                });
            }
            if (exit != 0 || !(command switch
            {
                "doctor" or "status" => code is "running" or "stopped",
                "setup" => code == "configured",
                "simulate" => code == "simulation_complete" && root.GetProperty("ticks").GetInt32() == 120,
                "start" => code is "started" or "stopped",
                "stop" => code == "stopped",
                _ => false
            })) throw new JsonException();
            string? sources = null;
            if (command == "start" && code == "started" && root.TryGetProperty("custom", out var custom))
                sources = $"Loaded at startup  ·  {custom.GetInt32():N0} custom  ·  {root.GetProperty("loose").GetInt32():N0} loose  ·  Missing IDs {root.GetProperty("missing").GetInt32():N0}";
            return new(code!, version, sources, nativeData);
        }
        catch (Exception e) when (e is JsonException or InvalidOperationException or KeyNotFoundException or FormatException)
        {
            throw new InvalidDataException("Incompatible response. Choose a D3Sanctuary management v1 build.");
        }
    }

    public static async Task<Reply> Cli(string path, string instance, string command, CancellationToken token, bool walk = false)
    {
        string[] args = command == "simulate"
            ? walk ? ["simulate", "--walk", "--json"] : ["simulate", "--json"]
            : [command, "--data-dir", instance, "--json"];
        var result = await Run(path, args, 15, token);
        return Decode(result.Output, command, result.Exit);
    }

    // Play waits up to a minute for the client to close and the game server to save.
    public static async Task<Reply> StopPlay(string path, string instance, CancellationToken token)
    {
        var result = await Run(path, ["stop", "--data-dir", instance, "--json"], 90, token);
        return Decode(result.Output, "stop", result.Exit);
    }

    public static async Task<PlayRun.Account[]> Heroes(string path, string instance, CancellationToken token)
    {
        var result = await Run(path, ["heroes", "--data-dir", instance, "--json"], 30, token);
        return PlayRun.ParseHeroes(result.Output);
    }

    // Creates, renames or deletes an account or changes its password. A password
    // is passed over standard input; an empty one with "password" removes it.
    public static async Task<string> Account(string path, string instance, string action, string name,
        CancellationToken token, string? newName = null, string? password = null)
    {
        var args = new List<string> { "account", action, "--name", name, "--data-dir", instance, "--json" };
        if (newName != null) args.AddRange(["--new-name", newName]);
        // "password" always reads a line; an empty line removes the password.
        if (action == "password") password ??= "";
        if (action == "password" || !string.IsNullOrEmpty(password)) args.Add("--password-stdin");
        else password = null;
        var result = await Run(path, [.. args], 60, token, password);
        return PlayRun.ParseAccountChange(result.Output);
    }

    // Lists the season and event settings, after saving any changes first.
    // Each change is "id=value"; "reset" clears every setting back to the game's default.
    public static async Task<PlayRun.Setting[]> Settings(string path, string instance, CancellationToken token,
        IEnumerable<string>? changes = null, bool reset = false)
    {
        var args = new List<string> { "settings", "--data-dir", instance, "--json" };
        if (reset) args.AddRange(["--reset", "all"]);
        foreach (var change in changes ?? []) args.AddRange(["--set", change]);
        var result = await Run(path, [.. args], 30, token);
        return PlayRun.ParseSettings(result.Output);
    }

    // Returns the zip's file name below bugreports.
    public static async Task<string> BugReport(string path, string instance, CancellationToken token)
    {
        var result = await Run(path, ["bugreport", "--data-dir", instance, "--json"], 120, token);
        try
        {
            using var doc = JsonDocument.Parse(result.Output);
            var root = doc.RootElement;
            if (root.GetProperty("schema").GetInt32() != 1 || root.GetProperty("command").GetString() != "bugreport")
                throw new JsonException();
            var code = root.GetProperty("code").GetString() ?? "";
            if (result.Exit != 0 || code != "report_written")
                throw new InvalidDataException(PlayRun.Explain(code, null));
            var name = root.GetProperty("report").GetString() ?? "";
            if (name == "" || name != Path.GetFileName(name)) throw new JsonException();
            return name;
        }
        catch (Exception e) when (e is JsonException or InvalidOperationException or KeyNotFoundException)
        {
            throw new InvalidDataException("This D3Sanctuary build cannot write bug reports. Upgrade the server first.");
        }
    }

    // Avoid opening large exports (including media) every time Home is shown.
    public static async Task<DefinitionReport?> Validate(string exe, string folder, bool full, CancellationToken token)
    {
        async Task<JsonElement> Query(bool audit)
        {
            string[] args = audit ? ["data", "--data-dir", folder, "--validate", "--json"]
                                  : ["data", "--data-dir", folder, "--json"];
            var result = await Run(exe, args, audit ? 600 : 60, token);
            using var doc = JsonDocument.Parse(result.Output);
            var root = doc.RootElement;
            if (root.GetProperty("schema").GetInt32() != 1 || root.GetProperty("command").GetString() != "data")
                throw new JsonException();
            string? code = root.GetProperty("code").GetString();
            if (code == "invalid_arguments" || (audit && code == "data_ready" && !root.TryGetProperty("blocked", out _)))
                throw new NotSupportedException("This server lacks detailed validation. Choose Upgrade server on Home if offered, or select a compatible build in Setup.");
            if (result.Exit != 0 || code != "data_ready" || !root.GetProperty("ok").GetBoolean())
                throw new InvalidDataException("Sanctuary could not open the saved selection. Check your folders and enabled packs, then save again.");
            return root.Clone();
        }
        if (!full)
        {
            var catalog = await Query(false);
            if ((long)catalog.GetProperty("loose").GetInt32() + catalog.GetProperty("custom").GetInt32() > 2048)
                return null;
        }
        token.ThrowIfCancellationRequested();
        return DefinitionReport.Read(await Query(true));
    }

    public static async Task<string> CheckData(string exe, string folder, string key, CancellationToken token)
    {
        if (key != "" && (!key.Contains('/') || key.Length > 512))
            throw new InvalidDataException("Enter a key such as sno.25/10 or behavior/patrol.");
        string[] args = key == "" ? ["data", "--data-dir", folder, "--json"]
            : ["data", "--data-dir", folder, "--record", key, "--json"];
        var result = await Run(exe, args, 30, token);
        using var doc = JsonDocument.Parse(result.Output);
        var root = doc.RootElement;
        if (root.GetProperty("schema").GetInt32() != 1 || root.GetProperty("command").GetString() != "data"
            || root.GetProperty("code").GetString() == "invalid_arguments")
            throw new InvalidDataException("This server lacks the data provider. Upgrade from Home or select a compatible build in Setup.");
        int Count(string field) => root.GetProperty(field).GetInt32();
        if (result.Exit != 0 || !root.GetProperty("ok").GetBoolean())
            throw new InvalidDataException(root.GetProperty("code").GetString() switch
            {
                "indexed_only" => "This ID is indexed but has no loose file or enabled pack.",
                "record_missing" => "No record with this key. Check the spelling and enabled packs.",
                "record_unreadable" => "The selected file could not be loaded. Check the original file and prepare the data again.",
                "invalid_arguments" => "Enter a key such as sno.25/10 or behavior/patrol.",
                _ => "Check the server installation and the saved sources."
            });
        if (key == "")
            return $"{Count("custom"):N0} custom  ·  {Count("loose"):N0} loose  ·  {Count("missing"):N0} indexed without files";
        var provider = root.GetProperty("state").GetString() switch
        {
            "loose" => "Loose file", "pack_json" => "Pack value", "pack_file" => "Pack file",
            _ => throw new InvalidDataException("Unknown provider response.")
        };
        var detail = $"{provider}  ·  Bytes loaded {Count("bytes"):N0}  ·  Sources {Count("providers")}";
        if (!root.TryGetProperty("definitionStatus", out var status)) return detail;
        var diagnosis = status.GetString() switch
        {
            "usable" => $"Usable {root.GetProperty("definition").GetString()} definition",
            "unresolved" => $"{Count("unresolved"):N0} unresolved references",
            "inactive" => "No active entries",
            "invalid" => "Invalid definition. Replace the file or correct the pack.",
            _ => "Raw data only. Sanctuary has no decoder for this format."
        };
        if (Count("rows") > 0) diagnosis += $"  ·  {Count("rows"):N0} rows";
        return detail + "\n" + diagnosis;
    }
}
