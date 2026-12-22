using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Platform.Storage;
using static TownPortal.Design;

namespace TownPortal;

public sealed partial class MainWindow
{
    Button WorkspaceSelector()
    {
        var button = Button("", () => Navigate(Section.Workspaces));
        button.HorizontalContentAlignment = HorizontalAlignment.Stretch;
        button.HorizontalAlignment = HorizontalAlignment.Stretch;
        button.Padding = new Thickness(14, 8);
        button.BorderThickness = new Thickness(1);
        button.FontWeight = FontWeight.Normal;
        button.Content = GridOf("*,Auto", Stack(2, Text("Workspace", 12, Muted),
            new TextBlock { Text = setup.Current.Name, TextTrimming = TextTrimming.CharacterEllipsis,
                FontSize = 14, Foreground = Ink(Bright) }), Arrow());
        ToolTip.SetTip(button, $"Manage workspaces · {setup.Current.Name}");
        Avalonia.Automation.AutomationProperties.SetName(button, "Manage workspaces");
        return button;
    }

    void ManageWorkspaces()
    {
        Heading("Local setup", "Workspaces",
            "Each workspace keeps its own settings, pack order and Sanctuary instance. Game files stay in place.");
        if (child != null)
            body.Children.Add(Text("Stop the running instance in Developer tools before switching workspaces.", 14, Warning));
        var current = setup.Current;
        var source = plan.Platform == "None" ? "No console data" : plan.Platform;
        var history = "Backups unavailable";
        try { int count = setup.BackupCount; history = count == 1 ? "1 backup" : $"{count} backups"; }
        catch (Exception e) { setup.Log.Fail(Operation.WorkspaceSettings, e); message.Text = e.Message; }
        body.Children.Add(Panel(Stack(8, Text("Open workspace", 13, Muted),
            Text(current.Name, 20, Bright, true),
            Text($"{plan.Mode} installation  ·  {source}  ·  {history}", 13, Muted),
            Row(6, Button("Rename", () => NameWorkspace(current)),
                Button("Duplicate", () => NameWorkspace(copy: true)),
                Button("View backups", () => Navigate(Section.Backups)))), true));
        foreach (var entry in setup.Workspaces.Where(w => w.Id != current.Id && !w.Removed))
        {
            var actions = Row(6);
            if (entry.Id != "default")
                actions.Children.Add(Button("Remove", () => ConfirmWorkspace("Remove workspace?",
                    $"Move {entry.Name} to Removed workspaces? Its configuration and backups will stay on this computer.",
                    "Confirm removal", () => setup.SetRemoved(entry.Id, true), Section.Workspaces)));
            var open = Button("Open", () => ChangeWorkspace(() => setup.Switch(entry.Id)), true);
            open.IsEnabled = child == null;
            actions.Children.Add(open);
            body.Children.Add(Panel(GridOf("*,10,Auto", Text(entry.Name, 16, Bright, true), new Border(), actions)));
        }
        var removed = setup.Workspaces.Where(w => w.Removed).ToArray();
        if (removed.Length > 0)
        {
            body.Children.Add(Text("Removed workspaces", 15, Muted, true));
            foreach (var entry in removed)
                body.Children.Add(GridOf("*,10,Auto", Text(entry.Name), new Border(),
                    Button("Recover", () => ChangeWorkspace(() => setup.SetRemoved(entry.Id, false), Section.Workspaces))));
        }
        Footer(Row(6, Button("Import…", ImportWorkspace), Button("Export…", ExportWorkspace)),
            Button("New workspace", () => NameWorkspace(), true));
    }

    void NameWorkspace(WorkspaceInfo? rename = null, bool copy = false, WorkspaceExport? import = null)
    {
        body.Children.Clear();
        message.Text = "";
        scroll.Offset = default;
        string title = rename != null ? "Rename workspace" : import != null ? "Import workspace"
            : copy ? "Duplicate workspace" : "New workspace";
        Heading("Workspaces", title, rename != null ? "Changing the name leaves files and backups in place."
            : import != null ? "Review these folder references before importing. Only import settings from someone you trust."
            : copy ? $"Copy the saved sources and pack order from {setup.Current.Name} into a separate instance."
            : "Start with a clean selection of game data and packs. You can add them from Home.");
        var input = new TextBox { Text = rename?.Name ?? import?.Name ?? (copy ? setup.Current.Name + " copy" : ""),
            MaxLength = 40, PlaceholderText = "Workspace name", MinHeight = 40 };
        Avalonia.Automation.AutomationProperties.SetName(input, "Workspace name");
        body.Children.Add(Stack(7, Text("Workspace name", 14, Bright, true), input));
        if (rename == null)
            body.Children.Add(Text("Uses the current server installation. You can change it later under Setup.", 14, Muted));
        if (import != null)
        {
            var src = import.Sources;
            var review = Stack(6, Text($"Console source  ·  {src.Platform}", 15, Bright, true));
            foreach (var (label, value) in new[] { ("PC", import.Pc), ("Game data", src.Base),
                ("Update", src.Update), ("Index", src.ConsoleIndex), ("Packs", src.Packs) })
                if (value.Length > 0) review.Children.Add(Text($"{label}  ·  {value}", 13, Muted));
            review.Children.Add(Text($"{src.PackOrder.Count(p => p.Enabled)} enabled pack choices", 13, Muted));
            body.Children.Add(Panel(review));
        }
        Footer(Button("Cancel", () => Navigate(Section.Workspaces)), Button(rename != null ? "Save name" :
            import != null ? "Import and open" : "Create and open", () =>
        {
            var name = input.Text ?? "";
            if (rename != null) ChangeWorkspace(() => setup.Rename(rename.Id, name), Section.Workspaces);
            else if (child != null) message.Text = "Stop the running instance in Developer tools first.";
            else Run(Operation.WorkspaceCreation, "Preparing a separate instance…",
                token => Task.Run(() => setup.Create(name, copy, token, import), token), () => ReloadWorkspace(Section.Home));
        }, true));
    }

    void ReloadWorkspace(Section destination)
    {
        if (logWindow?.Journal != setup.Log) logWindow?.Close();
        plan = setup.Load();
        EndEdit();
        repair = null;
        OpenWorkspace(destination);
    }

    void ChangeWorkspace(Action change, Section destination = Section.Home, Operation operation = Operation.WorkspaceSettings)
    {
        if (child != null && destination == Section.Home)
        {
            message.Text = "Stop the running instance in Developer tools first.";
            return;
        }
        Run(operation, "Saving workspace settings…", token => Task.Run(change, token), () => ReloadWorkspace(destination));
    }

    void ConfirmWorkspace(string title, string description, string button, Action change, Section destination)
    {
        var previous = section;
        body.Children.Clear();
        scroll.Offset = default;
        message.Text = "";
        Heading("Local workspace", title, description);
        Footer(Button("Cancel", () => Navigate(previous)), Button(button, () => ChangeWorkspace(change, destination, Operation.WorkspaceSettings), true));
    }

    async void ImportWorkspace()
    {
        try
        {
            var files = await StorageProvider.OpenFilePickerAsync(new FilePickerOpenOptions
            {
                Title = "Import workspace settings",
                FileTypeFilter = [new FilePickerFileType("TownPortal workspace") { Patterns = ["*.json"] }]
            });
            if (files.FirstOrDefault()?.TryGetLocalPath() is not { } path) return;
            if (new FileInfo(path).Length > 8 * 1024 * 1024) throw new InvalidDataException("Choose a workspace settings file under 8 MB.");
            var data = Setup.Import(await File.ReadAllTextAsync(path));
            if (section == Section.Workspaces) NameWorkspace(import: data);
        }
        catch (Exception e) { setup.Log.Fail(Operation.WorkspaceSettings, e); message.Text = e.Message; }
    }

    async void ExportWorkspace()
    {
        try
        {
            var json = setup.Export();
            var file = await StorageProvider.SaveFilePickerAsync(new FilePickerSaveOptions
            {
                Title = "Export settings including local folder paths", SuggestedFileName = "TownPortal.workspace.json",
                DefaultExtension = "json", ShowOverwritePrompt = true
            });
            if (file?.TryGetLocalPath() is not { } path) return;
            if (!path.EndsWith(".json", StringComparison.OrdinalIgnoreCase) ||
                Path.GetFullPath(path).StartsWith(Path.GetFullPath(setup.Home) + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase))
                throw new InvalidDataException("Save a .json file outside the TownPortal settings folder.");
            await File.WriteAllTextAsync(path, json);
            message.Text = "Exported sources and pack order. The file contains local folder paths.";
        }
        catch (Exception e) { setup.Log.Fail(Operation.WorkspaceSettings, e); message.Text = e.Message; }
    }
}
