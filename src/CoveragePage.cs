using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using static TownPortal.Design;

namespace TownPortal;

public sealed partial class MainWindow
{
    void LoadCoverage()
    {
        var snapshot = plan.Copy();
        CoverageReport? report = null;
        Run(Operation.DataCoverage, "Comparing saved packs with the console index…", async token =>
        {
            report = await Task.Run(() => CoverageReport.Inspect(snapshot, token), token);
            token.ThrowIfCancellationRequested();
        }, () => ShowCoverage(report!));
    }

    void ShowCoverage(CoverageReport report)
    {
        var view = report.View;
        var hasConsole = view.Console != null;
        var remaining = view.LooseIds != null ? "Remaining" : hasConsole ? "Console" : "Missing";
        Heading("Local workspace", "Data Coverage",
            "Preview how many console record IDs your enabled packs replace.");
        Footer(Row(8, Button("Data sources", () => Navigate(Section.Sources, true)),
            Button("Manage packs", () => Navigate(Section.Packs))),
            Button("Refresh", () => Navigate(Section.Coverage), true));

        if (!report.Measured)
        {
            body.Children.Add(Panel(Stack(7, Text("Coverage unavailable", 19, Bright, true),
                Text("A valid index and a readable pack selection are needed to calculate replacement counts.", 14, Muted))));
            if (view.Index.Count == 0)
            {
                body.Children.Add(Text(view.Notice, 14, Warning));
                body.Children.Add(Text("Choose a matching 2.7.7 coretoc.dat under Data Sources → Console data. You can use an index alone to find gaps without any console archives.", 14, Muted));
                body.Children.Add(Button("Choose index", () => Navigate(Section.Sources, true), true));
            }
            if (report.PackErrors.Count > 0)
            {
                body.Children.Add(Text("Pack issues", 16, Bright, true));
                foreach (var problem in report.PackErrors) body.Children.Add(Text(problem, 14, Warning));
                body.Children.Add(Button("Review packs", () => Navigate(Section.Packs), true));
            }
            else
            {
                body.Children.Add(Text($"{view.Custom.Winners.Count:N0} distinct custom records  ·  {view.Custom.Enabled} enabled packs", 14, Muted));
                if (view.Custom.Winners.Count > 0 || hasConsole)
                    body.Children.Add(Button("View sources", () => ShowSources(view)));
            }
            return;
        }

        var summary = GridOf("*,Auto", Text($"{report.Percentage} replaced", 24, Bright, true),
            Text(view.Reference, 14, Muted, true));
        var bar = Meter(report.Replaced, report.Total, 9);
        var totals = Text($"{report.Replaced:N0} of {report.Total:N0} indexed records  ·  Enabled packs {view.Custom.Enabled:N0}", 14, Bright);
        body.Children.Add(Panel(Stack(9, summary, bar, totals), true));

        Button Metric(string caption, int count, string mode)
        {
            var button = Button("", () => ShowSources(view, mode));
            button.HorizontalAlignment = HorizontalAlignment.Stretch;
            button.HorizontalContentAlignment = HorizontalAlignment.Stretch;
            button.Padding = new Thickness(13, 9);
            button.Content = GridOf("*,Auto", Stack(2, Text(caption, 13, Muted),
                Text($"{count:N0}", 19, mode == "Missing" && count > 0 ? Warning : Bright, true)),
                Text("›", 22, Sky));
            Avalonia.Automation.AutomationProperties.SetName(button, $"{caption} {count}");
            return button;
        }
        body.Children.Add(GridOf("*,9,*,9,*", Metric("Replaced", report.Replaced, "Replaced"), new Border(),
            Metric(view.LooseIds != null ? "Missing" : hasConsole ? "Still on console" : "Missing",
                view.LooseIds != null ? report.Missing : report.Remaining, view.LooseIds != null ? "Missing" : remaining), new Border(),
            Metric("Custom extras", report.Extras, "Extras")));
        if (view.ArchiveError != null) body.Children.Add(Text(view.ArchiveError, 14, Warning));
        if (report.Unlisted > 0)
            body.Children.Add(Text($"The index declares {report.Unlisted:N0} more records without IDs. These are excluded from the percentage.", 14, Warning));
        body.Children.Add(Text(view.LooseIds != null
            ? $"Loose files supply {report.Remaining - report.Missing:N0} of the remaining {report.Remaining:N0} records. The rest are missing."
            : hasConsole
            ? "Remaining IDs rely on the console archives. Extras have no matching index ID."
            : "No console archives available. Missing IDs have no enabled pack. Extras have no index match.", 13, Muted));

        var search = new TextBox { PlaceholderText = "Filter categories or group IDs", MinHeight = 36 };
        Avalonia.Automation.AutomationProperties.SetName(search, "Filter categories or group IDs");
        var gaps = new CheckBox { Content = "Remaining only", VerticalAlignment = VerticalAlignment.Center };
        var rows = Stack(7);
        body.Children.Add(GridOf("*,15,Auto", search, new Border(), gaps));
        body.Children.Add(GridOf("*,112,105,83", Text("Category", 13, Muted, true), Text("Replaced", 13, Muted, true),
            Text(remaining, 13, Muted, true), Text("Details", 13, Muted, true)));
        body.Children.Add(rows);

        void RenderGroups()
        {
            rows.Children.Clear();
            var term = search.Text?.Trim() ?? "";
            foreach (var group in report.Groups)
            {
                if (gaps.IsChecked == true && group.Remaining == 0 && group.Unlisted == 0) continue;
                if (!$"{group.Name} sno.{group.Id}".Contains(term, StringComparison.OrdinalIgnoreCase)) continue;
                var detail = Button("View", () => ShowSources(view, group.Remaining > 0 ? remaining : "Replaced", group.Id));
                detail.IsEnabled = group.Total > 0;
                Avalonia.Automation.AutomationProperties.SetName(detail, $"View {group.Name} records");
                var label = GridOf("*,Auto", Text(group.Name, 15, Bright, true), Text(group.Percentage, 13, Muted));
                var category = Stack(5, label, Meter(group.Replaced, group.Total, 5));
                if (group.Unlisted > 0) category.Children.Add(Text($"{group.Unlisted:N0} unlisted IDs", 12, Warning));
                var line = GridOf("*,112,105,83", new Border { Padding = new Thickness(0, 0, 22, 0), Child = category },
                    Text($"{group.Replaced:N0} / {group.Total:N0}", 14), Text($"{group.Remaining:N0}", 14, Muted), detail);
                rows.Children.Add(new Border { Background = Ink(Card), Padding = new Thickness(12, 7, 0, 7),
                    CornerRadius = new CornerRadius(8), Child = line });
            }
            if (rows.Children.Count == 0)
                rows.Children.Add(Text("No matching categories. Check your filters.", 14, Muted));
        }

        search.TextChanged += (_, _) => RenderGroups();
        gaps.IsCheckedChanged += (_, _) => RenderGroups();
        RenderGroups();
    }

    static ProgressBar Meter(int value, int maximum, double height) => new()
    {
        Height = height, Minimum = 0, Maximum = Math.Max(1, maximum), Value = value,
        Background = Ink(Line), Foreground = Ink(Accent)
    };
}
