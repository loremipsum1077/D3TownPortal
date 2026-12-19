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

    void SaveSource(Plan draft, Action validate)
    {
        Run("Checking your selection…", token => Task.Run(() =>
        {
            validate();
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
        Heading("Optional data", "Data Sources", "Save one source at a time. Your original files stay in place.");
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
            var choices = Row(8);
            foreach (var platform in new[] { "None", "Switch", "PS4" })
                choices.Children.Add(Button(platform, () =>
                {
                    if (draft.Platform != platform) { draft.Base = ""; draft.Update = ""; }
                    draft.Platform = platform;
                    EditSources(draft);
                }, draft.Platform == platform));
            body.Children.Add(choices);
            if (draft.Platform != "None")
            {
                Field(draft.Platform == "PS4" ? "PS4 base or merged folder" : "Switch romfs or parent folder",
                    draft.Base, value => draft.Base = value, picked: path =>
                    {
                        if (draft.Platform == "PS4") { draft.Update = Sources.SuggestUpdate(path); EditSources(draft); }
                    });
                if (draft.Platform == "PS4")
                    Field("Separate update folder  ·  leave blank if merged", draft.Update, value => draft.Update = value);
            }
            body.Children.Add(Text("Choose prepared 2.7.7 folders. Only the archive layout is checked. Select None to disconnect a source.", 14, Muted));
        }
        Footer(Button("Cancel", () => Navigate(Section.Home)), Button("Save source", () =>
            SaveSource(draft, () =>
            {
                if (!consoleTab) Sources.CheckPc(draft.Pc);
                else if (draft.Platform != "None") Sources.CheckConsole(draft);
            }), true));
    }

    void EditPacks(Plan draft)
    {
        body.Children.Clear();
        message.Text = "";
        Heading("Optional data", "Data Packs", "Choose a folder of custom JSON packs. You can inspect the resolved records here. The server does not load them yet.");
        Field("Pack folder", draft.Packs, value => draft.Packs = value);
        body.Children.Add(Button("Clear selection", () => { draft.Packs = ""; EditPacks(draft); }));
        if (plan.Packs != "")
        {
            body.Children.Add(Panel(Stack(7, Text("Saved folder", 15, Ivory, true), Text(plan.Packs, 14, Muted),
                Button("View records", Records))));
        }
        body.Children.Add(Text("Packs load in filename order. Each override must name the previous provider. Clearing the selection leaves your files intact.", 14, Muted));
        Footer(Button("Cancel", () => Navigate(Section.Home)), Button("Save packs", () =>
            SaveSource(draft, () => { if (draft.Packs != "") Catalog.Load(draft.Packs); }), true));
    }
}
