using Sanctuary.Data;
using Avalonia;
using Avalonia.Headless;
using Avalonia.Input.Platform;
using Avalonia.Input;
using System.IO.Compression;
using Avalonia.Controls;
using Avalonia.Interactivity;
using Avalonia.Threading;
using Avalonia.VisualTree;
using TownPortal;

static void Expect(bool pass, string title)
{
    if (!pass) throw new Exception("Failed: " + title);
    Console.WriteLine("PASS " + title);
}

static void Fails(Action test, string title)
{
    try { test(); }
    catch (InvalidDataException) { Expect(true, title); return; }
    throw new Exception("Expected failure: " + title);
}

if (UpdateChecks.Child(args) is int exitCode)
{
    Environment.ExitCode = exitCode;
    return;
}

if (args is ["--interrupt-edit", var draftHome])
{
    AppBuilder.Configure<App>().UseSkia().UseHeadless(new AvaloniaHeadlessPlatformOptions
        { UseHeadlessDrawing = false }).SetupWithoutStarting();
    var editor = new MainWindow(new Setup(draftHome));
    editor.Show();
    Dispatcher.UIThread.RunJobs();
    editor.GetVisualDescendants().OfType<TextBox>().Single().Text = "unfinished PC path";
    Environment.Exit(17); // Skip Closing, Closed and all dispatcher work.
}

if (args is ["--check-release", var folderToCheck])
{
    var source = new UpdateSource(UpdateChannel.Load()!, folderToCheck);
    var release = source.Check(default).GetAwaiter().GetResult() ?? throw new Exception("Expected newer build");
    release.Verify(Path.Combine(folderToCheck, "D3TownPortal.exe"));
    Expect(true, $"published app {AppRelease.Current} accepts signed {release.Version} package");
    return;
}

if (args is ["--notify", var testChannel])
{
    Environment.ExitCode = DesktopActivation.Notify(testChannel) ? 0 : 1;
    return;
}

if (args is ["--discover", var location])
{
    var report = GameDiscovery.Scan(Path.GetFullPath(location), true, default);
    Console.WriteLine($"Visited {report.Visited}, skipped {report.Skipped}, limited {report.Limited}");
    foreach (var group in report.Games.GroupBy(g => (g.Platform, g.Ready, Split: g.Update != "")))
        Console.WriteLine($"{group.Key} {group.Count()}");
    return;
}

var temp = Directory.CreateDirectory(Path.Combine("build", "test " + Guid.NewGuid().ToString("N")[..8]));
try
{
    string PathOf(string dir) => Path.Combine(temp.FullName, dir);
    if (args is ["--desktop-smoke"])
    {
        DesktopSmoke.Run(PathOf("native desktop"));
        return;
    }

    {
        const string head = "{\"schema\":1,\"version\":\"0.1.0\",\"command\":\"play\",";
        var step = PlayRun.Parse(head + "\"event\":\"step\",\"id\":\"login\",\"text\":\"Starting login\"}");
        Expect(step is { Kind: "step", Id: "login", Terminal: false }, "play step event");
        var stub = PlayRun.Parse(head + "\"event\":\"stub\",\"name\":\"Foo::Bar\",\"stage\":\"x\",\"text\":\"t\"}");
        Expect(stub is { Kind: "stub", Name: "Foo::Bar" }, "play stub event");
        var failed = PlayRun.Parse(head + "\"ok\":false,\"code\":\"service_failed\",\"state\":\"stopped\",\"playable\":false,\"service\":\"game\"}");
        Expect(failed is { Terminal: true, Ok: false, Code: "service_failed", Service: "game" }, "play terminal failure");
        Expect(PlayRun.Explain("service_failed", "game").Contains("game server"), "play failure explained");
        Expect(PlayRun.Explain("game_server_outdated", "game").Contains("Build-GameServer.cmd"), "old game server explained");
        Fails(() => PlayRun.Parse("{\"schema\":1,\"command\":\"start\",\"code\":\"started\",\"ok\":true}"), "play rejects other commands");
        Fails(() => PlayRun.Parse("not json"), "play rejects garbage");

        Expect(new[] { "192.168.1.20", "10.0.0.5", "172.16.0.1", "172.31.0.1", "100.64.0.1", "100.127.9.9" }.All(PlayRun.PrivateAddress)
            && !new[] { "127.0.0.1", "8.8.8.8", "172.32.0.1", "100.128.0.1", "192.168.01.2", "192.168.1", "1.2.3.4.5", "", "x.y.z.w",
                "192.168.1.256", " 192.168.1.2" }.Any(PlayRun.PrivateAddress), "private addresses");
        Expect(PlayRun.PlayArgs("D", PlayRun.Mode.Alone, "").SequenceEqual(["play", "--data-dir", "D", "--json"])
            && PlayRun.PlayArgs("D", PlayRun.Mode.Host, "192.168.1.20")[^2..].SequenceEqual(["--host", "192.168.1.20"])
            && PlayRun.PlayArgs("D", PlayRun.Mode.Join, "100.64.0.9")[^2..].SequenceEqual(["--join", "100.64.0.9"]), "play arguments");
        Fails(() => PlayRun.PlayArgs("D", PlayRun.Mode.Join, "8.8.8.8"), "public join refused");

        var listed = PlayRun.ParseSettings("{\"schema\":1,\"command\":\"settings\",\"ok\":true,\"code\":\"settings_listed\"," +
            "\"settings\":[{\"id\":\"season\",\"group\":\"season\",\"kind\":\"number\",\"value\":30,\"default\":1,\"low\":1," +
            "\"high\":99,\"label\":\"Season number\"}]}");
        Expect(listed is [{ Id: "season", Value: 30, Default: 1, High: 99, Kind: "number" }], "settings listed");
        Fails(() => PlayRun.ParseSettings("{\"schema\":1,\"command\":\"settings\",\"ok\":false,\"code\":\"settings_invalid\"}"),
            "damaged settings");

        var accounts = PlayRun.ParseHeroes("{\"schema\":1,\"version\":\"0.1.0\",\"command\":\"heroes\",\"ok\":true," +
            "\"code\":\"heroes_listed\",\"state\":\"unknown\",\"playable\":false,\"accounts\":[{\"id\":1,\"name\":\"Local\"," +
            "\"heroes\":[{\"id\":1,\"name\":\"Aldric\",\"class\":\"DemonHunter\",\"level\":12,\"hardcore\":true," +
            "\"seasonal\":false,\"female\":false,\"created\":0,\"lastPlayed\":60}]}]}");
        Expect(accounts is [{ Name: "Local", Heroes: [{ Name: "Aldric", Level: 12, Hardcore: true }] }]
            && accounts[0].Heroes[0].LastPlayed == DateTimeOffset.FromUnixTimeSeconds(60)
            && PlayRun.ClassLabel(accounts[0].Heroes[0].Class) == "Demon Hunter", "heroes listed");
        Fails(() => PlayRun.ParseHeroes("{\"schema\":1,\"command\":\"heroes\",\"ok\":false,\"code\":\"setup_required\"}"),
            "heroes failure");
        Expect(!accounts[0].HasPassword && PlayRun.ParseHeroes("{\"schema\":1,\"command\":\"heroes\",\"ok\":true," +
            "\"code\":\"heroes_listed\",\"accounts\":[{\"id\":2,\"name\":\"Bryn\",\"hasPassword\":true,\"heroes\":[]}]}")
            is [{ Name: "Bryn", HasPassword: true }], "account password flag");
        Expect(PlayRun.ParseAccountChange("{\"schema\":1,\"command\":\"account\",\"ok\":true,\"code\":\"account_created\",\"accountId\":2}")
            == "account_created", "account created");
        Fails(() => PlayRun.ParseAccountChange("{\"schema\":1,\"command\":\"account\",\"ok\":false,\"code\":\"account_exists\"}"),
            "account exists refused");
        Fails(() => PlayRun.ParseAccountChange("{\"schema\":1,\"command\":\"heroes\",\"ok\":true,\"code\":\"account_created\"}"),
            "account rejects other commands");

        var instance = PathOf("play instance");
        Directory.CreateDirectory(instance);
        File.WriteAllText(Path.Combine(instance, PlayRun.ConfigFile), "{\"Schema\":1,\"Python\":\"py\"}");
        var root = Path.GetFullPath(instance);
        PlayRun.WriteConfig(instance, new(Path.Combine(root, "a"), Path.Combine(root, "b.exe"), Path.Combine(root, "c"), Path.Combine(root, "d")));
        var config = PlayRun.ReadConfig(instance);
        Expect(config != null && config.Checkout == Path.Combine(root, "a").Replace('\\', '/')
            && File.ReadAllText(Path.Combine(instance, PlayRun.ConfigFile)).Contains("\"Python\": \"py\""), "play.json written, extra keys kept");
        Fails(() => PlayRun.WriteConfig(instance, new("relative", "b", "c", "d")), "play.json needs full paths");
        var friend = Path.Combine(root, "friend");
        PlayRun.WriteConfig(friend, new(Path.Combine(root, "a"), Path.Combine(root, "b.exe"), "", ""), joining: true);
        Expect(PlayRun.ReadConfig(friend) is { GameData: "", Decomp: "" }
            && !File.ReadAllText(Path.Combine(friend, PlayRun.ConfigFile)).Contains("Decomp"), "joining needs no game data or Decomp");
        Fails(() => PlayRun.WriteConfig(friend, new(Path.Combine(root, "a"), Path.Combine(root, "b.exe"), "", "")), "playing needs game data");
        Fails(() => PlayRun.WriteConfig(friend, new("", Path.Combine(root, "b.exe"), "", ""), joining: true), "joining needs the launcher");

        File.WriteAllText(Path.Combine(instance, PlayRun.ConfigFile), "{\"Schema\":1,\"Python\":\"py\",\"GameServer\":\"old\",\"Launcher\":\"old\"}");
        PlayRun.WriteConfig(instance, new(Path.Combine(root, "a"), Path.Combine(root, "b.exe"), Path.Combine(root, "c"), Path.Combine(root, "d")),
            python: Path.Combine(root, "python.exe"));
        var managed = File.ReadAllText(Path.Combine(instance, PlayRun.ConfigFile));
        Expect(managed.Contains("python.exe") && !managed.Contains("old"), "managed server files replace a developer's programs");

        // The managed game server: source sync, content digest and state.
        static ZipArchive Zip(params (string Name, string Text)[] files)
        {
            var stream = new MemoryStream();
            using (var zip = new ZipArchive(stream, ZipArchiveMode.Create, true))
                foreach (var (name, text) in files)
                {
                    using var writer = new StreamWriter(zip.CreateEntry(name).Open());
                    writer.Write(text);
                }
            return new ZipArchive(stream);
        }
        var source = Path.Combine(root, "source");
        GameServer.Sync(Zip(("top/a.txt", "one"), ("top/sub/b.txt", "two")), source, 1, default);
        var kept = new DateTime(2020, 1, 2, 3, 4, 6, DateTimeKind.Utc);
        File.SetLastWriteTimeUtc(Path.Combine(source, "a.txt"), kept);
        File.WriteAllText(Path.Combine(source, "generated.inc"), "mine");
        GameServer.Sync(Zip(("top/a.txt", "one"), ("top/c.txt", "new")), source, 1, default);
        Expect(File.GetLastWriteTimeUtc(Path.Combine(source, "a.txt")) == kept, "unchanged source keeps its time");
        Expect(File.ReadAllText(Path.Combine(source, "c.txt")) == "new" && !File.Exists(Path.Combine(source, "sub", "b.txt"))
            && File.ReadAllText(Path.Combine(source, "generated.inc")) == "mine", "source update adds, removes and keeps generated files");
        Fails(() => GameServer.Sync(Zip(("top/../../x.txt", "bad")), source, 1, default), "source outside its folder refused");
        var digest = GameServer.Digest(Zip(("p/b", "2"), ("p/a", "1")), _ => true, 1);
        Expect(digest == GameServer.Digest(Zip(("a", "1"), ("b", "2")), _ => true) && digest != GameServer.Digest(Zip(("a", "1"), ("b", "3")), _ => true),
            "source digest depends on names and contents only");
        Expect(digest == "e2cb7a5e828b2a312d5da6cda64ff26cd2b30f11751826412717d51976f8d425", "source digest matches tools/decomp_pin.py");
        var game = Path.Combine(root, "switch game");
        Directory.CreateDirectory(Path.Combine(game, "romfs"));
        Expect(new GameServer(root).Check(Path.Combine(game, "romfs")) == GameServer.State.NoGame, "game server needs the game's program");
        Directory.CreateDirectory(Path.Combine(game, "exefs"));
        File.WriteAllText(Path.Combine(game, "exefs", "main"), "synthetic");
        Expect(GameServer.Program(Path.Combine(game, "romfs")) == Path.Combine(game, "exefs", "main") && GameServer.Program(game) != null
            && new GameServer(root).Check(game) == GameServer.State.Missing, "game's program found beside romfs");

        foreach (var run in new[] { "20261220-101500", "20261221-080000", "notes" })
            Directory.CreateDirectory(Path.Combine(instance, "logs", run));
        Expect(PlayRun.Runs(instance) is ["20261221-080000", "20261220-101500"], "runs newest first");
        var log = Path.Combine(instance, "logs", "20261221-080000", "game.log");
        File.WriteAllLines(log, Enumerable.Range(1, 1000).Select(i => $"line {i}"));
        using (new FileStream(log, FileMode.Open, FileAccess.ReadWrite, FileShare.ReadWrite))
        {
            var tail = PlayRun.Tail(log, 10).Split(Environment.NewLine);
            Expect(tail.Length == 10 && tail[^2] == "line 1000", "log tail while the program writes");
        }
    }
    InstallationChecks.Run(PathOf("installation tests"), Expect, Fails);
    if (args is ["--installations"]) return;
    UpdateChecks.Run(PathOf("updates"), Expect);
    if (args is ["--updates"]) return;
    if (OperatingSystem.IsWindows())
    {
        var desktopFolder = Directory.CreateDirectory(PathOf("test desktop")).FullName;
        var shortcutPath = Path.Combine(desktopFolder, "D3TownPortal.lnk");
        var targetExe = Environment.ProcessPath!;
        Expect(DesktopShortcut.Create(desktopFolder, targetExe), "create real Windows shortcut in isolated desktop");
        var shell = Activator.CreateInstance(Type.GetTypeFromProgID("WScript.Shell", true)!)!;
        dynamic link = ((dynamic)shell).CreateShortcut(shortcutPath);
        Expect((string)link.TargetPath == targetExe && (string)link.WorkingDirectory == Path.GetDirectoryName(targetExe)
            && (string)link.Arguments == "", "shortcut targets executable with correct working directory");
        System.Runtime.InteropServices.Marshal.FinalReleaseComObject((object)link);
        System.Runtime.InteropServices.Marshal.FinalReleaseComObject(shell);
        var originalLink = Setup.Hash(shortcutPath);
        Expect(!DesktopShortcut.Create(desktopFolder, targetExe) && originalLink == Setup.Hash(shortcutPath)
            && Directory.GetFiles(desktopFolder).Length == 1, "shortcut creation never overwrites existing link");

        using var shutdown = new CancellationTokenSource();
        using var signal = new AutoResetEvent(false);
        var channel = "TownPortalTest." + Guid.NewGuid().ToString("N");
        var listener = DesktopActivation.Listen(channel, () => signal.Set(), shutdown.Token);
        for (int launch = 0; launch < 2; launch++)
        {
            using var secondLaunch = System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(targetExe)
            {
                UseShellExecute = false, CreateNoWindow = true, ArgumentList = { "--notify", channel }
            })!;
            Expect(secondLaunch.WaitForExit(8000) && secondLaunch.ExitCode == 0, "secondary launch exits successfully");
            Expect(signal.WaitOne(3000),
                "separate launch signals original instance");
        }
        shutdown.Cancel();
        Expect(listener.Wait(3000), "activation listener stops promptly");
    }
    var privateDir = PathOf("private log");
    var journal = new ActivityLog(privateDir);
    const string privateText = @"C:\Users\PrivatePlayer\game alice@example.invalid token=TOPSECRET";
    var privatePlan = new Plan { Version = privateText, Packs = privateText, Platform = privateText, Folder = privateText };
    journal.Fail(Operation.CustomPacks, new FileNotFoundException(privateText));
    var problem = new Requirement(privateText, RequirementState.Missing, privateText);
    journal.Checks(new Requirements(problem, problem, problem, problem, problem, false));
    var logFile = Path.Combine(privateDir, "activity.jsonl");
    Expect(!File.ReadAllText(logFile).Contains("PrivatePlayer") && !File.ReadAllText(logFile).Contains("TOPSECRET"),
        "raw exception and check details never persisted");
    File.AppendAllText(logFile, "broken TOPSECRET\n" + File.ReadLines(logFile).First().Replace("}", ",\"Summary\":\"TOPSECRET\"}") + "\n");
    var reopened = new ActivityLog(privateDir);
    var safeReport = reopened.Report(privatePlan);
    Expect(reopened.StorageIssue && reopened.Recent().Length == 7 && safeReport.Contains("Missing File"),
        "reopens structured log and skips damaged records");
    Expect(!safeReport.Contains("TOPSECRET") && !safeReport.Contains("PrivatePlayer") && !safeReport.Contains("alice@") &&
        !safeReport.Contains("Users") && !safeReport.Contains("private log"), "preview excludes injected text, personal data and paths");
    Expect(new ActivityLog(PathOf("another workspace")).Recent().Length == 0, "log history isolated");
    File.WriteAllText(logFile, new string(' ', 131072));
    reopened.Write(Operation.Setup, Outcome.Started);
    Expect(File.Exists(logFile + ".1") && new FileInfo(logFile).Length < 1024, "activity log rotates");
    var unwritable = new ActivityLog(logFile);
    unwritable.Write(Operation.Setup, Outcome.Started);
    Expect(unwritable.StorageIssue && unwritable.Recent().Length == 1, "unwritable log keeps in-memory events");
    var setup = new Setup(PathOf("user one"));
    var plan = setup.Load();
    plan.Pc = "";
    plan.Mode = Route.Custom;
    plan.Folder = PathOf("custom server");
    plan.Page = Step.Review;
    setup.Save(plan);
    Expect(setup.Load().Folder == plan.Folder && setup.Load().Page == Step.Review, "resume saved choices");
    var events = new Progress<string>();
    var token = CancellationToken.None;
    setup.Prepare(plan, events, token).GetAwaiter().GetResult();
    Expect(setup.Verify(plan, token).Result == "stopped" && plan.Complete, "verified offline installation");
    var path = plan.Installed;
    var original = plan.Digest;
    File.WriteAllText(path, "broken");
    setup.Prepare(plan, events, token).GetAwaiter().GetResult();
    Expect(Setup.Hash(path) == original && Directory.EnumerateFiles(plan.Folder, "*.bak").Any(), "repair with backup");
    Expect(setup.Backups().Single().Reason == "Before server setup", "backup before server repair");
    var savedConfig = File.ReadAllText(Path.Combine(setup.Instance, DataConfig.Filename));
    Expect(!savedConfig.Contains("Installed") && !savedConfig.Contains("Advanced") && !savedConfig.Contains("Digest"),
        "Sanctuary config contains no launcher state");
    File.Delete(Path.Combine(setup.Instance, DataConfig.Filename));
    Expect(setup.Load().Complete && DataConfig.Read(setup.Instance).Platform == "None",
        "existing launcher choices migrate to the instance");
    var other = new Plan { Mode = Route.Existing, Existing = path };
    setup.Prepare(other, events, token).GetAwaiter().GetResult();
    Expect(other.Digest == original, "existing installation");
    var primary = setup.Instance;
    var originalSettings = setup.Load();
    originalSettings.Packs = PathOf("shared");
    originalSettings.PackOrder = [new("high.json", true), new("low.json", false)];
    originalSettings.Platform = "Switch";
    originalSettings.Base = PathOf("game");
    setup.Save(originalSettings);
    setup.Create("Test copy", true, token).GetAwaiter().GetResult();
    var duplicateId = setup.Current.Id;
    Expect(setup.Instance != primary && File.Exists(Path.Combine(setup.Instance, "management-v1")) &&
        setup.Load().Installed == path && setup.Load().Base == originalSettings.Base &&
        DataConfig.Read(setup.Instance).PackOrder.SequenceEqual(originalSettings.PackOrder),
        "duplicate has its own configured instance and shared source paths");
    Expect(setup.Backups().Length == 0, "backups are private to each workspace");
    setup.Rename(duplicateId, "Patch test");
    Expect(new Setup(setup.Home).Current.Name == "Patch test", "remember active workspace after restart");
    Fails(() => setup.Rename(duplicateId, " default "), "reject duplicate workspace name");
    Fails(() => setup.SetRemoved(duplicateId, true), "protect active workspace");
    var changed = setup.Load();
    changed.PackOrder = [new("low.json", true)];
    changed.Base = PathOf("different");
    setup.Save(changed);
    var autoBackup = setup.Backups().Single();
    setup.Save(changed, false);
    setup.Save(changed);
    Expect(setup.Backups().Length == 1, "navigation and no-op saves skip automatic backups");
    setup.Restore(autoBackup);
    Expect(setup.Load().PackOrder.SequenceEqual(originalSettings.PackOrder) &&
        DataConfig.Read(setup.Instance).Base == originalSettings.Base, "restore both launcher and Sanctuary selections");
    var undo = setup.Backups().Single(b => b.Reason == "Before restore");
    setup.Restore(undo);
    Expect(setup.Load().Base == changed.Base, "undo a restored configuration");
    using (File.Open(Path.Combine(setup.Instance, "instance.lock"), FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None))
    {
        Fails(() => setup.Switch("default"), "running workspace blocks switching");
        Fails(() => setup.Restore(autoBackup), "running workspace blocks restore");
    }
    var portable = setup.Export();
    Expect(!portable.Contains("Digest") && !portable.Contains("Installed") && !portable.Contains("Existing"),
        "portable exports omit executable trust and installation");
    var imported = Setup.Import(portable);
    Fails(() => Setup.Import(portable.Replace("\"Schema\"", "\"Installed\":\"bad\",\"Schema\"")), "untrusted executable field rejected");
    setup.Switch("default");
    Expect(setup.Instance == primary && setup.Load().Base == originalSettings.Base, "legacy instance unaffected by duplicate");
    setup.SetRemoved(duplicateId, true);
    Fails(() => setup.Switch(duplicateId), "removed workspace hidden");
    setup.SetRemoved(duplicateId, false);
    setup.Switch(duplicateId);
    Expect(setup.Backups().Length == 3, "recover removed workspace with history");
    File.WriteAllText(Path.Combine(setup.Home, "backups", duplicateId, autoBackup.File), "damaged");
    Fails(() => setup.Restore(autoBackup), "damaged snapshot rejected");
    Expect(setup.Backups().Count(b => !b.Valid) == 1 && setup.Load().Base == changed.Base,
        "damaged backup leaves current workspace intact");
    setup.Create("Fresh", false, token).GetAwaiter().GetResult();
    Expect(setup.Load().Platform == "None" && setup.Load().PackOrder.Length == 0 && setup.Load().Packs == "",
        "new workspace starts without selected data");
    setup.Create("Imported", false, token, imported).GetAwaiter().GetResult();
    Expect(setup.Load().Base == changed.Base && setup.Load().PackOrder.SequenceEqual(changed.PackOrder),
        "import recreates a configuration in a separate instance");
    setup.Switch("default");
    originalSettings.Packs = originalSettings.Base = "";
    originalSettings.Platform = "None";
    originalSettings.PackOrder = [];
    setup.Save(originalSettings);
    var dir = Directory.CreateDirectory(PathOf("other"));
    var unknown = Path.Combine(dir.FullName, "d3sanctuary.exe");
    File.WriteAllText(unknown, "keep");
    plan.Folder = dir.FullName;
    Fails(() => setup.CheckInstall(plan), "unrelated file protected");
    Expect(File.ReadAllText(unknown) == "keep", "preserved contents");
    var pack = Catalog.Load(Path.GetFullPath("examples/packs"));
    Expect(pack.Count == 8 && pack.Single(x => x.Key == "behavior/patrol").Owner == "summer", "custom pack override");
    var bad = Directory.CreateDirectory(PathOf("bad pack"));
    File.WriteAllText(Path.Combine(bad.FullName, "a.json"), """{"schema":1,"pack":"x","datasets":{"foo":{"id":{"file":"../other"}}}}""");
    Fails(() => Catalog.Load(bad.FullName), "external reference rejected");
    var console = new Plan { Platform = "Switch", Base = PathOf("data") };
    void Fixture(string name)
    {
        var file = PathOf(name);
        Directory.CreateDirectory(Path.GetDirectoryName(file)!);
        using var writer = new BinaryWriter(File.Create(file));
        var nameBytes = "Monster\\Grove.mon\0"u8.ToArray();
        writer.Write(0xA1B2C3D4u);
        writer.Write(7);
        writer.Write(100L);
        writer.Write(8);
        writer.Write(1);
        writer.Write(0);
        writer.Write(84 + nameBytes.Length);
        writer.BaseStream.Position = 60;
        writer.Write(65536);
        writer.Write(16384);
        writer.BaseStream.Position = 80;
        writer.Write(0);
        writer.Write(nameBytes);
        writer.Write(new byte[100]);
    }
    var library = PathOf("games");
    var pcGame = Path.GetFullPath(PathOf("games/windows/client"));
    var buildId = new string('a', 32);
    Fixture("games/windows/client/x64/Diablo III64.exe");
    Fixture("games/windows/client/Data/data/data.001");
    Fixture("games/windows/client/Data/data/sample.idx");
    var configFolder = Directory.CreateDirectory(Path.Combine(pcGame, "Data/config/aa/aa"));
    File.WriteAllText(Path.Combine(configFolder.FullName, buildId),
        $"build-uid = d3\nbuild-name = 99920_Win32_2_8_0_RC\nroot = {buildId}\nencoding = {buildId} {buildId}");
    File.WriteAllText(Path.Combine(pcGame, ".build.info"), $"Active|Build Key|Version\n1|{buildId}|2.8.0.99920");
    Fixture("games/Switch/Diablo/game/romfs/CPKs/Common.cpk");
    Fixture("games/Switch/Diablo/game/romfs/Update/CPKs/Patch2_7_7.cpk");
    Fixture("games/PS4/DiabloIII/CUSA00242/CPKs/Common.cpk");
    Fixture("games/PS4/DiabloIII/CUSA00242-patch/CPKs/Common.cpk");
    Fixture("games/PS4/DiabloIII/CUSA00242-patch/Update/CPKs/Patch2_7_7.cpk");
    Fixture("games/unrelated/.build.info");
    var discovered = GameDiscovery.Scan(library, false, token);
    Expect(discovered.Games.Length == 3 && discovered.Games.All(g => g.Ready) &&
        discovered.Games.Single(g => g.Pc).Folder == pcGame, "one library discovers PC and both consoles without counting patch twice");
    var psGame = discovered.Games.Single(g => g.Platform == "PS4");
    Expect(psGame.Update == psGame.Folder + "-patch", "scan pairs matching PS4 patch");
    var discoveryDraft = new Plan { ConsoleIndex = "old", Packs = "packs", Pc = "current" };
    psGame.Apply(discoveryDraft);
    Expect(discoveryDraft.Pc == "current" && discoveryDraft.Packs == "packs" && discoveryDraft.ConsoleIndex == "" &&
        Sources.CheckConsole(discoveryDraft).Contains("PS4"), "applying discovered console preserves PC and packs and clears stale index");
    Expect(GameDiscovery.Scan(psGame.Folder, false, token).Games.Single().Ready, "scan supports a base folder directly");

    // The two folders that a player chooses, and the mistakes that are easy to make.
    var choice = new Plan();
    var files = GameChoice.Files(Edition.Current);
    var switchGame = Path.GetFullPath(PathOf("games/Switch/Diablo/game"));
    Expect(files.All(f => GameChoice.Problem(f, choice) == f.Missing) && !GameChoice.Ready(choice), "missing games are explained");
    void Refuses(int file, string folder, string words, string title)
    {
        try { files[file].Choose(choice, folder); }
        catch (InvalidDataException e) { Expect(e.Message.Contains(words) && !GameChoice.Ready(choice), title); return; }
        throw new Exception("Expected refusal: " + title);
    }
    Refuses(0, switchGame, "Diablo III was not found", "another folder is not the PC game");
    var program = Path.Combine(pcGame, "x64", "Diablo III64.exe");
    File.Move(program, program + ".away");
    File.WriteAllText(Path.Combine(pcGame, "Diablo III.exe"), "synthetic");
    Refuses(0, pcGame, "64-bit", "PC game without its 64-bit program");
    File.Delete(Path.Combine(pcGame, "Diablo III.exe"));
    File.Move(program + ".away", program);
    files[0].Choose(choice, Path.Combine(pcGame, "x64"));
    Expect(choice.Pc == pcGame && GameChoice.Ready(choice, joining: true) && !GameChoice.Ready(choice), "a folder inside the PC game is enough, and joining needs no more");
    Refuses(1, psGame.Folder, "Switch 2.7.7", "PS4 game cannot play");
    Refuses(1, switchGame, "exefs", "Switch game without exefs");
    var packedGame = Directory.CreateDirectory(PathOf("packed game")).FullName;
    File.WriteAllText(Path.Combine(packedGame, "Diablo.nsp"), "synthetic");
    Refuses(1, packedGame, "still packed (Diablo.nsp)", "packed Switch game");
    Expect(choice.Platform == "None" && choice.Base == "", "a refused folder changes nothing");
    Directory.CreateDirectory(Path.Combine(switchGame, "exefs"));
    File.WriteAllText(Path.Combine(switchGame, "exefs", "main"), "synthetic");
    foreach (var part in new[] { "", "exefs", "romfs", "romfs/CPKs" })
    {
        choice.Platform = "None";
        choice.Base = "";
        files[1].Choose(choice, Path.GetFullPath(Path.Combine(switchGame, part)));
        Expect(GameChoice.Ready(choice), $"Switch game from {(part == "" ? "its own folder" : part)}");
    }
    Directory.Delete(Path.Combine(switchGame, "exefs"), true);

    // The original game asks for two other folders, and the current game's folders do not count for it.
    files = GameChoice.Files(Edition.Original);
    var currentPc = choice.Pc;
    choice.Edition = Edition.Original;
    Expect(files.All(f => GameChoice.Problem(f, choice) == f.Missing) && !GameChoice.Ready(choice) && !GameChoice.Ready(choice, joining: true),
        "the original game needs its own two folders");
    Refuses(0, switchGame, "1.0.8", "another folder is not the original PC game");
    var otherPc = Directory.CreateDirectory(PathOf("other original")).FullName;
    File.WriteAllText(Path.Combine(otherPc, "Diablo III.exe"), "synthetic");
    Refuses(0, otherPc, "1.0.8.16603", "original PC game of another version");
    var disc = Directory.CreateDirectory(PathOf("disc")).FullName;
    Refuses(1, disc, "PS3_GAME", "a folder without a PS3 game");
    File.WriteAllText(Path.Combine(disc, "Diablo.iso"), "synthetic");
    Refuses(1, disc, "still packed (Diablo.iso)", "packed PS3 game");
    Directory.CreateDirectory(Path.Combine(disc, "PS3_GAME", "USRDIR", "CPKs"));
    Refuses(1, disc, "not complete", "PS3 game without its archives");
    Expect(choice.OriginalPc == "" && choice.OriginalPs3 == "" && choice.Pc == currentPc, "refused original folders change nothing");
    Fixture("games/old/Diablo III.exe");
    File.WriteAllText(PathOf("games/old/.build.info"), $"Active|Build Key|Version\n1|{buildId}|1.0");
    Fixture("games/other/romfs/CPKs/Common.cpk");
    Fixture("games/unknown/CPKs/Common.cpk");
    var incomplete = GameDiscovery.Scan(library, false, token);
    Expect(incomplete.Games.Count(g => !g.Ready) == 3 && incomplete.Games.Count(g => g.Ready) == 3,
        "unsupported client, missing patch and ambiguous console are separate from usable results");
    Fails(() => incomplete.Games.First(g => !g.Ready).Apply(discoveryDraft), "broken installs cannot be selected");
    Expect(GameDiscovery.Scan(PathOf("games/unrelated"), false, token).Games.Length == 0, "unrelated manifest ignored");
    try { GameDiscovery.Scan(library, false, new CancellationToken(true)); throw new Exception("scan ignored cancellation"); }
    catch (OperationCanceledException) { Expect(true, "cancel discovery"); }

    var parent = new Plan { Platform = "PS4", Base = PathOf("unpacked") };
    Fixture("unpacked/CUSA00242/CPKs/Common.cpk");
    Fixture("unpacked/CUSA00242-patch/CPKs/Common.cpk");
    Fixture("unpacked/CUSA00242-patch/Update/CPKs/Patch2_7_7.cpk");
    Expect(Sources.InspectConsole(parent).Update == Path.Combine(parent.Base, "CUSA00242-patch"),
        "unpacked parent finds PS4 base and matching update");
    Expect(Sources.DetectPlatform(parent.Base) == "PS4", "automatic PS4 selection");
    Fixture("unpacked/CUSA00433/CPKs/Common.cpk");
    Fails(() => Sources.InspectConsole(parent), "multiple PS4 folders require explicit choice");
    Fixture("data/romfs/CPKs/Common.cpk");
    Fails(() => Sources.CheckData(console), "missing update");
    Fixture("data/romfs/Update/CPKs/Patch2_7_7.cpk");
    Expect(Sources.DetectPlatform(console.Base) == "Switch", "automatic Switch selection");
    var noIndex = Preparation.ConsoleData(console, out var noIndexSummary);
    Expect(noIndexSummary.Contains("2 file entries") && noIndexSummary.Contains("No ID index"), "Switch files without external index");
    File.WriteAllText(PathOf("invalid.cpk"), "invalid");
    Fails(() => GameFiles.DirectoryNames(PathOf("invalid.cpk"), token), "invalid game directory rejected");
    Expect(Sources.CheckData(console).Contains("Switch"), "Switch layout");
    Fixture("update/CPKs/Common.cpk");
    Fixture("update/Update/CPKs/Patch2_7_7.cpk");
    console.Platform = "PS4";
    console.Update = PathOf("update");
    Expect(Sources.CheckData(console).Contains("1 base"), "split PS4 layout");
    var index = PathOf("update/coretoc.dat");
    using (var writer = new BinaryWriter(File.Create(index)))
    {
        writer.BaseStream.Position = 25 * 4;
        writer.Write(2);
        writer.BaseStream.Position = 844;
        foreach (var id in new[] { 10, 20 })
        {
            writer.Write(25);
            writer.Write(id);
            writer.Write(id == 10 ? 0 : 13);
        }
        writer.Write("Grove Beetle\0Ash Moth\0"u8);
    }
    var priority = Directory.CreateDirectory(PathOf("priority")).FullName;
    File.WriteAllText(Path.Combine(priority, "01.json"), """{"schema":1,"pack":"first","datasets":{"sno.25":{"10":{"value":1}}}}""");
    File.WriteAllText(Path.Combine(priority, "02.json"), """{"schema":1,"pack":"second","datasets":{"sno.25":{"10":{"value":2}}}}""");
    Fails(() => Catalog.Load(priority), "unmanaged conflicts require explicit approval");
    console.Packs = priority;
    console.PackOrder = [new("01.json", true), new("02.json", true)];
    var loose = Directory.CreateDirectory(PathOf("data/metadata/Monster"));
    using (var writer = new BinaryWriter(File.Create(Path.Combine(loose.FullName, "Grove.mon"))))
    {
        writer.Write(0xDEADBEEFu);
        writer.BaseStream.Position = 16;
        writer.Write(10);
        writer.Write(123);
    }
    var exported = new Plan { Platform = "Loose", Base = PathOf("data/metadata"), ConsoleIndex = index };
    var exportReport = CoverageReport.Inspect(exported);
    Expect(exportReport.Missing == 1 && exportReport.Remaining == 2 &&
        exportReport.View.Records(false, true, false).Single(r => r.Provider == "Missing").Key == "sno.25/20",
        "loose coverage counts only actual missing IDs");
    exported.Packs = priority;
    exported.PackOrder = console.PackOrder;
    Expect(CoverageReport.Inspect(exported).Replaced == 1, "loose records respect custom winners");
    var project = PathOf("project");
    var folder = Path.Combine(project, "save", "2.7.7", "loose");
    foreach (var item in new[] { "Worlds/10.wrl", "Font/enUS/10.fnt", "Font/frFR/10.fnt" })
    {
        var dest = Path.Combine(folder, item);
        Directory.CreateDirectory(Path.GetDirectoryName(dest)!);
        File.Copy(Path.Combine(loose.FullName, "Grove.mon"), dest);
    }
    Expect(Sources.DetectPlatform(project) == "Loose", "recognize loose save export");
    foreach (var system in new[] { "PS4", "Switch", "Loose" })
    {
        var fromFolder = new Plan { Platform = system, Base = project };
        var catalog = System.Text.Json.JsonSerializer.Deserialize<GameCatalog>(Preparation.ConsoleData(fromFolder, out _))!;
        Expect(catalog.Definitions.Count == 3 && catalog.Definitions["sno.48/10"].Gzip != null &&
            catalog.Definitions.ContainsKey("sno.19/10@frFR"), $"{system} loose import preserves localized versions");
    }
    var prep = new Preparation(PathOf("prepared-test"));
    prep.Run(console, events, token);
    string Probe(string key) => Processes.CheckData(path, prep.Folder, key, token).GetAwaiter().GetResult();
    Expect(Probe("sno.25/10").Contains("Pack value  ·  Bytes loaded 1  ·  Sources 3"),
        "native provider resolves two packs above original loose data");
    Fails(() => Probe("sno.25/20"), "native provider reports indexed only");
    var disabled = console.Copy();
    disabled.PackOrder = [new("01.json", false), new("02.json", false)];
    prep.Run(disabled, events, token, console: false);
    Expect(Probe("sno.25/10").StartsWith("Loose file"), "disabling both packs restores original");
    prep.Run(new Plan(), events, token);
    Fails(() => Probe("sno.25/10"), "disconnect clears provider mappings");
    prep.Run(console, events, token);
    var preparedConsole = Path.Combine(prep.Folder, Preparation.ConsoleFile);
    var preparedPacks = Path.Combine(prep.Folder, Preparation.PackFile);
    using (var json = System.Text.Json.JsonDocument.Parse(File.ReadAllText(preparedPacks)))
    {
        var winner = json.RootElement.GetProperty("Records").EnumerateArray().Single();
        Expect(winner.GetProperty("Owner").GetString() == "first" && winner.GetProperty("Value").GetInt32() == 1,
            "prepared catalog stores only winning values");
    }
    using (var game = System.Text.Json.JsonDocument.Parse(File.ReadAllBytes(preparedConsole)))
    {
        Expect(game.RootElement.GetProperty("Archives")[0].GetProperty("Names")[0].GetString() == "Monster/Grove.mon",
            "archive file directory built from folder");
        Expect(game.RootElement.GetProperty("Definitions").GetProperty("sno.25/10").GetProperty("Length").GetInt64() == 24,
            "loose definition indexed by embedded ID");
    }
    var savedGame = GameCatalog.Read(prep.Folder, console);
    using (var compressed = new MemoryStream(savedGame.Definitions["sno.25/10"].Gzip!))
    using (var stream = new System.IO.Compression.GZipStream(compressed, System.IO.Compression.CompressionMode.Decompress))
    using (var restored = new MemoryStream())
    {
        stream.CopyTo(restored);
        Expect(restored.ToArray().SequenceEqual(File.ReadAllBytes(Path.Combine(loose.FullName, "Grove.mon"))),
            "built monster definition round-trips including its payload");
    }
    var before = File.GetLastWriteTimeUtc(preparedConsole);
    var invalid = console.Copy();
    invalid.PackOrder = [new("absent.json", true)];
    Fails(() => prep.Run(invalid, events, token), "invalid pack stops preparation");
    Expect(prep.Current(Preparation.PackFile, Preparation.Packs(console, out _)), "previous pack catalog preserved");
    try { prep.Run(console, events, new CancellationToken(true)); throw new Exception("expected cancellation"); }
    catch (OperationCanceledException) { }
    prep.Run(console, events, token);
    Expect(File.GetLastWriteTimeUtc(preparedConsole) == before, "retry reuses completed console stage");
    Fixture("nested/game/romfs/CPKs/Common.cpk");
    Fixture("nested/game/romfs/Update/CPKs/Patch2_7_7.cpk");
    var nested = new Plan { Platform = "Switch", Base = PathOf("nested") };
    Directory.CreateDirectory(PathOf("nested/metadata"));
    File.Copy(index, PathOf("nested/metadata/coretoc.dat"));
    Expect(Sources.CheckData(nested).Contains("2 indexed records"), "automatic nested game and index discovery");
    var view = SourceView.Inspect(console, Catalog.Resolve(console));
    var match = view.Records(true, true, true).Single();
    Expect(match.Detail.Contains("first  >  second  >  PS4 index") && match.Key == "sno.25/10", "custom and console priority chain");
    Expect(view.Records(false, true, false).Single().Key == "sno.25/20", "unmodified console record");
    Expect(view.Console!.Files.Any(a => a.Source == "Update"), "archive provenance");
    var coverage = CoverageReport.Inspect(console);
    Expect(coverage.Measured && coverage.Total == 2 && coverage.Percentage == "50%" &&
        coverage.Replaced == 1 && coverage.Remaining == 1 && coverage.Missing == 0, "overlapping enabled packs count once");
    Expect(coverage.Groups.Single().Name == "Monster" && coverage.Groups.Single().Remaining == 1, "category coverage");
    var reference = console.Copy();
    reference.Platform = "None";
    reference.ConsoleIndex = index;
    coverage = CoverageReport.Inspect(reference);
    Expect(coverage.Missing == 1 && coverage.View.Records(false, true, false).Single().Provider == "Missing",
        "index without console archives identifies missing IDs");
    Expect(CoverageReport.Percent(1, 215319) == "<0.1%" && CoverageReport.Percent(215318, 215319) == ">99.9%",
        "small and near-complete percentages stay distinct");
    reference.PackOrder = [new("lost.json", true)];
    Expect(!CoverageReport.Inspect(reference).Measured && CoverageReport.Inspect(reference).PackErrors.Count == 1,
        "missing enabled pack blocks misleading coverage");
    console.PackOrder = [new("02.json", false), new("01.json", false)];
    view = SourceView.Inspect(console, Catalog.Resolve(console));
    Expect(view.Records(true, true, false).Count() == 2 && view.Custom.Winners.Count == 0, "disabled packs expose console records");
    Expect(CoverageReport.Inspect(console).Percentage == "0%", "disabled packs are excluded");
    File.WriteAllText(Path.Combine(priority, "03.json"), "invalid");
    Expect(Catalog.Resolve(console).Enabled == 0, "later additions start disabled");
    var goodIndex = File.ReadAllBytes(index);
    File.WriteAllText(index, "bad");
    Fails(() => ConsoleIndex.Read(index), "invalid index rejected");
    Expect(SourceView.Inspect(console, Catalog.Resolve(console)).Index.Count == 0, "no invented console matches");
    Expect(CoverageReport.Inspect(console).Percentage == "Unknown", "no percentage for unreadable index");
    File.WriteAllBytes(index, goodIndex);
    using (var partial = File.OpenWrite(index))
    {
        partial.Position = (140 + 25) * 4;
        partial.Write(BitConverter.GetBytes(5));
    }
    coverage = CoverageReport.Inspect(console);
    Expect(coverage.Unlisted == 3 && coverage.Total == 2, "unlisted IDs stay out of denominator");
    File.WriteAllBytes(index, goodIndex);
    var gamesAt = Array.IndexOf(args, "--games");
    if (gamesAt >= 0)
    {
        foreach (var platform in new[] { "Switch", "PS4" })
        {
            var root = Sources.LocateGame(Path.Combine(args[gamesAt + 1], platform));
            var source = new Plan { Base = root, Platform = Sources.DetectPlatform(root) };
            var bytes = Preparation.ConsoleData(source, out var detail);
            Expect(source.Platform == platform && bytes.Length > 0, $"Detected {detail}");
        }
    }
    var looseAt = Array.IndexOf(args, "--loose");
    if (looseAt >= 0)
    {
        var root = Path.GetFullPath(args[looseAt + 1]);
        var export = new Plan { Base = root, Platform = Sources.DetectPlatform(root) };
        byte[] nativeMap = [];
        var bytes = Preparation.ConsoleData(export, out var detail, token, map => nativeMap = map);
        var built = System.Text.Json.JsonSerializer.Deserialize<GameCatalog>(bytes)!;
        var scratch = Directory.CreateTempSubdirectory("provider-");
        try
        {
            File.WriteAllBytes(Path.Combine(scratch.FullName, Preparation.ConsoleMap), nativeMap);
            var sample = built.Definitions.FirstOrDefault(p => p.Value.Gzip != null);
            if (sample.Key != null)
            {
                string Load() => Processes.CheckData(path, scratch.FullName, sample.Key, token).GetAwaiter().GetResult();
                Expect(Load().StartsWith("Loose file"), "native provider reads and validates a real loose gameplay record");
                var parts = sample.Key.Split('/');
                var packJson = new { schema = 1, pack = "test", datasets = new Dictionary<string, object> {
                    [parts[0]] = new Dictionary<string, object> { [parts[1]] = new { value = 42 } } } };
                File.WriteAllText(Path.Combine(scratch.FullName, "override.json"), System.Text.Json.JsonSerializer.Serialize(packJson));
                Preparation.Packs(new Plan { Packs = scratch.FullName }, out _,
                    map => File.WriteAllBytes(Path.Combine(scratch.FullName, Preparation.PackMap), map));
                Expect(Load().StartsWith("Pack value"), "native provider overrides real gameplay record with a synthetic value");
            }
        }
        finally { scratch.Delete(true); }
        Expect(export.Platform == "Loose" && built.Archives.Length == 0 && built.Definitions.Count > 0,
            $"{detail} · {built.Definitions.Values.Count(d => d.Gzip != null)} gameplay records built");
    }
    var ps4At = Array.IndexOf(args, "--ps4");
    if (ps4At >= 0)
    {
        var ps4 = new Plan { Platform = "PS4", Base = Path.GetFullPath(args[ps4At + 1]) };
        var bytes = Preparation.ConsoleData(ps4, out var detail);
        using var snapshot = System.Text.Json.JsonDocument.Parse(bytes);
        Expect(snapshot.RootElement.GetProperty("Archives").GetArrayLength() > 0, $"{detail} · {bytes.Length:N0} bytes");
    }
    var indexAt = Array.IndexOf(args, "--index");
    if (indexAt >= 0)
    {
        var local = CoverageReport.Inspect(new Plan { ConsoleIndex = Path.GetFullPath(args[indexAt + 1]) });
        Expect(local.Measured && local.Groups.Sum(g => g.Total) == local.Total && local.Missing == local.Total,
            $"local index coverage · {local.Total} IDs across {local.Groups.Count} groups");
    }
    Fails(() => Processes.Decode("{}", "doctor", 0), "malformed management response");
    if (args.Contains("--pc") && Sources.FindPc() != "") Console.WriteLine(Sources.CheckPc(Sources.FindPc()));
    if (args.Contains("--developer"))
    {
        var dev = new Plan { Mode = Route.Developer, Source = Path.GetFullPath("../D3Sanctuary") };
        setup.Prepare(dev, events, token).GetAwaiter().GetResult();
        Expect(dev.Complete, "developer build");
    }

    var upgrades = new Setup(PathOf("upgrade"));
    var legacy = new Plan { Mode = Route.Custom, Folder = PathOf("managed") };
    upgrades.Prepare(legacy, events, token).GetAwaiter().GetResult();
    var bundle = Setup.Bundle ?? throw new Exception("Missing packaged bundle");
    Expect(legacy.BundleRevision == bundle.Revision && upgrades.AvailableUpgrade(legacy) == null,
        "fresh install records bundled revision and needs no upgrade");
    // Give the private test installation a distinct legacy server and companion fixture.
    var legacyTool = Path.Combine(legacy.Folder, "d3data.exe");
    File.AppendAllText(legacy.Installed, "previous local build");
    File.AppendAllText(legacyTool, "previous local build");
    legacy.Digest = Setup.Hash(legacy.Installed);
    legacy.ToolDigest = Setup.Hash(legacyTool);
    legacy.BundleRevision = bundle.Revision + 1;
    Expect(upgrades.AvailableUpgrade(legacy) == null, "never downgrade a newer revision");
    legacy.Version = "20.1.0";
    legacy.BundleRevision = 0;
    Expect(upgrades.AvailableUpgrade(legacy) == null, "never downgrade a newer server version");
    legacy.Version = "0.0.9";
    Expect(upgrades.AvailableUpgrade(legacy) == bundle, "higher semantic version detected");
    legacy.Version = bundle.Version;
    Expect(upgrades.AvailableUpgrade(legacy) == bundle, "legacy version without build stamp detected");
    foreach (var mode in new[] { Route.Existing, Route.Developer })
    {
        var external = legacy.Copy();
        external.Mode = mode;
        Expect(upgrades.AvailableUpgrade(external) == null, $"never upgrade {mode} installation");
    }
    var oldSingle = new Setup(PathOf("old single server"));
    var singlePlan = new Plan();
    oldSingle.Prepare(singlePlan, events, token).GetAwaiter().GetResult();
    Expect(!File.Exists(Path.Combine(oldSingle.DefaultFolder, "d3data.exe")), "single executable install");
    File.AppendAllText(singlePlan.Installed, "previous build");
    singlePlan.Digest = Setup.Hash(singlePlan.Installed);
    singlePlan.ToolDigest = "";
    singlePlan.BundleRevision = 0;
    oldSingle.Save(singlePlan);
    oldSingle.Upgrade(events, token).GetAwaiter().GetResult();
    Expect(oldSingle.Verify(oldSingle.Load(), token).Result == "stopped" &&
        oldSingle.Load().ToolDigest == "", "legacy Express upgrades to native data");
    legacy.BundleRevision = bundle.Revision - 1;
    legacy.Packs = PathOf("missing for upgrade");
    upgrades.Save(legacy);
    var statePath = Path.Combine(upgrades.Home, "setup-v1.json");
    var dataPath = Path.Combine(upgrades.Instance, DataConfig.Filename);
    var originalState = Setup.Hash(statePath);
    var originalData = Setup.Hash(dataPath);
    try
    {
        upgrades.Upgrade(events, token).GetAwaiter().GetResult();
        throw new Exception("Failed data check activated build");
    }
    catch (IOException e)
    {
        Expect(e.Message.Contains("previous server") && e.InnerException is InvalidDataException,
            "candidate fails health check on broken saved source");
    }
    Expect(Setup.Hash(statePath) == originalState && Setup.Hash(dataPath) == originalData &&
        upgrades.Verify(upgrades.Load(), token).Result == "stopped" &&
        !Directory.EnumerateDirectories(Path.Combine(legacy.Folder, "TownPortal-builds")).Any(),
        "rollback preserves settings and running capability and discards failed files");
    legacy.Packs = Path.GetFullPath("examples/packs");
    legacy.PackOrder = Catalog.Discover(legacy).Select(l => new PackChoice(l.Pack.File, true)).ToArray();
    upgrades.Save(legacy);
    originalData = Setup.Hash(dataPath);
    upgrades.Create("Second", true, token).GetAwaiter().GetResult();
    var peer = upgrades.Current.Id;
    upgrades.Switch("default");
    using (File.Open(Path.Combine(upgrades.Instance, "instance.lock"), FileMode.Open, FileAccess.ReadWrite, FileShare.None))
        Fails(() => upgrades.Upgrade(events, token).GetAwaiter().GetResult(), "running instance prevents upgrade");
    using (var stopUpgrade = new CancellationTokenSource())
    {
        var cancelAtHealthCheck = new CancelAtHealthCheck(stopUpgrade);
        try { upgrades.Upgrade(cancelAtHealthCheck, stopUpgrade.Token).GetAwaiter().GetResult(); }
        catch (OperationCanceledException) { }
        Expect(stopUpgrade.IsCancellationRequested && upgrades.Load().Installed == legacy.Installed &&
            !Directory.EnumerateDirectories(Path.Combine(legacy.Folder, "TownPortal-builds")).Any(),
            "cancel after staging keeps previous server and cleans candidate");
    }
    upgrades.Upgrade(events, token).GetAwaiter().GetResult();
    var upgraded = new Setup(upgrades.Home).Load();
    Expect(upgraded.Installed != legacy.Installed && upgrades.Target(upgraded) == upgraded.Installed &&
        upgraded.BundleRevision == bundle.Revision && upgraded.Digest == bundle.Server && upgraded.ToolDigest == "" &&
        upgrades.AvailableUpgrade(upgraded) == null && upgrades.Verify(upgraded, token).Result == "stopped",
        "verified server activated and persists after restart");
    Expect(Setup.Hash(dataPath) == originalData && upgraded.PackOrder.SequenceEqual(legacy.PackOrder) &&
        Setup.Hash(legacy.Installed) == legacy.Digest && Setup.Hash(legacyTool) == legacy.ToolDigest,
        "upgrade keeps pack order, source file and previous executables intact");
    upgrades.Switch(peer);
    Expect(upgrades.Load().Installed == legacy.Installed, "shared workspace stays on original build");
    upgrades.Upgrade(events, token).GetAwaiter().GetResult();
    Expect(upgrades.Load().Installed == upgraded.Installed, "second workspace reuses checked build");
    upgrades.Restore(upgrades.Backups().Single(b => b.Reason == "Before server upgrade"));
    Expect(upgrades.Load().Installed == legacy.Installed && upgrades.Verify(upgrades.Load(), token).Result == "stopped",
        "pre-upgrade snapshot restores previous server selection");

    upgrades.Backup("Trial", "Original pack selection");
    var trial = upgrades.Backups().Single(b => b.Reason == "Trial");
    var backupZip = PathOf("trial.zip");
    upgrades.ExportBackup(trial, backupZip, true, token);
    using (var zip = ZipFile.OpenRead(backupZip))
    using (var info = new StreamReader(zip.GetEntry("backup.json")!.Open()))
        Expect(!info.ReadToEnd().Contains("Installed") && zip.Entries.Count > 1, "portable ZIP excludes server trust and contains packs");
    var transfer = new Setup(PathOf("transfer"));
    var blank = legacy.Copy();
    blank.Packs = "";
    blank.PackOrder = [];
    transfer.Save(blank);
    transfer.ImportBackup(backupZip, token);
    var importedPoint = transfer.Backups().Single();
    var movedPlan = transfer.BackupPlan(importedPoint);
    Expect(importedPoint.Description == "Original pack selection" && !importedPoint.Automatic &&
        movedPlan.Packs.StartsWith(transfer.Home) && transfer.Load().Packs == "" &&
        Catalog.Resolve(movedPlan).Winners.Keys.SequenceEqual(Catalog.Resolve(legacy).Winners.Keys),
        "import stages isolated packs in history without applying them");
    transfer.Restore(importedPoint);
    transfer.SetRetention(1);
    for (int i = 0; i < 4; i++)
    {
        var edit = transfer.Load();
        edit.Pc = PathOf("location" + i);
        transfer.Save(edit);
    }
    Expect(new Setup(transfer.Home).Retention == 1 && transfer.BackupCount == 3 &&
        transfer.Backups().Any(b => b.Reason == "Before restore") &&
        transfer.Backups().Any(b => b.File == importedPoint.File), "retention protects manual snapshots and undo");
    Fails(() => transfer.DeleteBackup(importedPoint with { File = "../" + importedPoint.File }), "reject backup traversal");
    transfer.DeleteBackup(importedPoint);
    Expect(transfer.BackupCount == 2 && transfer.Storage(token).Packs > 0, "deleting a backup keeps managed files");
    upgrades.ExportBackup(trial, backupZip, false, token);
    transfer.ImportBackup(backupZip, token);
    Expect(transfer.BackupPlan(transfer.Backups().Single(b => b.Reason == "Trial")).Packs == legacy.Packs,
        "settings-only ZIP preserves folder reference");

    upgrades.Switch("default");
    upgrades.Restore(upgrades.Backups().First(b => b.Reason == "Before server upgrade" &&
        upgrades.BackupPlan(b).Packs == legacy.Packs));
    upgrades.DeleteBackup(upgrades.Backups().Single(b => b.Reason == "Before restore"));
    upgrades.SetRemoved(peer, true);
    Expect(upgrades.Storage(token).Unused.Count == 0, "removed workspace rollback protects shared build");
    upgrades.SetRemoved(peer, false);
    upgrades.Switch(peer);
    upgrades.DeleteBackup(upgrades.Backups().Single(b => b.Reason == "Before restore"));
    var cleanup = upgrades.Storage(token);
    Expect(cleanup.Unused.Count == 1 && cleanup.Builds > 0 && cleanup.History > 0, "only unused versioned build offered");
    upgrades.Save(upgraded, false);
    upgrades.Backup("Keep this build");
    upgrades.Save(legacy, false);
    Fails(() => upgrades.CleanBuilds(cleanup, token), "new backup invalidates cleanup preview");
    var keep = upgrades.Backups().Single(b => b.Reason == "Keep this build");
    File.WriteAllText(Path.Combine(upgrades.Home, "backups", peer, keep.File), "bad");
    Fails(() => upgrades.CleanBuilds(cleanup, token), "corrupt snapshot blocks cleanup");
    upgrades.DeleteBackup(keep);
    upgrades.CleanBuilds(cleanup, token);
    Expect(!File.Exists(upgraded.Installed) && File.Exists(legacy.Installed), "cleanup preserves base installation");

    AppBuilder.Configure<App>().UseSkia().UseHeadless(new AvaloniaHeadlessPlatformOptions
        { UseHeadlessDrawing = false }).SetupWithoutStarting();
    var damagedPreferences = new Setup(PathOf("display recovery"));
    damagedPreferences.SavePreferences(new Preferences(125));
    File.WriteAllText(Path.Combine(damagedPreferences.Home, "preferences-v1.json"), """{"Zoom":0}""");
    Expect(damagedPreferences.LoadPreferences() == new Preferences() && damagedPreferences.PreferenceWarning != null &&
        damagedPreferences.Warning == null, "invalid zoom falls back without blocking storage management");
    damagedPreferences.SavePreferences(new());
    Expect(damagedPreferences.PreferenceWarning == null, "new preferences recover damaged display file");
    var ui = new Setup(PathOf("wizard"));
    var window = new MainWindow(ui);
    window.Show();
    void Pump()
    {
        Dispatcher.UIThread.RunJobs();
        Thread.Sleep(15);
    }
    void Wait(Func<bool> predicate, string name)
    {
        var limit = DateTime.UtcNow.AddSeconds(12);
        do { Pump(); } while (!predicate() && DateTime.UtcNow < limit);
        Expect(predicate(), name);
    }
    void Capture(string name)
    {
        Pump();
        using var image = window.CaptureRenderedFrame();
        image?.Save(Path.GetFullPath("build/" + name + ".png"), new Avalonia.Media.Imaging.PngBitmapEncoderOptions());
    }
    Button? Find(string caption) => window.GetVisualDescendants().OfType<Button>()
        .FirstOrDefault(b => b.Content is string label && label.StartsWith(caption) && b.IsEffectivelyEnabled);
    void Click(string caption)
    {
        Wait(() => Find(caption) != null, caption);
        Find(caption)!.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        Pump();
    }
    bool HasText(string text) => window.GetVisualDescendants().OfType<TextBlock>().Any(t => t.Text == text);
    void SetAdvanced(bool enabled)
    {
        window.GetVisualDescendants().OfType<ToggleSwitch>().Single().IsChecked = enabled;
        Pump();
    }
    void ScanGames()
    {
        Click("Find games");
        var input = window.GetVisualDescendants().OfType<TextBox>().Single();
        input.Text = library;
        window.GetVisualDescendants().OfType<CheckBox>().Single(b => b.Content as string == "Include standard Windows PC locations").IsChecked = false;
        Pump();
        Click("Scan folder");
        Wait(() => Find("Use PS4") != null && Find("Use Switch") != null, "review both console options before selecting");
        if (Find("Use PC") != null) Click("Use PC");
    }
    void Shortcut(Key key, KeyModifiers modifiers = KeyModifiers.None)
    {
        window.RaiseEvent(new KeyEventArgs { RoutedEvent = InputElement.KeyDownEvent, Key = key, KeyModifiers = modifiers });
        Pump();
    }
    CheckBox Option(string name) => window.GetVisualDescendants().OfType<CheckBox>().Single(b => b.Content as string == name);
    Capture("welcome");
    Click("Settings");
    Capture("preferences");
    if (Find("Check for updates") is { } checkUpdates)
    {
        checkUpdates.BringIntoView();
        Capture("app-updates");
    }
    Option("Minimize to system tray").IsChecked = true;
    Pump();
    Expect(ui.LoadPreferences().MinimizeToTray, "tray option saved");
    Find("Create desktop shortcut")!.BringIntoView();
    Pump();
    Capture("desktop-settings");
    window.WindowState = WindowState.Minimized;
    Wait(() => !window.IsVisible, "minimize hides window with tray enabled");
    window.BringForward();
    Pump();
    Expect(window.IsVisible && window.WindowState == WindowState.Normal && Find("Done") != null,
        "restore from tray preserves open settings");
    Option("Minimize to system tray").IsChecked = false;
    window.WindowState = WindowState.Minimized;
    Pump();
    Expect(window.IsVisible && window.WindowState == WindowState.Minimized, "disable tray restores normal taskbar behavior");
    window.BringForward();
    Pump();
    Option("High contrast").IsChecked = true;
    Option("Reduce motion").IsChecked = true;
    Click("+");
    Expect(new Setup(ui.Home).LoadPreferences() == new Preferences(110, true, true), "display preferences persist during setup");
    Capture("contrast");
    Shortcut(Key.OemPlus, KeyModifiers.Control);
    Expect(ui.LoadPreferences().Zoom == 125, "keyboard zoom");
    window.Width = window.MinWidth;
    window.Height = window.MinHeight;
    for (int step = 0; step < 3; step++) Shortcut(Key.Add, KeyModifiers.Control);
    Capture("zoom");
    var doneButton = Find("Done")!;
    var edge = doneButton.TranslatePoint(new Point(doneButton.Bounds.Width, doneButton.Bounds.Height), window)!.Value;
    Expect(ui.LoadPreferences().Zoom == 200 && edge.X <= window.Width && edge.Y <= window.Height,
        "settings actions fit at maximum zoom and minimum window size");
    Shortcut(Key.D0, KeyModifiers.Control);
    window.Width = 1000;
    window.Height = 728;
    Shortcut(Key.Escape);
    Expect(Find("More setup options") != null && ui.LoadPreferences().Zoom == 100, "escape returns to unfinished setup");
    Shortcut(Key.OemComma, KeyModifiers.Control);
    var originalFocus = window.FocusManager?.GetFocusedElement();
    Shortcut(Key.F6);
    Expect(window.FocusManager?.GetFocusedElement() is Control nextFocus && nextFocus != originalFocus, "F6 moves keyboard focus between regions");
    Click("Reset app preferences");
    Click("Done");
    Expect(ui.LoadPreferences() == new Preferences(), "app preferences reset independently");
    Click("More setup options");
    Expect(!HasText("Developer setup"), "developer route hidden on first run");
    SetAdvanced(true);
    Expect(HasText("Developer setup"), "developer route available in advanced mode");
    SetAdvanced(false);
    Capture("installation");
    Click("Back");
    Expect(window.Icon != null, "portal window icon");
    window.Width = window.MinWidth;
    window.Height = window.MinHeight;
    Capture("compact");
    var footer = window.GetVisualDescendants().OfType<TextBlock>().Single(t => t.Text?.StartsWith("Development build") == true);
    var rail = window.GetVisualDescendants().OfType<TextBlock>().Single(t => t.Text == "Play");
    Expect(footer.TranslatePoint(default, window)!.Value.Y >=
        rail.TranslatePoint(default, window)!.Value.Y + rail.Bounds.Height, "footer clears navigation at minimum size");
    window.Width = 1000;
    window.Height = 728;
    ScanGames();
    Capture("discovery");
    Click("Use Switch");
    Click("Cancel");
    Expect(ui.Load().Platform == "None", "cancel discovered selection leaves setup unchanged");
    Expect(Find("Set up  →") == null && HasText("Switch game"), "setup waits for both games and names them");
    void Version(string title)
    {
        window.GetVisualDescendants().OfType<RadioButton>().Single(o => o.GroupName == "Versions" &&
            Avalonia.Automation.AutomationProperties.GetName(o)!.StartsWith(title)).IsChecked = true;
        Dispatcher.UIThread.RunJobs();
    }
    Version("Original");
    Expect(ui.Load().Edition == Edition.Original && HasText("PS3 game") && !HasText("Switch game") && Find("Set up  →") == null &&
        Find("Find games") == null, "the original game asks for its own two games");
    Capture("welcome-original");
    Version("Current");
    Expect(ui.Load().Edition == Edition.Current && HasText("Switch game") && !HasText("PS3 game"), "the version can be changed back");
    Click("More setup options");
    Click("Check & continue");
    Wait(() => Find("Skip PC") != null, "client screen");
    window.Close();
    window = new MainWindow(ui);
    window.Show();
    Click("Skip PC");
    Click("Skip all");
    Capture("review");
    Click("Finish setup");
    Wait(() => HasText("2 of 2 ready") && ui.Load().Complete, "desktop express setup without optional data");
    Expect(HasText("Choose your games to play") && Find("Choose games") != null, "home asks for the missing games");
    Click("Choose games");
    Version("Original");
    Expect(HasText("PS3 game") && !HasText("Players") && !HasText("Accounts"), "Play shows only what the original game has");
    Capture("play-original");
    Click("Home");
    Wait(() => HasText("2 of 2 ready"), "home for the original game");
    Expect(HasText("PS3 game") && !HasText("Custom packs (optional)"), "home shows the original game's folders");
    Capture("home-original");
    Click("Choose games");
    Version("Current");
    Click("Home");
    Wait(() => HasText("2 of 2 ready"), "home for the current game again");
    Capture("dashboard");
    RadioButton Player(string name) => window.GetVisualDescendants().OfType<RadioButton>()
        .Single(b => Avalonia.Automation.AutomationProperties.GetName(b)?.StartsWith(name) == true);
    Click("Play");
    Expect(Player("Just me").IsChecked == true && Find("Choose folder") != null, "play page starts with one player and offers the folders");
    Expect(window.GetVisualDescendants().OfType<Button>().Any(b => b.Content as string == "Play" && !b.IsEffectivelyEnabled),
        "play waits for the missing games");
    Player("Join").IsChecked = true;
    Pump();
    Expect(Player("Join").IsChecked == true && Player("Just me").IsChecked == false && HasText("Host address"),
        "choosing players redraws the play page");
    Player("Just me").IsChecked = true;
    Pump();
    Expect(!HasText("Host address"), "playing alone needs no address");
    Capture("play");
    void Workspaces()
    {
        window.GetVisualDescendants().OfType<Button>().Single(b =>
            Avalonia.Automation.AutomationProperties.GetName(b) == "Manage workspaces")
            .RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        Pump();
    }
    Workspaces();
    Click("New workspace");
    window.GetVisualDescendants().OfType<TextBox>().Single().Text = "Testing";
    Click("Create and open");
    Wait(() => HasText("2 of 2 ready") && ui.Current.Name == "Testing", "create and open new workspace");
    Workspaces();
    Click("Rename");
    window.GetVisualDescendants().OfType<TextBox>().Single().Text = "Mod testing";
    Click("Save name");
    Wait(() => ui.Current.Name == "Mod testing" && Find("View backups") != null, "rename desktop workspace");
    Click("Backups");
    Click("Back up now");
    Wait(() => HasText("Manual backup"), "manual backup listed");
    Capture("backups");
    Click("Backup options");
    window.GetVisualDescendants().OfType<TextBox>().Single(t => t.PlaceholderText == "Backup name").Text = "Checkpoint";
    Shortcut(Key.OemComma, KeyModifiers.Control);
    Shortcut(Key.Escape);
    Expect(window.GetVisualDescendants().OfType<TextBox>().Any(t => t.Text == "Checkpoint"), "settings preserves unsaved backup name");
    Click("Save backup");
    Wait(() => HasText("Checkpoint"), "named backup in history");
    Click("Delete…");
    Click("Delete permanently");
    Wait(() => HasText("Manual backup") && ui.BackupCount == 1, "delete selected backup");
    Click("Storage");
    Wait(() => HasText("Managed packs"), "review storage before cleanup");
    Capture("storage");
    Click("Back to backups");
    Click("Restore");
    Click("Restore settings");
    Wait(() => HasText("2 of 2 ready") && ui.Backups().Length == 2, "restore in desktop app retains previous state");
    Workspaces();
    Capture("workspaces");
    Click("Open");
    Wait(() => HasText("2 of 2 ready") && ui.Current.Id == "default", "return to original workspace");
    Workspaces();
    Click("Remove");
    Click("Confirm removal");
    Wait(() => Find("Recover") != null, "removed workspace recoverable");
    Click("Recover");
    Wait(() => Find("Open") != null, "recovered workspace listed");
    Click("Home");
    Wait(() => HasText("2 of 2 ready"), "workspace dashboard restored");
    Click("Data Coverage");
    Wait(() => Find("Choose index") != null && HasText("Coverage unavailable"), "no index guidance");
    Expect(Find("Developer tools") == null && Find("Start synthetic") == null, "simple mode hides tools");
    Click("Data Sources");
    Click("Console data");
    Click("PS4");
    Click("Cancel");
    Click("Discard changes");
    Expect(ui.Load().Platform == "None", "discard unsaved console draft");
    Click("Data Sources");
    Click("Console data");
    Click("PS4");
    Click("Data Sources");
    Click("Discard changes");
    Click("Console data");
    Click("Loose");
    var looseFields = window.GetVisualDescendants().OfType<TextBox>().ToList();
    looseFields[0].Text = exported.Base;
    looseFields[1].Text = index;
    Pump();
    Click("Save source");
    Wait(() => ui.Load().Platform == "Loose" && Find("Browse game files") != null, "loose import saved without archives");
    Click("View report");
    Expect(HasText("1 indexed ID without data") && Find("View coverage") != null, "home shows missing indexed files");
    Click("View coverage");
    Wait(() => HasText("Missing") && HasText("Remaining"), "loose dashboard distinguishes absent IDs");
    Capture("loose-coverage");
    Click("View");
    Wait(() => window.OwnedWindows.Count == 1, "loose coverage drilldown");
    var looseDialog = window.OwnedWindows.Single();
    Pump();
    looseDialog.GetVisualDescendants().OfType<Button>().Single(b => b.Content as string == "Missing")
        .RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
    Pump();
    Expect(looseDialog.GetVisualDescendants().OfType<ListBox>().Single().ItemCount == 1, "missing filter excludes supplied loose ID");
    looseDialog.Close();
    Pump();
    Click("Data Sources");
    Click("Console data");
    Click("PS4");
    var sourceFields = window.GetVisualDescendants().OfType<TextBox>().ToList();
    sourceFields[0].Text = console.Base;
    sourceFields[1].Text = console.Update;
    sourceFields[2].Text = index;
    Pump();
    Click("Save source");
    Wait(() => ui.Load().ConsoleIndex == index, "saved matching console index");
    Wait(() => Find("Recheck") != null, "automatic console preparation");
    Click("Browse game files");
    Wait(() => window.OwnedWindows.Count == 1, "prepared file browser opens");
    var gameBrowser = window.OwnedWindows.Single();
    Pump();
    gameBrowser.GetVisualDescendants().OfType<TextBox>().Single(t => !t.IsReadOnly).Text = "monster/";
    Pump();
    Expect(gameBrowser.GetVisualDescendants().OfType<ListBox>().Single().ItemCount == 2,
        "game file search preserves both archive providers");
    using (var bitmap = gameBrowser.CaptureRenderedFrame())
        bitmap?.Save(Path.GetFullPath("build/game-files.png"), new Avalonia.Media.Imaging.PngBitmapEncoderOptions());
    gameBrowser.Close();
    Pump();
    Expect(DataConfig.Read(ui.Instance).ConsoleIndex == index && !Directory.Exists(Path.Combine(ui.Home, "prepared")),
        "launcher saves source config without provider caches");
    Click("Data Packs");
    var examples = Directory.CreateDirectory(PathOf("sample packs"));
    foreach (var example in Directory.GetFiles("examples/packs", "*.json"))
        File.Copy(example, Path.Combine(examples.FullName, Path.GetFileName(example)));
    File.WriteAllText(Path.Combine(examples.FullName, "03-garden.json"),
        """{"schema":1,"pack":"garden","datasets":{"sno.25":{"10":{"value":{"health":42}}}}}""");
    window.GetVisualDescendants().OfType<TextBox>().Single().Text = examples.FullName;
    Pump();
    Click("Scan folder");
    Capture("packs");
    Click("View sources");
    Wait(() => window.OwnedWindows.Count != 0, "preview opens");
    var details = window.OwnedWindows.Single();
    Pump();
    using (var bitmap = details.CaptureRenderedFrame())
        bitmap?.Save(Path.GetFullPath("build/providers.png"), new Avalonia.Media.Imaging.PngBitmapEncoderOptions());
    var search = details.GetVisualDescendants().OfType<TextBox>().Single(t => !t.IsReadOnly);
    search.Text = "Ash Moth";
    Pump();
    Expect(details.GetVisualDescendants().OfType<TextBox>().Any(t => t.IsReadOnly && t.Text!.Contains("sno.25/20")), "search console record");
    details.Close();
    Pump();
    window.GetVisualDescendants().OfType<Button>().Last(b => b.Content as string == "Up")
        .RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
    Pump();
    Click("Up");
    window.Close();
    Click("Keep draft & exit");
    window = new MainWindow(ui);
    window.Show();
    Click("Resume draft");
    Click("Save packs");
    Wait(() => !File.Exists(Path.Combine(ui.Instance, "draft-v1.json")), "saved pack order clears recovery");
    Wait(() => HasText("3 of 3 enabled  ·  9 records"), "pack status refresh");
    Capture("prepared");
    Expect(Catalog.Resolve(ui.Load()).Winners["behavior/patrol"].Owner == "orchard", "saved order wins over default");
    Click("Data Coverage");
    Wait(() => HasText("50% replaced") && HasText("Still on console") && HasText("8"), "extras excluded from replacement percentage");
    Capture("coverage");
    Click("View");
    Wait(() => window.OwnedWindows.Count == 1, "coverage drill-down");
    var remainingWindow = window.OwnedWindows.Single();
    Pump();
    Expect(remainingWindow.GetVisualDescendants().OfType<TextBox>().Any(t => t.IsReadOnly && t.Text!.Contains("Ash Moth")),
        "category details show remaining record");
    remainingWindow.Close();
    Pump();
    Click("Refresh");
    Wait(() => HasText("50% replaced"), "refresh coverage");
    Click("Data Packs");
    window.GetVisualDescendants().OfType<ToggleSwitch>().First(t => t.OnContent as string == "").IsChecked = false;
    Pump();
    Click("Save packs");
    Wait(() => HasText("2 of 3 enabled  ·  3 records"), "disabled layer saved");
    Expect(Catalog.Resolve(ui.Load()).Winners["behavior/patrol"].Owner == "summer", "disabled layer skipped");
    Click("Diagnostics");
    Wait(() => Find("Run checks") != null, "diagnostics");
    Click("Check data");
    Wait(() => window.GetVisualDescendants().OfType<TextBlock>().Any(t => t.Text?.Contains("indexed without files") == true),
        "diagnostics reads saved native provider totals");
    Capture("provider");
    Click("View logs");
    var logs = window.OwnedWindows.OfType<LogWindow>().Single();
    var logList = logs.GetVisualDescendants().OfType<ListBox>().Single();
    Expect(logList.Items.OfType<LogEntry>().Any(e => e.Task == Operation.SanctuaryData && e.Result == Outcome.Passed),
        "viewer includes management data check");
    logs.GetVisualDescendants().OfType<ComboBox>().Single().SelectedIndex = 1;
    logs.GetVisualDescendants().OfType<TextBox>().Single(t => t.PlaceholderText == "Search activity and suggested fixes").Text = "missing file";
    ui.Log.Fail(Operation.CustomPacks, new FileNotFoundException(privateText));
    Wait(() => logList.Items.OfType<LogEntry>().Any(e => e.Task == Operation.CustomPacks && e.Reason == Cause.MissingFile),
        "live filtered event with suggested fix");
    Expect(logList.Items.OfType<LogEntry>().All(e => e.Level == "Error" && e.Summary.Contains("Missing File") && e.Advice != ""),
        "level and search filters combine");
    logs.GetVisualDescendants().OfType<TextBox>().Single(t => t.PlaceholderText == "Search activity and suggested fixes").Text = "";
    logs.GetVisualDescendants().OfType<ComboBox>().Single().SelectedIndex = 0;
    Pump();
    using (var frame = logs.CaptureRenderedFrame()) frame?.Save(Path.GetFullPath("build/logs.png"), new Avalonia.Media.Imaging.PngBitmapEncoderOptions());
    void LogClick(string text)
    {
        logs.GetVisualDescendants().OfType<Button>().Single(b => b.Content as string == text)
            .RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        Pump();
    }
    LogClick("Create support report");
    var reportBox = logs.GetVisualDescendants().OfType<TextBox>().Single();
    var shown = reportBox.Text!;
    Expect(reportBox.IsReadOnly && shown.Contains("Sanctuary Data") && !shown.Contains("TOPSECRET") && !shown.Contains("summer"),
        "report preview contains only safe fields");
    ui.Log.Write(Operation.Setup, Outcome.Canceled);
    Pump();
    Expect(reportBox.Text == shown, "report stays frozen during live activity");
    using (var frame = logs.CaptureRenderedFrame()) frame?.Save(Path.GetFullPath("build/support.png"), new Avalonia.Media.Imaging.PngBitmapEncoderOptions());
    LogClick("Copy report");
    Expect(logs.Clipboard!.TryGetTextAsync().GetAwaiter().GetResult() == shown, "clipboard matches reviewed report");
    LogClick("Back to logs");
    Expect(logList.Items.OfType<LogEntry>().First().Result == Outcome.Canceled, "return to live log");
    logs.Close();
    Click("Settings");
    var historyBeforePreferences = ui.BackupCount;
    Option("Remember window size").IsChecked = true;
    window.Width = 930;
    window.Height = 650;
    window.GetVisualDescendants().OfType<ComboBox>().Single(c =>
        Avalonia.Automation.AutomationProperties.GetName(c) == "Startup page after setup").SelectedIndex = 4;
    Expect(ui.BackupCount == historyBeforePreferences, "app preferences do not change workspace history");
    SetAdvanced(true);
    Expect(ui.Load().Advanced, "advanced preference saved");
    window.Close();
    Wait(() => !window.IsVisible, "finish closing before relaunch");
    window = new MainWindow(ui);
    window.Show();
    Wait(() => Find("Back up now") != null, "launch into selected startup page");
    Expect(window.Width == 930 && window.Height == 650, "window size restored");
    Click("Settings");
    Click("Reset app preferences");
    Click("Done");
    Click("Developer tools");
    Click("Start synthetic");
    Wait(() => Find("Stop synthetic") != null, "synthetic instance running");
    Expect(HasText("Loaded at startup  ·  3 custom  ·  0 loose  ·  Missing IDs 1"),
        "running instance received saved pack order and loose source");
    Capture("server-data");
    SetAdvanced(false);
    Expect(Find("Stop synthetic") != null && ui.Load().Advanced, "active process stays accessible");
    Click("Stop synthetic");
    Wait(() => Find("Start synthetic") != null, "synthetic instance stopped");
    SetAdvanced(false);
    Wait(() => HasText("2 of 2 ready") && Find("Developer tools") == null, "leaving advanced returns to home");
    Directory.Move(ui.Instance, PathOf("previous test instance"));
    Click("Recheck");
    Wait(() => HasText("1 of 2 ready"), "missing local instance detected");
    Click("Restore");
    Wait(() => HasText("2 of 2 ready"), "restored local instance");
    window.Close();
    var missingPack = ui.Load();
    missingPack.Packs = PathOf("no such folder");
    ui.Save(missingPack);
    window = new MainWindow(ui);
    window.Show();
    Wait(() => HasText("2 of 2 ready") && Find("Fix") != null, "optional issue does not block setup");
    Click("Fix");
    Click("Clear selection");
    Click("Save packs");
    Wait(() => HasText("2 of 2 ready") && ui.Load().Packs == "", "fixed optional pack directly");
    Wait(() => Find("View report") != null, "saved data rechecked after fix");
    var installed = ui.Load().Installed;
    File.WriteAllText(installed, "damaged test executable");
    Click("Recheck");
    Wait(() => HasText("0 of 2 ready"), "broken installation blocks instance check");
    Click("Fix");
    Click("Install or repair");
    Wait(() => HasText("2 of 2 ready"), "repair from dashboard");
    window.Width = window.MinWidth;
    window.Height = window.MinHeight;
    Capture("workspace-small");
    window.Close();

    // Exercise the reference-only workflow with full, partial and empty categories.
    var standalone = ui.Load();
    standalone.Platform = "None";
    standalone.ConsoleIndex = index;
    standalone.Packs = Directory.CreateDirectory(PathOf("coverage packs")).FullName;
    standalone.PackOrder = [];
    using (var writer = new BinaryWriter(File.Create(index)))
    {
        var offset = 0;
        foreach (var (group, count) in new[] { (3, 2), (25, 6), (52, 2) })
        {
            writer.BaseStream.Position = group * 4;
            writer.Write(count);
            writer.BaseStream.Position = (70 + group) * 4;
            writer.Write(offset);
            writer.BaseStream.Position = 844 + offset;
            for (int id = 1; id <= count; id++)
            {
                writer.Write(group);
                writer.Write(id);
                writer.Write(0);
            }
            writer.Write("Example\0"u8);
            offset += count * 12 + 8;
        }
    }
    File.WriteAllText(Path.Combine(standalone.Packs, "garden.json"), """
        {"schema":1,"pack":"garden","datasets":{
            "sno.25":{"1":{"value":1},"2":{"value":2},"3":{"value":3}},
            "sno.52":{"1":{"value":1},"2":{"value":2}},
            "garden":{"tree":{"value":1}}
        }}
        """);
    ui.Save(standalone);
    window = new MainWindow(ui);
    window.Show();
    Click("Data Coverage");
    Wait(() => HasText("50% replaced") && HasText("100%") && HasText("0%"), "mixed category coverage");
    Capture("coverage-gaps");
    var gapFilter = window.GetVisualDescendants().OfType<CheckBox>().Single();
    gapFilter.IsChecked = true;
    Pump();
    Expect(!HasText("Treasure class") && HasText("AI behavior"), "remaining-only filter");
    window.GetVisualDescendants().OfType<TextBox>().Single().Text = "sno.25";
    Pump();
    Expect(!HasText("AI behavior") && HasText("Monster"), "category ID filter");
    Click("View");
    Wait(() => window.OwnedWindows.Count == 1, "missing record details");
    var gaps = window.OwnedWindows.Single();
    Pump();
    Expect(gaps.GetVisualDescendants().OfType<ListBox>().Single().ItemCount == 3, "only missing records for selected category");
    gaps.Close();
    window.Close();

    File.WriteAllText(Path.Combine(standalone.Packs, "garden.json"), """
        {"schema":1,"pack":"garden","datasets":{
            "sno.3":{"1":{"value":{"$definition":"behavior","states":[12]}}},
            "sno.20":{"10":{"value":{"$definition":"difficulty","rows":[{"scalars":[-1,1,0,0,0,1]}]}}}
        }}
        """);
    window = new MainWindow(ui);
    window.Show();
    Wait(() => Find("Review issues") != null, "validation issues visible on home");
    Capture("definition-home");
    Click("Review issues");
    Expect(HasText("1 invalid or unreadable  ·  1 blocked by dependencies") &&
        HasText("AI behavior 1  ·  Pack garden") &&
        window.GetVisualDescendants().OfType<TextBlock>().Any(t => t.Text?.Contains("sno.4/12") == true),
        "bad record and missing dependency identify pack and target");
    Capture("definition-issues");
    Click("Review packs");
    Wait(() => Find("Save packs") != null && HasText("Game balance 10  ·  Pack garden"), "pack fix keeps the record in view");
    window.GetVisualDescendants().OfType<ToggleSwitch>().Single(t => t.OnContent as string == "").IsChecked = false;
    Click("Save packs");
    Wait(() => HasText("Game data  ·  No records to check"), "disabling invalid pack clears report");
    window.Width = window.MinWidth;
    window.Height = window.MinHeight;
    Click("View report");
    Capture("definition-small");
    window.Close();

    window = new MainWindow(upgrades);
    window.Show();
    Wait(() => Find("Upgrade server") != null, "upgrade offered on Home");
    Capture("server-upgrade");
    Click("Upgrade server");
    Wait(() => HasText("2 of 2 ready") && Find("Upgrade server") == null &&
        upgrades.Load().Installed == upgraded.Installed, "one-click upgrade refreshes Home");
    Wait(() => Find("View report") != null, "saved packs validated after upgrade");
    window.Close();

    var imports = new Setup(PathOf("pack installs"));
    var baseline = new Plan { Pc = "", Packs = Path.GetFullPath("examples/packs") };
    Task.Run(() => imports.Prepare(baseline, events, token)).GetAwaiter().GetResult();
    var previousPacks = imports.Load().Packs;
    var extra = PathOf("incoming.json");
    File.WriteAllText(extra, """{"schema":1,"pack":"extra","datasets":{"behavior":{"patrol":{"value":17}},"weather":{"grove":{"value":"snow"}}}}""");
    string Archive(string name, string relative = "folder/art/table.dat")
    {
        var path = PathOf(name + ".zip");
        using var zip = ZipFile.Open(path, ZipArchiveMode.Create);
        using (var manifest = new StreamWriter(zip.CreateEntry("folder/pack.json").Open()))
            manifest.Write("""{"schema":1,"pack":"PACKNAME","datasets":{"custom":{"PACKNAME":{"file":"art/table.dat"}}}}""".Replace("PACKNAME", name));
        using (var resource = new StreamWriter(zip.CreateEntry(relative).Open())) resource.Write(name);
        return path;
    }
    var zipOne = Archive("alpha");
    var zipTwo = Archive("beta");
    Fails(() => transfer.ImportBackup(zipOne, token), "ordinary pack ZIP cannot be imported as a backup");
    Fails(() => PackInstall.Prepare(imports, baseline, [Archive("unsafe", "../outside.dat")], token),
        "archive with parent path rejected");
    Fails(() => PackInstall.Prepare(imports, baseline, [Archive("missing", "folder/art/another.dat")], token),
        "archive missing a declared resource rejected");
    Fails(() => PackInstall.Prepare(imports, baseline, [extra, extra], token), "duplicate incoming name rejected");
    using (var batch = PackInstall.Prepare(imports, baseline, [zipOne, zipTwo], token))
    {
        var data = Catalog.Resolve(batch.Draft);
        var exampleSelection = batch.Draft.Copy();
        exampleSelection.PackOrder = batch.Draft.PackOrder.Select((p,i) => i == 1 ? new PackChoice(p.File, false) : p).ToArray();
        File.WriteAllText(Path.Combine(exampleSelection.Packs, "unrelated.txt"), "omit");
        transfer.Save(exampleSelection);
        transfer.Backup("Resources");
        transfer.ExportBackup(transfer.Backups().Single(b => b.Reason == "Resources"), backupZip, true, token);
        using (var contents = ZipFile.OpenRead(backupZip))
            Expect(contents.Entries.All(e => !e.FullName.Contains("unrelated")), "ZIP excludes unrelated files");
        transfer.ImportBackup(backupZip, token);
        var copied = transfer.Backups().Where(b => b.Reason == "Resources").Select(transfer.BackupPlan)
            .Single(p => p.Packs != exampleSelection.Packs);
        var layers = Catalog.Discover(copied);
        Expect(layers[0].Enabled && !layers[1].Enabled &&
            File.ReadAllText(layers[1].Pack.Entries.Single().Resource!) == "beta", "portable packs preserve disabled resources and priority");
        Expect(File.ReadAllText(data.Winners["custom/alpha"].Resource!) == "alpha" &&
            File.ReadAllText(data.Winners["custom/beta"].Resource!) == "beta", "ZIP resources isolated by pack");
    }
    Expect(!Directory.EnumerateDirectories(Path.Combine(imports.Home, "packs")).Any(), "discarded and failed imports cleaned up");

    window = new MainWindow(imports);
    window.Show();
    Click("Data Packs");
    void DropPack(params string[] paths)
    {
        var target = window.GetVisualDescendants().OfType<Border>().First(b => DragDrop.GetAllowDrop(b));
        var transfer = new DataTransfer();
        foreach (var path in paths)
        {
            var storage = window.StorageProvider.TryGetFileFromPathAsync(new Uri(path)).GetAwaiter().GetResult();
            transfer.Add(DataTransferItem.CreateFile(storage!));
        }
        target.RaiseEvent(new DragEventArgs(DragDrop.DropEvent, transfer, target, default, KeyModifiers.None));
        Wait(() => Find("Install now") != null, "drag and drop opens validated preview");
    }
    DropPack(extra);
    Expect(imports.Load().Packs == previousPacks, "drop leaves previous configuration selected");
    Click("Cancel");
    Click("Discard changes");
    Expect(imports.Load().Packs == previousPacks && !Directory.EnumerateDirectories(Path.Combine(imports.Home, "packs")).Any(),
        "cancel clears staged files");
    DropPack(extra, zipOne);
    Expect(HasText("2 shared records") && HasText("behavior/patrol"), "preview shows shared records");
    Capture("install-preview");
    Click("Prefer for 2 IDs");
    Click("Install now");
    Wait(() => Find("Recheck") != null && imports.Load().Packs != previousPacks, "one-click install saves selection");
    var installedPacks = Catalog.Resolve(DataConfig.Read(imports.Instance));
    Expect(installedPacks.Winners["behavior/patrol"].Owner == "summer" && installedPacks.Winners["weather/grove"].Owner == "summer" &&
        File.ReadAllText(installedPacks.Winners["custom/alpha"].Resource!) == "alpha", "saved priority matches conflict preview and ZIP file loads");
    Click("Data Packs");
    Click("Review conflicts");
    Click("Prefer for 2 IDs");
    Click("Save packs");
    Wait(() => Find("Recheck") != null && Catalog.Resolve(imports.Load()).Winners["behavior/patrol"].Owner == "extra",
        "existing packs can resolve overlaps after install");
    var beforeUpdate = imports.Load();
    File.WriteAllText(extra, """{"schema":1,"pack":"extra","datasets":{"behavior":{"patrol":{"value":25}}}}""");
    Click("Data Packs");
    DropPack(extra);
    Expect(HasText("1 incoming  ·  1 replaced by name"), "same-name update clearly identified");
    Click("Install now");
    Wait(() => Find("Recheck") != null && Catalog.Resolve(imports.Load()).Winners["behavior/patrol"].Preview == "25",
        "same-name update replaces only managed selection");
    Wait(() => Find("View report") != null, "Sanctuary validated updated packs");
    window.Close();
    var recovery = new Setup(PathOf("recovery"));
    recovery.Save(new Plan { Complete = true, Page = Step.Home, Pc = "saved PC" });
    recovery.SavePreferences(new Preferences(Start: StartPage.Sources));
    var draftPath = Path.Combine(recovery.Instance, "draft-v1.json");
    using (var interrupted = System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(Environment.ProcessPath!)
        { UseShellExecute = false, ArgumentList = { "--interrupt-edit", recovery.Home } })!)
    {
        Expect(interrupted.WaitForExit(15000) && interrupted.ExitCode == 17 && File.Exists(draftPath),
            "abrupt process exit retains the last keystroke");
    }
    window = new MainWindow(recovery);
    window.Show();
    Wait(() => Find("Resume draft") != null, "offer recovery before startup page");
    Capture("resume-draft");
    Click("Resume draft");
    TextBox PcEditor() => window.GetVisualDescendants().OfType<TextBox>().Single();
    Expect(PcEditor().Text == "unfinished PC path" && recovery.Load().Pc == "saved PC", "recover without applying");
    Click("Data Packs");
    Click("Keep editing");
    Expect(PcEditor().Text == "unfinished PC path", "navigation guard preserves form");
    window.Close();
    Click("Keep draft & exit");
    Expect(!window.IsVisible && File.Exists(draftPath), "exit with draft");
    window = new MainWindow(recovery);
    window.Show();
    Click("Resume draft");
    PcEditor().Text = "saved PC";
    Expect(!File.Exists(draftPath), "undo removes draft");
    Click("Setup");
    Click("Custom");
    window.Close();
    Click("Keep draft & exit");
    window = new MainWindow(recovery);
    window.Show();
    Click("Discard draft");
    Expect(!File.Exists(draftPath) && recovery.Load().Mode == Route.Express, "discard installation edit");
    Click("Console data");
    Click("PS4");
    window.Close();
    Click("Keep draft & exit");
    var newer = recovery.Load();
    newer.Pc = "newer PC";
    recovery.Save(newer);
    window = new MainWindow(recovery);
    window.Show();
    Pump();
    Expect(Find("Resume draft") == null && PcEditor().Text == "newer PC", "ignore stale draft");
    window.Close();
    File.WriteAllText(draftPath, "{");
    window = new MainWindow(recovery);
    window.Show();
    Pump();
    Expect(Find("Resume draft") == null && PcEditor().Text == "newer PC", "ignore damaged draft");
    window.Close();

    var librarySetup = new Setup(PathOf("discovery wizard"));
    var libraryPlan = librarySetup.Load();
    libraryPlan.Pc = "";
    libraryPlan.Packs = Path.GetFullPath("examples/packs");
    librarySetup.Save(libraryPlan);
    window = new MainWindow(librarySetup);
    window.Show();
    ScanGames();
    Click("Use PS4");
    Click("Use selection");
    Wait(() => Find("More setup options") != null && librarySetup.Load().Update == psGame.Update &&
        librarySetup.Load().Pc == pcGame, "setup keeps the discovered PC and separate PS4 update");
    Expect(Find("Set up  →") == null, "PS4 data alone cannot play");
    Click("More setup options");
    Click("Check & continue");
    Click("Continue");
    Click("Review setup");
    Click("Finish setup");
    Wait(() => Find("View report") != null && librarySetup.Load().Complete, "setup completes with discovered sources");
    Click("Data Sources");
    ScanGames();
    Click("Use Switch");
    Click("Save selection");
    Wait(() => Find("View report") != null && librarySetup.Load().Platform == "Switch", "workspace switches discovered console");
    var savedGames = DataConfig.Read(librarySetup.Instance);
    Expect(savedGames.Update == "" && savedGames.Packs == libraryPlan.Packs && librarySetup.Load().Pc == pcGame &&
        savedGames.Base.EndsWith("romfs"), "server receives discovered source with PC and packs preserved");
    window.Close();
    imports.Restore(imports.Backups().OrderByDescending(b => b.Created).First());
    Expect(imports.Load().Packs == beforeUpdate.Packs && Catalog.Resolve(imports.Load()).Winners["behavior/patrol"].Preview == "17" &&
        Catalog.Resolve(baseline).Layers.Count == 2, "restore returns previous pack contents and original folder stays intact");

    window = new MainWindow(imports);
    window.Show();
    Click("Data Packs");
    DropPack(zipOne);
    window.Close();
    Click("Keep draft & exit");
    window = new MainWindow(imports);
    window.Show();
    Click("Resume draft");
    Expect(Find("Save packs") != null && Find("Install now") == null, "staged files resume as a reviewed pack folder");
    Click("Save packs");
    Wait(() => Find("View report") != null, "recovered pack folder validates after save");
    window.Close();
    var community = new Setup(PathOf("community"));
    Task.Run(() => community.Prepare(new Plan(), events, token)).GetAwaiter().GetResult();
    var samples = new PackRepository();
    var disk = new PackRepository(Path.GetFullPath("examples/community"));
    Expect(samples.Packs.Count == 5 && samples.Packs.Select(p => p.Sha256).SequenceEqual(disk.Packs.Select(p => p.Sha256)), "embedded and local catalog agree");
    foreach (var listing in samples.Packs)
    {
        if (listing.MinServer != null)
        {
            Fails(() => samples.Prepare(community, community.Load(), listing, token), "reject future Sanctuary requirement");
            continue;
        }
        using var prepared = samples.Prepare(community, community.Load(), listing, token);
        Expect(Catalog.Resolve(prepared.Draft).Layers.First().Pack.Name == listing.Id, "preview sample " + listing.Id);
    }
    var repoFolder = Directory.CreateDirectory(PathOf("test catalog")).FullName;
    var repoIndex = Path.Combine(repoFolder, "catalog.json");
    var zipListing = samples.Packs[0] with { File = "alpha.zip", Id = "alpha", Sha256 = Setup.Hash(zipOne) };
    File.Copy(zipOne, Path.Combine(repoFolder, zipListing.File));
    void WriteIndex(params Listing[] packs) => File.WriteAllText(repoIndex,
        System.Text.Json.JsonSerializer.Serialize(new { schema = 1, name = "Local", packs }, System.Text.Json.JsonSerializerOptions.Web));
    WriteIndex(zipListing);
    using (var prepared = new PackRepository(repoFolder).Prepare(community, community.Load(), zipListing, token))
        Expect(Catalog.Resolve(prepared.Draft).Winners.ContainsKey("custom/alpha"), "catalog ZIP includes declared resources");
    WriteIndex(zipListing with { File = "../alpha.zip" });
    Fails(() => new PackRepository(repoFolder), "catalog rejects parent paths");
    WriteIndex(zipListing, zipListing);
    Fails(() => new PackRepository(repoFolder), "catalog rejects duplicate IDs");
    void RejectPackage(Listing listing)
    {
        WriteIndex(listing);
        using var staged = new PackRepository(repoFolder).Prepare(community, community.Load(), listing, token);
    }
    Fails(() => RejectPackage(zipListing with { Id = "not-alpha" }), "catalog rejects wrong pack identity");
    Fails(() => RejectPackage(zipListing with { Sha256 = new string('0', 64) }), "catalog rejects changed file");
    Expect(community.Load().Packs == "" && !Directory.EnumerateDirectories(Path.Combine(community.Home, "packs")).Any(),
        "catalog errors and preview cleanup leave workspace unchanged");

    window = new MainWindow(community);
    window.Show();
    Click("Data Packs");
    Click("Browse Packs");
    Wait(() => HasText("Amber Cache") && HasText("5 of 5 packs"), "sample catalog opens offline");
    Capture("community");
    Click("Check catalog");
    Wait(() => HasText("Verified 5 packages. Your workspace is unchanged.") && community.Load().Packs == "",
        "catalog check does not install samples");
    var categories = window.GetVisualDescendants().OfType<ComboBox>().Single();
    categories.SelectedItem = "Loot";
    Pump();
    Expect(HasText("2 of 5 packs"), "filter by pack category");
    TextBox PackSearch() => window.GetVisualDescendants().OfType<TextBox>()
        .Single(box => box.PlaceholderText == "Search packs or authors");
    var query = PackSearch();
    query.Text = "xyz";
    Wait(() => HasText("0 of 5 packs"), "empty search state");
    query.Text = "AMBER";
    Wait(() => HasText("1 of 5 packs"), "search sample catalog");
    Click("Details");
    Capture("community-details");
    Click("Back to results");
    Expect(query.Text == "AMBER" && HasText("1 of 5 packs"), "details preserve search and category");
    Click("Details");
    Click("Review installation");
    Click("Install now");
    Wait(() => Find("View report") != null && Catalog.Resolve(community.Load()).Winners["loot/grove-cache"].Owner == "amber-cache",
        "catalog installs into Sanctuary configuration");
    Click("Data Packs");
    Click("Browse Packs");
    Click("Details");
    Expect(Find("Review replacement") != null, "matching ID offers replacement");
    Click("Back to results");
    PackSearch().Text = "moonlit-cache";
    Wait(() => HasText("1 of 5 packs"), "search by pack ID");
    Click("Details");
    Click("Review installation");
    Wait(() => HasText("1 shared record") && HasText("loot/grove-cache"), "catalog conflict preview");
    Click("Cancel");
    Click("Discard changes");
    Expect(Catalog.Resolve(community.Load()).Layers.Count == 1, "cancel catalog install preserves active selection");
    Click("Browse Packs");
    Click("Details");
    Click("Remove from workspace");
    Click("Confirm removal");
    Wait(() => Find("Save packs") != null && community.Load().Packs == "", "remove last catalog pack");
    window.Close();
    community.Restore(community.Backups().OrderByDescending(b => b.Created).First());
    Expect(Catalog.Resolve(community.Load()).Layers.Single().Pack.Name == "amber-cache", "restore catalog removal from backup");
    var emptyBackup = new Setup(PathOf("empty portable selection"));
    Task.Run(() => emptyBackup.Prepare(new Plan(), events, token)).GetAwaiter().GetResult();
    emptyBackup.Backup("Empty selection");
    var emptyZip = PathOf("empty.zip");
    emptyBackup.ExportBackup(emptyBackup.Backups().Single(), emptyZip, true, token);
    emptyBackup.ImportBackup(emptyZip, token);
    Expect(emptyBackup.BackupCount == 2 && emptyBackup.Backups().All(b => !b.HasPacks),
        "empty selection survives portable backup with packs requested");

    var earlier = new PackRepository(starter: true);
    var oldEmber = earlier.Packs.Single(p => p.Id == "ember-watch");
    var ember = samples.Packs.Single(p => p.Id == "ember-watch");
    var quiet = samples.Packs.Single(p => p.Id == "quiet-trails");
    var initial = community.Load();
    var versionTest = new Setup(PathOf("pack version tests"));
    versionTest.Save(initial);
    using (var oldPair = earlier.Prepare(versionTest, initial, oldEmber, token))
    {
        Expect(oldPair.Added.SetEquals(["ember-watch", "quiet-trails"]), "automatic dependency installation");
        oldPair.Commit(versionTest, token);
    }
    var starting = versionTest.Load();
    var localDependency = Directory.CreateDirectory(PathOf("manual dependency")).FullName;
    File.Copy(Path.Combine("examples/community", quiet.File), Path.Combine(localDependency, "quiet.json"));
    Fails(() => samples.Prepare(versionTest, new Plan { Packs = localDependency }, ember, token),
        "manual pack is never silently replaced by a dependency");
    var transitive = samples.Packs[0] with { Requires = [new PackNeed(ember.Id, "1.0.0")] };
    WriteIndex(transitive, ember, quiet);
    var nestedCatalog = new PackRepository(repoFolder);
    Expect(nestedCatalog.Source == new PackRepository(repoFolder + Path.DirectorySeparatorChar).Source,
        "catalog folder identity survives a trailing separator");
    var dependencyTree = nestedCatalog.Resolve([nestedCatalog.Packs[0]], [], [], starting.Version);
    Expect(dependencyTree.Packages.Count == 3 && dependencyTree.Enable.Count == 3, "resolve transitive requirements");
    var limited = quiet with { MaxServer = "0.0.1" };
    WriteIndex(ember, limited);
    var futureCatalog = new PackRepository(repoFolder);
    Fails(() => futureCatalog.Resolve([futureCatalog.Packs[0]], [], [], "0.1.0"), "incompatible dependency blocks parent");
    versionTest.Backup("Before portable pack test");
    var packZip = PathOf("versions.zip");
    // Snapshots made within one clock tick share a write time, so find this one by name, not position.
    versionTest.ExportBackup(versionTest.Backups().Single(b => b.Reason == "Before portable pack test"), packZip, true, token);
    var beforeImport = versionTest.Backups().Select(b => b.File).ToHashSet();
    versionTest.ImportBackup(packZip, token);
    // Pick the snapshot the import created, not whichever automatic backup happens to sort first.
    var portablePlan = versionTest.BackupPlan(versionTest.Backups().Single(b => !beforeImport.Contains(b.File)));
    Expect(Setup.PackList(portablePlan) == Setup.PackList(starting), "portable backup retains versions and requirements");
    var originalOrder = Catalog.Discover(starting).Select(l => l.Pack.Name).ToArray();
    var originalVersions = PackVersion.Read(starting, Catalog.Discover(starting));
    Expect(originalVersions.Count == 3 && samples.Packs.Count(p => samples.Newer(p, originalVersions)) == 2,
        "preserve prior receipts and detect both updates");
    Fails(() => PackInstall.Without(versionTest, starting, "quiet-trails", token), "block removing a required pack");
    var disabledSelection = starting.Copy();
    disabledSelection.PackOrder = starting.PackOrder.Select(c => c.File.Contains("quiet-trails") ? c with { Enabled = false } : c).ToArray();
    Fails(() => PackVersion.Check(disabledSelection), "block disabling an active dependency");
    using (var staged = samples.Prepare(versionTest, starting, ember, token))
    {
        var updated = Catalog.Discover(staged.Draft);
        Expect(staged.Added.Count == 2 && updated.Select(l => l.Pack.Name).SequenceEqual(originalOrder) &&
            PackVersion.Read(staged.Draft, updated)["quiet-trails"].Version == "1.1.0", "single update upgrades dependency and preserves priority");
        var packPath = Path.Combine(staged.Draft.Packs, updated[0].Pack.File);
        File.WriteAllText(packPath, File.ReadAllText(packPath).Replace("ember-loop", "other-loop"));
        Fails(() => staged.Commit(versionTest, token), "reject modified versioned records");
    }
    foreach (var removeFile in new[] { true, false })
    {
        using var editedPreview = samples.Prepare(versionTest, starting, ember, token);
        var metadata = Path.Combine(editedPreview.Draft.Packs, PackVersion.FileName);
        if (removeFile) File.Delete(metadata);
        else File.WriteAllText(metadata, "[]");
        Fails(() => editedPreview.Commit(versionTest, token), "reject missing or changed version file during preview");
    }
    Expect(versionTest.Load().Packs == starting.Packs, "failed update leaves selection unchanged");
    disabledSelection.PackOrder = starting.PackOrder.Select(c => c with { Enabled = false }).ToArray();
    using (var staged = samples.PrepareBatch(versionTest, disabledSelection, [quiet, ember], token))
        Expect(Catalog.Discover(staged.Draft).All(l => !l.Enabled), "bulk update retains disabled states");
    WriteIndex(ember);
    Fails(() => new PackRepository(repoFolder).ValidateAll(token), "detect missing catalog dependency");
    WriteIndex(ember, quiet with { Requires = [new PackNeed(ember.Id, "1.0.0")] });
    Fails(() => new PackRepository(repoFolder).ValidateAll(token), "detect dependency cycle");
    WriteIndex(ember, quiet with { Version = "1.0.0" });
    Fails(() => new PackRepository(repoFolder).ValidateAll(token), "detect insufficient catalog version");
    using (var staged = samples.PrepareBatch(versionTest, starting, [quiet, ember], token))
        staged.Commit(versionTest, token);
    var packBackup = versionTest.Backups()[0];
    Fails(() => versionTest.RollbackPacks(packBackup, "outdated preview", token),
        "reject a stale rollback preview");
    var updatedPlan = versionTest.Load();
    updatedPlan.Pc = "keep-current-path";
    versionTest.Save(updatedPlan, saveData: false);
    versionTest.RollbackPacks(packBackup, Setup.PackList(versionTest.PreviousPacks(packBackup)), token);
    Expect(versionTest.Load().Pc == updatedPlan.Pc && versionTest.Load().Packs == starting.Packs,
        "pack rollback leaves unrelated workspace settings alone");

    window = new MainWindow(community);
    window.Show();
    Click("Data Packs");
    Click("Browse Packs");
    Click("Earlier samples");
    Wait(() => HasText("Earlier samples") && HasText("2 of 2 packs"), "earlier sample catalog");
    Click("Details");
    Click("Review installation");
    Wait(() => Find("Install now") != null && HasText("2 incoming  ·  0 replaced by name"), "preview automatic dependency");
    Click("Install now");
    Wait(() => Find("View report") != null, "installed earlier samples");
    Click("Data Packs");
    Click("Review 2 updates");
    Wait(() => Find("Update all") != null, "offer catalog updates");
    Capture("pack-updates");
    PackSearch().Text = "ember-watch";
    Wait(() => HasText("1 of 5 packs"), "find updatable pack");
    Click("Details");
    Capture("pack-update-detail");
    Click("Review update");
    Wait(() => Find("Install now") != null && HasText("2 incoming  ·  2 replaced by name"), "preview dependency upgrade");
    Click("Cancel");
    Click("Discard changes");
    Click("Browse Packs");
    Click("Update all");
    Click("Install now");
    Wait(() => Find("View report") != null && Setup.PackList(community.Load()).Contains("ember-watch v1.1.0"),
        "update all commits together");
    Click("Data Packs");
    Click("Roll back packs");
    Click("Review packs");
    Capture("pack-rollback");
    Click("Restore packs");
    Wait(() => Find("Review 2 updates") != null && Setup.PackList(community.Load()).Contains("ember-watch v1.0.0"),
        "restore prior pack versions");
    window.Close();

    var lifecycle = new Setup(PathOf("installation ui"));
    Task.Run(() => lifecycle.Prepare(new Plan(), events, token)).GetAwaiter().GetResult();
    window = new MainWindow(lifecycle);
    window.Show();
    Click("Setup");
    Capture("installation-management");
    Click("Move…");
    Wait(() => Find("Confirm move") != null, "review move destination");
    var moveParent = Directory.CreateDirectory(PathOf("new location")).FullName;
    window.GetVisualDescendants().OfType<TextBox>().Single().Text = moveParent;
    Click("Confirm move");
    Wait(() => HasText("2 of 2 ready") && lifecycle.Load().Installed.StartsWith(moveParent), "move from setup");
    var relocated = PathOf("offline folder");
    Directory.Move(lifecycle.Load().Folder, relocated);
    Click("Recheck");
    Wait(() => HasText("Recover your installation"), "home detects missing folder");
    Capture("installation-recovery");
    Click("Locate…");
    window.GetVisualDescendants().OfType<TextBox>().Single().Text = relocated;
    Click("Verify & reconnect");
    Wait(() => HasText("2 of 2 ready") && lifecycle.Load().Mode == Route.Existing, "locate from home");
    Click("Setup");
    Click("Uninstall…");
    Click("Cancel");
    Expect(!lifecycle.Load().Detached, "cancel uninstall");
    Click("Uninstall…");
    Click("Confirm uninstall");
    Wait(() => HasText("Your workspace is saved") && lifecycle.Load().Detached, "uninstall keeps home accessible");
    Click("Reinstall…");
    Click("Confirm reinstall");
    Wait(() => HasText("2 of 2 ready") && !lifecycle.Load().Detached, "reinstall from home");
    window.Close();
}
finally { temp.Delete(true); }

sealed class CancelAtHealthCheck(CancellationTokenSource stop) : IProgress<string>
{
    public void Report(string text)
    {
        if (text.StartsWith("Checking the server")) stop.Cancel();
    }
}
