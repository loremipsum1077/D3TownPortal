using System.Diagnostics;
using System.IO.Compression;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace TownPortal;

// Gets, builds and updates the game server that Play runs, in TownPortal's own
// folder. The server is recovered game code, so it is never shipped: every
// player builds it on their own PC, from public source and their own game files.
public sealed class GameServer(string home)
{
    public sealed record Download(string Name, string Url, string Sha256);

    // The NSDiablo3Decomp commit that the bundled Sanctuary source builds with.
    // tools/decomp_pin.py prints both values. The digest covers every file's
    // name and contents, because GitHub may pack the same commit differently.
    public const string DecompCommit = "ad7c54475e1869923cc2d5707ac18ed56da30315";
    public const string DecompDigest = "5d681fd23d145372331dcb401cfd3a2fc93456883d13b03e6b8b557e6b6d683f";

    static readonly Download Python = new("python-3.12.10",
        "https://api.nuget.org/v3-flatcontainer/python/3.12.10/python.3.12.10.nupkg",
        "0EB85C2DFCCCCF1B17352DE4C397F69194035B7D37149EACC16F1147D93DE3B8");
    static readonly Download Protoc = new("protoc-2.6.0",
        "https://github.com/protocolbuffers/protobuf/releases/download/v2.6.0/protoc-2.6.0-win32.zip",
        "AC837F5543FF5C318BB93D0306D12EECF1FBA90001D9D6409AA18057BC6443DA");

    // The compiler. It is free and may be shared, and it needs no installation. The
    // original game's server is built with it too, so it is kept once for both.
    public static readonly Download Compiler = new("llvm-mingw-20261117-ucrt-x86_64",
        "https://github.com/mstorsjo/llvm-mingw/releases/download/20261117/llvm-mingw-20261117-ucrt-x86_64.zip",
        "4D002E330A0F703625AA5CCBC37E96F8F824413E163BFC7336774AABD2C3A412");
    // Its parts for other kinds of processor.
    static readonly string[] CompilerUnused = ["aarch64-w64-mingw32", "armv7-w64-mingw32", "i686-w64-mingw32", "python"];

    // The source folders that decide whether the server must be built again.
    static readonly string[] Inputs = ["game/", "sql/", "src/", "cmake/", "tools/d3-local-launch/", "tools/Build-GameServer.ps1"];
    const long FreeSpace = 3L << 30;

    static readonly HttpClient Client = new() { Timeout = TimeSpan.FromMinutes(30) };
    static readonly Lazy<(string Package, string Source)> Bundled = new(() =>
    {
        using var stream = Payload();
        var package = Convert.ToHexString(SHA256.HashData(stream));
        stream.Position = 0;
        using var zip = new ZipArchive(stream);
        return (package, Digest(zip, name => Inputs.Any(i => name.StartsWith(i, StringComparison.Ordinal))));
    });

    public string Root => Path.Combine(home, "game-server");
    public string Checkout => Path.Combine(Root, "D3Sanctuary");
    public string Decomp => Path.Combine(Root, "NSDiablo3Decomp");
    public string PythonExe => Path.Combine(Root, "tools", Python.Name, "tools", "python.exe");
    public string BuildLog => Path.Combine(Root, "build.log");
    string ProtocExe => Path.Combine(Root, "tools", Protoc.Name, "protoc.exe");
    string BuildFolder => Path.Combine(Checkout, "build", "desktop", "full");
    string Server => Path.Combine(BuildFolder, "d3_full_server.exe");
    string BuiltFile => Path.Combine(Root, "built.json");

    static Stream Payload() => typeof(GameServer).Assembly.GetManifestResourceStream("ServerFiles")
        ?? throw new InvalidDataException("This developer build has no server files. Use the packaged app, or your own server folders in Advanced mode.");

    public enum State { NoGame, Missing, Outdated, Ready }

    sealed record Built(string Source, string Decomp, string Program);

    static Built Wanted(string program) => new(Bundled.Value.Source, DecompCommit, Setup.Hash(program));

    // The game's own program next to the chosen game data. The server's tables
    // are read from it.
    public static string? Program(string gameData)
    {
        if (gameData == "") return null;
        var folder = Path.TrimEndingDirectorySeparator(gameData);
        return new[] { folder, Path.GetDirectoryName(folder) ?? folder }
            .Select(f => Path.Combine(f, "exefs", "main")).FirstOrDefault(File.Exists);
    }

    public State Check(string gameData)
    {
        if (Program(gameData) is not { } program) return State.NoGame;
        if (!File.Exists(Server)) return State.Missing;
        try { return JsonSerializer.Deserialize<Built>(File.ReadAllText(BuiltFile)) == Wanted(program) ? State.Ready : State.Outdated; }
        catch (Exception e) when (e is IOException or JsonException or UnauthorizedAccessException) { return State.Outdated; }
    }

    // The guarded launcher and the tables' scripts. This is all that joining a friend needs.
    public void Unpack(CancellationToken token)
    {
        Directory.CreateDirectory(Root);
        var stamp = Path.Combine(Root, "package.txt");
        var complete = File.Exists(stamp) && File.ReadAllText(stamp) == Bundled.Value.Package
            && File.Exists(Path.Combine(Checkout, "bin", "d3-local-launch.exe"))
            && File.Exists(Path.Combine(Checkout, "tools", "Build-GameServer.ps1"));
        if (complete) return;
        File.Delete(stamp);
        using var zip = new ZipArchive(Payload());
        Sync(zip, Checkout, 0, token);
        File.WriteAllText(stamp, Bundled.Value.Package);
    }

    // Everything Play needs. Does nothing when the server is up to date.
    public async Task Prepare(string gameData, IProgress<string> progress, CancellationToken token)
    {
        Directory.CreateDirectory(Root);
        var program = Program(gameData) ?? throw new InvalidDataException(
            "The game's program was not found. Choose the unpacked Switch 2.7.7 folder that holds both exefs and romfs in Data Sources.");
        var ready = Check(gameData) == State.Ready;
        Unpack(token);
        progress.Report("Getting the tools that build the game server…");
        await Unzip(Python, Path.Combine(Root, "tools", Python.Name), "tools", token);
        if (ready) return;

        if (!File.Exists(Server) && new DriveInfo(Path.GetPathRoot(Path.GetFullPath(Root))!).AvailableFreeSpace < FreeSpace)
            throw new InvalidDataException("Building the game server needs 3 GB of free disk space.");
        var wanted = Wanted(program);
        File.Delete(BuiltFile);
        File.Delete(BuildLog);
        await Unzip(Protoc, Path.Combine(Root, "tools", Protoc.Name), "", token);
        var compiler = await GetCompiler(home, progress, token);
        await GetDecomp(progress, token);

        // The converted program belongs to one game copy. Convert it again each time.
        progress.Report("Reading the server's tables from your game…");
        File.Delete(Path.Combine(Decomp, "data", "2.7.7", "main.elf"));
        var game = Path.GetDirectoryName(Path.GetDirectoryName(program))!;
        const string tables = "The server's tables could not be read from your game. Play needs the Switch 2.7.7 update. Open build log shows the details.";
        await Run(PythonExe, ["-X", "utf8", Path.Combine(Decomp, "tools", "bootstrap_game_data.py"), "--only", "2.7.7", game], compiler, tables, token);
        await Run(PythonExe, ["-X", "utf8", Path.Combine(Decomp, "tools", "bootstrap_protobuf.py"), "--protoc", ProtocExe], compiler, tables, token);

        progress.Report("Building the game server…");
        var started = DateTime.UtcNow;
        var build = Run("powershell.exe", ["-NoProfile", "-NonInteractive", "-ExecutionPolicy", "Bypass", "-File",
            Path.Combine(Checkout, "tools", "Build-GameServer.ps1"), "-Decomp", Decomp, "-Llvm", compiler], compiler,
            "The game server could not be built. Open build log shows the details.", token);
        while (await Task.WhenAny(build, Task.Delay(2000, CancellationToken.None)) != build)
        {
            var parts = Directory.Exists(BuildFolder) ? Directory.EnumerateFiles(BuildFolder, "*.obj").Count() : 0;
            progress.Report($"Building the game server…  {parts:N0} parts done, {(int)(DateTime.UtcNow - started).TotalMinutes} min so far");
        }
        await build;
        if (!File.Exists(Server)) throw new IOException("The game server could not be built. Open build log shows the details.");
        await File.WriteAllTextAsync(BuiltFile, JsonSerializer.Serialize(wanted), token);
    }

    // Forget the compiled parts, so that the next Play builds everything again.
    public void Reset()
    {
        File.Delete(BuiltFile);
        if (Directory.Exists(BuildFolder)) Directory.Delete(BuildFolder, true);
    }

    async Task GetDecomp(IProgress<string> progress, CancellationToken token)
    {
        var stamp = Path.Combine(Root, "decomp.txt");
        if (File.Exists(stamp) && await File.ReadAllTextAsync(stamp, token) == DecompCommit) return;
        progress.Report("Getting the game server's source…");
        var file = Path.Combine(Root, "decomp.zip");
        try
        {
            await Fetch($"https://codeload.github.com/loremipsum1077/NSDiablo3Decomp/zip/{DecompCommit}", file, token);
            using var zip = ZipFile.OpenRead(file);
            if (Digest(zip, _ => true, 1) != DecompDigest)
                throw new InvalidDataException("The game server's source did not match its expected contents. Try again later.");
            File.Delete(stamp);
            Sync(zip, Decomp, 1, token);
        }
        finally { File.Delete(file); }
        await File.WriteAllTextAsync(stamp, DecompCommit, token);
    }

    // The compiler's folder, which holds bin. Downloads it the first time.
    internal static async Task<string> GetCompiler(string home, IProgress<string> progress, CancellationToken token)
    {
        var folder = Path.Combine(home, "tools", Compiler.Name);
        if (!Directory.Exists(folder)) progress.Report("Getting the free LLVM compiler, 190 MB. This happens once…");
        await Unzip(Compiler, folder, Path.Combine(Compiler.Name, "bin"), token,
            name => !CompilerUnused.Any(part => name.StartsWith($"{Compiler.Name}/{part}/", StringComparison.Ordinal)));
        return Path.Combine(folder, Compiler.Name);
    }

    // Gets a tool once. A finished folder is only ever moved into place whole.
    internal static async Task Unzip(Download item, string folder, string wanted, CancellationToken token, Func<string, bool>? include = null)
    {
        if (Directory.Exists(folder)) return;
        var stage = folder + ".new";
        var file = folder + ".zip";
        Directory.CreateDirectory(Path.GetDirectoryName(folder)!);
        try
        {
            await Fetch(item.Url, file, token);
            if (!Setup.Hash(file).Equals(item.Sha256, StringComparison.OrdinalIgnoreCase))
                throw new InvalidDataException("A downloaded tool did not match its expected contents. Try again later.");
            if (Directory.Exists(stage)) Directory.Delete(stage, true);
            using (var zip = ZipFile.OpenRead(file))
                foreach (var entry in zip.Entries.Where(e => !e.FullName.EndsWith('/') && include?.Invoke(e.FullName) != false))
                {
                    token.ThrowIfCancellationRequested();
                    var path = Path.GetFullPath(Path.Combine(stage, entry.FullName));
                    if (!path.StartsWith(Path.GetFullPath(stage) + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase))
                        throw new InvalidDataException("A downloaded tool holds an unexpected name.");
                    Directory.CreateDirectory(Path.GetDirectoryName(path)!);
                    entry.ExtractToFile(path);
                }
            if (!Directory.Exists(Path.Combine(stage, wanted))) throw new InvalidDataException("A downloaded tool is not complete. Try again later.");
            Directory.Move(stage, folder);
        }
        finally { File.Delete(file); }
    }

    internal static async Task Fetch(string url, string file, CancellationToken token)
    {
        try
        {
            using var request = new HttpRequestMessage(HttpMethod.Get, url);
            request.Headers.UserAgent.ParseAdd("D3TownPortal");
            using var response = await Client.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, token);
            response.EnsureSuccessStatusCode();
            await using var output = File.Create(file);
            await response.Content.CopyToAsync(output, token);
        }
        catch (HttpRequestException e)
        {
            throw new IOException("A download failed. Setting up the game server needs the internet once. Check the connection and try again.", e);
        }
    }

    // One value for the names and contents of a zip's files, whatever its compression.
    internal static string Digest(ZipArchive zip, Func<string, bool> include, int skip = 0)
    {
        var lines = new SortedDictionary<string, string>(StringComparer.Ordinal);
        foreach (var (name, entry) in Files(zip, skip))
        {
            if (!include(name)) continue;
            using var data = entry.Open();
            lines.Add(name, Convert.ToHexString(SHA256.HashData(data)).ToLowerInvariant());
        }
        return Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(
            string.Concat(lines.Select(l => $"{l.Key}\0{l.Value}\n"))))).ToLowerInvariant();
    }

    static IEnumerable<(string Name, ZipArchiveEntry Entry)> Files(ZipArchive zip, int skip)
    {
        foreach (var entry in zip.Entries)
        {
            if (entry.FullName.EndsWith('/')) continue;
            var parts = entry.FullName.Split('/');
            if (parts.Length <= skip || parts.Any(p => p is "" or "." or ".." || p.IndexOfAny(['\\', ':']) >= 0))
                throw new InvalidDataException("The server files hold an unexpected name.");
            yield return (string.Join('/', parts.Skip(skip)), entry);
        }
    }

    // Makes the folder hold the zip's files. Unchanged files keep their time, so
    // an update compiles only what changed. Files that an earlier zip put here and
    // this one lacks are removed. Generated files and the build folder stay.
    internal static void Sync(ZipArchive zip, string folder, int skip, CancellationToken token)
    {
        Directory.CreateDirectory(folder);
        var list = Path.Combine(folder, ".townportal-files");
        var before = File.Exists(list) ? File.ReadAllLines(list) : [];
        var files = Files(zip, skip).ToArray();
        var names = files.Select(f => f.Name).ToHashSet(StringComparer.Ordinal);
        // Written first, so an interrupted run still knows every file it may have made.
        File.WriteAllLines(list, names.Union(before));
        foreach (var (name, entry) in files)
        {
            token.ThrowIfCancellationRequested();
            using var buffer = new MemoryStream();
            using (var data = entry.Open()) data.CopyTo(buffer);
            var bytes = buffer.ToArray();
            var path = Path.Combine(folder, name);
            if (File.Exists(path) && new FileInfo(path).Length == bytes.Length && File.ReadAllBytes(path).AsSpan().SequenceEqual(bytes)) continue;
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            File.WriteAllBytes(path, bytes);
        }
        foreach (var old in before.Except(names)) File.Delete(Path.Combine(folder, old));
        File.WriteAllLines(list, names);
    }

    async Task Run(string exe, string[] args, string compiler, string failure, CancellationToken token)
    {
        var start = new ProcessStartInfo(exe)
        {
            CreateNoWindow = true, UseShellExecute = false, RedirectStandardOutput = true, RedirectStandardError = true,
            WorkingDirectory = Root
        };
        foreach (var arg in args) start.ArgumentList.Add(arg);
        // A Python set up on this PC must not change how ours behaves.
        foreach (var name in start.Environment.Keys.Where(k => k.StartsWith("PYTHON", StringComparison.OrdinalIgnoreCase)).ToArray())
            start.Environment.Remove(name);
        start.Environment.Remove("PSModulePath");  // PowerShell 7's modules do not load in Windows PowerShell.
        start.Environment["PATH"] = string.Join(';', new[] { Path.GetDirectoryName(PythonExe), Path.Combine(compiler, "bin"),
            Environment.GetEnvironmentVariable("PATH") }.Where(p => !string.IsNullOrEmpty(p)));
        await using var log = TextWriter.Synchronized(new StreamWriter(BuildLog, append: true) { AutoFlush = true });
        using var child = new Process { StartInfo = start };
        child.OutputDataReceived += (_, e) => { if (e.Data != null) log.WriteLine(e.Data); };
        child.ErrorDataReceived += (_, e) => { if (e.Data != null) log.WriteLine(e.Data); };
        if (!child.Start()) throw new IOException(failure);
        child.BeginOutputReadLine();
        child.BeginErrorReadLine();
        try { await child.WaitForExitAsync(token); }
        catch (OperationCanceledException)
        {
            if (!child.HasExited) child.Kill(true);
            await child.WaitForExitAsync(CancellationToken.None);
            throw;
        }
        if (child.ExitCode != 0) throw new IOException(failure);
    }
}
