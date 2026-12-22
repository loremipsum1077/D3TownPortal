using System.Net.NetworkInformation;
using System.Net.Sockets;
using System.Text.Json;

namespace TownPortal;

// The launcher side of `d3sanctuary play`, `heroes` and the run logs. Kept free
// of UI so the checks can test it.
public static class PlayRun
{
    public const string ConfigFile = "play.json";

    public sealed record Config(string Checkout, string Client, string GameData, string Decomp);

    // Who plays: only this PC, friends who join this PC, or this PC joining a friend.
    public enum Mode { Alone, Host, Join }

    // A private IPv4 address that friends may use: a home network (10/8,
    // 172.16/12, 192.168/16) or a private overlay such as Tailscale (100.64/10).
    // The same rule as d3sanctuary's, which checks it again.
    public static bool PrivateAddress(string text)
    {
        var parts = text.Split('.');
        if (parts.Length != 4) return false;
        var bytes = new int[4];
        for (var i = 0; i < 4; i++)
        {
            var part = parts[i];
            if (part.Length is 0 or > 3 || part.Any(c => c is < '0' or > '9') || (part.Length > 1 && part[0] == '0'))
                return false;
            bytes[i] = int.Parse(part);
            if (bytes[i] > 255) return false;
        }
        return bytes[0] == 10 || (bytes[0] == 172 && bytes[1] is >= 16 and <= 31) || (bytes[0] == 192 && bytes[1] == 168)
            || (bytes[0] == 100 && bytes[1] is >= 64 and <= 127);
    }

    // This PC's private addresses, each with the name of its network adapter.
    public static (string Address, string Adapter)[] LocalAddresses()
    {
        try
        {
            return NetworkInterface.GetAllNetworkInterfaces()
                .Where(n => n.OperationalStatus == OperationalStatus.Up && n.NetworkInterfaceType != NetworkInterfaceType.Loopback)
                .SelectMany(n => n.GetIPProperties().UnicastAddresses
                    .Where(a => a.Address.AddressFamily == AddressFamily.InterNetwork)
                    .Select(a => (a.Address.ToString(), n.Name)))
                .Where(a => PrivateAddress(a.Item1))
                .Distinct().ToArray();
        }
        catch (NetworkInformationException) { return []; }
    }

    // The arguments of `d3sanctuary play` for a mode.
    public static string[] PlayArgs(string instance, Mode mode, string address)
    {
        var args = new List<string> { "play", "--data-dir", instance, "--json" };
        if (mode != Mode.Alone)
        {
            if (!PrivateAddress(address))
                throw new InvalidDataException(mode == Mode.Host ? "Choose one of this PC's private network addresses."
                    : "Enter the host's private network address, such as 192.168.1.20 or 100.101.102.103.");
            args.AddRange([mode == Mode.Host ? "--host" : "--join", address]);
        }
        return [.. args];
    }

    public sealed record Event(string Kind, string Id, string Text, string? Code = null, bool Ok = false,
        string? Service = null, string? Name = null)
    {
        public bool Terminal => Code != null;
    }

    public sealed record Hero(long Id, string Name, string Class, long Level, bool Hardcore, bool Seasonal,
        DateTimeOffset? LastPlayed);

    public sealed record Account(long Id, string Name, Hero[] Heroes, bool HasPassword = false);

    // One of the game's own season and event settings that d3sanctuary allows.
    public sealed record Setting(string Id, string Group, string Kind, int Value, int Default, int Low, int High, string Label);

    // The unmodified client inside the PC client folder that Setup checked.
    public static string ClientExe(string pc) => Path.Combine(pc, "x64", "Diablo III64.exe");

    public static Config? ReadConfig(string instance)
    {
        try
        {
            using var doc = JsonDocument.Parse(File.ReadAllBytes(Path.Combine(instance, ConfigFile)));
            var root = doc.RootElement;
            if (root.GetProperty("Schema").GetInt32() != 1) return null;
            string Get(string key) => root.TryGetProperty(key, out var value) ? value.GetString() ?? "" : "";
            return new(Get("Checkout"), Get("Client"), Get("GameData"), Get("Decomp"));
        }
        catch (Exception e) when (e is IOException or JsonException or InvalidOperationException or KeyNotFoundException
            or UnauthorizedAccessException) { return null; }
    }

    // Writes play.json. Keeps any keys a developer added by hand, such as Python.
    // Joining a friend runs only the client, so the game data and Decomp may be empty.
    public static void WriteConfig(string instance, Config config, bool joining = false)
    {
        foreach (var (label, path, optional) in new[] { ("D3Sanctuary", config.Checkout, false), ("PC client", config.Client, false),
                     ("Switch game data", config.GameData, joining), ("NSDiablo3Decomp checkout", config.Decomp, joining) })
            if (path == "" ? !optional : !Path.IsPathFullyQualified(path))
                throw new InvalidDataException($"Choose the {label} folder first.");
        var values = new Dictionary<string, object>();
        var file = Path.Combine(instance, ConfigFile);
        try
        {
            using var doc = JsonDocument.Parse(File.ReadAllBytes(file));
            foreach (var property in doc.RootElement.EnumerateObject())
                if (property.Value.ValueKind == JsonValueKind.String) values[property.Name] = property.Value.GetString()!;
        }
        catch (Exception e) when (e is IOException or JsonException or InvalidOperationException) { }
        values["Schema"] = 1;
        values["Checkout"] = Slashes(config.Checkout);
        values["Client"] = Slashes(config.Client);
        if (config.GameData != "") values["GameData"] = Slashes(config.GameData);
        if (config.Decomp != "") values["Decomp"] = Slashes(config.Decomp);
        Directory.CreateDirectory(instance);
        var temp = file + "." + Guid.NewGuid().ToString("N") + ".tmp";
        try
        {
            File.WriteAllBytes(temp, JsonSerializer.SerializeToUtf8Bytes(values, new JsonSerializerOptions { WriteIndented = true }));
            File.Move(temp, file, true);
        }
        finally { File.Delete(temp); }
    }

    // The script that builds the game server from the player's own checkout. It
    // runs in a console window that stays open, so its result can be read.
    public static string BuildScript(string checkout) => Path.Combine(checkout, "Build-GameServer.cmd");

    public static string BuildArguments(string checkout, string decomp)
    {
        foreach (var path in new[] { checkout, decomp })
            if (!Path.IsPathFullyQualified(path) || path.Contains('"') || path.Contains('%'))
                throw new InvalidDataException("Choose the D3Sanctuary and NSDiablo3Decomp folders first.");
        return $"/d /k \"\"{BuildScript(checkout)}\" -Decomp \"{decomp.TrimEnd('\\', '/')}\"\"";
    }

    static string Slashes(string path) => path.Replace('\\', '/');

    public static Event Parse(string line)
    {
        try
        {
            using var doc = JsonDocument.Parse(line);
            var root = doc.RootElement;
            if (root.GetProperty("schema").GetInt32() != 1 || root.GetProperty("command").GetString() != "play")
                throw new JsonException();
            string? Text(string key) => root.TryGetProperty(key, out var value) && value.ValueKind == JsonValueKind.String
                ? value.GetString() : null;
            if (root.TryGetProperty("code", out var code))
                return new("terminal", "", "", code.GetString() ?? "", root.GetProperty("ok").GetBoolean(), Text("service"));
            return new(Text("event") ?? throw new JsonException(), Text("id") ?? "", Text("text") ?? "", Name: Text("name"));
        }
        catch (Exception e) when (e is JsonException or InvalidOperationException or KeyNotFoundException or FormatException)
        {
            throw new InvalidDataException("Incompatible response. Choose a D3Sanctuary build with play support.");
        }
    }

    public static string Program(string id) => id switch
    {
        "login" => "login server", "tls" => "TLS front", "game" => "game server", "gateway" => "PC gateway",
        "client" => "game", "tables" => "message tables", _ => id
    };

    // What a terminal code means, in words for the person.
    public static string Explain(string code, string? service) => code switch
    {
        "stopped" => "Stopped.",
        "play_unconfigured" or "play_config_invalid" => "Play setup is incomplete. Check the folders below and start again.",
        "client_missing" => "The PC client was not found. Check the PC client in Data Sources.",
        "client_unsupported" => "This PC client build is not supported. Play needs Windows build 2.8.0.99920.",
        "game_data_missing" => "The Switch game data folder was not found. Check it in Data Sources.",
        "decomp_missing" => "The NSDiablo3Decomp checkout was not found. Check the folder below.",
        "program_missing" => $"A program is missing: {service ?? "unknown"}. Choose Build game server below, or choose the right D3Sanctuary folder.",
        "game_server_outdated" => "The game server is older than the D3Sanctuary folder. Choose Build game server below, then Play again.",
        "tables_failed" => "Making the message tables failed. Open Logs for details.",
        "port_in_use" => $"Another program uses the {Program(service ?? "")} port. Close it and start again.",
        "service_failed" => $"The {Program(service ?? "")} stopped unexpectedly. Open Logs for details.",
        "service_timeout" => $"The {Program(service ?? "")} did not answer in time. Open Logs for details.",
        "client_failed" => "The game could not be started. Open Logs for details.",
        "already_running" => "Sanctuary is already running in this workspace.",
        "busy" => "Another operation is in progress. Wait a moment and retry.",
        "setup_required" => "Finish setup for this workspace first.",
        "invalid_arguments" => "This D3Sanctuary build cannot play this way. Upgrade the server first.",
        "settings_invalid" => "The seasons and events file is damaged. Open Seasons & events and save again.",
        "host_unavailable" => "That address does not belong to this PC any more. Choose another one and start again.",
        _ => $"Sanctuary reported {code}. Open Logs for details."
    };

    public static Account[] ParseHeroes(string output)
    {
        try
        {
            using var doc = JsonDocument.Parse(output);
            var root = doc.RootElement;
            if (root.GetProperty("schema").GetInt32() != 1 || root.GetProperty("command").GetString() != "heroes")
                throw new JsonException();
            if (root.GetProperty("code").GetString() == "invalid_arguments")
                throw new NotSupportedException("This D3Sanctuary build cannot list heroes. Upgrade the server first.");
            if (!root.GetProperty("ok").GetBoolean())
                throw new InvalidDataException(Explain(root.GetProperty("code").GetString() ?? "", null));
            return root.GetProperty("accounts").EnumerateArray().Select(account => new Account(
                account.GetProperty("id").GetInt64(), account.GetProperty("name").GetString() ?? "",
                HasPassword: account.TryGetProperty("hasPassword", out var locked) && locked.ValueKind == JsonValueKind.True,
                Heroes: account.GetProperty("heroes").EnumerateArray().Select(hero => new Hero(
                    hero.GetProperty("id").GetInt64(), hero.GetProperty("name").GetString() ?? "",
                    hero.GetProperty("class").GetString() ?? "", hero.GetProperty("level").GetInt64(),
                    hero.GetProperty("hardcore").GetBoolean(), hero.GetProperty("seasonal").GetBoolean(),
                    hero.GetProperty("lastPlayed").ValueKind == JsonValueKind.Number
                        ? DateTimeOffset.FromUnixTimeSeconds(hero.GetProperty("lastPlayed").GetInt64()) : null)).ToArray()))
                .ToArray();
        }
        catch (Exception e) when (e is JsonException or InvalidOperationException or KeyNotFoundException or FormatException)
        {
            throw new InvalidDataException("Incompatible response. Choose a D3Sanctuary build that can list heroes.");
        }
    }

    // The result of `d3sanctuary account ...`: the code on success, or an
    // exception with words for the person.
    public static string ParseAccountChange(string output)
    {
        string code;
        bool ok;
        try
        {
            using var doc = JsonDocument.Parse(output);
            var root = doc.RootElement;
            if (root.GetProperty("schema").GetInt32() != 1 || root.GetProperty("command").GetString() != "account")
                throw new JsonException();
            code = root.GetProperty("code").GetString() ?? "";
            ok = root.GetProperty("ok").GetBoolean();
        }
        catch (Exception e) when (e is JsonException or InvalidOperationException or KeyNotFoundException or FormatException)
        {
            throw new InvalidDataException("Incompatible response. Choose a D3Sanctuary build that can change accounts.");
        }
        if (ok && code is "account_created" or "password_set" or "password_removed" or "account_renamed" or "account_deleted")
            return code;
        throw new InvalidDataException(code switch
        {
            "invalid_name" => "Use 1 to 32 characters for the name, with no spaces at the start or end.",
            "invalid_password" => "Use 4 to 128 characters for the password.",
            "account_exists" => "An account with that name already exists.",
            "account_missing" => "That account no longer exists. Refresh the page.",
            "saves_in_use" => "Stop play before you delete an account.",
            "setup_required" => "Finish setup for this workspace first.",
            "invalid_arguments" => "This D3Sanctuary build cannot change accounts. Upgrade the server first.",
            _ => $"Sanctuary reported {code}. Check the installation and retry."
        });
    }

    // The reply of `d3sanctuary settings`: every allowed setting with its value.
    public static Setting[] ParseSettings(string output)
    {
        string code;
        try
        {
            using var doc = JsonDocument.Parse(output);
            var root = doc.RootElement;
            if (root.GetProperty("schema").GetInt32() != 1 || root.GetProperty("command").GetString() != "settings")
                throw new JsonException();
            code = root.GetProperty("code").GetString() ?? "";
            if (root.GetProperty("ok").GetBoolean())
                return root.GetProperty("settings").EnumerateArray().Select(s => new Setting(
                    s.GetProperty("id").GetString() ?? "", s.GetProperty("group").GetString() ?? "",
                    s.GetProperty("kind").GetString() ?? "", s.GetProperty("value").GetInt32(),
                    s.GetProperty("default").GetInt32(), s.GetProperty("low").GetInt32(),
                    s.GetProperty("high").GetInt32(), s.GetProperty("label").GetString() ?? "")).ToArray();
        }
        catch (Exception e) when (e is JsonException or InvalidOperationException or KeyNotFoundException or FormatException)
        {
            throw new InvalidDataException("Incompatible response. Choose a D3Sanctuary build that has seasons and events.");
        }
        throw new InvalidDataException(code switch
        {
            "invalid_arguments" => "This D3Sanctuary build has no seasons and events yet. Upgrade the server first.",
            "unknown_setting" or "invalid_setting_value" => "Sanctuary refused a value. Refresh the page and try again.",
            "settings_invalid" => "The seasons and events file is damaged. Use Reset all to start again.",
            "setup_required" => "Finish setup for this workspace first.",
            _ => $"Sanctuary reported {code}. Check the installation and retry."
        });
    }

    public static string ClassLabel(string name) => name switch
    {
        "DemonHunter" => "Demon Hunter", "WitchDoctor" => "Witch Doctor", _ => name
    };

    // Run folders below logs, newest first. Their names are UTC times.
    public static string[] Runs(string instance)
    {
        var logs = Path.Combine(instance, "logs");
        if (!Directory.Exists(logs)) return [];
        return Directory.EnumerateDirectories(logs).Select(Path.GetFileName).OfType<string>()
            .Where(name => System.Text.RegularExpressions.Regex.IsMatch(name, @"^\d{8}-\d{6}(-\d+)?$"))
            .OrderDescending(StringComparer.Ordinal).ToArray();
    }

    public static string RunLabel(string run) =>
        DateTime.TryParseExact(run[..15], "yyyyMMdd-HHmmss", null,
            System.Globalization.DateTimeStyles.AssumeUniversal, out var time) ? time.ToLocalTime().ToString("g") : run;

    // The end of a log, read with sharing so a running program can keep writing.
    public static string Tail(string file, int lines = 400, int bytes = 256 * 1024)
    {
        using var stream = new FileStream(file, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
        if (stream.Length > bytes) stream.Seek(-bytes, SeekOrigin.End);
        using var reader = new StreamReader(stream);
        var text = reader.ReadToEnd().Replace("\r\n", "\n").Split('\n');
        return string.Join(Environment.NewLine, text.Skip(Math.Max(0, text.Length - lines)));
    }
}
