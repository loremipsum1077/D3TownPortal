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
}
