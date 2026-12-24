using Avalonia;
using Avalonia.Controls;
using static TownPortal.Design;

namespace TownPortal;

public sealed partial class MainWindow
{
    string searchFolder = "";
    bool standardPc = true;

    Button FindGames() => Button("Find games…", DiscoverGames);

    void DiscoverGames()
    {
        if (Guard(DiscoverGames)) return;
        EndEdit();
        var origin = plan.Page;
        var wizard = origin != Step.Home;
        var initial = plan.Copy();
        var results = Stack(9);
        var overview = Text("Choose a parent folder or an installation. Game files stay untouched.", 14, Muted);
        FoundGame? pc = null, console = null;
        GameSearch? scan = null;
        var use = Button(wizard ? "Use selection" : "Save selection", Apply, true);
        var path = searchFolder;
        void Reset()
        {
            results.Children.Clear();
            scan = null;
            pc = console = null;
            use.IsEnabled = false;
            overview.Text = "Scan to check this folder and its subfolders.";
        }

        void Search()
        {
            Reset();
            searchFolder = path;
            var root = path;
            var includePc = standardPc;
            var progress = new Progress<int>(n =>
            {
                if (busy != null && scan == null) message.Text = $"Looking for games…  {n:N0} folders checked";
            });
            Run(Operation.GameDiscovery, "Looking for games…",
                async token =>
                {
                    scan = await Task.Run(() => GameDiscovery.Scan(root, includePc, token, progress), token);
                    token.ThrowIfCancellationRequested();
                }, () =>
                {
                    var ready = scan!.Games.Where(g => g.Ready).ToArray();
                    var clients = ready.Where(g => g.Pc).ToArray();
                    var consoles = ready.Where(g => !g.Pc).ToArray();
                    if (initial.Pc == "" && clients.Length == 1) pc = clients[0];
                    if (initial.Platform == "None" && consoles.Length == 1) console = consoles[0];
                    Render();
                });
        }

        void Render()
        {
            var report = scan!;
            results.Children.Clear();
            var available = report.Games.Where(g => g.Ready).ToArray();
            var counts = available.GroupBy(g => g.Platform).Select(group => $"{group.Count()} {group.Key}");
            overview.Text = (available.Length == 0 ? "No compatible installations" : string.Join("  ·  ", counts))
                + $"  /  {report.Visited:N0} folders checked";
            if (report.Skipped > 0) overview.Text += $"  ·  {report.Skipped:N0} linked or inaccessible folders skipped";
            if (report.Limited) overview.Text += "\nScan limit reached. Choose a smaller folder to search further.";
            use.IsEnabled = pc != null || console != null;
            if (report.Games.Length == 0)
                results.Children.Add(Text("No installations found. Try a folder containing the PC game or an unpacked Switch or PS4 game.", 14, Warning));
            string Display(string folder)
            {
                var relative = Path.GetRelativePath(path, folder);
                return relative == "." || relative.StartsWith("..") ? folder : relative;
            }
            var extra = available.DistinctBy(g => g.Platform).Count();
            foreach (var game in report.Games)
            {
                if (available.Length > extra && game == available[extra])
                    results.Children.Add(Text("Other installations", 16, Bright, true));
                if (game == report.Games.ElementAtOrDefault(available.Length))
                    results.Children.Add(Text("Needs attention", 16, Warning, true));
                var selected = game == pc || game == console;
                var current = game.Pc ? GameDiscovery.Same(initial.Pc, game.Folder) :
                    initial.Platform == game.Platform && GameDiscovery.Same(initial.Base, game.Folder)
                    && GameDiscovery.Same(initial.Update, game.Update);
                var label = game.Platform + (current ? "  ·  Current" : "");
                var info = Stack(3, Text(label, 16, Bright, true),
                    Text(Display(game.Folder), 13, Muted), Text(game.Detail, 13, game.Ready ? Muted : Warning));
                if (game.Update != "") info.Children.Add(Text("Update  ·  " + Display(game.Update), 13, Muted));
                Control action = new Border();
                if (game.Ready)
                {
                    var choose = Button(selected ? "✓ Selected" : "Use " + game.Platform, () =>
                    {
                        if (game.Pc) pc = selected ? null : game;
                        else console = selected ? null : game;
                        Render();
                    }, selected);
                    Avalonia.Automation.AutomationProperties.SetName(choose, $"{choose.Content} {game.Folder}");
                    action = choose;
                }
                var card = Panel(GridOf("*,10,Auto", info, new Border(), action), selected);
                card.Padding = new Thickness(14, 10);
                ToolTip.SetTip(card, game.Folder);
                results.Children.Add(card);
            }
            if (report.Games.Any(g => !g.Pc))
                results.Children.Add(Text("Archive checks confirm the folder layout. Home checks usable records after setup.", 13, Muted));
        }

        void Apply()
        {
            var selection = initial.Copy();
            pc?.Apply(selection);
            console?.Apply(selection);
            Run(Operation.DataSelection, "Checking selected installations…", token => Task.Run(() =>
            {
                if (pc != null) Sources.CheckPc(selection.Pc);
                if (console != null) selection.ConsoleSummary(token);
                token.ThrowIfCancellationRequested();
                if (!wizard) setup.Save(selection);
            }, token), () =>
            {
                plan = selection;
                if (wizard)
                {
                    Changed();
                    refused.Clear();
                    ShowPage(origin is Step.Review or Step.Welcome ? origin : Step.Data);
                }
                else Navigate(Section.Home);
            });
        }

        body.Children.Clear();
        body.Spacing = 8;
        body.Margin = new Thickness(0, 0, 14, 0);
        scroll.Offset = default;
        message.Text = "";
        Heading("Setup guide", "Find games", "Choose your PC game and your Switch game. Play uses these two. Other saved choices stay unchanged.");
        Field("Games folder", path, value => { if (path != value) { path = value; Reset(); } }, picked: value => { path = value; Search(); });
        var defaults = new CheckBox { Content = "Include standard Windows PC locations", IsChecked = standardPc, Foreground = Ink(Bright) };
        defaults.IsCheckedChanged += (_, _) => { standardPc = defaults.IsChecked == true; Reset(); };
        body.Children.Add(GridOf("*,Auto", defaults, Button("Scan folder", Search)));
        body.Children.Add(overview);
        body.Children.Add(results);
        use.IsEnabled = false;
        Footer(Button("Cancel", () => ShowPage(origin)), use);
    }
}
