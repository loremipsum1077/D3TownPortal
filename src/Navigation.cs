using Avalonia;
using Avalonia.Controls;
using Avalonia.Input.Platform;
using Avalonia.Layout;
using Avalonia.Media;
using static TownPortal.Design;

namespace TownPortal;

public sealed partial class MainWindow
{
    enum Section { Home, Play, Logs, Accounts, Events, Rules, Workspaces, Backups, Setup, Sources, Packs, Coverage, Diagnostics, Developer, Settings }
    Section section;
    bool consoleTab;
    DefinitionIssue? repair;

    Control ModeSwitch()
    {
        var toggle = new ToggleSwitch
        {
            IsChecked = plan.Advanced, OnContent = "Advanced mode", OffContent = "Advanced mode",
            FontSize = 13, Foreground = Ink(Bright)
        };
        Avalonia.Automation.AutomationProperties.SetName(toggle, "Advanced mode");
        toggle.IsCheckedChanged += (_, _) =>
        {
            if (plan.Advanced == toggle.IsChecked) return;
            if (child != null && !playing)
            {
                toggle.IsChecked = true;
                message.Text = "Stop the synthetic instance in Developer tools before leaving Advanced mode.";
                return;
            }
            if (dirty)
            {
                var enabled = toggle.IsChecked;
                toggle.IsChecked = plan.Advanced;
                Guard(() => toggle.IsChecked = enabled);
                return;
            }
            plan.Advanced = toggle.IsChecked == true;
            if (!plan.Advanced)
            {
                if (plan.Page != Step.Home && plan.Mode == Route.Developer) plan.Mode = Route.Express;
                if (section == Section.Developer) section = Section.Home;
            }
            ShowPage(plan.Page);
        };
        return toggle;
    }

    void Navigate(Section destination, bool console = false, DefinitionIssue? issue = null)
    {
        if (busy != null) return;
        if (Guard(() => Navigate(destination, console, issue))) return;
        EndEdit();
        repair = issue;
        section = destination;
        consoleTab = console;
        ShowPage(Step.Home);
    }

    void WorkspaceNavigation()
    {
        void PageLink(Section page, string label)
        {
            var active = section == page;
            var link = Button(label, () => { if (page == Section.Settings) OpenSettings(); else Navigate(page); });
            Avalonia.Automation.AutomationProperties.SetName(link, label + (active ? ", current page" : ""));
            link.HorizontalAlignment = HorizontalAlignment.Stretch;
            link.HorizontalContentAlignment = HorizontalAlignment.Left;
            Place(link, active);
            rail.Children.Add(link);
        }
        PageLink(Section.Home, "Home");
        PageLink(Section.Play, "Play");
        // The original game has none of these.
        var current = plan.Edition == Edition.Current;
        if (current)
        {
            PageLink(Section.Accounts, "Accounts");
            PageLink(Section.Events, "Seasons & events");
            PageLink(Section.Rules, "Server rules");
            PageLink(Section.Logs, "Logs");
        }
        // Playing above, what it runs on below.
        rail.Children.Add(new Border { Height = 1, Background = Ink(Line), Margin = new Thickness(14, 8) });
        PageLink(Section.Setup, "Setup");
        if (current)
        {
            PageLink(Section.Sources, "Data Sources");
            PageLink(Section.Packs, "Data Packs");
            PageLink(Section.Coverage, "Data Coverage");
        }
        PageLink(Section.Backups, "Backups");
        PageLink(Section.Diagnostics, "Diagnostics");
        if (plan.Advanced) PageLink(Section.Developer, "Developer tools");
        PageLink(Section.Settings, "Settings");
    }

    void DrawSection()
    {
        switch (section)
        {
            case Section.Workspaces: ManageWorkspaces(); break;
            case Section.Backups: ShowBackups(); break;
            case Section.Setup: ManageInstallation(editing ?? plan.Copy()); break;
            case Section.Sources: EditSources(editing ?? plan.Copy()); break;
            case Section.Packs: EditPacks(editing ?? plan.Copy()); break;
            case Section.Coverage: LoadCoverage(); break;
            case Section.Play: PlayPage(); break;
            case Section.Logs: LogsPage(); break;
            case Section.Accounts: AccountsPage(); break;
            case Section.Events: EventsPage(); break;
            case Section.Rules: RulesPage(); break;
            default: RefreshChecks(); break;
        }
    }

    void RefreshChecks()
    {
        Requirements? report = null;
        var snapshot = plan.Copy();
        Run(Operation.WorkspaceCheck, "Checking your workspace…", async token =>
        {
            report = await Task.Run(() => Requirements.Check(setup, snapshot, token), token);
        }, () =>
        {
            var checks = report!;
            setup.Log.Checks(checks);
            setup.Log.Write(Operation.WorkspaceCheck,
                checks.ReadyCount == 2 && checks.SourceErrors == 0 ? Outcome.Passed : Outcome.Warning);
            if (section == Section.Developer && plan.Advanced) DeveloperTools(checks);
            else if (section == Section.Diagnostics) Diagnostics(checks);
            else Dashboard(checks);
        });
    }

    void StatusRow(Requirement item, Action action, string? label = null)
    {
        var skipped = item.State == RequirementState.Skipped;
        var blocked = item.State == RequirementState.Blocked;
        var color = item.Passed ? Good : skipped || blocked ? Muted : Warning;
        var symbol = item.Passed ? "✓" : skipped || blocked ? "–" : "!";
        var button = Button(label ?? (item.Passed ? "Manage" : skipped ? "Add" : blocked ? "Setup" : "Fix"), action);
        button.Width = 98;
        button.Padding = new Thickness(10, 6);
        var row = Panel(GridOf("30,*,Auto", Text(symbol, 18, color, true),
            new Border { Padding = new Thickness(0, 0, 12, 0),
                Child = Stack(3, Text(item.Name, 15, Bright, true), Text(item.Detail, 13,
                    item.State is RequirementState.Missing or RequirementState.Unconfigured ? Warning : Muted)) }, button));
        row.Padding = new Thickness(16, 6);
        body.Children.Add(row);
    }

    void Dashboard(Requirements checks)
    {
        var ready = checks.ReadyCount == 2;
        Heading("Local workspace", "Your Sanctuary", ready
            ? "Everything for this workspace, and what it still needs."
            : "Finish the required steps below to restore your local workspace.");
        if (upgradeNotice != null)
        {
            body.Children.Add(Text(upgradeNotice, 14, Good, true));
            upgradeNotice = null;
        }
        UpgradeOffer(checks.Running || child != null, ready || plan.ToolDigest == "");
        var playable = GameChoice.Ready(plan);
        var original = plan.Edition == Edition.Original;
        if (ready)
            body.Children.Add(Panel(GridOf("*,12,Auto",
                Stack(4, Text(playable ? "Ready to play" : "Choose your games to play", 16, playable ? Good : Warning, true),
                    Text(playable ? "The Play page starts the server and the game together."
                        : original ? "The original Diablo III needs your PC 1.0.8 game and your PS3 game."
                        : "Play needs your PC game and your unpacked Switch 2.7.7 game.", 13, Muted)), new Border(),
                Button(playable ? "Play" : "Choose games", () => Navigate(Section.Play), true))));
        // Records only matter to people who add data of their own. The console archives work without them.
        if (!original && (!ready || checks.SourceErrors > 0 || plan.Packs != "" || plan.Platform == "Loose" || plan.ConsoleIndex != "" || plan.Advanced))
            DefinitionDashboard(checks);
        body.Children.Add(GridOf("*,Auto", Text("Server", 17, Bright, true),
            Text($"{checks.ReadyCount} of 2 ready", 14, ready ? Good : Warning, true)));
        StatusRow(checks.Server, () => Navigate(Section.Setup), plan.Detached ? "Reinstall" : null);
        if (checks.Instance.State == RequirementState.Unconfigured)
            StatusRow(checks.Instance, () => Run(Operation.Restore, "Restoring the local instance…", async token =>
            {
                setup.CheckExecutable(plan);
                await setup.Command(plan.Installed, "setup", token);
            }, () => Navigate(Section.Home)), "Restore");
        else if (checks.Instance.State == RequirementState.Blocked)
            StatusRow(checks.Instance, () => Navigate(Section.Setup));
        else
            StatusRow(checks.Instance, () => Navigate(Section.Diagnostics), "Details");
        if (original)
        {
            SectionTitle("Game files");
            GameFiles(child == null);
            Footer(Text($"Last checked at {DateTime.Now:t}", 13, Muted), Button("Recheck", () => Navigate(Section.Home)));
            return;
        }
        var summary = checks.SourceErrors switch
        {
            0 => playable ? "Both games found" : "Play needs both games", 1 => "1 source needs attention",
            _ => $"{checks.SourceErrors} sources need attention"
        };
        body.Children.Add(GridOf("*,Auto", Text("Game files", 17, Bright, true),
            Text(summary, 13, checks.SourceErrors == 0 ? Muted : Warning)));
        StatusRow(checks.Client, () => Navigate(Section.Sources));
        StatusRow(checks.ConsoleData, () => Navigate(Section.Sources, true));
        StatusRow(checks.Packs, () => Navigate(Section.Packs));
        Footer(checks.ConsoleData.Passed && plan.Platform != "None"
                ? Button("Browse game files", BrowseGame) : Text($"Last checked at {DateTime.Now:t}", 13, Muted),
            Button("Recheck", () => Navigate(Section.Home)));
    }

    void Diagnostics(Requirements checks)
    {
        Heading("Local workspace", "Diagnostics", "These checks read your current installation and selected folders. They do not launch the game.");
        body.Children.Add(Row(8, Button("View logs", () => OpenLogs()), Button("Create support report", () => OpenLogs(true), true)));
        var results = new[] { checks.Server, checks.Instance, checks.Client, checks.ConsoleData, checks.Packs };
        foreach (var item in results)
        {
            var label = item.State switch
            {
                RequirementState.Ready => "Passed", RequirementState.Missing => "Check failed",
                RequirementState.Blocked => "Blocked", RequirementState.Unconfigured => "Setup needed", _ => "Skipped"
            };
            body.Children.Add(Stack(4, GridOf("*,Auto", Text(item.Name, 15, Bright, true),
                Text(label, 14, item.Passed ? Good : item.State == RequirementState.Skipped ? Muted : Warning, true)),
                Text(item.Detail, 14, Muted), new Border { Height = 1, Background = Ink(Line) }));
        }
        if (checks.Server.Passed && checks.ConsoleData.State != RequirementState.Missing && checks.Packs.State != RequirementState.Missing &&
            (checks.ConsoleData.Passed || checks.Packs.Passed))
        {
            var key = new TextBox { PlaceholderText = "Optional record key, e.g. sno.25/10 or behavior/patrol" };
            Avalonia.Automation.AutomationProperties.SetName(key, "Optional record key");
            var result = Text("Check saved sources. Changes take effect on the next server start.", 13, Muted);
            body.Children.Add(Panel(Stack(7, Text("Sanctuary data provider", 15, Bright, true),
                GridOf("*,10,Auto", key, new Border(), Button("Check data", () =>
                {
                    var record = key.Text?.Trim() ?? "";
                    var summary = "";
                    result.Text = "Checking…";
                    Run(Operation.SanctuaryData, "Reading the saved data selection…", async token =>
                    {
                        setup.CheckExecutable(plan);
                        try
                        {
                            summary = await Processes.CheckData(plan.Installed, setup.Instance, record, token);
                        }
                        catch (InvalidDataException ex) { result.Text = ex.Message; throw; }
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
        Heading("Advanced mode", "Developer tools", "Starting the test server loads saved data sources. Marker and walk tests use synthetic data.");
        body.Children.Add(Panel(Stack(7, Text(checks.Instance.Detail, 16, Bright, true), Text(plan.Installed, 14, Muted))));
        if (playing) body.Children.Add(Text("Play is running. Stop it on the Play page first.", 14, Warning));
        else if (checks.ReadyCount == 2)
        {
            var running = checks.Running || child != null;
            if (activeSources != null) body.Children.Add(Text(activeSources, 14, Bright, true));
            body.Children.Add(Button(running ? "Stop synthetic" : "Start synthetic", () =>
                Run(running ? Operation.SanctuaryStop : Operation.SanctuaryStart, "Updating instance…", running ? Stop : Start, () => Navigate(Section.Developer)), true));
            body.Children.Add(Row(8, Button("Marker test", () => Simulate(false)), Button("Walk test", () => Simulate(true))));
        }
        else body.Children.Add(Text(checks.Server.Detail, 14, Warning));
        Footer(Button("Open setup", () => Navigate(Section.Setup)), Button("Recheck", () => Navigate(Section.Developer)));
    }
}
