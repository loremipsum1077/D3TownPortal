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
        File.WriteAllText(file, "fixture");
    }
    Fixture("data/romfs/CPKs/Common.cpk");
    Fails(() => Sources.CheckData(console), "missing update");
    Fixture("data/romfs/Update/CPKs/Patch2_7_7.cpk");
    Expect(Sources.CheckData(console).Contains("Switch"), "Switch layout");
    Fixture("update/CPKs/Common.cpk");
    Fixture("update/Update/CPKs/Patch2_7_7.cpk");
    console.Platform = "PS4";
    console.Update = PathOf("update");
    Expect(Sources.CheckData(console).Contains("1 base"), "split PS4 layout");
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
    Capture("welcome");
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
    Wait(() => Find("Advanced") != null && ui.Load().Complete, "desktop express setup");
    Capture("dashboard");
    Click("Advanced");
    Click("Start synthetic");
    Wait(() => Find("Stop synthetic") != null, "synthetic instance running");
    Click("Stop synthetic");
    Wait(() => Find("Start synthetic") != null, "synthetic instance stopped");
    window.Close();
}
finally { temp.Delete(true); }
