using Avalonia.Controls;
using Avalonia.Platform.Storage;
using static TownPortal.Design;

namespace TownPortal;

public sealed partial class MainWindow
{
    static string SizeLabel(long bytes) => bytes >= 1048576 ? $"{bytes / 1048576d:N1} MiB" :
        bytes >= 1024 ? $"{bytes / 1024d:N1} KiB" : $"{bytes:N0} B";

    Button BackToHistory() => Button("Back to backups", () => Navigate(Section.Backups));

    void BackupView(string title, string description)
    {
        body.Children.Clear();
        scroll.Offset = default;
        message.Text = "";
        Heading(setup.Current.Name, title, description);
    }

    void ShowBackups()
    {
        BackupView("Backups", "Save your server settings, game folders and pack order. Game files and characters stay separate.");
        Footer(Row(6, Button("Import ZIP…", ImportZip), Button("Storage", ScanStorage)),
            Button("Back up now", () => ChangeWorkspace(() => setup.Backup(), Section.Backups, Operation.Backup), true));
        try
        {
            var backups = setup.Backups();
            var limit = setup.Retention;
            body.Children.Add(GridOf("*,Auto", Stack(4,
                Text($"{backups.Length:N0} saved  ·  {SizeLabel(backups.Sum(b => b.Bytes))}", 16, Bright, true),
                Text(limit == 0 ? "Unlimited automatic history" : $"Keep {limit} recent automatic backups plus protected entries", 13, Muted)),
                Button("Backup options", BackupOptions)));
            if (backups.Length == 0)
                body.Children.Add(Panel(Stack(5, Text("No backups yet", 17, Bright, true),
                    Text("Choose Back up now for a quick snapshot or Backup options to add a name and notes.", 14, Muted))));
            foreach (var backup in backups)
            {
                var restore = Button("Restore…", () => CompareBackup(backup));
                restore.IsEnabled = backup.Valid;
                var detail = Stack(4, Text(backup.Reason, 16, Bright, true),
                    Text($"{backup.Created:g}  ·  {SizeLabel(backup.Bytes)}", 13, Muted), Text(backup.Summary, 13, Muted));
                if (backup.Description != "") detail.Children.Add(Text(backup.Description, 14));
                var export = Button("Export…", () => ExportOptions(backup));
                export.IsEnabled = backup.Valid;
                body.Children.Add(Panel(GridOf("*,8,Auto", detail, new Border(), Row(5, restore, export, Button("Delete…", () => DeletePrompt(backup))))));
            }
        }
        catch (Exception e) { setup.Log.Fail(Operation.Backup, e); message.Text = e.Message; }
    }

    void BackupOptions()
    {
        BackupView("Backup options", "Named backups stay here until you delete them.");
        var name = new TextBox { PlaceholderText = "Backup name", MaxLength = 60 };
        Avalonia.Automation.AutomationProperties.SetName(name, "Backup name");
        var notes = new TextBox { PlaceholderText = "Optional notes", MaxLength = 300, TextWrapping = Avalonia.Media.TextWrapping.Wrap };
        Avalonia.Automation.AutomationProperties.SetName(notes, "Optional backup notes");
        body.Children.Add(Panel(Stack(8, Text("Named backup", 17, Bright, true), name, notes,
            Button("Save backup", () =>
            {
                var title = name.Text ?? "";
                var description = notes.Text ?? "";
                ChangeWorkspace(() => setup.Backup(title, description), Section.Backups, Operation.Backup);
            }, true))));
        var count = new TextBox { Text = setup.Retention.ToString(), MaxLength = 4, Width = 90 };
        Avalonia.Automation.AutomationProperties.SetName(count, "Automatic backup limit, zero for unlimited");
        body.Children.Add(Panel(Stack(8, Text("Automatic history", 17, Bright, true),
            Text("Keep this many recent settings changes and restores. Enter 0 for unlimited. Manual backups, imported backups, server rollback points and the latest undo are protected.", 14, Muted),
            Row(8, count, Button("Review limit", () =>
            {
                if (!int.TryParse(count.Text, out int n) || n is < 0 or > 1000)
                { message.Text = "Enter a number from 0 to 1,000."; return; }
                BackupView("Apply backup limit?", n == 0 ? "Keep all future backups." :
                    $"Keep the latest {n} automatic settings backups. Older unprotected entries will be permanently deleted now and as new entries are added.");
                Footer(BackToHistory(), Button("Apply limit", () =>
                    ChangeWorkspace(() => setup.SetRetention(n), Section.Backups, Operation.Backup), true));
            })))));
        Footer(BackToHistory(), new Border());
    }

    void DeletePrompt(BackupInfo backup)
    {
        BackupView("Delete backup?", $"Permanently delete “{backup.Reason}” from {backup.Created:G}? You will lose this restore point. Current settings and pack files stay in place.");
        Footer(BackToHistory(), Button("Delete permanently", () =>
            ChangeWorkspace(() => setup.DeleteBackup(backup), Section.Backups, Operation.Backup), true));
    }

    void CompareBackup(BackupInfo backup)
    {
        try
        {
            var current = setup.Load();
            var saved = setup.RestoreSelection(backup);
            BackupView("Restore settings?", $"Review “{backup.Reason}” from {backup.Created:G}. Your current settings will be backed up first. Original files must still be available.");
            int changes = 0;
            void Compare(string label, string before, string after)
            {
                if (before == after) return;
                changes++;
                body.Children.Add(Panel(Stack(5, Text(label, 15, Bright, true),
                    Text("Current  ·  " + (before == "" ? "None" : before), 13, Muted),
                    Text("Backup  ·  " + (after == "" ? "None" : after), 14))));
            }
            string Order(Plan p) => p.PackOrder.Length == 0 ? "Folder order" :
                string.Join("\n", p.PackOrder.Select((c, i) => $"{i+1}. {c.File} ({(c.Enabled ? "on" : "off")})"));
            string Server(Plan p) => p.Detached ? "Uninstalled" : $"{p.Mode} {p.Version}  ·  {p.Installed}";
            Compare("Sanctuary", Server(current), Server(saved));
            Compare("Installation folder", current.Folder, saved.Folder);
            Compare("Existing server", current.Existing, saved.Existing);
            Compare("Developer source", current.Source, saved.Source);
            Compare("Advanced mode", current.Advanced.ToString(), saved.Advanced.ToString());
            Compare("PC game", current.Pc, saved.Pc);
            Compare("Console", current.Platform, saved.Platform);
            Compare("Game data", current.Base, saved.Base);
            Compare("Update", current.Update, saved.Update);
            Compare("Index", current.ConsoleIndex, saved.ConsoleIndex);
            Compare("Pack folder", current.Packs, saved.Packs);
            Compare("Pack priority", Order(current), Order(saved));
            if (changes == 0) body.Children.Add(Text("These settings match your current workspace.", 15, Good));
            var restore = Button("Restore settings", () => ChangeWorkspace(() => setup.Restore(backup), Section.Home, Operation.Restore), true);
            restore.IsEnabled = child == null;
            if (child != null) message.Text = "Stop the running instance before restoring.";
            Footer(BackToHistory(), restore);
        }
        catch (Exception e) { setup.Log.Fail(Operation.Restore, e); message.Text = e.Message; }
    }

    void ExportOptions(BackupInfo backup)
    {
        BackupView("Export backup", "This ZIP contains local game paths, pack choices and notes. The destination workspace supplies the server. Only share it with someone you trust.");
        var packs = new CheckBox { IsEnabled = backup.HasPacks, Content = "Include custom pack files and resources" };
        body.Children.Add(Panel(Stack(6, Text(backup.Reason, 16, Bright, true), packs,
            Text(!backup.HasPacks ? "This snapshot has no pack folder." : "Includes enabled and disabled packs as they exist today. Leave unchecked to keep only the folder reference.", 14, Muted))));
        Footer(BackToHistory(), Button("Save ZIP…", () => ExportZip(backup, packs.IsChecked == true), true));
    }

    async void ExportZip(BackupInfo backup, bool packs)
    {
        try
        {
            var file = await StorageProvider.SaveFilePickerAsync(new FilePickerSaveOptions
            {
                Title = "Save portable backup", SuggestedFileName = "TownPortal.backup.zip",
                DefaultExtension = "zip", ShowOverwritePrompt = true
            });
            if (file?.TryGetLocalPath() is not { } path || section != Section.Backups) return;
            Run(Operation.Backup, "Exporting backup…", token => Task.Run(() => setup.ExportBackup(backup, path, packs, token), token),
                () => { Navigate(Section.Backups); message.Text = "Backup exported."; });
        }
        catch (Exception e) { setup.Log.Fail(Operation.Backup, e); message.Text = e.Message; }
    }

    async void ImportZip()
    {
        try
        {
            var files = await StorageProvider.OpenFilePickerAsync(new FilePickerOpenOptions
            {
                Title = "Add a trusted backup to history",
                FileTypeFilter = [new FilePickerFileType("TownPortal backup") { Patterns = ["*.zip"] }]
            });
            if (files.FirstOrDefault()?.TryGetLocalPath() is not { } path || section != Section.Backups) return;
            Run(Operation.Backup, "Checking backup…", token => Task.Run(() => setup.ImportBackup(path, token), token),
                () => { Navigate(Section.Backups); message.Text = "Added to history. Review with Restore before applying."; });
        }
        catch (Exception e) { setup.Log.Fail(Operation.Backup, e); message.Text = e.Message; }
    }

    void ScanStorage()
    {
        StorageReport report = null!;
        Run(Operation.Backup, "Checking all workspaces and backups…",
            token => Task.Run(() => report = setup.Storage(token), token), () =>
        {
            BackupView("Storage", "Across all workspaces, including removed ones. Game folders, external packs and base installations are excluded.");
            var bytes = SizeLabel(report.Unused.Sum(b => b.Bytes));
            foreach (var (label, size) in new[] { ("Backup history", report.History), ("Managed packs", report.Packs), ("Versioned servers", report.Builds) })
                body.Children.Add(GridOf("*,Auto", Text(label), Text(SizeLabel(size), 15, Bright, true)));
            body.Children.Add(Panel(Stack(6, Text($"Unused server builds  ·  {bytes}", 17, Bright, true),
                Text("Only verified server copies without workspace or backup references can be removed. Pack files stay available for exported settings.", 14, Muted))));
            foreach (var item in report.Unused) body.Children.Add(Text($"{SizeLabel(item.Bytes)}  ·  {item.Folder}", 13, Muted));
            var clean = Button("Review cleanup", () =>
            {
                BackupView("Remove unused builds?", $"Permanently delete {report.Unused.Count} unused server build(s) and free {bytes}? TownPortal will check the references again first.");
                Footer(BackToHistory(), Button("Remove builds", () => Run(Operation.Backup, "Removing unused builds…",
                    token => Task.Run(() => setup.CleanBuilds(report, token), token),
                    () => { Navigate(Section.Backups); message.Text = $"Freed {bytes}."; }), true));
            }, true);
            clean.IsEnabled = report.Unused.Count > 0;
            Footer(BackToHistory(), clean);
        });
    }
}
