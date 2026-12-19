using Avalonia;
using Avalonia.Controls;
using Avalonia.Input.Platform;
using Avalonia.Layout;
using Avalonia.Media;
using System.Diagnostics;
using static TownPortal.Design;

namespace TownPortal;

public sealed partial class MainWindow
{
    enum Section { Home, Setup, Sources, Packs, Coverage, Diagnostics, Developer, Settings }
    Section section;
    bool consoleTab;

    Control ModeSwitch()
    {
        var toggle = new ToggleSwitch
        {
            IsChecked = plan.Advanced, OnContent = "Advanced mode", OffContent = "Advanced mode",
            FontSize = 13, Foreground = Ink(Ivory)
        };
        toggle.IsCheckedChanged += (_, _) =>
        {
            if (plan.Advanced == toggle.IsChecked) return;
            if (child != null)
            {
                toggle.IsChecked = true;
                message.Text = "Stop the synthetic instance in Developer tools before leaving Advanced mode.";
                return;
            }
            plan.Advanced = toggle.IsChecked == true;
            if (!plan.Advanced)
            {
                if (plan.Page == Step.Welcome && plan.Mode == Route.Developer) plan.Mode = Route.Express;
                if (section == Section.Developer) section = Section.Home;
            }
            ShowPage(plan.Page);
        };
        return toggle;
    }

    void Navigate(Section destination, bool console = false)
    {
        if (busy != null) return;
        section = destination;
        consoleTab = console;
        ShowPage(Step.Home);
    }

    void WorkspaceNavigation()
    {
        void Link(Section page, string label)
        {
            var active = section == page;
            var link = Button(label, () => Navigate(page));
            link.HorizontalAlignment = HorizontalAlignment.Stretch;
            link.HorizontalContentAlignment = HorizontalAlignment.Left;
            link.Background = active ? Shade("#571811", Rail, true) : Ink(Rail);
            link.Foreground = Ink(active ? Ivory : Muted);
            link.BorderThickness = new Thickness(2, 0, 0, 0);
            link.BorderBrush = Ink(active ? Fire : Rail);
            link.CornerRadius = new CornerRadius(0);
            link.FontSize = 15;
            link.FontWeight = active ? FontWeight.SemiBold : FontWeight.Normal;
            rail.Children.Add(link);
        }
        Link(Section.Home, "Home");
        Link(Section.Setup, "Setup");
        Link(Section.Sources, "Data Sources");
        Link(Section.Packs, "Data Packs");
        Link(Section.Coverage, "Data Coverage");
        Link(Section.Diagnostics, "Diagnostics");
        if (plan.Advanced) Link(Section.Developer, "Developer tools");
        Link(Section.Settings, "Settings");
    }

    void DrawSection()
    {
        switch (section)
        {
            case Section.Setup: ManageInstallation(plan.Copy()); break;
            case Section.Sources: EditSources(plan.Copy()); break;
            case Section.Packs: EditPacks(plan.Copy()); break;
            case Section.Coverage: LoadCoverage(); break;
            case Section.Settings:
                Heading("Preferences", "Settings", "These choices are saved for your Windows user.");
                body.Children.Add(Panel(Stack(8, Text("Advanced mode", 16, Ivory, true),
                    Text("Use the switch at the bottom of the sidebar to show developer builds, process controls and offline simulations.", 14, Muted),
                    Text(plan.Advanced ? "Enabled" : "Disabled", 14, Gold, true))));
                body.Children.Add(Panel(Stack(8, Text("Local storage", 16, Ivory, true), Text(setup.Home, 14, Muted),
                    Button("Open settings folder", () =>
                    {
                        try { Process.Start(new ProcessStartInfo(setup.Home) { UseShellExecute = true }); }
                        catch (Exception e) { message.Text = e.Message; }
                    }))));
                body.Children.Add(Text("Your configuration and private instance are stored here. Game files stay in their original locations.", 14, Muted));
                break;
            default: RefreshChecks(); break;
        }
    }

    void RefreshChecks()
    {
        Requirements? report = null;
        var snapshot = plan.Copy();
        Run("Checking your workspace…", async token =>
        {
            report = await Task.Run(() => Requirements.Check(setup, snapshot, token), token);
        }, () =>
        {
            var checks = report!;
            if (section == Section.Developer && plan.Advanced) DeveloperTools(checks);
            else if (section == Section.Diagnostics) Diagnostics(checks);
            else Dashboard(checks);
        });
    }

    void StatusRow(Requirement item, Action action, string? label = null)
    {
        var skipped = item.State == RequirementState.Skipped;
        var blocked = item.State == RequirementState.Blocked;
        var color = item.Passed ? Gold : skipped || blocked ? Muted : Amber;
        var symbol = item.Passed ? "✓" : skipped || blocked ? "–" : "!";
        var button = Button(label ?? (item.Passed ? "Manage" : skipped ? "Add" : blocked ? "Setup" : "Fix"), action);
        button.Width = 98;
        var row = Panel(GridOf("30,*,Auto", Text(symbol, 18, color, true),
            new Border { Padding = new Thickness(0, 0, 12, 0),
                Child = Stack(3, Text(item.Name, 15, Ivory, true), Text(item.Detail, 13,
                    item.State is RequirementState.Missing or RequirementState.Unconfigured ? Amber : Muted)) }, button));
        row.Padding = new Thickness(16, 10);
        body.Children.Add(row);
    }

    void Dashboard(Requirements checks)
    {
        var ready = checks.ReadyCount == 2;
        Heading("Local workspace", "Your Sanctuary", ready
            ? "Local setup is complete. Gameplay is still in development."
            : "Finish the required steps below to restore your local workspace.");
        body.Children.Add(GridOf("*,Auto", Text("Requirements", 17, Ivory, true),
            Text($"{checks.ReadyCount} of 2 ready", 14, ready ? Gold : Amber, true)));
        StatusRow(checks.Server, () => Navigate(Section.Setup));
        if (checks.Instance.State == RequirementState.Unconfigured)
            StatusRow(checks.Instance, () => Run("Restoring the local instance…", async token =>
            {
                setup.CheckExecutable(plan);
                await Processes.Cli(plan.Installed, setup.Instance, "setup", token);
            }, () => Navigate(Section.Home)), "Restore");
        else if (checks.Instance.State == RequirementState.Blocked)
            StatusRow(checks.Instance, () => Navigate(Section.Setup));
        else
            StatusRow(checks.Instance, () => Navigate(Section.Diagnostics), "Details");
        var summary = checks.SourceErrors switch
        {
            0 when checks.NeedsPreparation => "Prepare data to refresh your catalog",
            0 => "Not required for setup", 1 => "1 source needs attention",
            _ => $"{checks.SourceErrors} sources need attention"
        };
        body.Children.Add(GridOf("*,Auto", Text("Optional data", 17, Ivory, true),
            Text(summary, 13, checks.SourceErrors == 0 ? Muted : Amber)));
        StatusRow(checks.Client, () => Navigate(Section.Sources));
        StatusRow(checks.ConsoleData, () => Navigate(Section.Sources, true));
        StatusRow(checks.Packs, () => Navigate(Section.Packs));
        var prepare = Button("Prepare data", () =>
        {
            var reporter = new Progress<string>(status => { if (busy != null) message.Text = status; });
            Run("Preparing saved data…", token => Task.Run(() =>
                new Preparation(setup.Home).Run(plan, reporter, token, checks.ConsoleData.Passed, checks.Packs.Passed),
                token), () => Navigate(Section.Home));
        }, true);
        Footer(checks.NeedsPreparation ? prepare : checks.ConsoleData.Passed && plan.Platform != "None"
                ? Button("Browse game files", BrowseGame) : Text($"Last checked at {DateTime.Now:t}", 13, Muted),
            Button("Recheck", () => Navigate(Section.Home), true));
    }

    void Diagnostics(Requirements checks)
    {
        Heading("Local workspace", "Diagnostics", "These checks read your current installation and selected folders. They do not launch the game.");
        var results = new[] { checks.Server, checks.Instance, checks.Client, checks.ConsoleData, checks.Packs };
        foreach (var item in results)
        {
            var label = item.State switch
            {
                RequirementState.Ready => "Passed", RequirementState.Missing => "Check failed",
                RequirementState.Blocked => "Blocked", RequirementState.Unconfigured => "Setup needed", _ => "Skipped"
            };
            body.Children.Add(Stack(4, GridOf("*,Auto", Text(item.Name, 15, Ivory, true),
                Text(label, 14, item.Passed ? Gold : item.State == RequirementState.Skipped ? Muted : Amber, true)),
                Text(item.Detail, 14, Muted), new Border { Height = 1, Background = Ink("#413227") }));
        }
        if (checks.Server.Passed && !checks.NeedsPreparation && checks.ConsoleData.State != RequirementState.Missing && checks.Packs.State != RequirementState.Missing &&
            (checks.ConsoleData.Passed || checks.Packs.Passed))
        {
            var key = new TextBox { PlaceholderText = "Optional record key, e.g. sno.25/10 or behavior/patrol" };
            var result = Text("Leave blank for totals or enter a key to load one record.", 13, Muted);
            body.Children.Add(Panel(Stack(7, Text("Sanctuary data provider", 15, Ivory, true),
                GridOf("*,10,Auto", key, new Border(), Button("Check data", () =>
                {
                    var record = key.Text?.Trim() ?? "";
                    var summary = "";
                    result.Text = "Checking…";
                    Run("Reading the saved data selection…", async token =>
                    {
                        setup.CheckExecutable(plan);
                        try
                        {
                            summary = await Processes.CheckData(plan.Installed, new Preparation(setup.Home).Folder, record, token);
                        }
                        catch (InvalidDataException ex) { summary = ex.Message; }
                    }, () => result.Text = summary);
                })), result)));
        }
        body.Children.Add(Button("Copy status summary", async () =>
        {
            try
            {
                var clipboard = Clipboard ?? throw new InvalidOperationException("Clipboard unavailable.");
                await clipboard.SetTextAsync(string.Join(Environment.NewLine, results.Select(r => $"{r.Name} — {r.State}")));
                message.Text = "Copied check names and status only. Folder paths were excluded.";
            }
            catch (Exception ex) { message.Text = ex.Message; }
        }));
        Footer(Button("View requirements", () => Navigate(Section.Home)), Button("Run checks", () => Navigate(Section.Diagnostics), true));
    }

    void DeveloperTools(Requirements checks)
    {
        Heading("Advanced mode", "Developer tools", "Use the synthetic process and offline tests independently of your game data.");
        body.Children.Add(Panel(Stack(7, Text(checks.Instance.Detail, 16, Ivory, true), Text(plan.Installed, 14, Muted))));
        if (checks.ReadyCount == 2)
        {
            var running = checks.Running || child != null;
            body.Children.Add(Button(running ? "Stop synthetic" : "Start synthetic", () =>
                Run("Updating instance…", running ? Stop : Start, () => Navigate(Section.Developer)), true));
            body.Children.Add(Row(8, Button("Marker test", () => Simulate(false)), Button("Walk test", () => Simulate(true))));
        }
        else body.Children.Add(Text(checks.Server.Detail, 14, Amber));
        Footer(Button("Open setup", () => Navigate(Section.Setup)), Button("Recheck", () => Navigate(Section.Developer)));
    }
}
