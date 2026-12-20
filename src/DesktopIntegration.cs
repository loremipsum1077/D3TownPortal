using Avalonia.Controls;
using Avalonia.Threading;
using System.Runtime.InteropServices;
using System.Runtime.Versioning;

namespace TownPortal;

[SupportedOSPlatform("windows")]
public static class DesktopShortcut
{
    public static bool Create(string desktop, string executable)
    {
        if (!Path.IsPathFullyQualified(desktop) || !Directory.Exists(desktop) ||
            !Path.IsPathFullyQualified(executable) || !File.Exists(executable) ||
            !Path.GetExtension(executable).Equals(".exe", StringComparison.OrdinalIgnoreCase))
            throw new InvalidDataException("Windows couldn’t find the desktop or TownPortal executable.");

        var destination = Path.Combine(desktop, "D3TownPortal.lnk");
        if (File.Exists(destination)) return false;
        var staging = Path.Combine(desktop, $".TownPortal-{Guid.NewGuid():N}.lnk");
        var shellType = Type.GetTypeFromProgID("WScript.Shell", throwOnError: true)!;
        object shell = Activator.CreateInstance(shellType)!;
        try
        {
            object shortcut = ((dynamic)shell).CreateShortcut(staging);
            try
            {
                dynamic link = shortcut;
                link.TargetPath = executable;
                link.WorkingDirectory = Path.GetDirectoryName(executable);
                link.Description = "Open D3 TownPortal";
                link.Save();
            }
            finally { Marshal.FinalReleaseComObject(shortcut); }
            File.Move(staging, destination);
            return true;
        }
        finally
        {
            Marshal.FinalReleaseComObject(shell);
            File.Delete(staging);
        }
    }
}

public sealed partial class MainWindow
{
    TrayIcon? tray;
    WindowState restoreState = WindowState.Normal;
    bool finished;

    void CreateShortcut()
    {
        if (settingsStatus == null || !OperatingSystem.IsWindows()) return;
        try
        {
            var desktop = Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory);
            settingsStatus.Text = DesktopShortcut.Create(desktop, Environment.ProcessPath ?? "")
                ? "Created D3TownPortal on your desktop."
                : "D3TownPortal already exists on your desktop. Remove the old shortcut first if you moved the app.";
        }
        catch (Exception ex)
        {
            setup.Log.Fail(Operation.WorkspaceSettings, ex);
            settingsStatus.Text = "Couldn’t create a shortcut. Check desktop access or use Send to Desktop in File Explorer.";
        }
    }

    void ConfigureTray(bool enabled)
    {
        if (!enabled)
        {
            tray?.Dispose();
            tray = null;
            return;
        }
        if (tray != null) return;

        var open = new NativeMenuItem("Open TownPortal");
        var logs = new NativeMenuItem("Logs & support");
        var exit = new NativeMenuItem("Exit TownPortal");
        open.Click += (_, _) => BringForward();
        logs.Click += (_, _) => { BringForward(); if (!closing && !finished) OpenLogs(); };
        exit.Click += (_, _) => Close();
        var icon = new TrayIcon();
        try
        {
            icon.Icon = Icon;
            icon.ToolTipText = "D3 TownPortal";
            icon.Menu = new NativeMenu { Items = { open, logs, new NativeMenuItemSeparator(), exit } };
            icon.Clicked += (_, _) => BringForward();
            icon.IsVisible = true;
            tray = icon;
        }
        catch { icon.Dispose(); throw; }
    }

    void StartDesktop()
    {
        try { ConfigureTray(preferences.MinimizeToTray); }
        catch (Exception ex)
        {
            setup.Log.Fail(Operation.WorkspaceSettings, ex);
            preferences = preferences with { MinimizeToTray = false };
            message.Text = "Tray unavailable. TownPortal will minimize to the taskbar.";
        }
        restoreState = WindowState == WindowState.Maximized ? WindowState.Maximized : WindowState.Normal;
        PropertyChanged += (_, change) =>
        {
            if (change.Property != WindowStateProperty) return;
            if (WindowState != WindowState.Minimized)
                restoreState = WindowState;
            else if (tray != null)
                Dispatcher.UIThread.Post(() =>
                {
                    if (tray != null && !finished && !closing && WindowState == WindowState.Minimized && IsVisible)
                        Hide();
                });
        };
        Closed += (_, _) =>
        {
            finished = true;
            ConfigureTray(false);
        };
    }

    public void BringForward()
    {
        if (closing || finished) return;
        var state = restoreState;
        bool restore = !IsVisible || WindowState == WindowState.Minimized;
        if (!IsVisible) Show();
        if (restore) WindowState = state;
        Activate();
        // A modal data browser must be dismissed before the owner can take focus.
        foreach (var window in OwnedWindows)
            if (window.IsVisible && window != logWindow) window.Activate();
    }
}
