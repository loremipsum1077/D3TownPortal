using Avalonia;
using Avalonia.Controls;
using static TownPortal.Design;

namespace TownPortal;

public sealed partial class MainWindow
{
    CancellationTokenSource? validation;

    void RepairHint()
    {
        if (repair == null) return;
        body.Children.Add(Panel(Stack(4, Text(repair.Title, 15, Warning, true),
            Text(repair.Advice, 14, Bright), Text("Save your changes to check again.", 13, Muted))));
    }

    void DefinitionDashboard(Requirements checks)
    {
        var card = Panel(new Border());
        card.Padding = new Thickness(16, 12);
        body.Children.Add(card);
        void Show(string title, string detail, Control action, bool warning = false)
        {
            card.Child = GridOf("*,12,Auto",
                Stack(4, Text(title, 16, warning ? Warning : Bright, true), Text(detail, 13, Muted)),
                new Border(), action);
        }
        void SourcesPage() => Navigate(Section.Sources, true);
        void PacksPage() => Navigate(Section.Packs);
        if (checks.ReadyCount != 2)
        {
            if (!checks.Server.Passed && child == null)
            {
                Show(plan.Detached ? "Your workspace is saved" : "Recover your installation",
                    "Find the previous copy or install the bundled server. Your data stays in place.",
                    Row(6, Button("Locate…", () => InstallationAction(InstallAction.Locate)),
                        Button(plan.Detached ? "Reinstall…" : "Repair…", () => InstallationAction(InstallAction.Repair), true)), true);
                return;
            }
            Show("Game data check paused", "Restore the local workspace below to check game data.",
                Button("Open setup", () => Navigate(Section.Setup)));
            return;
        }
        if (checks.ConsoleData.State == RequirementState.Missing || checks.Packs.State == RequirementState.Missing)
        {
            var packs = checks.Packs.State == RequirementState.Missing;
            Show("Game data check paused", packs ? checks.Packs.Detail : checks.ConsoleData.Detail,
                packs ? Button("Review packs", PacksPage) : Button("Review folder", SourcesPage), true);
            return;
        }
        if (!checks.ConsoleData.Passed && !checks.Packs.Passed)
        {
            Show("No game data selected", "Optional for local setup. Add a loose export or use custom packs on their own.",
                Row(6, Button("Add data", SourcesPage), Button("Add packs", PacksPage)));
            return;
        }

        var snapshot = plan.Copy();
        async Task Scan(bool full)
        {
            using var cancel = new CancellationTokenSource();
            validation = cancel;
            var log = setup.Log;
            var stop = Button("Stop check", () => cancel.Cancel());
            Show("Checking game data…", "Sanctuary is checking the saved sources and their dependencies.", stop);
            try
            {
                var report = await Processes.Validate(snapshot.Installed, setup.Instance, full, cancel.Token);
                cancel.Token.ThrowIfCancellationRequested();
                if (report == null)
                {
                    Show("Large game data selection", "Checking every file may take a while. Start the check when you’re ready.",
                        Button("Check records", () => _ = Scan(true)));
                    return;
                }
                if (report.Invalid > 0) log.Write(Operation.Definitions, Outcome.Failed, Cause.InvalidRecords);
                if (report.Blocked > 0) log.Write(Operation.Definitions, Outcome.Warning, Cause.MissingDependencies);
                if (report.Missing > 0) log.Write(Operation.Definitions, Outcome.Warning, Cause.MissingRecords);
                if (report.Invalid + report.Blocked + report.Missing == 0)
                    log.Write(Operation.Definitions, report.Checked == 0 ? Outcome.Skipped : Outcome.Passed);
                var detail = report.Checked == 0
                    ? "An index or archive alone supplies no definitions. Add loose files or enable a pack."
                    : $"{report.Usable:N0} usable  ·  {report.Blocked:N0} blocked by dependencies  ·  {report.Invalid:N0} invalid";
                if (report.Missing > 0) detail += report.Missing == 1 ? "\n1 indexed ID has no file or pack." : $"\n{report.Missing:N0} indexed IDs have no file or pack.";
                if (report.Unsupported > 0) detail += $"  {report.Unsupported:N0} raw only.";
                if (checks.Running) detail += "\nSaved selection only. Restart Sanctuary to apply changes.";
                Show("Game data  ·  " + report.Summary, detail,
                    Button(report.Problems > 0 ? "Review issues" : "View report", () => ShowDefinitions(report), report.Problems > 0),
                    report.Problems > 0);
            }
            catch (OperationCanceledException) when (cancel.IsCancellationRequested)
            {
                if (validation == cancel)
                    Show("Game data check stopped", "Your sources are unchanged.", Button("Try again", () => _ = Scan(full)));
            }
            catch (NotSupportedException error)
            {
                log.Fail(Operation.Definitions, error);
                Show("Validation unavailable", error.Message, Button("Open setup", () => Navigate(Section.Setup)), true);
            }
            catch (Exception error)
            {
                log.Fail(Operation.Definitions, error);
                Show("Game data check failed", error is InvalidDataException or TimeoutException ? error.Message :
                    "Check Sanctuary in Setup, then retry.", Button("Try again", () => _ = Scan(full)), true);
            }
            finally { if (validation == cancel) validation = null; }
        }
        _ = Scan(false);
    }

    void ShowDefinitions(DefinitionReport report)
    {
        body.Children.Clear();
        scroll.Offset = default;
        Heading("Saved selection", "Game data report",
            "These checks cover the definitions Sanctuary understands. Gameplay is still in development.");
        Control Metric(string label, int value) =>
            Stack(3, Text($"{value:N0}", 21, Bright, true), Text(label, 13, Muted));
        body.Children.Add(Panel(Stack(10,
            GridOf("*,*,*,*", Metric("Indexed IDs", report.Indexed), Metric("Readable", report.Available),
                Metric("Decoded", report.Parsed), Metric("Usable", report.Usable)),
            Text($"{report.Checked:N0} checked  ·  {report.Loose:N0} loose files  ·  {report.Custom:N0} custom records", 13, Muted))));
        void SourcesPage() => Navigate(Section.Sources, true);
        void PacksPage() => Navigate(Section.Packs);
        if (report.Problems > 0)
        {
            body.Children.Add(Text($"{report.Invalid:N0} invalid or unreadable  ·  {report.Blocked:N0} blocked by dependencies", 16, Warning, true));
            if (report.Problems > report.Issues.Length)
                body.Children.Add(Text($"Showing {report.Issues.Length} examples. Fix the source, save and recheck to see what remains.", 13, Muted));
            foreach (var issue in report.Issues)
            {
                var action = issue.Custom
                    ? Button("Review packs", () => Navigate(Section.Packs, issue: issue))
                    : Button("Review folder", () => Navigate(Section.Sources, true, issue));
                body.Children.Add(Panel(GridOf("*,10,Auto",
                    Stack(4, Text(issue.Title, 15, Bright, true), Text(issue.Advice, 14, Muted)), new Border(), action)));
            }
        }
        if (report.Missing > 0)
            body.Children.Add(Panel(GridOf("*,10,Auto", Stack(5,
                Text(report.Missing == 1 ? "1 indexed ID without data" : $"{report.Missing:N0} indexed IDs without data", 15, Bright, true),
                Text("The index lists IDs, including media. Use coverage to find missing files by category. These gaps don’t prevent local setup.", 13, Muted)),
                new Border(), Button("View coverage", () => Navigate(Section.Coverage)))));
        if (report.Checked == 0)
            body.Children.Add(Text("Choose a loose game data folder in Data Sources or enable a custom pack. Archives alone provide file names.", 14, Muted));
        if (report.Unsupported > 0)
            body.Children.Add(Text($"Raw data only  ·  {report.Unsupported:N0}\nSanctuary can read the files but doesn’t support decoding these formats yet.", 14, Muted));
        if (report.Inactive > 0)
            body.Children.Add(Text($"Decoded tables with no active entries  ·  {report.Inactive:N0}", 14, Muted));
        Footer(Row(6, Button("Back to Home", () => Navigate(Section.Home)), Button("Sources", SourcesPage), Button("Packs", PacksPage)),
            Button("Recheck", () => Navigate(Section.Home), true));
    }
}
