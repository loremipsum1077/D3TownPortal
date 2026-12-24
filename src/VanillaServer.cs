using System.Diagnostics;
using System.IO.Compression;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace TownPortal;

// Everything for the original Diablo III, 1.0.8: checks the player's two games,
// builds the server from them, keeps the heroes and starts the game. All that is
// made from the games stays in TownPortal's own folder. Both games are only read.
public sealed class VanillaServer(string home)
{
    // Translates the PS3 program. MIT license. The digest covers every file's name and contents.
    const string LifterCommit = "e85647a33ce5f9391788f0e3f52ab395a7fe6a89";
    const string LifterDigest = "d22250876b1a7b3bbcaea5cf99055e9e7496606e41753299cff621ca60febb1f";
    const string Pypi = "https://files.pythonhosted.org/packages/";

    static readonly GameServer.Download Python = new("python-3.12.10",
        "https://api.nuget.org/v3-flatcontainer/python/3.12.10/python.3.12.10.nupkg",
        "0EB85C2DFCCCCF1B17352DE4C397F69194035B7D37149EACC16F1147D93DE3B8");
    // Python packages that read the two programs.
    static readonly GameServer.Download[] Packages =
    [
        new("unicorn", Pypi + "70/3d/de7be9bd1addabe6d8a1369381f8a080400c349850e978689c5e18287957/unicorn-2.1.4-cp37-abi3-win_amd64.whl",
            "d7107500c64ce5c168fbff6bef9485b5db1350050036f4cea568650cf8bdbdf5"),
        new("pefile", Pypi + "54/16/12b82f791c7f50ddec566873d5bdd245baa1491bac11d15ffb98aecc8f8b/pefile-2024.8.26-py3-none-any.whl",
            "76f8b485dcd3b1bb8166f1128d395fa3d87af26360c2358fb75b80019b957c6f"),
        new("elftools", Pypi + "46/2a/f9697576603dae937727827505a6126a066affb227034e77e6f9068910da/pyelftools-0.33-py3-none-any.whl",
            "f215ad5f47d3f1373a21496a6c9e0707c622840d0622f23ff7ce08678b020036")
    ];

    const string GameExe = "Diablo III.exe";
    const string PcHash = "F2C792C80A9C8504FD177CCB8C6B6F5FAC24591F7C61E1254C4C50A6E7FBDFEB";
    const string Ps3Hash = "F596C53DEEEAF0F2D41517B7E9D29A8755A326566B18E05CB4C39794450A42E7";
    static readonly (string File, int Offset, byte Original, byte Patched) PcPatch = (GameExe, 0x7486A0, 0x55, 0xC3);
    static readonly string[] PcFiles = ["CoreData.mpq", "ClientData.mpq", "Texture.mpq", "Sound.mpq"];
    static readonly string[] Archives = ["Common.cpk", "CacheCommon.cpk", "enGB_CacheCommon.cpk",
        "CacheAct1.cpk", "CacheAct2.cpk", "CacheAct3.cpk", "CacheAct4.cpk"];
    const long FreeSpace = 13L << 30;

    // The server's own source: Sanctuary's "original" folder, inside the bundled server files.
    const string Prefix = "original/";
    static readonly Lazy<string> Source = new(() =>
    {
        using var zip = Payload();
        return GameServer.Digest(zip, name => name.StartsWith(Prefix, StringComparison.Ordinal));
    });

    static ZipArchive Payload() => new(typeof(VanillaServer).Assembly.GetManifestResourceStream("ServerFiles")
        ?? throw new InvalidDataException("This developer build has no server files. Use the packaged app."));

    public string Root => Path.Combine(home, "original-game");
    public string Files => Path.Combine(Root, "game");
    public string BuildLog => Path.Combine(Root, "build.log");
    public string Sessions => Path.Combine(Files, "sessions");
    string Tools => Path.Combine(Root, "tools");
    string PythonExe => Path.Combine(Tools, Python.Name, "tools", "python.exe");
    string PackageFolder => Path.Combine(Tools, "packages");
    string Lifter => Path.Combine(Tools, "ps3recomp");
    string Checkout => Path.Combine(Root, "source");
    string Scripts => Path.Combine(Checkout, "original", "research", "play");
    string SettingsFile => Path.Combine(Files, "settings.json");
    string BuiltFile => Path.Combine(Root, "built.json");

    // --- The two games ---

    // One line for the PC game in this folder. The message of the exception says what to do.
    public static string CheckPc(string folder)
    {
        var exe = Path.Combine(folder, GameExe);
        if (!File.Exists(exe))
            throw new InvalidDataException($"There is no \"{GameExe}\" in this folder. Choose the folder of the original PC game, version 1.0.8.");
        var mpqs = Path.Combine(folder, "Data_D3", "PC", "MPQs");
        var missing = PcFiles.Where(name => !File.Exists(Path.Combine(mpqs, name)))
            .Concat(File.Exists(Path.Combine(folder, "Bnet", "battle.net.dll")) ? [] : ["battle.net.dll"]).ToArray();
        if (HashOf(exe, PcPatch) != PcHash)
            throw new InvalidDataException("This PC game has another version. The original Diablo III needs exactly 1.0.8.16603.");
        if (missing.Length > 0) throw new InvalidDataException("This PC game is not complete. Missing: " + string.Join(", ", missing));
        return "PC game 1.0.8.16603";
    }

    // The folder may be PS3_GAME, or the one that holds it.
    public static string CheckPs3(string folder)
    {
        var game = Ps3Game(folder) ?? throw new InvalidDataException(
            "There is no PS3 game in this folder. Choose the folder that has PS3_GAME in it.");
        var archives = Path.Combine(game, "USRDIR", "CPKs");
        var missing = Archives.Where(name => !File.Exists(Path.Combine(archives, name))).ToArray();
        if (missing.Length > 0) throw new InvalidDataException("This PS3 game is not complete. Missing in CPKs: " + string.Join(", ", missing));
        var program = Ps3Program(game) ?? throw new InvalidDataException(
            "This PS3 game's program is still encrypted. Decrypt USRDIR\\EBOOT.BIN and save the result beside it as EBOOT.ELF.");
        if (HashOf(program) != Ps3Hash)
            throw new InvalidDataException("This PS3 game is another edition or version. The original Diablo III needs the European disc, BLES01921, version 01.00.");
        return "PS3 game BLES01921, version 01.00";
    }

    static string? Ps3Game(string folder)
    {
        if (folder == "") return null;
        folder = Path.TrimEndingDirectorySeparator(folder);
        var up = Path.GetDirectoryName(folder);
        return new[] { Path.Combine(folder, "PS3_GAME"), folder, up, up == null ? null : Path.GetDirectoryName(up) }
            .FirstOrDefault(f => f != null && Directory.Exists(Path.Combine(f, "USRDIR", "CPKs")));
    }

    static string? Ps3Program(string game) => new[] { Path.Combine(game, "USRDIR"), game, Path.GetDirectoryName(game) ?? game }
        .Select(f => Path.Combine(f, "EBOOT.ELF")).FirstOrDefault(File.Exists);

    // The pages ask for this each time they are drawn, so a file that did not change is read once.
    static readonly Dictionary<string, (long Size, DateTime Time, string Hash)> hashes = new(StringComparer.OrdinalIgnoreCase);

    static string HashOf(string file, (string File, int Offset, byte Original, byte Patched)? patch = null)
    {
        var info = new FileInfo(file);
        lock (hashes)
            if (hashes.TryGetValue(info.FullName, out var known) && known.Size == info.Length && known.Time == info.LastWriteTimeUtc)
                return known.Hash;
        if (info.Length > 100 << 20) return "";     // Neither program is that big.
        var bytes = File.ReadAllBytes(file);
        // A copy that was already patched to log in to a local server is the same game.
        if (patch is { } p && bytes.Length > p.Offset && bytes[p.Offset] == p.Patched) bytes[p.Offset] = p.Original;
        var hash = Convert.ToHexString(SHA256.HashData(bytes));
        lock (hashes) hashes[info.FullName] = (info.Length, info.LastWriteTimeUtc, hash);
        return hash;
    }

    // --- Setup ---

    public enum State { NoGame, Missing, Outdated, Ready }

    sealed record Built(string Source, string Pc, string Ps3);

    static Built Wanted(string pc, string ps3) => new(Source.Value, Path.GetFullPath(pc), Path.GetFullPath(ps3));

    public State Check(string pc, string ps3)
    {
        if (pc == "" || ps3 == "") return State.NoGame;
        if (!File.Exists(SettingsFile) || !File.Exists(Path.Combine(Files, "server.exe"))) return State.Missing;
        try { return JsonSerializer.Deserialize<Built>(File.ReadAllText(BuiltFile)) == Wanted(pc, ps3) ? State.Ready : State.Outdated; }
        catch (Exception e) when (e is IOException or JsonException or UnauthorizedAccessException) { return State.Outdated; }
    }

    // Everything that playing and making heroes need. Does nothing when all is up to date.
    public async Task Prepare(string pc, string ps3, IProgress<string> progress, CancellationToken token)
    {
        CheckPc(pc);
        CheckPs3(ps3);
        if (Check(pc, ps3) == State.Ready) return;
        var tools = await BuildTools.Find(token);
        if (!tools.Ready) throw new InvalidDataException("Install Microsoft's C++ build tools first. The button is above.");
        Directory.CreateDirectory(Root);
        if (!File.Exists(Path.Combine(Files, "client", GameExe))
            && new DriveInfo(Path.GetPathRoot(Path.GetFullPath(Root))!).AvailableFreeSpace < FreeSpace)
            throw new InvalidDataException("Setting up the original Diablo III needs 13 GB of free disk space. Most of it is a copy of the PC game.");
        var wanted = Wanted(pc, ps3);
        File.Delete(BuiltFile);
        File.Delete(BuildLog);
        using (var zip = Payload()) GameServer.Sync(Only(zip, Prefix), Checkout, 0, token);
        progress.Report("Getting the tools that build the server…");
        await Task.WhenAll([Unzip(Python, Path.Combine(Tools, Python.Name), "", token), GetLifter(token),
            .. Packages.Select(p => Unzip(p, Path.Combine(PackageFolder, p.Name), p.Name, token))]);

        var game = Ps3Game(ps3)!;
        await RunSetup(["--pc", Path.GetFullPath(pc), "--ps3", game, "--elf", Ps3Program(game)!, "--home", Files,
            "--lifter", Lifter, "--clang", tools.Clang, "--json"], tools, progress, token);
        await File.WriteAllTextAsync(BuiltFile, JsonSerializer.Serialize(wanted), token);
    }

    // Build everything again at the next Play. The heroes stay.
    public void Reset()
    {
        File.Delete(BuiltFile);
        File.Delete(Path.Combine(Files, "made.json"));
    }

    // The part of the bundled files that is ours, as a zip of its own.
    static ZipArchive Only(ZipArchive zip, string prefix)
    {
        var buffer = new MemoryStream();
        using (var copy = new ZipArchive(buffer, ZipArchiveMode.Create, true))
            foreach (var entry in zip.Entries.Where(e => e.FullName.StartsWith(prefix, StringComparison.Ordinal) && !e.FullName.EndsWith('/')))
            {
                using var from = entry.Open();
                using var to = copy.CreateEntry(entry.FullName, CompressionLevel.NoCompression).Open();
                from.CopyTo(to);
            }
        buffer.Position = 0;
        return new ZipArchive(buffer);
    }

    async Task GetLifter(CancellationToken token)
    {
        var stamp = Path.Combine(Lifter, ".pinned-commit");
        if (File.Exists(stamp) && await File.ReadAllTextAsync(stamp, token) == LifterCommit) return;
        Directory.CreateDirectory(Tools);
        var file = Lifter + ".zip";
        try
        {
            await GameServer.Fetch($"https://codeload.github.com/sp00nznet/ps3recomp/zip/{LifterCommit}", file, token);
            using var zip = ZipFile.OpenRead(file);
            if (GameServer.Digest(zip, _ => true, 1) != LifterDigest)
                throw new InvalidDataException("A downloaded tool did not match its expected contents. Try again later.");
            File.Delete(stamp);
            GameServer.Sync(zip, Lifter, 1, token);
        }
        finally { File.Delete(file); }
        await File.WriteAllTextAsync(stamp, LifterCommit, token);
    }

    // A finished folder is only ever moved into place whole.
    static async Task Unzip(GameServer.Download item, string folder, string wanted, CancellationToken token)
    {
        if (Directory.Exists(folder)) return;
        var stage = folder + ".new";
        var file = folder + ".zip";
        Directory.CreateDirectory(Path.GetDirectoryName(folder)!);
        try
        {
            await GameServer.Fetch(item.Url, file, token);
            if (!Setup.Hash(file).Equals(item.Sha256, StringComparison.OrdinalIgnoreCase))
                throw new InvalidDataException("A downloaded tool did not match its expected contents. Try again later.");
            if (Directory.Exists(stage)) Directory.Delete(stage, true);
            ZipFile.ExtractToDirectory(file, stage);
            token.ThrowIfCancellationRequested();
            Directory.Move(stage, folder);
        }
        finally { File.Delete(file); }
        if (!Directory.Exists(Path.Combine(folder, wanted))) throw new InvalidDataException("A downloaded tool is not complete. Try again later.");
    }

    ProcessStartInfo Script(string name, IEnumerable<string> args)
    {
        var start = new ProcessStartInfo(PythonExe)
        {
            CreateNoWindow = true, UseShellExecute = false, RedirectStandardInput = true, RedirectStandardOutput = true,
            RedirectStandardError = true, WorkingDirectory = Root,
            StandardOutputEncoding = Encoding.UTF8, StandardErrorEncoding = Encoding.UTF8
        };
        foreach (var arg in new[] { Path.Combine(Scripts, name) }.Concat(args)) start.ArgumentList.Add(arg);
        // A Python set up on this PC must not change how ours behaves.
        foreach (var key in start.Environment.Keys.Where(k => k.StartsWith("PYTHON", StringComparison.OrdinalIgnoreCase)).ToArray())
            start.Environment.Remove(key);
        start.Environment["PYTHONUTF8"] = "1";
        start.Environment["PYTHONPATH"] = string.Join(';', Packages.Select(p => Path.Combine(PackageFolder, p.Name)));
        return start;
    }

    async Task RunSetup(string[] args, BuildTools.Found tools, IProgress<string> progress, CancellationToken token)
    {
        var start = Script("setup_play.py", args);
        start.Environment["PATH"] = Path.GetDirectoryName(tools.Clang) + ";" + Environment.GetEnvironmentVariable("PATH");
        await using var log = TextWriter.Synchronized(new StreamWriter(BuildLog) { AutoFlush = true });
        using var child = new Process { StartInfo = start };
        string? failure = null;
        var text = "Building the server…";
        child.OutputDataReceived += (_, e) =>
        {
            if (e.Data == null) return;
            log.WriteLine(e.Data);
            try
            {
                using var line = JsonDocument.Parse(e.Data);
                text = line.RootElement.GetProperty("text").GetString() ?? "";
                if (line.RootElement.GetProperty("event").GetString() == "failed") failure = text;
            }
            catch (Exception x) when (x is JsonException or KeyNotFoundException or InvalidOperationException) { }
        };
        child.ErrorDataReceived += (_, e) => { if (e.Data != null) log.WriteLine(e.Data); };
        if (!child.Start()) throw new IOException("The setup could not be started.");
        child.StandardInput.Close();
        child.BeginOutputReadLine();
        child.BeginErrorReadLine();
        var started = DateTime.UtcNow;
        var exit = child.WaitForExitAsync(token);
        try
        {
            while (await Task.WhenAny(exit, Task.Delay(1000, CancellationToken.None)) != exit)
            {
                var minutes = (int)(DateTime.UtcNow - started).TotalMinutes;
                progress.Report(text + (minutes > 0 ? $"  ({minutes} min so far)" : ""));
            }
            await exit;
        }
        catch (OperationCanceledException)
        {
            if (!child.HasExited) child.Kill(true);
            await child.WaitForExitAsync(CancellationToken.None);
            throw;
        }
        if (child.ExitCode != 0) throw new IOException(failure ?? "The original Diablo III could not be set up. Open build log shows the details.");
    }

    // --- Heroes ---

    // Whether there may be heroes to read. Cheap, so that a page can ask.
    public bool HasHeroes => File.Exists(SettingsFile) && File.Exists(PythonExe) && Directory.Exists(Sessions);

    public sealed record Hero(string Id, string Name, string Class, int Level, bool Hardcore, bool Last);

    // The class names that the script takes, and what the game calls them.
    public static readonly (string Id, string Label)[] Classes =
        [("barbarian", "Barbarian"), ("demonhunter", "Demon Hunter"), ("monk", "Monk"), ("witchdoctor", "Witch Doctor"), ("wizard", "Wizard")];

    // The game's rule for hero names.
    public static bool GoodName(string name) => name.Length is >= 2 and <= 12 && char.IsAsciiLetter(name[0]) && name.All(char.IsAsciiLetterOrDigit);

    public Task<Hero[]> Heroes(CancellationToken token) => HeroScript(["heroes"], token);

    public Task<Hero[]> NewHero(string name, string kind, bool female, bool hardcore, CancellationToken token)
    {
        if (!GoodName(name)) throw new InvalidDataException("Use 2 to 12 letters or digits for the name, and start with a letter.");
        return HeroScript(["new", name, kind, .. female ? ["--female"] : Array.Empty<string>(), .. hardcore ? ["--hardcore"] : Array.Empty<string>()], token);
    }

    public Task<Hero[]> DeleteHero(string id, CancellationToken token) => HeroScript(["delete", id], token);

    async Task<Hero[]> HeroScript(string[] args, CancellationToken token)
    {
        using var child = Process.Start(Script("play_native.py", ["--settings", SettingsFile, .. args])) ?? throw new IOException("The heroes could not be read.");
        child.StandardInput.Close();
        var errors = child.StandardError.ReadToEndAsync(token);
        var output = await child.StandardOutput.ReadToEndAsync(token);
        await errors;
        await child.WaitForExitAsync(token);
        return ParseHeroes(output);
    }

    public static Hero[] ParseHeroes(string output)
    {
        try
        {
            using var doc = JsonDocument.Parse(output);
            var root = doc.RootElement;
            if (root.GetProperty("schema").GetInt32() != 1 || root.GetProperty("command").GetString() != "heroes") throw new JsonException();
            if (!root.GetProperty("ok").GetBoolean()) throw new InvalidDataException(root.GetProperty("text").GetString());
            return root.GetProperty("heroes").EnumerateArray().Select(h => new Hero(h.GetProperty("id").GetString() ?? "",
                h.GetProperty("name").GetString() ?? "", h.GetProperty("class").GetString() ?? "", h.GetProperty("level").GetInt32(),
                h.GetProperty("hardcore").GetBoolean(), h.GetProperty("last").GetBoolean())).ToArray();
        }
        catch (Exception e) when (e is JsonException or InvalidOperationException or KeyNotFoundException or FormatException)
        {
            throw new InvalidDataException("The heroes could not be read. Set up the original Diablo III again.");
        }
    }

    // --- Play ---

    // Writes the same lines as `d3sanctuary play --json`. Stop ends it, and so does closing its input.
    public Process Start(string hero) => Process.Start(Script("play_native.py", ["--settings", SettingsFile, "--json", .. hero == "" ? Array.Empty<string>() : ["--hero", hero]]))
        ?? throw new IOException("The original Diablo III could not be started.");

    public static void Stop(Process play)
    {
        try { play.StandardInput.WriteLine("stop"); play.StandardInput.Close(); }
        catch (Exception e) when (e is IOException or InvalidOperationException or ObjectDisposedException) { }  // It has ended already.
    }
}
