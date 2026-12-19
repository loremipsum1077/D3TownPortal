using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using static TownPortal.Design;

namespace TownPortal;

public sealed partial class MainWindow
{
    void EditPacks(Plan draft)
    {
        body.Children.Clear();
        message.Text = "";
        Heading("Optional data", "Data Packs",
            "Highest priority first. The first enabled pack with a matching ID wins. Saving prepares the winning records locally.");
        var rows = Stack(8);
        List<Layer> layers = [];
        Resolution? result = null;
        var summary = Text("", 14, Gold, true);
        var preview = Button("View sources", () =>
        {
            if (result != null) OpenSources(draft, result);
        });
        var save = Button("Save packs", () =>
        {
            draft.PackOrder = layers.Select(l => new PackChoice(l.Pack.File, l.Enabled)).ToArray();
            SaveSource(draft, packs: true);
        }, true);

        void Render()
        {
            rows.Children.Clear();
            message.Text = "";
            for (var i = 0; i < layers.Count; i++)
            {
                var position = i;
                var layer = layers[i];
                var pack = layer.Pack;
                var toggle = new ToggleSwitch { IsChecked = layer.Enabled, OnContent = "", OffContent = "",
                    VerticalAlignment = VerticalAlignment.Center };
                Avalonia.Automation.AutomationProperties.SetName(toggle, "Enable " + pack.Name);
                toggle.IsCheckedChanged += (_, _) =>
                {
                    layers[position] = layer with { Enabled = toggle.IsChecked == true };
                    Render();
                };
                Button Move(string label, int target)
                {
                    var move = Button(label, () =>
                    {
                        (layers[position], layers[target]) = (layers[target], layers[position]);
                        Render();
                    });
                    move.IsEnabled = target >= 0 && target < layers.Count;
                    Avalonia.Automation.AutomationProperties.SetName(move, $"{label} priority for {pack.Name}");
                    return move;
                }
                var detail = pack.Error ?? $"{pack.File}  ·  {pack.Entries.Count} records";
                var item = Panel(GridOf("28,58,*,Auto", Text($"{i + 1}", 14, Muted), toggle,
                    new Border { Padding = new Thickness(0, 0, 8, 0), Child = Stack(3,
                        Text(pack.Name, 15, layer.Enabled ? Ivory : Muted, true),
                        Text(detail, 13, pack.Error == null ? Muted : Amber)) },
                    Row(5, Move("Up", i - 1), Move("Down", i + 1))));
                item.Padding = new Thickness(14, 10);
                rows.Children.Add(item);
            }
            try
            {
                result = Catalog.Resolve(layers);
                var source = draft.Platform == "None" ? "No console" : draft.Platform;
                summary.Text = $"{source}   /   {result.Enabled} of {layers.Count} packs enabled   /   {result.Winners.Count:N0} custom records";
                if (result.Overrides > 0)
                    rows.Children.Insert(0, Text($"Shared records: {result.Overrides}. Saving uses this order even if a pack declares a different override.", 13, Amber));
                if (layers.Count == 0)
                    rows.Children.Add(Text("Browse for a folder of JSON packs, or view the console sources on their own.", 14, Muted));
                preview.IsEnabled = layers.Count > 0 || draft.Platform != "None" || draft.ConsoleIndex != "";
                save.IsEnabled = true;
            }
            catch (InvalidDataException ex)
            {
                summary.Text = "Review enabled packs";
                message.Text = ex.Message;
                save.IsEnabled = preview.IsEnabled = false;
            }
        }

        void Scan()
        {
            draft.PackOrder = layers.Count > 0
                ? layers.Select(l => new PackChoice(l.Pack.File, l.Enabled)).ToArray()
                : draft.Packs == plan.Packs ? plan.PackOrder : [];
            try
            {
                layers = Catalog.Discover(draft);
                Render();
            }
            catch (Exception ex)
            {
                rows.Children.Clear();
                layers.Clear();
                message.Text = ex.Message;
                summary.Text = "Choose a valid pack folder or clear the selection.";
                save.IsEnabled = preview.IsEnabled = false;
            }
        }

        Field("Pack folder", draft.Packs, value =>
        {
            if (value == draft.Packs) return;
            draft.Packs = value;
            layers.Clear();
            rows.Children.Clear();
            summary.Text = "Select Scan folder to preview the new selection.";
            save.IsEnabled = preview.IsEnabled = false;
        }, picked: path => { if (draft.Packs != path) layers.Clear(); draft.Packs = path; Scan(); });
        body.Children.Add(Row(8, Button("Scan folder", Scan), Button("Clear selection", () =>
        {
            draft.Packs = "";
            draft.PackOrder = [];
            EditPacks(draft);
        }), preview));
        body.Children.Add(summary);
        body.Children.Add(rows);
        Footer(Button("Cancel", () => Navigate(Section.Home)), save);
        Scan();
    }

    void OpenSources(Plan draft, Resolution result)
    {
        SourceView? view = null;
        Run("Reading local source indexes…", async token =>
        {
            view = await Task.Run(() => SourceView.Inspect(draft, result, token), token);
            token.ThrowIfCancellationRequested();
        }, () => ShowSources(view!));
    }

    void BrowseGame()
    {
        GameCatalog? catalog = null;
        SourceView? view = null;
        Run("Opening prepared game files…", token => Task.Run(() =>
        {
            catalog = GameCatalog.Read(new Preparation(setup.Home).Folder, plan);
            var coverage = CoverageReport.Inspect(plan, token);
            view = coverage.PackErrors.Count == 0 ? coverage.View :
                coverage.View with { Notice = "Fix the enabled packs to see custom providers." };
        }, token), () => ShowSources(view!, game: catalog));
    }

    async void ShowSources(SourceView view, string? coverageTab = null, int? group = null, GameCatalog? game = null)
    {
        try
        {
            var window = new Window { Title = "Data sources", Icon = PortalIcon(), Background = Ink(Ash),
                Width = 780, Height = 690, MinWidth = 600, MinHeight = 510,
                WindowStartupLocation = WindowStartupLocation.CenterOwner };
            var filter = new TextBox { PlaceholderText = "Search by ID, name, category or provider" };
            var list = new ListBox();
            var preview = new TextBox { IsReadOnly = true, AcceptsReturn = true, Height = 120,
                TextWrapping = Avalonia.Media.TextWrapping.Wrap };
            var tabs = Row(6);
            var count = Text("", 13, Muted);
            var mode = game != null ? "Files" : coverageTab ?? (view.Index.Count == 0 && view.Custom.Winners.Count == 0 && view.Console?.Files.Count > 0 ? "Archives" : "All");
            var remaining = view.LooseIds != null ? "Remaining" : view.Console == null ? "Missing" : "Console";
            var prefix = group.HasValue ? $"sno.{group}/" : "";
            var page = 0;
            const int size = 100;
            var visible = new List<SourceRecord>();
            var previous = Button("Previous", () => page--);
            var next = Button("Next", () => page++);
            previous.Click += (_, _) => Refresh();
            next.Click += (_, _) => Refresh();

            IEnumerable<SourceRecord> Matches()
            {
                var term = filter.Text?.Trim() ?? "";
                bool Contains(string text) => text.Contains(term, StringComparison.OrdinalIgnoreCase);
                if (mode == "Files" && game != null)
                {
                    foreach (var record in game.Search(term, view.Custom)) yield return record;
                    yield break;
                }
                if (mode == "Archives")
                {
                    if (view.Console != null)
                        foreach (var archive in view.Console.Files)
                            if (Contains(archive.File) || Contains(archive.Source))
                                yield return new(archive.File, view.Console.Platform, archive.Source,
                                    "Game archive. Browse prepared files from Home.", false, false);
                    yield break;
                }
                bool? indexed = coverageTab == null ? null : mode != "Extras";
                foreach (var row in view.Records(mode != remaining && mode != "Missing", mode == "All" || mode == remaining || mode == "Missing",
                    mode == "Overrides", term, prefix, indexed))
                    if (mode != "Missing" || view.Missing(row.Key)) yield return row;
            }

            void Selection()
            {
                var at = list.SelectedIndex;
                if (at < 0 || at >= visible.Count) { preview.Text = ""; return; }
                var selected = visible[at];
                preview.Text = selected.Key + "   ·   " + selected.Provider
                    + (selected.Label == "" ? "" : "\n" + selected.Label) + "\n" + selected.Detail;
            }

            void Refresh()
            {
                visible = Matches().Skip(page * size).Take(size + 1).ToList();
                next.IsEnabled = visible.Count > size;
                if (next.IsEnabled) visible.RemoveAt(size);
                previous.IsEnabled = page > 0;
                count.Text = visible.Count == 0 ? "No matches" : $"Showing {page * size + 1}–{page * size + visible.Count}";
                list.ItemsSource = visible.Select(r => $"{r.Key}    {r.Label}    ·    {r.Provider}" + (r.Overrides ? "    ·    Override" : "")).ToList();
                if (visible.Count > 0) { list.SelectedIndex = 0; list.ScrollIntoView(0); }
                Selection();
            }

            void SelectMode(string value)
            {
                mode = value;
                page = 0;
                tabs.Children.Clear();
                string[] options = game != null ? ["Files", "Archives", "All", "Packs", "Overrides"] : coverageTab == null ? ["All", "Packs", remaining, "Overrides", "Archives"]
                    : group.HasValue ? ["All", remaining, "Replaced"] : ["All", remaining, "Replaced", "Extras"];
                if (view.LooseIds != null && coverageTab != null) options = [.. options, "Missing"];
                foreach (var tab in options)
                {
                    var button = Button(tab, () => SelectMode(tab), tab == mode);
                    button.IsEnabled = tab switch
                    {
                        "Console" or "Missing" => view.Index.Count > 0, "Archives" => view.Console?.Files.Count > 0,
                        "Packs" or "Overrides" => view.Custom.Winners.Count > 0, _ => true
                    };
                    tabs.Children.Add(button);
                }
                Refresh();
            }
            filter.TextChanged += (_, _) => { page = 0; Refresh(); };
            list.SelectionChanged += (_, _) => Selection();
            SelectMode(mode);
            var grid = new Grid { RowDefinitions = new RowDefinitions("Auto,*,Auto") };
            grid.Children.Add(Stack(9, Text(game != null ? "Prepared game files" : group.HasValue ? $"{ConsoleIndex.Category(group.Value)}   ·   sno.{group}"
                : coverageTab != null ? "Coverage details" : "Source preview", 22, Gold, true),
                Text(game == null ? view.Notice : $"{game.Platform}  ·  {game.Archives.Sum(a => a.Names.Length):N0} file entries  ·  {game.Definitions.Values.Count(f => f.Gzip != null):N0} definitions built", 14, Muted),
                Text(game == null ? "Preview only. Save changes and use Diagnostics to test a record in Sanctuary."
                    : game.Archives.Length == 0 ? "Gameplay definitions are built locally. Media stays linked to the original files."
                    : "Archive searches show file names. Only loose gameplay definitions include record data.", 13, Muted),
                tabs, filter, new Border { Height = 2 }));
            Grid.SetRow(list, 1);
            grid.Children.Add(list);
            var bottom = Stack(8, GridOf("*,Auto", count, Row(6, previous, next)), preview);
            Grid.SetRow(bottom, 2);
            grid.Children.Add(bottom);
            window.Content = new Border { Padding = new Thickness(22), Child = grid };
            await window.ShowDialog(this);
        }
        catch (Exception ex) { message.Text = ex.Message; }
    }
}
