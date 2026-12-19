using System.Diagnostics;
using System.Text.Json;

namespace TownPortal;

public static class Processes
{
    public static Process Start(string exe, IEnumerable<string> args)
    {
        var start = new ProcessStartInfo(exe)
        {
            CreateNoWindow = true, UseShellExecute = false, RedirectStandardOutput = true,
            RedirectStandardError = true, WorkingDirectory = Path.GetDirectoryName(exe)!
        };
        foreach (var arg in args) start.ArgumentList.Add(arg);
        return Process.Start(start) ?? throw new IOException("Could not start the selected tool.");
    }

    static async Task<(int Exit, string Output, string Error)> Run(
        string exe, string[] args, int seconds, CancellationToken token)
    {
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(token);
        timeout.CancelAfter(TimeSpan.FromSeconds(seconds));
        using var child = Start(exe, args);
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

    public record Reply(string Code, string Version);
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
            if (!root.GetProperty("ok").GetBoolean())
            {
                if (command == "doctor" && code == "setup_required" && exit == 3) return new(code, version);
                throw new IOException(code switch
                {
                    "busy" or "already_running" => "Another operation is in progress. Wait a moment and retry.",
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
            return new(code!, version);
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
            throw new InvalidDataException("This server lacks the data provider. Install the included build into a new Custom folder.");
        int Count(string field) => root.GetProperty(field).GetInt32();
        if (result.Exit != 0 || !root.GetProperty("ok").GetBoolean())
            throw new InvalidDataException(root.GetProperty("code").GetString() switch
            {
                "indexed_only" => "This ID is indexed but has no loose file or enabled pack.",
                "record_missing" => "No record with this key. Check the spelling and enabled packs.",
                "record_unreadable" => "The selected file could not be loaded. Check the original file and prepare the data again.",
                "invalid_arguments" => "Enter a key such as sno.25/10 or behavior/patrol.",
                _ => "Recheck the workspace and prepare the data again."
            });
        if (key == "")
            return $"{Count("custom"):N0} custom  ·  {Count("loose"):N0} loose  ·  {Count("missing"):N0} indexed without files";
        var provider = root.GetProperty("state").GetString() switch
        {
            "loose" => "Loose file", "pack_json" => "Pack value", "pack_file" => "Pack file",
            _ => throw new InvalidDataException("Unknown provider response.")
        };
        return $"{provider}  ·  Bytes loaded {Count("bytes"):N0}  ·  Sources {Count("providers")}";
    }
}
