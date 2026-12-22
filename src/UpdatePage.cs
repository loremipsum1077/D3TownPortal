using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Platform.Storage;
using static TownPortal.Design;

namespace TownPortal;

public sealed partial class MainWindow
{
    readonly UpdateChannel? channel = UpdateChannel.Load();
    CancellationTokenSource? updating;
    bool handingOff;
    string? updateNotice;

    internal void UpdateResult(bool success)
    {
        updateNotice = success ? $"TownPortal updated to {AppRelease.Current}." :
            "TownPortal couldn’t finish the update. Your previous version is running.";
        setup.Log.Write(Operation.AppUpdate, success ? Outcome.Passed : Outcome.Failed);
        Opened += (_, _) => message.Text = updateNotice;
    }

    Button? offerUpdate;
    Button? updateCheck;

    async void CheckAtStartup()
    {
        if (!preferences.CheckUpdates || channel == null || string.IsNullOrEmpty(channel.Feed)) return;
        try
        {
            using var stop = new CancellationTokenSource(TimeSpan.FromSeconds(20));
            var release = await Task.Run(() => new UpdateSource(channel).Check(stop.Token));
            if (release == null || finished || !preferences.CheckUpdates) return;
            updateNotice = $"TownPortal {release.Version} is available. Check for updates to review it.";
            offerUpdate = Button("Update available", () =>
            {
                OpenSettings();
                Avalonia.Threading.Dispatcher.UIThread.Post(() => updateCheck?.BringIntoView());
            });
            sidebarBottom.Children.Insert(0, offerUpdate);
        }
        catch (Exception e) { setup.Log.Fail(Operation.AppUpdate, e); }
    }

    Control UpdatePanel()
    {
        var online = !string.IsNullOrEmpty(channel?.Feed);
        var status = Text(updateNotice ?? (online ? "Check for a newer version of the launcher." :
            "No public feed yet. Check the updates folder beside the app or choose a local update folder."), 14, Muted);
        AutomationProperties.SetLiveSetting(status, AutomationLiveSetting.Polite);
        var actions = Stack(7);
        Button check = null!, browse = null!, cancel = null!;
        check = Button("Check for updates", () => Check(online ? null : Path.Combine(AppContext.BaseDirectory, "updates")));
        updateCheck = check;
        browse = Button("Choose update folder…", async () =>
        {
            try
            {
                var folders = await StorageProvider.OpenFolderPickerAsync(new FolderPickerOpenOptions
                    { Title = "Choose the folder containing update.json and D3TownPortal.exe" });
                if (folders.FirstOrDefault()?.TryGetLocalPath() is { } path && settingsHost.IsVisible) Check(path);
            }
            catch { status.Text = "Couldn’t open this folder. Try another location."; }
        });
        void ResetActions()
        {
            actions.Children.Clear();
            actions.Children.Add(check);
            actions.Children.Add(browse);
        }
        ResetActions();

        async void Check(string? folder)
        {
            if (updating != null || channel == null) return;
            var source = new UpdateSource(channel, folder);
            ResetActions();
            await Work(async token =>
            {
                status.Text = "Checking for updates…";
                var release = await Task.Run(() => source.Check(token), token);
                token.ThrowIfCancellationRequested();
                if (release == null) { status.Text = "You’re up to date with this source."; return; }
                status.Text = $"TownPortal {release.Version} is available ({release.Bytes / 1048576d:N1} MB). " +
                    "TownPortal will verify the update and reopen. Your workspaces and installed server stay in place.";
                actions.Children.Insert(0, Button("Update & restart", () => Install(source, release), true));
            });
        }

        async void Install(UpdateSource source, AppRelease release)
        {
            if (dirty || child != null || busy != null || pendingInstall != null)
            {
                status.Text = "Save or discard your edits and stop any running server before updating.";
                return;
            }
            // Single-file assemblies have no physical DLL location.
#pragma warning disable IL3000
            if (typeof(App).Assembly.Location.Length != 0)
#pragma warning restore IL3000
            {
                status.Text = "Open the packaged TownPortal executable to install an update.";
                return;
            }
            await Work(async token =>
            {
                var target = Environment.ProcessPath!;
                var id = Guid.NewGuid().ToString("N");
                var stage = UpdateInstaller.Stage(target, id);
                var progress = new Progress<int>(percent =>
                {
                    if (updating != null && !handingOff) status.Text = $"Preparing update… {percent}%";
                });
                try
                {
                    await Task.Run(() => source.Stage(release, stage, token, progress), token);
                    token.ThrowIfCancellationRequested();
                    setup.Save(plan, saveData: false);
                    handingOff = true;
                    cancel.IsVisible = false;
                    status.Text = "Verifying the package and restarting TownPortal…";
                    await Task.Run(() => UpdateInstaller.Start(target, id, release));
                }
                catch
                {
                    handingOff = false;
                    try { File.Delete(stage); } catch (IOException) { }
                    throw;
                }
            });
        }

        cancel = Button("Cancel update", () => { if (!handingOff) updating?.Cancel(); });
        cancel.IsVisible = false;
        async Task Work(Func<CancellationToken, Task> task)
        {
            if (updating != null) return;
            using var stop = new CancellationTokenSource(TimeSpan.FromMinutes(5));
            updating = stop;
            selector.IsEnabled = rail.IsEnabled = sidebarBottom.IsEnabled = actions.IsEnabled = false;
            cancel.IsVisible = true;
            setup.Log.Write(Operation.AppUpdate, Outcome.Started);
            try
            {
                await task(stop.Token);
                if (!handingOff) setup.Log.Write(Operation.AppUpdate, Outcome.Passed);
            }
            catch (OperationCanceledException)
            {
                status.Text = "Update canceled or timed out. Try again when ready.";
                setup.Log.Write(Operation.AppUpdate, Outcome.Canceled);
            }
            catch (Exception e)
            {
                setup.Log.Fail(Operation.AppUpdate, e);
                status.Text = e switch
                {
                    FileNotFoundException or DirectoryNotFoundException => "No update found. Choose a folder with update.json and D3TownPortal.exe.",
                    UnauthorizedAccessException or IOException =>
                        "Check free space and write access to the app folder, then try again.",
                    HttpRequestException => "Couldn’t reach the update feed. Check your connection and try again.",
                    _ => "Couldn’t verify this update. Use a matching package from the original publisher."
                };
            }
            finally
            {
                updating = null;
                cancel.IsVisible = false;
                selector.IsEnabled = rail.IsEnabled = sidebarBottom.IsEnabled = actions.IsEnabled = true;
            }
            if (handingOff) Close();
        }
        if (channel == null)
        {
            actions.IsVisible = false;
            status.Text = "Use a packaged build to check for updates.";
        }
        var content = Stack(8, Text($"TownPortal updates   /   {AppRelease.Current}", 17, Bright, true), status, actions, cancel);
        if (online)
        {
            var automatic = new CheckBox { Content = "Check at startup", Foreground = Ink(Bright), IsChecked = preferences.CheckUpdates };
            automatic.IsCheckedChanged += (_, _) =>
            {
                if (automatic.IsChecked != preferences.CheckUpdates)
                    ApplyPreferences(preferences with { CheckUpdates = automatic.IsChecked == true });
            };
            refreshOptions += () => automatic.IsChecked = preferences.CheckUpdates;
            content.Children.Add(automatic);
        }
        return Panel(content);
    }
}
