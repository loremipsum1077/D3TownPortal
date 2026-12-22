using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Platform.Storage;
using static TownPortal.Design;

namespace TownPortal;

public sealed partial class MainWindow
{
    PackInstall? pendingInstall;

    void DiscardInstall()
    {
        pendingInstall?.Dispose();
        pendingInstall = null;
    }

    Control InstallTarget(Func<Plan> selection)
    {
        void Import(IEnumerable<IStorageItem> files)
        {
            if (busy != null || section != Section.Packs || pendingInstall != null) return;
            var paths = files.Select(f => f.TryGetLocalPath() ?? "").ToArray();
            if (paths.Length == 0) return;
            var draft = selection();
            Run(Operation.PackImport, "Checking packs and copying resources…", token => Task.Run(() =>
            {
                pendingInstall = PackInstall.Prepare(setup, draft, paths, token);
            }, token), () => EditPacks(pendingInstall!.Draft));
        }
        var pick = Button("Install pack…", async () =>
        {
            try
            {
                var files = await StorageProvider.OpenFilePickerAsync(new FilePickerOpenOptions
                {
                    AllowMultiple = true, Title = "Choose data packs",
                    FileTypeFilter = [new FilePickerFileType("Data packs") { Patterns = ["*.json", "*.zip"] }]
                });
                Import(files);
            }
            catch (Exception ex) { setup.Log.Fail(Operation.PackImport, ex); message.Text = ex.Message; }
        }, true);
        var target = Panel(GridOf("*,12,Auto", Stack(3, Text("Drop JSON or ZIP packs here", 15, Bright, true),
            Text("Review changes before installing.", 13, Muted)), new Border(), pick));
        target.Padding = new Thickness(14, 10);
        DragDrop.SetAllowDrop(target, true);
        DragDrop.AddDragOverHandler(target, (_, e) =>
        {
            e.DragEffects = e.DataTransfer.TryGetFiles()?.Any() == true ? DragDropEffects.Copy : DragDropEffects.None;
            target.BorderBrush = Ink(Accent);
            e.Handled = true;
        });
        DragDrop.AddDragLeaveHandler(target, (_, _) => target.BorderBrush = Ink(CardEdge));
        DragDrop.AddDropHandler(target, (_, e) =>
        {
            target.BorderBrush = Ink(CardEdge);
            e.Handled = true;
            e.DragEffects = DragDropEffects.Copy;
            try { Import(e.DataTransfer.TryGetFiles() ?? []); }
            catch (Exception ex) { setup.Log.Fail(Operation.PackImport, ex); message.Text = ex.Message; }
        });
        return target;
    }

    void InstallSelection(PackInstall install)
    {
        Run(Operation.PackInstall, "Saving your pack selection…",
            token => Task.Run(() => install.Commit(setup, token), token), () =>
            {
                EndEdit();
                plan = install.Draft;
                Navigate(Section.Home);
                message.Text = "Packs installed. Restore the previous selection from Backups.";
            });
    }

    static Control ConflictPanel(Resolution result, Action<string, int> refresh, string query, int firstPage)
    {
        var changes = result.Providers.Where(p => p.Value.Count > 1).OrderBy(p => p.Key, StringComparer.Ordinal).ToArray();
        var positions = result.Layers.Select((layer, rank) => (layer, rank))
            .Where(p => p.layer.Enabled).ToDictionary(p => p.layer.Pack.Name, p => p.rank);
        var panel = Stack(9);
        var page = firstPage;
        const int size = 6;
        var search = new TextBox { Text = query, PlaceholderText = "Find a record or pack" };
        Avalonia.Automation.AutomationProperties.SetName(search, "Find a record or pack");
        var records = Stack(10);
        void Show()
        {
            records.Children.Clear();
            var term = search.Text?.Trim() ?? "";
            bool Matches(string value) => value.Contains(term, StringComparison.OrdinalIgnoreCase);
            var found = changes.Where(p => Matches(p.Key) || p.Value.Any(e => Matches(e.Owner))).ToArray();
            var back = Button("Previous", () => { page--; Show(); });
            var next = Button("Next", () => { page++; Show(); });
            back.IsEnabled = page > 0;
            next.IsEnabled = (page + 1) * size < found.Length;
            if (found.Length > size)
                records.Children.Add(GridOf("*,Auto", Text($"{found.Length} matches  ·  Page {page + 1}", 13, Muted), Row(6, back, next)));
            if (found.Length == 0) records.Children.Add(Text("No matching conflicts.", 14, Muted));
            foreach (var (key, providers) in found.Skip(page * size).Take(size))
            {
                var rows = Stack(7, Text(key, 15, Bright, true));
                var winner = providers[0].Owner;
                var first = positions[winner];
                foreach (var entry in providers)
                {
                    var value = entry.Preview.Length > 120 ? entry.Preview[..120] + "…" : entry.Preview;
                    Control action = Text("Winner", 14, Good, true);
                    if (entry.Owner != winner)
                    {
                        var from = positions[entry.Owner];
                        var preferred = result.Layers[from];
                        var affected = preferred.Pack.Entries.Count(e =>
                            result.Winners[e.Key].Owner != entry.Owner &&
                            positions[result.Winners[e.Key].Owner] >= first);
                        action = Button(affected == 1 ? "Prefer pack" : $"Prefer for {affected} IDs", () =>
                        {
                            result.Layers.RemoveAt(from);
                            result.Layers.Insert(first, preferred);
                            refresh(term, page);
                        });
                        Avalonia.Automation.AutomationProperties.SetName(action, $"Prefer {entry.Owner} for {key}, changes {affected} records");
                    }
                    rows.Children.Add(GridOf("*,12,Auto", Stack(3, Text(entry.Owner, 14, Bright, true),
                        Text(value, 13, Muted)), new Border(), action));
                }
                records.Children.Add(Panel(rows));
            }
        }
        search.TextChanged += (_, _) => { if (search.Text != query) { query = search.Text ?? ""; page = 0; Show(); } };
        panel.Children.Add(Text("Prefer moves the entire pack above the winner. Review all affected records.", 14, Muted));
        if (changes.Length > 1) panel.Children.Add(search);
        panel.Children.Add(records);
        Show();
        return panel;
    }
}
