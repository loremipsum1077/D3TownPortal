using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Layout;
using Avalonia.Threading;
using Avalonia.VisualTree;
using System.Diagnostics;
using static TownPortal.Design;

namespace TownPortal;

public sealed partial class MainWindow
{
    readonly Grid frame;
    readonly Grid main = new();
    bool compactSettings;

    // Keep zoom, reset and Done reachable even at 200% on the smallest window.
    void FitSettings()
    {
        var compact = settingsHost.IsVisible &&
            (display.Bounds.Width * 100 < 840 * preferences.Zoom || display.Bounds.Height * 100 < 510 * preferences.Zoom);
        if (compact == compactSettings) return;
        compactSettings = compact;
        frame.Children[0].IsVisible = !compact;
        frame.ColumnDefinitions[0].Width = new GridLength(compact ? 0 : 232);
        settingsHost.Padding = new Thickness(compact ? 12 : 32, compact ? 12 : 28);
        display.Minimum(compact ? 410 : 840, compact ? 270 : 510);
        display.Offset = default;
    }

    readonly Border settingsHost = new() { IsVisible = false, Padding = new Thickness(32, 28) };
    readonly ZoomView display = new(840, 510);
    Preferences preferences;
    Control? previousFocus;
    TextBlock? settingsStatus;
    Action? refreshOptions;

    void SaveSize()
    {
        if (!preferences.RememberSize || WindowState == WindowState.Minimized) return;
        var next = WindowState == WindowState.Maximized ? preferences with { Maximized = true } :
            preferences with { Width = (int)Math.Max(MinWidth, Width), Height = (int)Math.Max(MinHeight, Height), Maximized = false };
        try { setup.SavePreferences(next); }
        catch (Exception e) { setup.Log.Fail(Operation.WorkspaceSettings, e); }
    }

    void ApplyPreferences(Preferences next)
    {
        try
        {
            if (!preferences.MinimizeToTray && next.MinimizeToTray) ConfigureTray(true);
            setup.SavePreferences(next);
            if (preferences.MinimizeToTray && !next.MinimizeToTray) ConfigureTray(false);
            if (next.HighContrast != preferences.HighContrast) Contrast(next.HighContrast);
            if (next.Zoom != preferences.Zoom)
            {
                display.Apply(next.Zoom);
                logWindow?.SetZoom(next.Zoom);
            }
            preferences = next;
            FitSettings();
            if (settingsStatus != null) settingsStatus.Text = "Saved for all workspaces";
        }
        catch (Exception e)
        {
            setup.Log.Fail(Operation.WorkspaceSettings, e);
            if (next.MinimizeToTray != preferences.MinimizeToTray)
            {
                if (!preferences.MinimizeToTray) ConfigureTray(false);
                (settingsStatus ?? message).Text = "Couldn’t update tray settings. Check desktop access and try again.";
            }
            else (settingsStatus ?? message).Text = "Couldn’t save preferences. Check folder permissions and free space.";
        }
        refreshOptions?.Invoke();
    }

    void ZoomBy(int delta)
    {
        int i = Array.IndexOf(Preferences.Sizes, preferences.Zoom);
        ApplyPreferences(preferences with { Zoom = Preferences.Sizes[Math.Clamp(i + delta, 0, Preferences.Sizes.Length - 1)] });
    }

    void RegisterShortcuts()
    {
        AddHandler(KeyDownEvent, (_, e) =>
        {
            if (prompting)
            {
                if (e.Key == Key.Escape) { dismissPrompt?.Invoke(); e.Handled = true; }
                return;
            }
            if (e.KeyModifiers == (KeyModifiers.Control | KeyModifiers.Shift) && e.Key == Key.OemPlus) ZoomBy(1);
            else if (e.KeyModifiers == KeyModifiers.Control)
            {
                switch (e.Key)
                {
                    case Key.OemComma when busy == null: OpenSettings(); break;
                    case Key.OemPlus or Key.Add: ZoomBy(1); break;
                    case Key.OemMinus or Key.Subtract: ZoomBy(-1); break;
                    case Key.D0 or Key.NumPad0: ApplyPreferences(preferences with { Zoom = 100 }); break;
                    default: return;
                }
            }
            else if (e.KeyModifiers == KeyModifiers.None && e.Key == Key.F1) OpenLogs();
            else if (e.KeyModifiers == KeyModifiers.None && e.Key == Key.Escape && settingsHost.IsVisible)
            {
                if (settingsHost.GetVisualDescendants().OfType<ComboBox>().Any(c => c.IsDropDownOpen)) return;
                HideSettings();
            }
            else if (e.Key == Key.F6 && e.KeyModifiers is KeyModifiers.None or KeyModifiers.Shift)
            {
                Control[] groups = [selector, rail, sidebarBottom, settingsHost, body, footer];
                var focused = FocusManager?.GetFocusedElement() as Control;
                int index = Array.FindIndex(groups, g => focused != null && g.IsVisualAncestorOf(focused));
                for (int step = 1; step <= groups.Length; step++)
                {
                    int offset = e.KeyModifiers == KeyModifiers.Shift ? -step : step;
                    var group = groups[(index + offset + groups.Length * 2) % groups.Length];
                    if (group.GetVisualDescendants().OfType<Control>().FirstOrDefault(c =>
                        c.Focusable && c.IsTabStop && c.IsEffectivelyVisible && c.IsEffectivelyEnabled) is { } target &&
                        target.Focus(NavigationMethod.Tab)) break;
                }
            }
            else return;
            e.Handled = true;
        }, RoutingStrategies.Tunnel);
    }

    void HideSettings(bool restoreFocus = true)
    {
        if (!settingsHost.IsVisible || updating != null) return;
        settingsHost.IsVisible = false;
        FitSettings();
        settingsHost.Child = null;
        updateCheck = null;
        settingsStatus = null;
        refreshOptions = null;
        main.IsVisible = true;
        if (restoreFocus) previousFocus?.Focus(NavigationMethod.Tab);
        previousFocus = null;
    }

    void OpenSettings()
    {
        if (settingsHost.IsVisible || busy != null) return;
        previousFocus = FocusManager?.GetFocusedElement() as Control;
        var title = Text("Settings", 26, Bright, true);
        AutomationProperties.SetHeadingLevel(title, 1);
        settingsStatus = Text("Changes save automatically", 13, Muted);
        AutomationProperties.SetLiveSetting(settingsStatus, AutomationLiveSetting.Polite);
        var zoom = Text("", 17, Bright, true);
        AutomationProperties.SetLiveSetting(zoom, AutomationLiveSetting.Polite);
        var smaller = Button("−", () => ZoomBy(-1));
        var larger = Button("+", () => ZoomBy(1));
        AutomationProperties.SetName(smaller, "Zoom out");
        AutomationProperties.SetName(larger, "Zoom in");
        zoom.Width = 55;
        zoom.TextAlignment = Avalonia.Media.TextAlignment.Center;
        var contrast = new CheckBox { Content = "High contrast", Foreground = Ink(Bright) };
        var motion = new CheckBox { Content = "Reduce motion", Foreground = Ink(Bright) };
        var minimize = new CheckBox { Content = "Minimize to system tray", Foreground = Ink(Bright) };
        var remember = new CheckBox { Content = "Remember window size", Foreground = Ink(Bright) };
        var start = new ComboBox { Width = 196, ItemsSource = new[] {
            "Home", "Data Sources", "Data Packs", "Data Coverage", "Backups", "Diagnostics" } };
        AutomationProperties.SetName(start, "Startup page after setup");
        bool syncing = false;
        refreshOptions = () =>
        {
            syncing = true;
            zoom.Text = $"{preferences.Zoom}%";
            smaller.IsEnabled = preferences.Zoom > Preferences.Sizes[0];
            larger.IsEnabled = preferences.Zoom < Preferences.Sizes[^1];
            contrast.IsChecked = preferences.HighContrast;
            motion.IsChecked = preferences.ReduceMotion;
            minimize.IsChecked = preferences.MinimizeToTray;
            remember.IsChecked = preferences.RememberSize;
            start.SelectedIndex = (int)preferences.Start;
            syncing = false;
        };
        refreshOptions();
        contrast.IsCheckedChanged += (_, _) => { if (!syncing) ApplyPreferences(preferences with { HighContrast = contrast.IsChecked == true }); };
        motion.IsCheckedChanged += (_, _) => { if (!syncing) ApplyPreferences(preferences with { ReduceMotion = motion.IsChecked == true }); };
        minimize.IsCheckedChanged += (_, _) => { if (!syncing) ApplyPreferences(preferences with { MinimizeToTray = minimize.IsChecked == true }); };
        remember.IsCheckedChanged += (_, _) => { if (!syncing) ApplyPreferences(preferences with { RememberSize = remember.IsChecked == true }); };
        start.SelectionChanged += (_, _) =>
        {
            if (!syncing && start.SelectedIndex >= 0) ApplyPreferences(preferences with { Start = (StartPage)start.SelectedIndex });
        };
        var resetZoom = Button("Reset", () => ApplyPreferences(preferences with { Zoom = 100 }));
        AutomationProperties.SetName(resetZoom, "Reset zoom to 100 percent");
        var content = Stack(12, title,
            Panel(Stack(8, Text("Display & accessibility", 17, Bright, true),
                GridOf("*,Auto", Text("Interface size"), Row(6, smaller, zoom, larger, resetZoom)),
                contrast, motion, Text("Use a steady progress bar while TownPortal works.", 13, Muted))),
            Panel(Stack(8, Text("Startup", 17, Bright, true),
                GridOf("*,Auto", Text("Open after setup"), start), remember,
                Text("Unfinished setup always resumes where you left off.", 13, Muted))),
            Panel(Stack(8, Text("Windows desktop", 17, Bright, true), minimize,
                Text("Click the tray icon or open TownPortal again to return. Closing the window exits the app.", 13, Muted),
                Button("Create desktop shortcut", CreateShortcut))),
            UpdatePanel(),
            Panel(Stack(7, Text("Keyboard shortcuts", 17, Bright, true),
                Shortcut("Settings  /  Return", "Ctrl + ,   /   Esc"),
                Shortcut("Zoom in  /  out  /  reset", "Ctrl + plus  /  minus  /  0"),
                Shortcut("Next  /  previous area", "F6  /  Shift + F6"),
                Shortcut("Next  /  previous control", "Tab  /  Shift + Tab"),
                Shortcut("Logs & support", "F1"))),
            Panel(Stack(8, Text("Local storage", 17, Bright, true), Text(setup.Home, 13, Muted),
                Button("Open settings folder", () =>
                {
                    try { Process.Start(new ProcessStartInfo(setup.Home) { UseShellExecute = true }); }
                    catch (Exception e) { if (settingsStatus != null) settingsStatus.Text = e.Message; }
                }),
                Text("Advanced mode is controlled separately for each workspace in the sidebar.", 13, Muted))),
            Button("Reset app preferences", () => ApplyPreferences(new())));
        content.Margin = new Thickness(0, 0, 10, 0);
        var grid = new Grid { RowDefinitions = new RowDefinitions("*,Auto") };
        var done = Button("Done", () => HideSettings(), true);
        var actions = GridOf("*,Auto", settingsStatus, done);
        actions.Margin = new Thickness(0, 12, 0, 0);
        Grid.SetRow(actions, 1);
        grid.Children.Add(new ScrollViewer { Content = content });
        grid.Children.Add(actions);
        main.IsVisible = false;
        settingsHost.Child = grid;
        settingsHost.IsVisible = true;
        FitSettings();
        Dispatcher.UIThread.Post(() => { if (larger.IsEffectivelyVisible) (larger.IsEnabled ? larger : smaller).Focus(NavigationMethod.Tab); });

        static Control Shortcut(string label, string key) => GridOf("*,Auto", Text(label, 14, Muted), Text(key, 14));
    }
}
