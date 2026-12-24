using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Platform.Storage;
using System.Diagnostics;
using static TownPortal.Design;

namespace TownPortal;

// Play, Logs and Accounts: the pages that drive `d3sanctuary play`, read its run
// logs and list the saved heroes.
public sealed partial class MainWindow
{
    bool playing, playReady;
    string? focusTiles;
    string playState = "";
    string? playError;
    readonly List<string> playLines = [];
    TextBlock? playStatus, playEvents;
    string? logRun, logFile;
    PlayRun.Mode playMode;
    string playAddress = "";
    BuildTools.Found? buildTools;

    // The game shows Battle.net's login page, but the login server runs on this PC.
    const string SignIn = "At the game’s login page, type any made-up name and password. It is checked on this PC only, so never " +
        "type your real Battle.net password.";

    // The Switch romfs folder below the saved game data folder.
    internal static string GameData(Plan plan)
    {
        if (plan.Base == "") return "";
        return new[] { plan.Base, Path.Combine(plan.Base, "romfs"), Path.Combine(plan.Base, "game", "romfs") }
            .FirstOrDefault(dir => File.Exists(Path.Combine(dir, "CPKs", "Common.cpk"))) ?? plan.Base;
    }

    void PlayPage()
    {
        var running = child != null;
        if (running && !playing)
        {
            body.Children.Add(Text("The synthetic instance is running. Stop it in Developer tools before you play.", 14, Warning));
            Footer(new Border(), Button("Developer tools", () => Navigate(Section.Developer)));
            return;
        }
        // Only when there is something to tell: a run in progress, or why the last one ended.
        playStatus = null;
        if (running || playError != null)
        {
            playStatus = Text(running ? playState : playError!, 16, playError != null && !running ? Warning : playReady ? Good : Bright, true);
            body.Children.Add(Panel(running && playMode == PlayRun.Mode.Alone && plan.Edition == Edition.Current ? Stack(6, playStatus, Text(SignIn, 14, Bright)) : playStatus));
        }

        SectionTitle("Version");
        EditionTiles(!running);
        if (plan.Edition == Edition.Original)
        {
            SectionTitle("Game files");
            var games = GameFiles(!running);
            if (games || running)
            {
                VanillaPlay(running);
                return;
            }
            GameHelp();
            var play = Button("Play", () => { }, true);
            play.IsEnabled = false;
            play.FontSize = 17;
            play.Padding = new Thickness(40, 10);
            Footer(new Border(), play);
            return;
        }

        var client = plan.Pc == "" ? "" : PlayRun.ClientExe(plan.Pc);
        var data = plan.Platform == "Switch" ? GameData(plan) : "";
        PlayersSection(running);
        SectionTitle("Game files");
        var ready = GameFiles(!running, playMode == PlayRun.Mode.Join);
        if (!ready && playMode != PlayRun.Mode.Join)
            GameHelp();

        var server = new GameServer(setup.Home);
        var own = plan.Advanced && plan.OwnServer;
        // Only the folders that a developer chose. The managed ones are not theirs to edit.
        var saved = own ? PlayRun.ReadConfig(setup.Instance) : null;
        if (saved != null && saved.Checkout == server.Checkout.Replace('\\', '/')) saved = null;
        var checkout = saved?.Checkout is { Length: > 0 } c ? c : plan.Mode == Route.Developer ? plan.Source : "";
        var decomp = saved?.Decomp ?? "";
        var state = GameServer.State.Ready;
        if (own || plan.Advanced) SectionTitle("Game server");
        if (plan.Advanced)
        {
            var choice = new CheckBox { IsChecked = own, IsEnabled = !running, Content = "Use my own server folders", Foreground = Ink(Bright) };
            choice.IsCheckedChanged += (_, _) => { plan.OwnServer = choice.IsChecked == true; Navigate(Section.Play); };
            body.Children.Add(choice);
        }
        if (!own && !running) state = ServerCard(server, data);

        void Folder(string label, string value, string hint, Action<string> set)
        {
            var input = new TextBox { Text = value, PlaceholderText = hint, MinHeight = 40, IsEnabled = !running,
                VerticalContentAlignment = VerticalAlignment.Center };
            input.PropertyChanged += (_, change) => { if (change.Property == TextBox.TextProperty) set(input.Text?.Trim() ?? ""); };
            var browse = Button("Browse…", async () =>
            {
                try
                {
                    var folder = (await StorageProvider.OpenFolderPickerAsync(new FolderPickerOpenOptions { Title = label }))
                        .FirstOrDefault()?.TryGetLocalPath();
                    if (folder != null) input.Text = folder;
                }
                catch (Exception ex) { message.Text = ex.Message; }
            });
            browse.IsEnabled = !running;
            Avalonia.Automation.AutomationProperties.SetName(input, label);
            Avalonia.Automation.AutomationProperties.SetName(browse, "Browse for " + label);
            body.Children.Add(Stack(7, Text(label, 14, Bright, true), GridOf("*,10,Auto", input, new Border(), browse)));
        }
        if (own) Folder("D3Sanctuary folder", checkout, "An unpacked D3Sanctuary release, or your own checkout", v => checkout = v);
        if (own) Folder("NSDiablo3Decomp checkout", decomp, playMode == PlayRun.Mode.Join ? "Not needed to join a friend" : "The checkout the game server was built from", v => decomp = v);

        PlayProgress();

        var action = running
            ? Button("Stop", () => Run(Operation.PlayStop, "Stopping. Waiting for the game server to save…",
                token => Processes.StopPlay(plan.Installed, setup.Instance, token), () => Navigate(Section.Play)), true)
            : Button(state == GameServer.State.Ready || playMode == PlayRun.Mode.Join ? "Play" : "Set up and play", () => Run(Operation.Play, "Starting Sanctuary…", async token =>
            {
                if (client == "" || !File.Exists(client)) throw new InvalidDataException("Choose the PC game first.");
                // Joining a friend runs only the client; the friend's PC runs the game.
                if (data == "" && playMode != PlayRun.Mode.Join)
                    throw new InvalidDataException("Choose the Switch game first.");
                var args = PlayRun.PlayArgs(setup.Instance, playMode, playAddress);
                var joining = playMode == PlayRun.Mode.Join;
                await setup.Verify(plan, token);
                if (own) PlayRun.WriteConfig(setup.Instance, new(checkout, client, data, decomp), joining);
                else
                {
                    var reporter = new Progress<string>(text => { if (busy != null) message.Text = text; });
                    try
                    {
                        await Task.Run(async () =>
                        {
                            if (joining) server.Unpack(token);
                            else await server.Prepare(data, reporter, token);
                        }, token);
                    }
                    catch (Exception e) when (e is not OperationCanceledException)
                    {
                        // Draw the card again, now with the build log, and keep the message.
                        Avalonia.Threading.Dispatcher.UIThread.Post(() =>
                        {
                            if (busy != null || closing || section != Section.Play) return;
                            var text = message.Text;
                            ShowPage(Step.Home);
                            message.Text = text;
                        }, Avalonia.Threading.DispatcherPriority.Background);
                        throw;
                    }
                    PlayRun.WriteConfig(setup.Instance, new(server.Checkout, client, joining ? "" : data, joining ? "" : server.Decomp),
                        joining, server.PythonExe);
                }
                StartPlay(args);
            }, () => Navigate(Section.Play)), true);
        // Each thing that is missing has its own button above.
        if (!running) action.IsEnabled = ready && (state != GameServer.State.NoGame) &&
            (buildTools is not { Ready: false } || state == GameServer.State.Ready);
        action.FontSize = 17;
        action.Padding = new Thickness(40, 10);
        var note = running ? "Closing the game stops everything. Stop waits for the game server to save."
            : playMode == PlayRun.Mode.Join || !ready ? "" : state == GameServer.State.Ready ? SignIn
            : "This happens once and takes a few minutes. Then the game starts.";
        Footer(Text(note, 13, Muted), Row(12, Link("Open logs", () => Navigate(Section.Logs)), action));
    }

    // What the running game, or the one before, has said.
    void PlayProgress()
    {
        playEvents = null;
        if (playLines.Count == 0) return;
        SectionTitle("Progress");
        playEvents = Text(string.Join(Environment.NewLine, playLines.TakeLast(14)), 13, Muted);
        playEvents.FontFamily = new FontFamily("Cascadia Mono, Consolas, monospace");
        body.Children.Add(Panel(playEvents));
    }

    void SectionTitle(string title)
    {
        var heading = Text(title, 17, Bright, true);
        Avalonia.Automation.AutomationProperties.SetHeadingLevel(heading, 2);
        if (body.Children.Count > 0) heading.Margin = new Thickness(0, 10, 0, 0);
        body.Children.Add(heading);
    }

    // What the player needs to know about the game server that TownPortal keeps.
    GameServer.State ServerCard(GameServer server, string data)
    {
        if (playMode == PlayRun.Mode.Join || data == "") return GameServer.State.Ready;
        GameServer.State state;
        try { state = server.Check(data); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or InvalidDataException)
        {
            body.Children.Add(Panel(Text(e.Message, 14, Warning)));
            return GameServer.State.Missing;
        }
        var actions = Row(6);
        if (File.Exists(server.BuildLog) && state != GameServer.State.Ready)
            actions.Children.Add(Button("Open build log", () => Open(server.BuildLog)));
        var building = state is GameServer.State.Missing or GameServer.State.Outdated;
        if (building && buildTools == null) FindBuildTools();
        if (building && buildTools is { Ready: false })
        {
            BuildToolsCard(server.Root);
            return state;
        }
        if (state == GameServer.State.Ready)
        {
            if (!plan.Advanced) return state;
            actions.Children.Add(Button("Build again", () => Run(Operation.ServerFiles, "Removing the old build…",
                token => Task.Run(server.Reset, token), () => Navigate(Section.Play))));
        }
        var (title, detail) = state switch
        {
            GameServer.State.NoGame => ("The game's program is missing", "Choose the unpacked Switch 2.7.7 folder that holds both exefs and romfs."),
            GameServer.State.Missing => ("The game server is not built yet", "TownPortal gets its source and builds it from your own game when you press the button below. " +
                "This happens once, needs the internet and takes a few minutes."),
            GameServer.State.Outdated => ("The game server needs an update", "TownPortal builds the new version when you press the button below. Your heroes are kept."),
            _ => ("The game server is ready", "Built on this PC from your own game.")
        };
        var card = Stack(6, Text(title, 16, state == GameServer.State.Ready ? Bright : Warning, true), Text(detail, 13, Muted));
        if (actions.Children.Count > 0) card.Children.Add(actions);
        body.Children.Add(Panel(card));
        return state;
    }

    void BuildToolsCard(string folder) =>
        body.Children.Add(Panel(Stack(8, Text("Microsoft's C++ build tools are needed once", 16, Warning, true),
            Text("TownPortal builds the game server on this PC, and Windows does not come with a compiler. " +
                "The tools are free, take several GB, and Windows asks for your permission. " +
                "Installing them accepts Microsoft's license terms.", 13, Muted),
            Row(6, Button("Install build tools", () => Run(Operation.BuildTools, "Starting…", token =>
            {
                var reporter = new Progress<string>(text => { if (busy != null) message.Text = text; });
                return Task.Run(() => BuildTools.Install(folder, reporter, token), token);
            }, () => { buildTools = null; Navigate(Section.Play); }), true),
                Button("License terms", () => Open(BuildTools.License)),
                Button("Check again", () => { buildTools = null; Navigate(Section.Play); })))));

    async void FindBuildTools()
    {
        try { buildTools = await Task.Run(() => BuildTools.Find(CancellationToken.None)); }
        catch (Exception e) { setup.Log.Fail(Operation.BuildTools, e); return; }
        if (!buildTools.Ready && !closing && busy == null && section == Section.Play && plan.Page == Step.Home) ShowPage(Step.Home);
    }

    void Open(string target)
    {
        try { Process.Start(new ProcessStartInfo(target) { UseShellExecute = true }); }
        catch (Exception e) { message.Text = e.Message; }
    }

    // One choice out of a few, side by side.
    Grid Tiles<T>(string group, (T Value, string Title, string Detail)[] options, T current, bool enabled, Action<T> choose)
    {
        var tiles = new Grid { ColumnDefinitions = new ColumnDefinitions(string.Join(",12,", options.Select(_ => "*"))) };
        for (var i = 0; i < options.Length; i++)
        {
            var (value, title, detail) = options[i];
            var chosen = Equals(value, current);
            var option = new RadioButton
            {
                Content = Stack(2, Text(title, 15, Bright, true), Text(detail, 13, Muted)), GroupName = group, IsChecked = chosen,
                IsEnabled = enabled, Padding = new Thickness(8, 5, 0, 0), HorizontalAlignment = HorizontalAlignment.Stretch,
                VerticalAlignment = VerticalAlignment.Top, VerticalContentAlignment = VerticalAlignment.Top
            };
            Avalonia.Automation.AutomationProperties.SetName(option, $"{title}. {detail}");
            option.IsCheckedChanged += (_, _) =>
            {
                if (option.IsChecked != true || chosen) return;
                focusTiles = option.IsFocused ? group : null;
                choose(value);
            };
            // The page is drawn again for each choice. Keep the keyboard where it was.
            if (chosen && focusTiles == group)
            {
                focusTiles = null;
                option.AttachedToVisualTree += (_, _) => Avalonia.Threading.Dispatcher.UIThread.Post(() => option.Focus(Avalonia.Input.NavigationMethod.Tab));
            }
            var tile = Panel(option, chosen);
            tile.Padding = new Thickness(14, 8, 14, 14);
            Grid.SetColumn(tile, i * 2);
            tiles.Children.Add(tile);
        }
        return tiles;
    }

    // Alone, hosting friends on a private network, or joining a friend's game.
    void PlayersSection(bool running)
    {
        SectionTitle("Players");
        var modes = new[]
        {
            (PlayRun.Mode.Alone, "Just me", "Play alone on this PC."),
            (PlayRun.Mode.Host, "Host", "Friends join this PC."),
            (PlayRun.Mode.Join, "Join", "Play in a friend's game.")
        };
        body.Children.Add(Tiles("Players", modes, playMode, !running, mode =>
        {
            playMode = mode;
            playAddress = "";
            Navigate(Section.Play);
        }));
        if (playMode == PlayRun.Mode.Host)
        {
            var addresses = PlayRun.LocalAddresses();
            if (addresses.Length == 0)
            {
                body.Children.Add(Text("This PC has no private network address. Connect to your home network, or to a private " +
                    "network such as Tailscale, ZeroTier or WireGuard, then come back.", 13, Warning));
                return;
            }
            if (!addresses.Any(a => a.Address == playAddress)) playAddress = addresses[0].Address;
            var choice = new ComboBox { ItemsSource = addresses.Select(a => $"{a.Address}  ·  {a.Adapter}").ToArray(),
                SelectedIndex = Array.FindIndex(addresses, a => a.Address == playAddress), MinWidth = 260, IsEnabled = !running };
            Avalonia.Automation.AutomationProperties.SetName(choice, "Address friends join at");
            choice.SelectionChanged += (_, _) => { if (choice.SelectedIndex >= 0) playAddress = addresses[choice.SelectedIndex].Address; };
            body.Children.Add(Stack(7, Text("Address friends join at", 14, Bright, true), choice));
            body.Children.Add(Text("Friends need an account with a password from the Accounts page, and must be on the same " +
                "home network or private network. Nothing is opened to the internet. Windows may ask once whether " +
                "d3sanctuary may accept connections: allow it on private networks only.", 13, Muted));
        }
        else if (playMode == PlayRun.Mode.Join)
        {
            var input = new TextBox { Text = playAddress, PlaceholderText = "For example 192.168.1.20", MinHeight = 40,
                MaxLength = 15, IsEnabled = !running };
            Avalonia.Automation.AutomationProperties.SetName(input, "Host address");
            input.PropertyChanged += (_, change) => { if (change.Property == TextBox.TextProperty) playAddress = input.Text?.Trim() ?? ""; };
            body.Children.Add(Stack(7, Text("Host address", 14, Bright, true), input));
            body.Children.Add(Text("Ask the host for the address TownPortal shows them. Sign in on the game's login page with " +
                "the account and password the host made for you. Only the game client runs on this PC.", 13, Muted));
        }
    }

    void StartPlay(string[] args) => ObserveStart(Processes.Start(plan.Installed, args));

    void ObserveStart(Process process)
    {
        process.BeginErrorReadLine();
        child = process;
        playing = true;
        playReady = false;
        playError = null;
        playState = "Starting…";
        playLines.Clear();
        _ = ObservePlay(process);
    }

    async Task ObservePlay(Process process)
    {
        PlayRun.Event? last = null;
        try
        {
            while (await process.StandardOutput.ReadLineAsync() is { } line)
            {
                PlayRun.Event item;
                try { item = PlayRun.Parse(line); }
                catch (InvalidDataException) { continue; }
                if (item.Terminal) { last = item; break; }
                switch (item.Kind)
                {
                    case "step": playState = $"Starting the {PlayRun.Program(item.Id)}…"; break;
                    case "ready":
                        playReady = true;
                        playState = playMode switch
                        {
                            PlayRun.Mode.Host => $"Running. Friends can join at {playAddress}.",
                            PlayRun.Mode.Join => "Running. Have fun in your friend's game.",
                            _ => "Running. Have fun in Sanctuary."
                        };
                        break;
                    case "client_exited": playState = "The game closed. Stopping…"; break;
                }
                var text = item.Kind == "stub" ? $"Reached an unfinished game function: {item.Name}" : item.Text;
                // Waiting stages repeat one line every ten seconds; keep only the newest.
                if (item.Kind == "progress" && playLines.Count > 0 && playLines[^1].EndsWith("  " + text))
                    playLines.RemoveAt(playLines.Count - 1);
                playLines.Add($"{DateTime.Now:T}  {text}");
                if (playLines.Count > 200) playLines.RemoveAt(0);
                if (section == Section.Play && plan.Page == Step.Home && busy == null)
                {
                    if (item.Kind is "ready" or "client_exited") ShowPage(Step.Home);
                    else
                    {
                        if (playStatus != null) playStatus.Text = playState;
                        if (playEvents != null) playEvents.Text = string.Join(Environment.NewLine, playLines.TakeLast(14));
                        else ShowPage(Step.Home);
                    }
                }
            }
            await process.WaitForExitAsync();
        }
        catch (Exception e) { setup.Log.Fail(Operation.Play, e); }
        var ok = last is { Ok: true };
        playError = last == null ? "Sanctuary stopped without a result. Open Logs for details."
            : ok ? null : last.Code == "play_failed" ? last.Text : PlayRun.Explain(last.Code!, last.Service);
        vanillaHeroes = null;       // Read their levels again.
        setup.Log.Write(Operation.Play, ok ? Outcome.Stopped : Outcome.Failed, ok ? Cause.None : Cause.UnexpectedExit);
        playLines.Add($"{DateTime.Now:T}  {(ok ? "Stopped." : playError)}");
        child = null;
        playing = playReady = false;
        process.Dispose();
        if (!closing && busy == null && plan.Page == Step.Home && section is Section.Play or Section.Home) ShowPage(Step.Home);
    }

    void LogsPage()
    {
        Heading("Local play", "Logs", "Each play run keeps a log for every program. The ten newest runs are kept.");
        var runs = PlayRun.Runs(setup.Instance);
        var report = Button("Create bug report", () =>
        {
            var name = "";
            Run(Operation.BugReport, "Writing a bug report…", async token =>
                name = await Processes.BugReport(plan.Installed, setup.Instance, token), () =>
            {
                Navigate(Section.Logs);
                message.Text = $"Saved bugreports/{name}. Paths and names were replaced. Read it before you share it.";
            });
        }, true);
        if (runs.Length == 0)
        {
            body.Children.Add(Text("No runs yet. Logs appear here after you press Play.", 14, Muted));
            Footer(Button("Open Play", () => Navigate(Section.Play)), report);
            return;
        }
        if (logRun == null || !runs.Contains(logRun)) logRun = runs[0];
        var folder = Path.Combine(setup.Instance, "logs", logRun);
        var files = Directory.EnumerateFiles(folder, "*.log").Select(Path.GetFileName).OfType<string>().Order().ToArray();
        if (logFile == null || !files.Contains(logFile)) logFile = files.FirstOrDefault(f => f == "game.log") ?? files.FirstOrDefault();

        var runPicker = new ComboBox { ItemsSource = runs.Select(r => PlayRun.RunLabel(r) + (r == runs[0] ? "  (newest)" : "")).ToArray(),
            SelectedIndex = Array.IndexOf(runs, logRun), MinWidth = 220 };
        runPicker.SelectionChanged += (_, _) => { if (runPicker.SelectedIndex >= 0) { logRun = runs[runPicker.SelectedIndex]; logFile = null; Navigate(Section.Logs); } };
        var filePicker = new ComboBox { ItemsSource = files.Select(f => PlayRun.Program(Path.GetFileNameWithoutExtension(f))).ToArray(),
            SelectedIndex = logFile == null ? -1 : Array.IndexOf(files, logFile), MinWidth = 180 };
        filePicker.SelectionChanged += (_, _) => { if (filePicker.SelectedIndex >= 0) { logFile = files[filePicker.SelectedIndex]; Navigate(Section.Logs); } };
        Avalonia.Automation.AutomationProperties.SetName(runPicker, "Run");
        Avalonia.Automation.AutomationProperties.SetName(filePicker, "Program log");
        body.Children.Add(Row(10, runPicker, filePicker, Button("Refresh", () => Navigate(Section.Logs)),
            Button("Open folder", () =>
            {
                try { Process.Start(new ProcessStartInfo(folder) { UseShellExecute = true }); }
                catch (Exception ex) { message.Text = ex.Message; }
            })));
        string text;
        try { text = logFile == null ? "This run has no logs." : PlayRun.Tail(Path.Combine(folder, logFile)); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { text = "The log could not be read: " + ex.Message; }
        var view = new TextBox { Text = text, IsReadOnly = true, AcceptsReturn = true, TextWrapping = TextWrapping.NoWrap,
            FontFamily = new FontFamily("Cascadia Mono, Consolas, monospace"), FontSize = 12, Height = 360 };
        Avalonia.Automation.AutomationProperties.SetName(view, "Log text");
        body.Children.Add(view);
        view.AttachedToVisualTree += (_, _) => view.CaretIndex = text.Length;
        Footer(Text("Shows the last 400 lines.", 13, Muted), report);
    }

    void AccountsPage()
    {
        Heading("Local play", "Accounts", "Local accounts and their heroes, read from this workspace's saves.");
        PlayRun.Account[] accounts = [];
        Run(Operation.Heroes, "Reading heroes…", async token =>
        {
            setup.CheckExecutable(plan);
            accounts = await Processes.Heroes(plan.Installed, setup.Instance, token);
        }, () =>
        {
            var heroes = accounts.Sum(a => a.Heroes.Length);
            if (heroes == 0)
                body.Children.Add(Text("No heroes yet. Create one on the character screen after you press Play.", 14, Muted));
            foreach (var account in accounts)
            {
                var count = account.Heroes.Length == 1 ? "1 hero" : $"{account.Heroes.Length} heroes";
                body.Children.Add(GridOf("*,Auto", Stack(2, Text(account.Name, 17, Bright, true),
                        Text($"{count}  ·  {(account.HasPassword ? "Password set" : "No password")}", 13, Muted)),
                    Row(6, Button("Rename", () => AccountForm("rename", account)),
                        Button("Password", () => AccountForm("password", account)),
                        Button("Delete", () => AccountForm("delete", account)))));
                foreach (var hero in account.Heroes)
                {
                    var tags = string.Join("  ·  ", new[] { $"Level {hero.Level}", PlayRun.ClassLabel(hero.Class),
                        hero.Hardcore ? "Hardcore" : "", hero.Seasonal ? "Seasonal" : "" }.Where(t => t != ""));
                    var played = hero.LastPlayed is { } time ? $"Last played {time.ToLocalTime():g}" : "Not played yet";
                    var row = Panel(GridOf("*,Auto", Stack(3, Text(hero.Name, 15, hero.Hardcore ? Warning : Bright, true),
                        Text(tags, 13, Muted)), Text(played, 13, Muted)));
                    row.Padding = new Thickness(16, 8);
                    body.Children.Add(row);
                }
            }
            body.Children.Add(Text("Friends who join your games sign in on the game's login page with their account name and password. " +
                "Playing alone, an empty or new name uses the first account.", 13, Muted));
            Footer(Row(6, Button("Backups", () => Navigate(Section.Backups)), Button("Refresh", () => Navigate(Section.Accounts))),
                Button("New account", () => AccountForm("create", null), true));
        });
    }

    // One form for each account change: create, rename, password and delete.
    void AccountForm(string action, PlayRun.Account? account)
    {
        body.Children.Clear();
        message.Text = "";
        scroll.Offset = default;
        var who = account?.Name ?? "";
        var (title, description) = action switch
        {
            "create" => ("New account", "Each friend who plays with you needs an account. Choose a password so only they can use it."),
            "rename" => ($"Rename {who}", "The heroes stay with the account."),
            "password" => ($"Password for {who}", "Leave both boxes empty to remove the password."),
            _ => ($"Delete {who}", account!.Heroes.Length == 0 ? "This account has no heroes."
                : $"This also deletes its {(account.Heroes.Length == 1 ? "hero" : $"{account.Heroes.Length} heroes")}: " +
                  string.Join(", ", account.Heroes.Select(h => h.Name)) + ". Make a backup first if you may want them back.")
        };
        Heading("Accounts", title, description);
        TextBox? name = null, secret = null, again = null;
        TextBox Field(string label, string text, bool hidden)
        {
            var box = new TextBox { Text = text, PlaceholderText = label, MinHeight = 40, MaxLength = hidden ? 128 : 32 };
            if (hidden) box.PasswordChar = '•';
            Avalonia.Automation.AutomationProperties.SetName(box, label);
            body.Children.Add(Stack(7, Text(label, 14, Bright, true), box));
            return box;
        }
        if (action is "create" or "rename") name = Field("Account name", action == "rename" ? who : "", false);
        if (action is "create" or "password")
        {
            secret = Field(action == "create" ? "Password (optional)" : "New password", "", true);
            again = Field("Repeat the password", "", true);
        }
        Footer(Button("Cancel", () => Navigate(Section.Accounts)), Button(action switch
        {
            "create" => "Create account", "rename" => "Save name", "password" => "Save password", _ => "Delete account"
        }, () =>
        {
            var password = secret?.Text ?? "";
            if (secret != null && password != (again?.Text ?? ""))
            {
                message.Text = "The passwords do not match.";
                return;
            }
            var target = action == "create" ? (name?.Text ?? "").Trim() : who;
            var newName = action == "rename" ? (name?.Text ?? "").Trim() : null;
            Run(Operation.AccountChange, "Saving the account…", async token =>
            {
                setup.CheckExecutable(plan);
                await Processes.Account(plan.Installed, setup.Instance, action, target, token, newName,
                    secret != null ? password : null);
            }, () => Navigate(Section.Accounts));
        }, true));
    }
}
