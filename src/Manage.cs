using Avalonia;
using Avalonia.Controls;
using static TownPortal.Design;

namespace TownPortal;

public sealed partial class MainWindow
{
    void ManageInstallation(Plan draft)
    {
        body.Children.Clear();
        message.Text = "";
        Heading("Local workspace", "Setup", "Review or repair your installation. Your optional data choices are kept.");
        body.Children.Add(Panel(Stack(6, Text($"D3Sanctuary {plan.Version}", 16, Ivory, true), Text(plan.Installed, 14, Muted))));
        if (child != null)
        {
            body.Children.Add(Text("Stop the synthetic instance before changing the server.", 15, Amber));
            Footer(new Border(), Button("Developer tools", () => Navigate(Section.Developer), true));
            return;
        }
        if (draft.Mode == Route.Developer && !plan.Advanced)
        {
            body.Children.Add(Text("To rebuild this installation, turn on Advanced mode. You can also use the included server.", 14, Muted));
        }
        var choices = Row(6);
        foreach (var mode in Enum.GetValues<Route>())
        {
            if (mode == Route.Developer && !plan.Advanced) continue;
            choices.Children.Add(Button(mode.ToString(), () =>
            {
                draft.Mode = mode;
                ManageInstallation(draft);
            }, draft.Mode == mode));
        }
        body.Children.Add(choices);
        switch (draft.Mode)
        {
            case Route.Express:
                body.Children.Add(Text("Install the bundled development build in your user folder.", 14, Muted));
                body.Children.Add(Text(setup.DefaultFolder, 14, Gold));
                break;
            case Route.Custom:
                Field("Dedicated installation folder", draft.Folder, v => draft.Folder = v);
                break;
            case Route.Existing:
                Field("Trusted D3Sanctuary executable", draft.Existing, v => draft.Existing = v, true);
                body.Children.Add(Text("Applying this selection runs the chosen executable in place.", 14, Muted));
                break;
            case Route.Developer when plan.Advanced:
                Field("Trusted D3Sanctuary source folder", draft.Source, v => draft.Source = v);
                body.Children.Add(Text("This runs CMake and builds the selected source locally.", 14, Muted));
                break;
        }
        var apply = Button(draft.Mode switch
        {
            Route.Existing => "Use this server", Route.Developer => "Build and configure", _ => "Install or repair"
        }, () =>
        {
            var reporter = new Progress<string>(status => { if (busy != null) message.Text = status; });
            Run("Checking installation…", token => Task.Run(() =>
                setup.Prepare(draft, reporter, token, checkSources: false), token), () =>
            {
                plan = draft;
                Navigate(Section.Home);
            });
        }, true);
        apply.IsEnabled = draft.Mode != Route.Developer || plan.Advanced;
        Footer(Button("Cancel", () => Navigate(Section.Home)), apply);
    }

    void SaveSource(Plan draft, bool packs = false)
    {
        var reporter = new Progress<string>(status => { if (busy != null) message.Text = status; });
        Run("Preparing your selection…", token => Task.Run(() =>
        {
            if (!consoleTab && !packs) Sources.CheckPc(draft.Pc);
            new Preparation(setup.Home).Run(draft, reporter, token, consoleTab && !packs, packs);
            token.ThrowIfCancellationRequested();
            setup.Save(draft);
        }, token), () =>
        {
            plan = draft;
            Navigate(Section.Home);
        });
    }

    void EditSources(Plan draft)
    {
        body.Children.Clear();
        message.Text = "";
        Heading("Optional data", "Data Sources", "Saving prepares your selection automatically. Original files stay in place.");
        body.Children.Add(Row(8, Button("PC client", () => Navigate(Section.Sources), !consoleTab),
            Button("Console data", () => Navigate(Section.Sources, true), consoleTab)));
        if (!consoleTab)
        {
            Field("Diablo III installation", draft.Pc, value => draft.Pc = value);
            body.Children.Add(Text("Choose the folder containing .build.info and Data. The current Windows check supports 2.8.0.99920.", 14, Muted));
            body.Children.Add(Row(8, Button("Detect installation", () =>
            {
                var path = Sources.FindPc();
                if (path == "") { message.Text = "No installation found in the default folders. Choose Browse."; return; }
                draft.Pc = path;
                EditSources(draft);
            }), Button("Clear selection", () => { draft.Pc = ""; EditSources(draft); })));
        }
        else
        {
            var choices = Row(8, Button("Choose folder…", () => ChooseGame(draft, false), true));
            foreach (var platform in new[] { "None", "Switch", "PS4", "Loose" })
                choices.Children.Add(Button(platform, () =>
                {
                    if (draft.Platform != platform) { draft.Base = ""; draft.Update = ""; draft.ConsoleIndex = ""; }
                    draft.Platform = platform;
                    EditSources(draft);
                }, draft.Platform == platform));
            body.Children.Add(choices);
            if (draft.Platform != "None")
            {
                Field(draft.Platform == "PS4" ? "Unpacked PS4 game or parent folder" : draft.Platform == "Loose" ? "Loose game data folder" : "Unpacked Switch game or romfs folder",
                    draft.Base, value => draft.Base = value, picked: path =>
                    {
                        draft.ConsoleIndex = "";
                        if (draft.Platform == "PS4") draft.Update = Sources.SuggestUpdate(path);
                        EditSources(draft);
                    });
                if (draft.Platform == "PS4")
                    Field("Separate update folder  ·  leave blank if merged", draft.Update, value => draft.Update = value);
            }
            Field(draft.Platform == "None" ? "Reference index  ·  optional" : "Matching console index  ·  optional",
                draft.ConsoleIndex, value => draft.ConsoleIndex = value, index: true);
            body.Children.Add(Text(draft.Platform == "None"
                ? "Choose a 2.7.7 coretoc.dat to measure pack coverage without console archives. Clear the field to remove the reference."
                : draft.Platform == "Loose" ? "Choose a loose, pack, metadata or definitions folder from either platform. A matching index is optional."
                : "Unpack your 2.7.7 game before setup. No keys are needed here. We look for the index automatically and build a searchable file list even if it’s missing.", 14, Muted));
        }
        Footer(Button("Cancel", () => Navigate(Section.Home)), Button("Save source", () =>
            SaveSource(draft), true));
    }
}
