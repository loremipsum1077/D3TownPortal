using Avalonia;
using Avalonia.Headless;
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

var temp = Directory.CreateDirectory(Path.Combine("build", "test " + Guid.NewGuid().ToString("N")[..8]));
try
{
    string PathOf(string dir) => Path.Combine(temp.FullName, dir);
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
    var other = new Plan { Mode = Route.Existing, Existing = path };
    setup.Prepare(other, events, token).GetAwaiter().GetResult();
    Expect(other.Digest == original, "existing installation");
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

    AppBuilder.Configure<App>().UseSkia().UseHeadless(new AvaloniaHeadlessPlatformOptions
        { UseHeadlessDrawing = false }).SetupWithoutStarting();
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
    Capture("welcome");
    Expect(!HasText("Developer setup"), "developer route hidden on first run");
    SetAdvanced(true);
    Expect(HasText("Developer setup"), "developer route available in advanced mode");
    SetAdvanced(false);
    Expect(window.Icon != null, "portal window icon");
    window.Width = window.MinWidth;
    window.Height = window.MinHeight;
    Capture("compact");
    var footer = window.GetVisualDescendants().OfType<TextBlock>().Single(t => t.Text?.StartsWith("Development build") == true);
    var rail = window.GetVisualDescendants().OfType<TextBlock>().Single(t => t.Text == "Workspace");
    Expect(footer.TranslatePoint(default, window)!.Value.Y >=
        rail.TranslatePoint(default, window)!.Value.Y + rail.Bounds.Height, "footer clears navigation at minimum size");
    window.Width = 1000;
    window.Height = 728;
    Click("Review Express");
    Click("Back");
    Click("Step by step");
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
    Capture("dashboard");
    Click("Data Coverage");
    Wait(() => Find("Choose index") != null && HasText("Coverage unavailable"), "no index guidance");
    Expect(Find("Developer tools") == null && Find("Start synthetic") == null, "simple mode hides tools");
    Click("Data Sources");
    Click("Console data");
    Click("PS4");
    Click("Cancel");
    Expect(ui.Load().Platform == "None", "discard unsaved console draft");
    Click("Data Sources");
    Click("Console data");
    Click("PS4");
    Click("Data Sources");
    Click("Console data");
    Click("Loose");
    var looseFields = window.GetVisualDescendants().OfType<TextBox>().ToList();
    looseFields[0].Text = exported.Base;
    looseFields[1].Text = index;
    Pump();
    Click("Save source");
    Wait(() => ui.Load().Platform == "Loose" && Find("Browse game files") != null, "loose import saved without archives");
    Click("Data Coverage");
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
    File.WriteAllText(Path.Combine(new Preparation(ui.Home).Folder, Preparation.ConsoleFile), "corrupt");
    Click("Recheck");
    Wait(() => Find("Prepare data") != null, "damaged catalog prompts repair");
    Click("Prepare data");
    Wait(() => Find("Recheck") != null && Find("Prepare data") == null, "catalog repair from Home");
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
    Click("Save packs");
    Wait(() => HasText("3 of 3 enabled  ·  9 records  ·  Prepared"), "pack status refresh");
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
    Wait(() => HasText("2 of 3 enabled  ·  3 records  ·  Prepared"), "disabled layer saved");
    Expect(Catalog.Resolve(ui.Load()).Winners["behavior/patrol"].Owner == "summer", "disabled layer skipped");
    Click("Diagnostics");
    Wait(() => Find("Run checks") != null, "diagnostics");
    Click("Check data");
    Wait(() => window.GetVisualDescendants().OfType<TextBlock>().Any(t => t.Text?.Contains("indexed without files") == true),
        "diagnostics reads saved native provider totals");
    Capture("provider");
    Click("Settings");
    SetAdvanced(true);
    Expect(ui.Load().Advanced, "advanced preference saved");
    window.Close();
    window = new MainWindow(ui);
    window.Show();
    Click("Developer tools");
    Click("Start synthetic");
    Wait(() => Find("Stop synthetic") != null, "synthetic instance running");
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
}
finally { temp.Delete(true); }
