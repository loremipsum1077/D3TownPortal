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
    string playState = "";
    string? playError;
    readonly List<string> playLines = [];
    TextBlock? playStatus, playEvents;
    string? logRun, logFile;
    PlayRun.Mode playMode;
    string playAddress = "";

    // The Switch romfs folder below the saved game data folder.
    static string GameData(Plan plan)
    {
        if (plan.Base == "") return "";
        return new[] { plan.Base, Path.Combine(plan.Base, "romfs"), Path.Combine(plan.Base, "game", "romfs") }
            .FirstOrDefault(dir => File.Exists(Path.Combine(dir, "CPKs", "Common.cpk"))) ?? plan.Base;
    }

    void PlayPage()
    {
        Heading("Local play", "Play", "Starts the login server, game server and gateway, then the game. Everything stays on this PC.");
        var saved = PlayRun.ReadConfig(setup.Instance);
        var checkout = saved?.Checkout is { Length: > 0 } c ? c : plan.Mode == Route.Developer ? plan.Source : "";
        var decomp = saved?.Decomp ?? "";
        var running = child != null;
        if (running && !playing)
        {
            body.Children.Add(Text("The synthetic instance is running. Stop it in Developer tools before you play.", 14, Amber));
            Footer(new Border(), Button("Developer tools", () => Navigate(Section.Developer)));
            return;
        }
        var state = running ? playState : playError ?? (playLines.Count > 0 ? "Stopped." : "Ready when you are.");
        playStatus = Text(state, 16, running ? playReady ? Gold : Ivory : playError != null ? Amber : Ivory, true);
        body.Children.Add(Panel(Stack(6, playStatus,
            Text(running ? "Closing the game stops everything. Stop waits for the game server to save." :
                "The first start makes the message tables from your own client and game server, which takes a few minutes.", 13, Muted))));

        var client = plan.Pc == "" ? "" : PlayRun.ClientExe(plan.Pc);
        var data = plan.Platform == "Switch" ? GameData(plan) : "";
        body.Children.Add(Text("Game files", 17, Ivory, true));
        void Fixed(string label, string value, string missing)
        {
            var row = Panel(GridOf("*,Auto", Stack(3, Text(label, 15, Ivory, true),
                Text(value != "" ? value : missing, 13, value != "" ? Muted : Amber)),
                Button("Change", () => Navigate(Section.Sources, label != "PC client"))));
            row.Padding = new Thickness(16, 8);
            body.Children.Add(row);
        }
        Fixed("PC client", client, "Choose the Windows 2.8.0.99920 client in Data Sources.");
        Fixed("Switch game data", data, plan.Platform is "None" or "Switch"
            ? "Choose the unpacked Switch 2.7.7 game in Data Sources."
            : "Play needs the Switch 2.7.7 game data. Choose it in Data Sources.");

        body.Children.Add(Text("Server files", 17, Ivory, true));
        TextBox Folder(string label, string value, string hint, Action<string> set)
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
            body.Children.Add(Stack(7, Text(label, 14, Ivory, true), GridOf("*,10,Auto", input, new Border(), browse)));
            return input;
        }
        Folder("D3Sanctuary folder", checkout, "An unpacked D3Sanctuary release, or your own checkout", v => checkout = v);
        Folder("NSDiablo3Decomp checkout", decomp, playMode == PlayRun.Mode.Join ? "Not needed to join a friend" : "The checkout the game server was built from", v => decomp = v);

        if (!running && playMode != PlayRun.Mode.Join)
            body.Children.Add(Stack(7, Button("Build game server", () =>
            {
                try
                {
                    var arguments = PlayRun.BuildArguments(checkout, decomp);
                    if (!File.Exists(PlayRun.BuildScript(checkout)))
                        throw new InvalidDataException("That D3Sanctuary folder has no Build-GameServer.cmd. Choose an unpacked release.");
                    Process.Start(new ProcessStartInfo("cmd.exe", arguments) { UseShellExecute = true, WorkingDirectory = checkout })?.Dispose();
                    message.Text = "Building in its own window. Choose Play when it says Done.";
                }
                catch (Exception ex) { message.Text = ex.Message; }
            }), Text("Needed once, and again after the D3Sanctuary folder is updated. It uses your own files and takes a few minutes.", 13, Muted)));

        PlayersSection(running);

        if (playLines.Count > 0)
        {
            body.Children.Add(Text("Progress", 17, Ivory, true));
            playEvents = Text(string.Join(Environment.NewLine, playLines.TakeLast(14)), 13, Muted);
            playEvents.FontFamily = new FontFamily("Cascadia Mono, Consolas, monospace");
            body.Children.Add(Panel(playEvents));
        }
        else playEvents = null;

        var action = running
            ? Button("Stop", () => Run(Operation.PlayStop, "Stopping. Waiting for the game server to save…",
                token => Processes.StopPlay(plan.Installed, setup.Instance, token), () => Navigate(Section.Play)), true)
            : Button("Play", () => Run(Operation.Play, "Starting Sanctuary…", async token =>
            {
                if (client == "" || !File.Exists(client)) throw new InvalidDataException("Choose the PC client in Data Sources first.");
                // Joining a friend runs only the client; the friend's PC runs the game.
                if (data == "" && playMode != PlayRun.Mode.Join)
                    throw new InvalidDataException("Choose the Switch game data in Data Sources first.");
                var args = PlayRun.PlayArgs(setup.Instance, playMode, playAddress);
                await setup.Verify(plan, token);
                PlayRun.WriteConfig(setup.Instance, new(checkout, client, data, decomp), playMode == PlayRun.Mode.Join);
                StartPlay(args);
            }, () => Navigate(Section.Play)), true);
        Footer(Button("Open logs", () => Navigate(Section.Logs)), action);
    }

    // Alone, hosting friends on a private network, or joining a friend's game.
    void PlayersSection(bool running)
    {
        body.Children.Add(Text("Players", 17, Ivory, true));
        var modes = new[] { "Just me", "Host: friends join this PC", "Join a friend's game" };
        var picker = new ComboBox { ItemsSource = modes, SelectedIndex = (int)playMode, MinWidth = 260, IsEnabled = !running };
        Avalonia.Automation.AutomationProperties.SetName(picker, "Players");
        picker.SelectionChanged += (_, _) =>
        {
            if (picker.SelectedIndex < 0 || (int)playMode == picker.SelectedIndex) return;
            playMode = (PlayRun.Mode)picker.SelectedIndex;
            playAddress = "";
            Navigate(Section.Play);
        };
        body.Children.Add(picker);
        if (playMode == PlayRun.Mode.Host)
        {
            var addresses = PlayRun.LocalAddresses();
            if (addresses.Length == 0)
            {
                body.Children.Add(Text("This PC has no private network address. Connect to your home network, or to a private " +
                    "network such as Tailscale, ZeroTier or WireGuard, then come back.", 13, Amber));
                return;
            }
            if (!addresses.Any(a => a.Address == playAddress)) playAddress = addresses[0].Address;
            var choice = new ComboBox { ItemsSource = addresses.Select(a => $"{a.Address}  ·  {a.Adapter}").ToArray(),
                SelectedIndex = Array.FindIndex(addresses, a => a.Address == playAddress), MinWidth = 260, IsEnabled = !running };
            Avalonia.Automation.AutomationProperties.SetName(choice, "Address friends join at");
            choice.SelectionChanged += (_, _) => { if (choice.SelectedIndex >= 0) playAddress = addresses[choice.SelectedIndex].Address; };
            body.Children.Add(Stack(7, Text("Address friends join at", 14, Ivory, true), choice));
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
            body.Children.Add(Stack(7, Text("Host address", 14, Ivory, true), input));
            body.Children.Add(Text("Ask the host for the address TownPortal shows them. Sign in on the game's login page with " +
                "the account and password the host made for you. Only the game client runs on this PC.", 13, Muted));
        }
    }

    void StartPlay(string[] args)
    {
        var process = Processes.Start(plan.Installed, args);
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
            : ok ? null : PlayRun.Explain(last.Code!, last.Service);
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
                body.Children.Add(GridOf("*,Auto", Stack(2, Text(account.Name, 17, Ivory, true),
                        Text($"{count}  ·  {(account.HasPassword ? "Password set" : "No password")}", 13, Muted)),
                    Row(6, Button("Rename", () => AccountForm("rename", account)),
                        Button("Password", () => AccountForm("password", account)),
                        Button("Delete", () => AccountForm("delete", account)))));
                foreach (var hero in account.Heroes)
                {
                    var tags = string.Join("  ·  ", new[] { $"Level {hero.Level}", PlayRun.ClassLabel(hero.Class),
                        hero.Hardcore ? "Hardcore" : "", hero.Seasonal ? "Seasonal" : "" }.Where(t => t != ""));
                    var played = hero.LastPlayed is { } time ? $"Last played {time.ToLocalTime():g}" : "Not played yet";
                    var row = Panel(GridOf("*,Auto", Stack(3, Text(hero.Name, 15, hero.Hardcore ? Amber : Ivory, true),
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
            body.Children.Add(Stack(7, Text(label, 14, Ivory, true), box));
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
