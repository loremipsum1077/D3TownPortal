using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using static TownPortal.Design;

namespace TownPortal;

// Seasons, events and server rules: the settings that `d3sanctuary settings`
// saves per workspace and that Play uses the next time it starts the game server.
// Both pages read the same list and show only their own groups.
public sealed partial class MainWindow
{
    sealed record SettingsView(Section Section, string Title, string Intro, string Noun,
        (string Id, string Title, string Note)[] Groups);

    static readonly SettingsView EventsView = new(Section.Events, "Seasons & events",
        "Turn on a season, the Darkening of Tristram or community event buffs. Changes apply the next time you press Play.",
        "seasons and events",
        [
            ("season", "Season", "Which season the world is in. Seasonal heroes are not available yet."),
            ("event", "Events", "The community event switch turns on the buffs below."),
            ("buff", "Community event buffs", "Bonuses that Blizzard ran as weekend and patch events."),
            ("theme", "Season themes", "Each season's special rule. Dark alchemy and nesting portals were on in the last patch.")
        ]);

    static readonly SettingsView RulesView = new(Section.Rules, "Server rules",
        "Change how fast heroes level, how much loot drops and how many followers come along. " +
        "Changes apply the next time you press Play, for everyone in the game.",
        "server rules",
        [
            ("rules", "Rates", "100% is the game's own rate. Rates stack with the community event buffs."),
            ("followers", "Followers", "Only when you play alone, as in the original game.")
        ]);

    void EventsPage() => SettingsPage(EventsView);

    void RulesPage() => SettingsPage(RulesView);

    void SettingsPage(SettingsView view)
    {
        Heading("Local play", view.Title, view.Intro);
        PlayRun.Setting[] settings = [];
        Run(Operation.Settings, $"Reading {view.Noun}…", async token =>
        {
            setup.CheckExecutable(plan);
            settings = await Processes.Settings(plan.Installed, setup.Instance, token);
        }, () => DrawSettings(view, settings));
    }

    void DrawSettings(SettingsView view, PlayRun.Setting[] settings)
    {
        var chosen = settings.ToDictionary(s => s.Id, s => s.Value);
        var shown = settings.Where(s => view.Groups.Any(g => g.Id == s.Group)).ToArray();
        if (shown.Length == 0)
            body.Children.Add(Panel(Text("This server build has none of these settings. Update D3Sanctuary to use them.",
                14, Muted)));
        foreach (var (id, title, note) in view.Groups)
        {
            var members = shown.Where(s => s.Group == id).ToArray();
            if (members.Length == 0) continue;
            body.Children.Add(Stack(3, Text(title, 17, Bright, true), Text(note, 13, Muted)));
            foreach (var setting in members)
            {
                Control input;
                if (setting.Kind == "toggle")
                {
                    var toggle = new ToggleSwitch { IsChecked = setting.Value != 0, OnContent = "On", OffContent = "Off" };
                    toggle.IsCheckedChanged += (_, _) => chosen[setting.Id] = toggle.IsChecked == true ? 1 : 0;
                    input = toggle;
                }
                else
                {
                    var number = new NumericUpDown { Value = setting.Value, Minimum = setting.Low, Maximum = setting.High,
                        Increment = setting.Kind == "percent" ? 25 : 1, FormatString = "0", MinWidth = 140 };
                    number.ValueChanged += (_, _) => chosen[setting.Id] = (int)Math.Clamp(number.Value ?? setting.Default,
                        setting.Low, setting.High);
                    input = number;
                }
                Avalonia.Automation.AutomationProperties.SetName(input, setting.Label);
                var row = Panel(GridOf("*,Auto", Stack(2, Text(setting.Label, 15, Bright),
                    Text(setting.Value == setting.Default ? "Default" : $"Default {setting.Default}", 12, Muted)), input));
                row.Padding = new Thickness(16, 8);
                body.Children.Add(row);
            }
        }
        // Reset only touches this page's settings; the other page keeps its choices.
        Footer(Row(6, Button("Reset all", () => SaveSettings(view, shown.Where(s => s.Value != s.Default)
                .Select(s => $"{s.Id}={s.Default}").ToArray())),
                Button("Refresh", () => Navigate(view.Section))),
            Button("Save", () => SaveSettings(view, shown.Where(s => chosen[s.Id] != s.Value)
                .Select(s => $"{s.Id}={chosen[s.Id]}").ToArray()), true));
    }

    void SaveSettings(SettingsView view, string[] changes)
    {
        PlayRun.Setting[] saved = [];
        Run(Operation.Settings, $"Saving {view.Noun}…", async token =>
        {
            setup.CheckExecutable(plan);
            saved = await Processes.Settings(plan.Installed, setup.Instance, token, changes, false);
        }, () =>
        {
            body.Children.Clear();
            Heading("Local play", view.Title, view.Intro);
            DrawSettings(view, saved);
            message.Text = child != null && playing ? "Saved. Stop and start Play again to use them." : "Saved.";
        });
    }
}
