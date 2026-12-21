using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using static TownPortal.Design;

namespace TownPortal;

// Seasons and events: the game's own settings that Blizzard's servers used to
// switch, saved per workspace by `d3sanctuary settings` and used the next time
// Play starts the game server.
public sealed partial class MainWindow
{
    void EventsPage()
    {
        Heading("Local play", "Seasons & events", "Turn on a season, the Darkening of Tristram or community event buffs. " +
            "Changes apply the next time you press Play.");
        PlayRun.Setting[] settings = [];
        Run(Operation.Settings, "Reading seasons and events…", async token =>
        {
            setup.CheckExecutable(plan);
            settings = await Processes.Settings(plan.Installed, setup.Instance, token);
        }, () => DrawSettings(settings));
    }

    void DrawSettings(PlayRun.Setting[] settings)
    {
        var chosen = settings.ToDictionary(s => s.Id, s => s.Value);
        var groups = new (string Id, string Title, string Note)[]
        {
            ("season", "Season", "Which season the world is in. Seasonal heroes are not available yet."),
            ("event", "Events", "The community event switch turns on the buffs below."),
            ("buff", "Community event buffs", "Bonuses that Blizzard ran as weekend and patch events."),
            ("theme", "Season themes", "Each season's special rule. Dark alchemy and nesting portals were on in the last patch.")
        };
        foreach (var (id, title, note) in groups)
        {
            var members = settings.Where(s => s.Group == id).ToArray();
            if (members.Length == 0) continue;
            body.Children.Add(Stack(3, Text(title, 17, Ivory, true), Text(note, 13, Muted)));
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
                var row = Panel(GridOf("*,Auto", Stack(2, Text(setting.Label, 15, Ivory),
                    Text(setting.Value == setting.Default ? "Default" : $"Default {setting.Default}", 12, Muted)), input));
                row.Padding = new Thickness(16, 8);
                body.Children.Add(row);
            }
        }
        Footer(Row(6, Button("Reset all", () => SaveSettings([], true)), Button("Refresh", () => Navigate(Section.Events))),
            Button("Save", () => SaveSettings(settings.Where(s => chosen[s.Id] != s.Value)
                .Select(s => $"{s.Id}={chosen[s.Id]}").ToArray(), false), true));
    }

    void SaveSettings(string[] changes, bool reset)
    {
        PlayRun.Setting[] saved = [];
        Run(Operation.Settings, "Saving seasons and events…", async token =>
        {
            setup.CheckExecutable(plan);
            saved = await Processes.Settings(plan.Installed, setup.Instance, token, changes, reset);
        }, () =>
        {
            body.Children.Clear();
            Heading("Local play", "Seasons & events", "Turn on a season, the Darkening of Tristram or community event buffs. " +
                "Changes apply the next time you press Play.");
            DrawSettings(saved);
            message.Text = child != null && playing ? "Saved. Stop and start Play again to use them." : "Saved.";
        });
    }
}
