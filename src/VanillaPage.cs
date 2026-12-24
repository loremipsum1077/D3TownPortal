using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;
using System.Diagnostics;
using static TownPortal.Design;

namespace TownPortal;

// Play for the original Diablo III: its setup, its heroes and its Play button.
public sealed partial class MainWindow
{
    VanillaServer.Hero[]? vanillaHeroes;
    string vanillaHero = "", vanillaName = "", vanillaKind = "barbarian", vanillaError = "";
    bool vanillaFemale, vanillaHardcore, vanillaMaking, vanillaReading;

    // Everything on Play below the two game folders.
    void VanillaPlay(bool running)
    {
        var server = new VanillaServer(setup.Home);
        var state = VanillaServer.State.Missing;
        try { state = server.Check(plan.OriginalPc, plan.OriginalPs3); }
        catch (InvalidDataException e) { body.Children.Add(Panel(Text(e.Message, 14, Warning))); }
        var needed = state is VanillaServer.State.Missing or VanillaServer.State.Outdated;
        if (!running && needed)
        {
            if (buildTools == null) FindBuildTools();
            if (buildTools is { Ready: false }) BuildToolsCard(server.Root);
            else
            {
                var card = Stack(6, Text(state == VanillaServer.State.Missing ? "The original game is not set up yet" : "The original game needs an update", 16, Warning, true),
                    Text(state == VanillaServer.State.Missing
                        ? "TownPortal builds its server from your PS3 game and makes its own copy of your PC game when you press the button below. " +
                          "This happens once, needs the internet and 13 GB, and takes several minutes. Your two games are not changed."
                        : "TownPortal builds the new version when you press the button below. Your heroes are kept.", 13, Muted));
                if (File.Exists(server.BuildLog)) card.Children.Add(Row(6, Button("Open build log", () => Open(server.BuildLog))));
                body.Children.Add(Panel(card));
            }
        }
        else if (!running && plan.Advanced && state == VanillaServer.State.Ready)
            body.Children.Add(Panel(Stack(6, Text("The original game is ready", 16, Bright, true), Row(6, Button("Build again",
                () => Run(Operation.ServerFiles, "Removing the old build…", token => Task.Run(server.Reset, token), () => Navigate(Section.Play)))))));

        VanillaHeroes(running);
        if (running) body.Children.Add(Panel(Stack(4, Text("At the game's login screen", 15, Bright, true),
            Text("Type any made-up email and password. Nothing is sent to Blizzard.", 13, Muted))));
        PlayProgress();

        var action = running
            ? Button("Stop", () => { if (child != null) VanillaServer.Stop(child); playState = "Stopping. Waiting for the game server to save…"; Navigate(Section.Play); }, true)
            : Button(state == VanillaServer.State.Ready ? "Play" : "Set up and play", () =>
            {
                Process? game = null;
                Run(Operation.Play, "Starting the original Diablo III…", async token =>
                {
                    if (plan.OriginalPc == "" || plan.OriginalPs3 == "") throw new InvalidDataException("Choose the folders of both games first.");
                    if (vanillaMaking && !VanillaServer.GoodName(vanillaName))
                        throw new InvalidDataException("Give your hero a name of 2 to 12 letters or digits that starts with a letter.");
                    var reporter = new Progress<string>(text => { if (busy != null) message.Text = text; });
                    await Task.Run(async () =>
                    {
                        await server.Prepare(plan.OriginalPc, plan.OriginalPs3, reporter, token);
                        // A setup that was made before may already have heroes, although the page could not show them.
                        if (vanillaMaking) await MakeHero(server, token);
                        else vanillaHeroes ??= await server.Heroes(token);
                    }, token);
                    if (vanillaHeroes is not { Length: > 0 }) throw new InvalidDataException("Make a hero first.");
                    token.ThrowIfCancellationRequested();
                    game = server.Start(vanillaHeroes.Any(h => h.Id == vanillaHero) ? vanillaHero : "");
                }, () => { if (game != null) ObserveStart(game); Navigate(Section.Play); });
            }, true);
        action.FontSize = 17;
        action.Padding = new Thickness(40, 10);
        Footer(Text(running ? "Closing the game saves your hero and stops everything." : "", 13, Muted),
            Row(12, Link("Open logs", () => { if (Directory.Exists(server.Sessions)) Open(server.Sessions); else message.Text = "There are no logs yet."; }), action));
    }

    async Task MakeHero(VanillaServer server, CancellationToken token)
    {
        var before = await server.Heroes(token);
        vanillaHeroes = await server.NewHero(vanillaName, vanillaKind, vanillaFemale, vanillaHardcore, token);
        vanillaHero = vanillaHeroes.Select(h => h.Id).Except(before.Select(h => h.Id)).FirstOrDefault() ?? "";
        vanillaMaking = false;
        vanillaName = "";
    }

    // Choose a hero, or make one. The original game's own hero screen shows only the chosen one.
    void VanillaHeroes(bool running)
    {
        var server = new VanillaServer(setup.Home);
        SectionTitle("Hero");
        if (server.HasHeroes && vanillaHeroes == null)
        {
            body.Children.Add(Text(vanillaError != "" ? vanillaError : "Reading your heroes…", 13, vanillaError != "" ? Warning : Muted));
            if (vanillaError == "") ReadHeroes(server);
            return;
        }
        var heroes = vanillaHeroes ?? [];
        if (heroes.Length == 0) vanillaMaking = true;
        if (heroes.Length > 0 && !heroes.Any(h => h.Id == vanillaHero)) vanillaHero = heroes.FirstOrDefault(h => h.Last)?.Id ?? heroes[0].Id;
        foreach (var hero in heroes)
        {
            var kind = VanillaServer.Classes.FirstOrDefault(c => c.Id == hero.Class).Label ?? "";
            var detail = $"Level {hero.Level}  ·  {kind}" + (hero.Hardcore ? "  ·  Hardcore" : "");
            var chosen = !vanillaMaking && hero.Id == vanillaHero;
            var option = new RadioButton
            {
                Content = Stack(2, Text(hero.Name, 15, Bright, true), Text(detail, 13, Muted)), GroupName = "Heroes",
                IsChecked = chosen, IsEnabled = !running, Padding = new Thickness(8, 0, 0, 0)
            };
            Avalonia.Automation.AutomationProperties.SetName(option, $"{hero.Name}. {detail}");
            option.IsCheckedChanged += (_, _) =>
            {
                if (option.IsChecked != true || (vanillaHero == hero.Id && !vanillaMaking)) return;
                vanillaHero = hero.Id;
                vanillaMaking = false;
                Navigate(Section.Play);
            };
            var delete = Link("Delete", () => DeleteHero(server, hero));
            delete.IsEnabled = !running;
            Avalonia.Automation.AutomationProperties.SetName(delete, "Delete " + hero.Name);
            var row = Panel(GridOf("*,Auto", option, delete), chosen);
            row.Padding = new Thickness(14, 8);
            body.Children.Add(row);
        }
        if (running) return;
        if (!vanillaMaking)
        {
            body.Children.Add(Row(6, Button("New hero", () => { vanillaMaking = true; Navigate(Section.Play); })));
            return;
        }

        var name = new TextBox { Text = vanillaName, PlaceholderText = "2 to 12 letters or digits", MaxLength = 12, MinHeight = 40, Width = 240 };
        Avalonia.Automation.AutomationProperties.SetName(name, "Hero name");
        name.PropertyChanged += (_, change) => { if (change.Property == TextBox.TextProperty) vanillaName = name.Text?.Trim() ?? ""; };
        var kinds = new ComboBox { ItemsSource = VanillaServer.Classes.Select(c => c.Label).ToArray(), MinWidth = 170, MinHeight = 40,
            SelectedIndex = Array.FindIndex(VanillaServer.Classes, c => c.Id == vanillaKind) };
        Avalonia.Automation.AutomationProperties.SetName(kinds, "Class");
        kinds.SelectionChanged += (_, _) => { if (kinds.SelectedIndex >= 0) vanillaKind = VanillaServer.Classes[kinds.SelectedIndex].Id; };
        var body2 = new ComboBox { ItemsSource = new[] { "Male", "Female" }, SelectedIndex = vanillaFemale ? 1 : 0, MinWidth = 120, MinHeight = 40 };
        Avalonia.Automation.AutomationProperties.SetName(body2, "Male or female");
        body2.SelectionChanged += (_, _) => vanillaFemale = body2.SelectedIndex == 1;
        var hardcore = new CheckBox { IsChecked = vanillaHardcore, Content = "Hardcore: this hero can die only once", Foreground = Ink(Bright) };
        hardcore.IsCheckedChanged += (_, _) => vanillaHardcore = hardcore.IsChecked == true;
        var form = Stack(12, Text(heroes.Length == 0 ? "Make your first hero" : "New hero", 16, Bright, true), Row(10, name, kinds, body2), hardcore);
        if (heroes.Length > 0) form.Children.Add(Row(6, Button("Cancel", () => { vanillaMaking = false; Navigate(Section.Play); })));
        body.Children.Add(Panel(form));
    }

    void DeleteHero(VanillaServer server, VanillaServer.Hero hero)
    {
        body.Children.Clear();
        message.Text = "";
        scroll.Offset = default;
        Heading("Play", $"Delete {hero.Name}", "The hero disappears from the list. This cannot be undone here.");
        Footer(Button("Cancel", () => Navigate(Section.Play)), Button("Delete hero", () => Run(Operation.AccountChange, "Deleting the hero…",
            async token => vanillaHeroes = await server.DeleteHero(hero.Id, token), () => Navigate(Section.Play)), true));
    }

    async void ReadHeroes(VanillaServer server)
    {
        if (vanillaReading) return;
        vanillaReading = true;
        try { vanillaHeroes = await Task.Run(() => server.Heroes(CancellationToken.None)); }
        catch (Exception e) { setup.Log.Fail(Operation.Heroes, e); vanillaError = e.Message; }
        vanillaReading = false;
        if (!closing && busy == null && section == Section.Play && plan.Page == Step.Home) ShowPage(Step.Home);
    }
}
