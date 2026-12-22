using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Templates;
using Avalonia.Input.Platform;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Platform.Storage;
using Avalonia.Threading;
using static TownPortal.Design;

namespace TownPortal;

public sealed partial class MainWindow
{
    LogWindow? logWindow;

    void OpenLogs(bool preview = false)
    {
        if (logWindow == null)
        {
            logWindow = new LogWindow(setup.Log, () => plan);
            logWindow.SetZoom(preferences.Zoom);
            logWindow.Closed += (_, _) => logWindow = null;
            logWindow.Show(this);
        }
        logWindow.WindowState = WindowState.Normal;
        logWindow.Activate();
        if (preview) logWindow.Preview();
    }
}

public sealed class LogWindow : Window
{
    readonly ZoomView display = new(620, 460);
    public void SetZoom(int percent) => display.Apply(percent);
    public ActivityLog Journal { get; }
    readonly Func<Plan> current;
    readonly TextBox search = new() { PlaceholderText = "Search activity and suggested fixes" };
    readonly ComboBox level = new() { ItemsSource = new[] { "All levels", "Error", "Warning", "Info" }, SelectedIndex = 0, Width = 135 };
    TextBlock status = Text("", 13, Warning);
    Control? history;
    TextBlock? historyStatus;
    readonly ListBox list = new() { Background = Ink(Rail) };
    readonly TextBlock count = Text("", 13, Muted);
    bool reviewing, queued;

    public LogWindow(ActivityLog journal, Func<Plan> current)
    {
        Content = display;
        Avalonia.Automation.AutomationProperties.SetName(search, "Search activity");
        Avalonia.Automation.AutomationProperties.SetName(level, "Activity level");
        Avalonia.Automation.AutomationProperties.SetName(list, "Activity events");
        Journal = journal;
        this.current = current;
        Title = "TownPortal · Logs & support";
        Icon = PortalIcon();
        Width = 800;
        Height = 650;
        MinWidth = 620;
        MinHeight = 460;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        Background = Ink(Night);
        list.ItemTemplate = new FuncDataTemplate<LogEntry>((e, _) =>
        {
            if (e == null) return new Border(); // Avalonia clears recycled rows during filtering.
            var color = e.Level == "Info" ? Muted : e.Level == "Error" ? Danger : Warning;
            var details = Stack(4, Text(e.Summary, 14, Bright, true));
            if (e.Advice.Length > 0) details.Children.Add(Text(e.Advice, 13, Muted));
            return GridOf("118,76,*", Text(e.Utc.ToLocalTime().ToString("MMM d HH:mm:ss"), 13, Muted),
                Text(e.Level, 14, color, true), details);
        });
        search.TextChanged += (_, _) => Refresh();
        level.SelectionChanged += (_, _) => Refresh();
        Journal.Changed += QueueRefresh;
        Closed += (_, _) => Journal.Changed -= QueueRefresh;
        ShowHistory();
    }

    void QueueRefresh() => Dispatcher.UIThread.Post(() =>
    {
        if (queued || reviewing) return;
        queued = true;
        Dispatcher.UIThread.Post(() => { queued = false; Refresh(); }, DispatcherPriority.Background);
    });

    void Refresh()
    {
        if (reviewing) return;
        var query = search.Text?.Trim() ?? "";
        var items = Journal.Recent().Where(e => (level.SelectedIndex == 0 || e.Level == level.SelectedItem as string)
            && (e.Summary + " " + e.Advice).Contains(query, StringComparison.OrdinalIgnoreCase)).ToArray();
        var selected = list.SelectedItem;
        list.ItemsSource = items;
        if (selected is LogEntry entry && items.Contains(entry)) list.SelectedItem = entry;
        count.Text = items.Length == 0 ? "No matching events" : $"{items.Length} events  ·  Newest first  ·  Local time";
        if (Journal.StorageIssue) count.Text += "  ·  Some history could not be read or saved.";
    }

    void LayoutPage(string title, string description, Control tools, Control center, Control actions)
    {
        status = Text("", 13, Warning);
        var grid = new Grid { RowDefinitions = new RowDefinitions("Auto,Auto,*,Auto,Auto") };
        Control[] rows = [Stack(6, Text(title, 25, Bright, true), Text(description, 14, Muted)), tools, center, status, actions];
        for (var i = 0; i < rows.Length; i++)
        {
            var row = new Border { Child = rows[i], Padding = new Thickness(0, i == 0 ? 0 : 12, 0, 0) };
            Grid.SetRow(row, i);
            grid.Children.Add(row);
        }
        display.Page = new Border { Padding = new Thickness(26), Child = grid };
    }

    void ShowHistory()
    {
        reviewing = false;
        if (history != null)
        {
            status = historyStatus!;
            status.Text = "";
            display.Page = history;
            Refresh();
            return;
        }
        LayoutPage("Activity log", "TownPortal and Sanctuary checks for this workspace. Select an event to copy its details.",
            Stack(10, GridOf("*,10,Auto", search, new Border(), level), count), list,
            GridOf("Auto,*,Auto", Button("Copy event", () =>
            {
                if (list.SelectedItem is LogEntry e) Copy((e.Summary + "  " + e.Advice).TrimEnd());
                else status.Text = "Select an event first.";
            }), new Border(), Button("Create support report", Preview, true)));
        history = display.Page;
        historyStatus = status;
        Refresh();
    }

    public void Preview()
    {
        reviewing = true;
        var report = Journal.Report(current());
        var preview = new TextBox
        {
            Text = report, IsReadOnly = true, AcceptsReturn = true, TextWrapping = TextWrapping.Wrap,
            FontSize = 14, Padding = new Thickness(14)
        };
        Avalonia.Automation.AutomationProperties.SetName(preview, "Support report preview");
        ScrollViewer.SetVerticalScrollBarVisibility(preview, Avalonia.Controls.Primitives.ScrollBarVisibility.Auto);
        LayoutPage("Review support report", "Only the text below will be copied or saved. Nothing is uploaded.",
            Text("Includes versions, source types, check results and up to 40 events. Names, paths, timestamps, raw errors and file contents are excluded.", 14, Muted),
            preview, GridOf("Auto,*,Auto", Button("Back to logs", ShowHistory), new Border(),
                Row(8, Button("Save as file…", () => SaveReport(report)), Button("Copy report", () => Copy(report), true))));
    }

    async void Copy(string value)
    {
        try
        {
            if (Clipboard == null) throw new InvalidOperationException();
            await Clipboard.SetTextAsync(value);
            status.Text = "Copied to clipboard.";
        }
        catch (Exception e)
        {
            Journal.Fail(Operation.SupportReport, e);
            status.Text = "Clipboard unavailable. Try saving the report as a file.";
        }
    }

    async void SaveReport(string report)
    {
        try
        {
            var file = await StorageProvider.SaveFilePickerAsync(new FilePickerSaveOptions
            {
                Title = "Save support report", SuggestedFileName = "TownPortal-report.txt",
                DefaultExtension = "txt", ShowOverwritePrompt = true,
                FileTypeChoices = [new FilePickerFileType("Text file") { Patterns = ["*.txt"] }]
            });
            if (file == null) return;
            if (file.TryGetLocalPath() is not { } path || !path.EndsWith(".txt", StringComparison.OrdinalIgnoreCase))
            {
                status.Text = "Choose a local .txt file.";
                return;
            }
            await File.WriteAllTextAsync(path, report);
            status.Text = "Report saved. Share only the text file you reviewed.";
        }
        catch (Exception e)
        {
            Journal.Fail(Operation.SupportReport, e);
            status.Text = "Could not save the report. Choose a writable folder and try again.";
        }
    }
}
