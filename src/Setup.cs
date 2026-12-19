using System.Diagnostics;
using System.Reflection;
using System.Security.Cryptography;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace TownPortal;

public enum Route { Express, Custom, Existing, Developer }
public enum Step { Welcome, Install, Client, Data, Review, Home }

public sealed class Plan
{
    public Route Mode { get; set; }
    public Step Page { get; set; }
    public string Folder { get; set; } = "";
    public string Existing { get; set; } = "";
    public string Source { get; set; } = "";
    public string Pc { get; set; } = "";
    public string Platform { get; set; } = "None";
    public string Base { get; set; } = "";
    public string Update { get; set; } = "";
    public string Packs { get; set; } = "";
    public PackChoice[] PackOrder { get; set; } = [];
    public string ConsoleIndex { get; set; } = "";
    public string Version { get; set; } = "";
    public string Digest { get; set; } = "";
    public string Installed { get; set; } = "";
    public bool Complete { get; set; }
    public bool QuickReview { get; set; }
    public bool Advanced { get; set; }

    public Plan Copy() => (Plan)MemberwiseClone();
}

public sealed class Setup(string home)
{
    public string Home => home;
    public string DefaultFolder => Path.Combine(home, "Server");
    public string Instance => Path.Combine(home, "instances", "default");
    string State => Path.Combine(home, "setup-v1.json");
    static readonly JsonSerializerOptions Json = new()
    {
        WriteIndented = true, PropertyNameCaseInsensitive = true,
        Converters = { new JsonStringEnumConverter(allowIntegerValues: false) }
    };
    public string? Warning { get; private set; }

    public Plan Load()
    {
        Plan plan = new();
        try
        {
            if (File.Exists(State))
            {
                plan = JsonSerializer.Deserialize<Plan>(File.ReadAllText(State), Json) ?? throw new JsonException();
                if (typeof(Plan).GetProperties().Any(p => p.GetValue(plan) == null)
                    || plan.PackOrder.Any(p => p == null || string.IsNullOrWhiteSpace(p.File))
                    || plan.PackOrder.Select(p => p.File).Distinct().Count() != plan.PackOrder.Length
                    || plan.Platform is not ("Switch" or "PS4" or "Loose" or "None")) throw new JsonException();
                return plan;
            }
            var old = Path.Combine(home, "sources.json");
            if (File.Exists(old))
            {
                using var profile = JsonDocument.Parse(File.ReadAllText(old));
                var data = profile.RootElement;
                if (data.GetProperty("schema").GetInt32() != 1) throw new JsonException();
                plan.Pc = data.GetProperty("pc").GetString() ?? "";
                plan.Base = data.GetProperty("base").GetString() ?? "";
                plan.Platform = data.GetProperty("platform").GetString() ?? "None";
                plan.Update = data.GetProperty("update").GetString() ?? "";
                plan.Packs = data.GetProperty("packs").GetString() ?? "";
            }
            else plan.Pc = Sources.FindPc();
            var saved = Path.Combine(home, "executable.txt");
            if (File.Exists(saved)) plan.Existing = File.ReadAllText(saved).Trim();
        }
        catch (Exception e) when (e is JsonException or IOException or UnauthorizedAccessException
                                  or KeyNotFoundException or InvalidOperationException or FormatException)
        {
            Warning = "Saved settings could not be read. Review the folders before continuing.";
            plan = new();
            if (File.Exists(State)) File.Copy(State, State + "." + Guid.NewGuid().ToString("N") + ".bak");
        }
        plan.Folder = DefaultFolder;
        var sibling = new[] { "..", "../.." }
            .Select(relative => Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, relative, "D3Sanctuary")))
            .FirstOrDefault(path => File.Exists(Path.Combine(path, "CMakeLists.txt")));
        plan.Source = sibling ?? "";
        if (!File.Exists(plan.Existing))
            plan.Existing = (sibling == null ? new[] { DefaultFolder } :
                new[] { DefaultFolder, Path.Combine(sibling, "build", "stage", "bin"), Path.Combine(sibling, "build", "Release") })
                .Select(f => Path.Combine(f, "d3sanctuary.exe")).FirstOrDefault(File.Exists) ?? "";
        return plan;
    }

    public void Save(Plan plan)
    {
        Directory.CreateDirectory(home);
        var tmp = State + ".tmp";
        File.WriteAllText(tmp, JsonSerializer.Serialize(plan, Json));
        File.Move(tmp, State, true);
    }

    static Stream Payload() => typeof(Setup).Assembly.GetManifestResourceStream("Sanctuary")
        ?? throw new InvalidDataException("This developer build has no bundled server. Use an existing installation or the packaged app.");
    public static string Hash(string path)
    {
        using var file = File.OpenRead(path);
        return Convert.ToHexString(SHA256.HashData(file));
    }

    public string Target(Plan plan) => plan.Mode switch
    {
        Route.Existing => plan.Existing,
        Route.Developer => Path.Combine(home, "developer", SourceId(plan.Source), "Release", "d3sanctuary.exe"),
        _ => Path.Combine(plan.Mode == Route.Express ? DefaultFolder : plan.Folder, "d3sanctuary.exe")
    };

    static string SourceId(string path) =>
        Convert.ToHexString(SHA256.HashData(System.Text.Encoding.UTF8.GetBytes(path)))[..16];

    public static string? Cmake()
    {
        var paths = (Environment.GetEnvironmentVariable("PATH") ?? "").Split(';')
            .Select(p => Path.Combine(p, "cmake.exe"));
        foreach (var root in new[] { Environment.SpecialFolder.ProgramFiles, Environment.SpecialFolder.ProgramFilesX86 })
        {
            var vs = Path.Combine(Environment.GetFolderPath(root), "Microsoft Visual Studio");
            if (Directory.Exists(vs))
                paths = paths.Concat(Directory.EnumerateDirectories(vs).SelectMany(Directory.EnumerateDirectories)
                    .Select(d => Path.Combine(d, @"Common7\IDE\CommonExtensions\Microsoft\CMake\CMake\bin\cmake.exe")));
        }
        return paths.FirstOrDefault(File.Exists);
    }

    public string CheckInstall(Plan p)
    {
        if (p.Mode == Route.Existing)
        {
            if (!Path.IsPathFullyQualified(p.Existing) || !File.Exists(p.Existing)
                || !Path.GetFileName(p.Existing).Equals("d3sanctuary.exe", StringComparison.OrdinalIgnoreCase))
                throw new InvalidDataException("Choose a trusted d3sanctuary.exe, or go back and select Express.");
            return "Existing executable found. Its compatibility will be checked during setup.";
        }
        if (p.Mode == Route.Developer)
        {
            if (!Path.IsPathFullyQualified(p.Source) || !File.Exists(Path.Combine(p.Source, "CMakeLists.txt"))
                || !File.Exists(Path.Combine(p.Source, "src", "main.cpp")))
                throw new InvalidDataException("Select the D3Sanctuary source folder containing CMakeLists.txt.");
            if (Cmake() == null) throw new InvalidDataException("Install Visual Studio C++ Build Tools with CMake, or use Express.");
            return "CMake and source found. A C++ compiler is required for the build.";
        }
        using var payload = Payload();
        var target = Target(p);
        if (!Path.IsPathFullyQualified(target)) throw new InvalidDataException("Choose an absolute installation folder.");
        var dir = new DirectoryInfo(Path.GetDirectoryName(target)!);
        while (!dir.Exists) dir = dir.Parent ?? throw new InvalidDataException("Choose an available drive.");
        if (new DriveInfo(dir.Root.FullName).AvailableFreeSpace < payload.Length * 2 + 1048576)
            throw new InvalidDataException("Free some disk space or choose a different location.");
        using (File.Create(Path.Combine(dir.FullName, Path.GetRandomFileName()), 1, FileOptions.DeleteOnClose)) { }
        var digest = Convert.ToHexString(SHA256.HashData(payload));
        if (File.Exists(target) && Hash(target) != digest)
        {
            if (target != p.Installed || p.Digest != digest)
                throw new InvalidDataException("Another server is in this folder. Select Existing or choose an empty folder in Custom.");
            return "Repair needed. The previous executable will be kept as a backup.";
        }
        return "Bundled server available. Storage and write access checked.";
    }

    void Install(Plan p, CancellationToken token)
    {
        using var payload = Payload();
        var digest = Convert.ToHexString(SHA256.HashData(payload));
        var target = Target(p);
        Directory.CreateDirectory(Path.GetDirectoryName(target)!);
        if (File.Exists(target) && Hash(target) == digest) return;
        var temp = target + "." + Guid.NewGuid().ToString("N") + ".tmp";
        try
        {
            payload.Position = 0;
            using (var file = File.Open(temp, FileMode.CreateNew, FileAccess.Write)) payload.CopyTo(file);
            if (Hash(temp) != digest) throw new InvalidDataException("File verification failed. Retry setup.");
            token.ThrowIfCancellationRequested();
            if (File.Exists(target) && target == p.Installed && p.Digest == digest)
                File.Replace(temp, target, target + "." + Guid.NewGuid().ToString("N") + ".bak");
            else File.Move(temp, target);
        }
        finally { File.Delete(temp); }
    }

    public async Task Prepare(Plan p, IProgress<string> progress, CancellationToken token, bool checkSources = true)
    {
        progress.Report("Checking folders and prerequisites");
        CheckInstall(p);
        if (checkSources)
        {
            Sources.CheckPc(p.Pc);
            new Preparation(home).Run(p, progress, token);
        }
        token.ThrowIfCancellationRequested();
        var exe = Target(p);
        if (p.Mode == Route.Developer)
        {
            var folder = Path.GetDirectoryName(Path.GetDirectoryName(exe))!;
            progress.Report("Configuring the developer build");
            await Processes.Build(Cmake()!, ["-S", p.Source, "-B", folder, "-DBUILD_TESTING=OFF",
                "-DCMAKE_BUILD_TYPE=Release", "-DCMAKE_MSVC_RUNTIME_LIBRARY=MultiThreaded", "-A", "x64"], home, token);
            progress.Report("Building the management executable");
            await Processes.Build(Cmake()!, ["--build", folder, "--config", "Release", "--target", "d3sanctuary"], home, token);
        }
        else if (p.Mode != Route.Existing)
        {
            progress.Report("Installing and verifying the local server");
            Install(p, token);
        }
        progress.Report("Checking the management interface");
        var hash = Hash(exe);
        var doctor = await Processes.Cli(exe, Instance, "doctor", token);
        if (doctor.Code == "setup_required")
        {
            progress.Report("Creating your private instance");
            await Processes.Cli(exe, Instance, "setup", token);
            doctor = await Processes.Cli(exe, Instance, "doctor", token);
            if (doctor.Code == "setup_required") throw new InvalidDataException("Instance setup did not finish. Retry.");
        }
        progress.Report("Running an offline check");
        await Processes.Cli(exe, Instance, "simulate", token);
        p.Installed = exe;
        p.Digest = hash;
        p.Version = doctor.Version;
        p.Complete = true;
        p.Page = Step.Home;
        Save(p);
    }

    public void CheckExecutable(Plan p)
    {
        if (!File.Exists(p.Installed) || Hash(p.Installed) != p.Digest)
            throw new InvalidDataException("Server missing or changed. Review installation to restore or select it again.");
    }

    public async Task<string> Verify(Plan p, CancellationToken token)
    {
        CheckExecutable(p);
        var status = await Processes.Cli(p.Installed, Instance, "doctor", token);
        if (status.Code == "setup_required") throw new InvalidDataException("Instance missing. Run setup again to restore it.");
        return status.Code;
    }
}
