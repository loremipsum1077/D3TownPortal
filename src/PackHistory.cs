using Avalonia.Controls;
using static TownPortal.Design;

namespace TownPortal;

public sealed partial class Setup
{
    internal Plan PreviousPacks(BackupInfo backup)
    {
        var current = Load();
        var old = BackupPlan(backup);
        current.Packs = old.Packs;
        current.PackOrder = [.. old.PackOrder];
        return current;
    }

    internal static string PackList(Plan selection)
    {
        var layers = Catalog.Resolve(selection).Layers;
        var versions = PackVersion.Read(selection, layers);
        PackVersion.Check(selection, layers, versions);
        return layers.Count == 0 ? "No packs" : string.Join("\n", layers.Select((layer, i) =>
            $"{i + 1}. {layer.Pack.Name}" +
            (versions.TryGetValue(layer.Pack.Name, out var v) ? $" v{v.Version}" : " (local)") +
            (layer.Enabled ? "" : " · disabled")));
    }

    internal void RollbackPacks(BackupInfo backup, string expected, CancellationToken token)
    {
        CheckStopped(Current.Id);
        var selection = PreviousPacks(backup);
        if (PackList(selection) != expected) throw new InvalidDataException("The selection changed. Review the backup again.");
        token.ThrowIfCancellationRequested();
        Save(selection);
    }
}

public sealed partial class MainWindow
{
    void PackHistory()
    {
        if (Guard(() => { Navigate(Section.Packs); PackHistory(); })) return;
        BackupInfo[] choices = [];
        Run(Operation.Backup, "Looking for previous pack selections…", token => Task.Run(() =>
        {
            var seen = new List<Plan> { plan };
            choices = setup.Backups().Where(b =>
            {
                token.ThrowIfCancellationRequested();
                if (!b.Valid) return false;
                var old = setup.BackupPlan(b);
                if (seen.Any(p => p.Packs == old.Packs && p.PackOrder.SequenceEqual(old.PackOrder))) return false;
                seen.Add(old);
                return true;
            }).ToArray();
        }, token), () =>
        {
            EndEdit();
            body.Children.Clear();
            scroll.Offset = default;
            Heading("My Packs", "Roll back packs", "Restore a previous pack folder, priority and enabled state. Other workspace settings stay as they are.");
            if (choices.Length == 0) body.Children.Add(Text("No earlier pack selections in Backups.", 15, Muted));
            foreach (var backup in choices)
                body.Children.Add(Panel(GridOf("*,Auto", Stack(5,
                    Text($"{backup.Created:g}   ·   {backup.Reason}", 15, Bright), Text(backup.Summary, 14, Muted)),
                    Button("Review packs", () => ReviewPacks(backup)))));
            Footer(Button("My Packs", () => Navigate(Section.Packs)), new Border());
        });
    }

    void ReviewPacks(BackupInfo backup)
    {
        string list = "";
        Run(Operation.Backup, "Checking the saved pack versions…", token => Task.Run(() =>
        {
            list = Setup.PackList(setup.PreviousPacks(backup));
        }, token), () =>
        {
            body.Children.Clear();
            scroll.Offset = default;
            Heading("Pack rollback", "Restore these packs?", "These packs will replace the whole current selection. TownPortal saves an undo point first.");
            body.Children.Add(Panel(Stack(8, Text($"{backup.Created:g}   ·   {backup.Reason}", 15, Bright), Text(list))));
            Footer(Button("Back", PackHistory), Button("Restore packs", () =>
                Run(Operation.Restore, "Restoring packs…", token => Task.Run(() => setup.RollbackPacks(backup, list, token), token),
                    () =>
                    {
                        ReloadWorkspace(Section.Packs);
                        message.Text = "Packs restored. Roll back again to undo.";
                    }), true));
        });
    }
}
