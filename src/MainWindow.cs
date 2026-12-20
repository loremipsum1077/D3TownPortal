using Avalonia;
using Avalonia.Controls;
using Avalonia.Automation;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Platform.Storage;
using Avalonia.Threading;
using System.Diagnostics;
using static TownPortal.Design;

namespace TownPortal;

public sealed partial class MainWindow : Window
{
    readonly Setup setup;
    readonly Border selector = new();
    Plan plan;
    readonly StackPanel body = Stack(13), rail = Stack(6);
    readonly StackPanel sidebarBottom = Stack(14);
    readonly Grid footer = new();
    readonly TextBlock message = Text("", 14, Amber);
    readonly ProgressBar progress = new() { Height = 3, Foreground = Ink(UiGold), IsVisible = false };
    readonly ScrollViewer scroll;
    CancellationTokenSource? busy;
    bool closing;

    public MainWindow(Setup setup)
    {
        this.setup = setup;
        plan = setup.Load();
        setup.Log.Write(Operation.Launcher, setup.Warning == null ? Outcome.Started : Outcome.Warning);
        if (plan.Mode == Route.Developer && plan.Page != Step.Home) plan.Advanced = true;
        Title = "D3TownPortal";
        Icon = PortalIcon();
        preferences = setup.LoadPreferences();
        Contrast(preferences.HighContrast);
        MinWidth = 840;
        MinHeight = 570;
        Width = preferences.RememberSize ? preferences.Width : 1000;
        Height = preferences.RememberSize ? preferences.Height : 728;
        if (preferences.RememberSize)
        {
            if (Screens.Primary is { } screen)
            {
                Width = Math.Max(MinWidth, Math.Min(Width, screen.WorkingArea.Width / screen.Scaling));
                Height = Math.Max(MinHeight, Math.Min(Height, screen.WorkingArea.Height / screen.Scaling - 40));
            }
            if (preferences.Maximized) WindowState = WindowState.Maximized;
        }
        AutomationProperties.SetLiveSetting(message, AutomationLiveSetting.Polite);
        WindowStartupLocation = WindowStartupLocation.CenterScreen;
        Background = Shade("#1D1613", Ash);
        var side = new Grid { RowDefinitions = new RowDefinitions("Auto,*,Auto"), ClipToBounds = true };
        void Add(Grid panel, int row, Control c)
        {
            Grid.SetRow(c, row);
            panel.Children.Add(c);
        }
        Add(side, 0, new Border { Padding = new Thickness(24, 26, 18, 14),
            Child = Stack(5, Text("D3 TownPortal", 23, Gold, true), selector) });
        Add(side, 1, new ScrollViewer { Content = new Border { Padding = new Thickness(15, 0), Child = rail } });
        Add(side, 2, new Border { Padding = new Thickness(26, 10, 12, 24), Child = Stack(12, Button("Logs & support", () => OpenLogs()), sidebarBottom) });
        main.RowDefinitions = new RowDefinitions("*,Auto,Auto,Auto");
        scroll = new ScrollViewer { Content = body };
        Add(main, 0, scroll);
        Add(main, 1, progress);
        Add(main, 2, new Border { Child = message, Padding = new Thickness(0, 12) });
        Add(main, 3, footer);
        frame = GridOf("232,*", new Border { Background = Ink(Rail), BorderBrush = Ink(Bronze), BorderThickness = new Thickness(0, 0, 1, 0), Child = side },
            new Border { Padding = new Thickness(36, 32, 36, 26), Child = new Grid { Children = { main, settingsHost } } });
        display.Page = frame;
        display.SizeChanged += (_, _) => FitSettings();
        Content = display;
        display.Apply(preferences.Zoom);
        RegisterShortcuts();
        Closed += (_, _) => DiscardInstall();
        Closing += (_, e) =>
        {
            if (updating != null)
            {
                e.Cancel = true;
                if (!handingOff) updating.Cancel();
                return;
            }
            validation?.Cancel();
            if (busy != null) { closing = e.Cancel = true; busy.Cancel(); }
            else if (dirty && Guard(Close, exiting: true)) e.Cancel = true;
            else if (child != null) { e.Cancel = true; StopOwnedAndClose(); }
            else { Save(); SaveSize(); }
        };
        Opened += InitializeWindow;
        void InitializeWindow(object? sender, EventArgs args)
        {
            Opened -= InitializeWindow;
            if (plan.Complete && plan.Page == Step.Home)
                section = preferences.Start switch
                {
                    StartPage.Sources => Section.Sources,
                    StartPage.Packs => Section.Packs,
                    StartPage.Coverage => Section.Coverage,
                    StartPage.Backups => Section.Backups,
                    StartPage.Diagnostics => Section.Diagnostics,
                    _ => Section.Home
                };
            OpenWorkspace(section);
            StartDesktop();
            CheckAtStartup();
            if ((setup.Warning ?? setup.PreferenceWarning) is { } warning) message.Text = warning;
        }
    }

    void Save()
    {
        try { setup.Save(plan, saveData: false); }
        catch (Exception ex) { setup.Log.Fail(Operation.WorkspaceSettings, ex); message.Text = "Could not save progress. " + ex.Message; }
    }

    void Changed()
    {
        plan.Complete = false;
        Save();
    }

    void Heading(string caption, string title, string description)
    {
        var heading = Text(title, 30, Gold, true);
        AutomationProperties.SetHeadingLevel(heading, 1);
        body.Children.Add(Stack(8, Text(caption.ToUpperInvariant(), 12, UiGold, true),
            heading, Text(description, 15, Muted)));
        body.Children.Add(new Border { Height = 2 });
    }

    void Footer(Control left, Control right)
    {
        footer.Children.Clear();
        footer.Children.Add(GridOf("*,Auto", left, right));
    }

    void ShowPage(Step step)
    {
        HideSettings(false);
        validation?.Cancel();
        DiscardInstall();
        plan.Page = step;
        if (step != Step.Review) plan.QuickReview = false;
        Save();
        message.Text = "";
        selector.Child = step == Step.Home ? WorkspaceSelector() : Button("Settings", OpenSettings);
        rail.Children.Clear();
        sidebarBottom.Children.Clear();
        if (step == Step.Welcome || step == Step.Home) sidebarBottom.Children.Add(ModeSwitch());
        if (offerUpdate != null) sidebarBottom.Children.Add(offerUpdate);
        sidebarBottom.Children.Add(Text($"Development build   /   {AppRelease.Current}", 12, Muted));
        body.Children.Clear();
        body.Spacing = step == Step.Home && section is Section.Home or Section.Coverage or Section.Diagnostics or Section.Packs ? 8 : 13;
        body.Margin = step == Step.Home && section is Section.Home or Section.Coverage or Section.Diagnostics or Section.Packs ? new Thickness(0, 0, 14, 0) : default;
        footer.Children.Clear();
        scroll.Offset = default;
        if (step == Step.Home)
        {
            WorkspaceNavigation();
            DrawSection();
            return;
        }
        string[] names = ["Get started", "Installation", "PC client", "Game data", "Review"];
        for (var i = 0; i < names.Length; i++)
        {
            var active = (int)step == i;
            var color = active ? Ivory : Muted;
            rail.Children.Add(new Border
            {
                Background = active ? Shade("#571811", Rail, true) : Ink(Rail),
                BorderBrush = Ink(active ? Fire : Rail), BorderThickness = new Thickness(2, 0, 0, 0),
                Padding = new Thickness(14, 11), Child = Row(14,
                    Text($"0{i + 1}", 12, active ? Amber : "#A08B75", true), Text(names[i], 15, color, active))
            });
        }
        rail.Children.Add(new Border { Padding = new Thickness(14, 15),
            Child = Text("Workspace", 15, Muted, true) });
        switch (step)
        {
            case Step.Welcome: Welcome(); break;
            case Step.Install: Installation(); break;
            case Step.Client: Client(); break;
            case Step.Data: Data(); break;
            case Step.Review: Review(); break;
        }
    }

    void Welcome()
    {
        Heading("Setup guide   /   01", "Set up your workspace",
            "Choose how to install D3Sanctuary. You can close this guide and pick up where you left off.");
        var options = new[]
        {
            ("Express setup", "Install the included development build for this user. Works offline."),
            ("Custom setup", "Choose where to install the included server."),
            ("Use an existing installation", "Connect a trusted D3Sanctuary executable you already have."),
            ("Developer setup", "Build from a local source checkout using CMake and Visual Studio.")
        };
        for (var i = 0; i < options.Length; i++)
        {
            var mode = (Route)i;
            if (mode == Route.Developer && !plan.Advanced) continue;
            var selected = plan.Mode == mode;
            var title = Text(options[i].Item1, 16, selected ? Gold : Ivory, true);
            var option = Button("", () => { plan.Mode = mode; Changed(); ShowPage(Step.Welcome); });
            AutomationProperties.SetName(option, options[i].Item1 + (selected ? ", selected" : ""));
            AutomationProperties.SetHelpText(option, options[i].Item2);
            option.HorizontalAlignment = HorizontalAlignment.Stretch;
            option.HorizontalContentAlignment = HorizontalAlignment.Stretch;
            option.Padding = new Thickness(0);
            option.Content = Panel(GridOf("32,*", Text(selected ? "●" : "○", 19, selected ? Amber : Muted),
                Stack(4, GridOf("*,Auto", title, Text(i == 0 ? "RECOMMENDED" : "", 11, Gold, true)),
                    Text(options[i].Item2, 14, Muted))), selected);
            body.Children.Add(option);
        }
        body.Children.Add(Text("Setup prepares a local test instance. Game support is still in development.", 13, Muted));
        var express = plan.Mode == Route.Express;
        var actions = Row(10, Button(express ? "Step by step" : "Continue  →", () => ShowPage(Step.Install), !express));
        if (express) actions.Children.Add(Button("Review Express setup  →", () =>
        {
            plan.QuickReview = true;
            ShowPage(Step.Review);
        }, true));
        Footer(Button("Save & exit", Close), actions);
    }

    void Field(string label, string value, Action<string> set, bool file = false, Action<string>? picked = null,
        bool index = false)
    {
        var input = new TextBox { Text = value, PlaceholderText = index ? "Auto-detect coretoc.dat" : file ? "Choose an executable" : "Choose a folder",
            VerticalContentAlignment = VerticalAlignment.Center, MinHeight = 40 };
        input.PropertyChanged += (_, change) => { if (change.Property != TextBox.TextProperty) return; var current = input.Text?.Trim() ?? ""; if (value != current)
            { value = current; set(current); if (plan.Page != Step.Home) Changed(); else Checkpoint(); } };
        var browse = Button("Browse…", async () =>
        {
            try
            {
                var path = file || index
                    ? (await StorageProvider.OpenFilePickerAsync(new FilePickerOpenOptions { Title = label,
                        FileTypeFilter = [index ? new FilePickerFileType("Console index") { Patterns = ["coretoc.dat"] }
                            : new FilePickerFileType("D3Sanctuary") { Patterns = ["d3sanctuary.exe"] }] }))
                        .FirstOrDefault()?.TryGetLocalPath()
                    : (await StorageProvider.OpenFolderPickerAsync(new FolderPickerOpenOptions { Title = label }))
                        .FirstOrDefault()?.TryGetLocalPath();
                if (path == null) return;
                input.Text = path;
                set(path);
                if (plan.Page != Step.Home) Changed(); else Checkpoint();
                picked?.Invoke(path);
            }
            catch (Exception ex) { message.Text = ex.Message; }
        });
        AutomationProperties.SetName(input, label);
        AutomationProperties.SetName(browse, "Browse for " + label);
        body.Children.Add(Stack(7, Text(label, 14, Ivory, true),
            GridOf("*,10,Auto", input, new Border(), browse)));
    }

    void Installation()
    {
        Heading("Setup guide   /   02", "Install D3Sanctuary", plan.Mode switch
        {
            Route.Existing => "Select a trusted executable. It will be run in place after you confirm setup.",
            Route.Developer => "Only select source code you trust. The build runs locally and uses a separate build folder.",
            _ => "The management server is included. No downloads, developer tools or administrator access required."
        });
        if (plan.Mode == Route.Custom) Field("Install in a dedicated folder", plan.Folder, v => plan.Folder = v);
        if (plan.Mode == Route.Existing) Field("Server executable", plan.Existing, v => plan.Existing = v, true);
        if (plan.Mode == Route.Developer) Field("D3Sanctuary source folder", plan.Source, v => plan.Source = v);
        if (plan.Mode == Route.Express) body.Children.Add(Panel(Stack(6, Text("Installation folder", 15, Ivory, true),
            Text(setup.DefaultFolder, 14, Muted))));
        body.Children.Add(Panel(Stack(9, Text("System check", 16, Ivory, true),
            Text("✓   Windows x64", 14, UiGold), Text("✓   Desktop runtime included", 14, UiGold),
            Text(plan.Mode switch { Route.Developer => "Next we’ll check for CMake and the source files.",
                Route.Existing => "Next we’ll check your selection.", _ => "Next we’ll check storage and write access." }, 14, Muted))));
        body.Children.Add(Text("Your private instance stays separate from the game installation.", 14, Muted));
        Footer(Button("Back", () => ShowPage(Step.Welcome)), Button("Check & continue  →", () =>
            Check(() => setup.CheckInstall(plan), Step.Client), true));
    }

    void Client()
    {
        Heading("Setup guide   /   03", "Find your PC client",
            "Optional. Choose an existing Windows installation to verify its version and storage. Your game files stay untouched.");
        body.Children.Add(FindGames());
        Field("Diablo III folder", plan.Pc, v => plan.Pc = v);
        body.Children.Add(Panel(Stack(7, Text("What to look for", 15, Ivory, true),
            Text("Select the folder containing the game and Data. This build checks Windows version 2.8.0.99920.", 14, Muted))));
        body.Children.Add(Button("Skip PC client", () => { plan.Pc = ""; Changed(); ShowPage(Step.Data); }));
        Footer(Button("Back", () => ShowPage(Step.Install)), Button("Continue  →", () =>
            Check(() => Sources.CheckPc(plan.Pc), Step.Data), true));
    }

    async void ChooseGame(Plan draft, bool wizard)
    {
        try
        {
            var folder = (await StorageProvider.OpenFolderPickerAsync(new FolderPickerOpenOptions
                { Title = "Choose your Switch, PS4 or loose game data folder" })).FirstOrDefault()?.TryGetLocalPath();
            if (folder == null) return;
            folder = Sources.LocateGame(folder);
            var platform = Sources.DetectPlatform(folder);
            draft.Platform = platform;
            draft.Base = folder;
            draft.Update = platform == "PS4" ? Sources.SuggestUpdate(folder) : "";
            draft.ConsoleIndex = "";
            if (wizard)
            {
                Changed();
                ShowPage(Step.Data);
                Check(() => Sources.CheckData(draft), Step.Review);
            }
            else
            {
                EditSources(draft);
                SaveSource(draft);
            }
        }
        catch (Exception ex) { message.Text = ex.Message; }
    }

    void Data()
    {
        Heading("Setup guide   /   04", "Choose game data",
            "Select a Switch or PS4 game folder, a loose export or custom packs. Loose files work without archives.");
        body.Children.Add(FindGames());
        var choices = Row(8, Button("Choose folder…", () => ChooseGame(plan, true)));
        foreach (var platform in new[] { "None", "Switch", "PS4", "Loose" })
            choices.Children.Add(Button(platform, () =>
            {
                if (plan.Platform != platform) { plan.Base = ""; plan.Update = ""; plan.ConsoleIndex = ""; }
                plan.Platform = platform;
                Changed();
                ShowPage(Step.Data);
            }, plan.Platform == platform));
        body.Children.Add(choices);
        if (plan.Platform != "None")
            Field(plan.Platform == "PS4" ? "Unpacked PS4 game or parent folder" : plan.Platform == "Loose" ? "Loose game data folder" : "Unpacked Switch game or romfs folder",
                plan.Base, v => plan.Base = v, picked: path =>
                {
                    plan.ConsoleIndex = "";
                    if (plan.Platform == "PS4") plan.Update = Sources.SuggestUpdate(path);
                    ShowPage(Step.Data);
                });
        if (plan.Platform != "None")
            Field("Matching index  ·  optional if detected", plan.ConsoleIndex, v => plan.ConsoleIndex = v, index: true);
        if (plan.Platform == "PS4") Field("Separate 2.7.7 update  ·  leave blank if merged", plan.Update, v => plan.Update = v);
        Field("Custom data packs  ·  optional", plan.Packs, v => { plan.Packs = v; plan.PackOrder = []; });
        body.Children.Add(Text("Choose a folder of JSON packs for any data category. After setup, use Diagnostics to test record loading in Sanctuary.", 14, Muted));
        body.Children.Add(Button("Skip all game data", () =>
        {
            plan.Platform = "None"; plan.Base = plan.Update = plan.Packs = plan.ConsoleIndex = ""; plan.PackOrder = []; Changed(); ShowPage(Step.Review);
        }));
        Footer(Button("Back", () => ShowPage(Step.Client)), Button("Review setup  →", () =>
            Check(() => Sources.CheckData(plan), Step.Review), true));
    }

    void Check(Action action, Step next) =>
        Run(Operation.DataSelection, "Checking your selection…", token => Task.Run(action, token), () => ShowPage(next));
}
