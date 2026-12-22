using Avalonia;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Themes.Fluent;
using Avalonia.Styling;

namespace TownPortal;

public sealed class App : Application
{
    [STAThread]
    public static int Main(string[] args)
    {
        if (args is ["--apply-update", var pid, var id, var manifest])
            return UpdateChannel.Load() is { } channel ? UpdateInstaller.Apply(pid, id, manifest, channel) : 1;
        if (args is ["--verify-release"])
        {
            try
            {
                var path = Path.Combine(AppContext.BaseDirectory, "update.json");
                var manifestFile = System.Text.Json.JsonSerializer.Deserialize<AppRelease>(File.ReadAllBytes(path))!;
                if (manifestFile.Version != AppRelease.Current.ToString()) return 1;
                manifestFile.Check(UpdateChannel.Load()!, AppRelease.Current);
                manifestFile.Verify(Environment.ProcessPath!);
                return 0;
            }
            catch { return 1; }
        }
        if (args is ["--verify-package"])
        {
            // Exercise the embedded payload without opening or changing a user profile.
            var temp = Directory.CreateTempSubdirectory("TownPortalCheck");
            try
            {
                var setup = new Setup(temp.FullName);
                var plan = new Plan();
                setup.Prepare(plan, new Progress<string>(), CancellationToken.None).GetAwaiter().GetResult();
                Processes.CheckData(plan.Installed, setup.Instance, "", CancellationToken.None).GetAwaiter().GetResult();
                var server = new GameServer(temp.FullName);
                server.Unpack(CancellationToken.None);
                if (!new[] { "bin/d3-local-launch.exe", "bin/loopback_guard.dll", "game/link_server.py", "tools/Build-GameServer.ps1" }
                    .All(f => File.Exists(Path.Combine(server.Checkout, f)))) return 1;
                return setup.Verify(setup.Load(), CancellationToken.None).GetAwaiter().GetResult() == "stopped" ? 0 : 1;
            }
            catch { return 1; }
            finally { temp.Delete(true); }
        }
        if (args is ["--build-game-server", var folder, var game])
        {
            // The same setup as Play's button, without a window, for tests on a PC with the game.
            try
            {
                var steps = new ConsoleSteps();
                new GameServer(Path.GetFullPath(folder)).Prepare(game, steps, CancellationToken.None).GetAwaiter().GetResult();
                return 0;
            }
            catch (Exception e) { Console.WriteLine(e.Message); return 1; }
        }
        if (args is ["--check-build-tools", var scratch])
        {
            // Finds the compiler and checks Microsoft's installer. Installs nothing.
            try
            {
                Console.WriteLine(BuildTools.Find(CancellationToken.None).GetAwaiter().GetResult());
                Console.WriteLine(Path.GetFileName(BuildTools.FetchInstaller(Path.GetFullPath(scratch), CancellationToken.None).GetAwaiter().GetResult()));
                return 0;
            }
            catch (Exception e) { Console.WriteLine(e.Message); return 1; }
        }
        using var mutex = new Mutex(true, "Local\\D3TownPortal.Desktop", out var first);
        if (!first) return DesktopActivation.Notify(DesktopActivation.Channel) ? 0 : 1;
        return AppBuilder.Configure<App>().UsePlatformDetect().StartWithClassicDesktopLifetime(args);
    }

    sealed class ConsoleSteps : IProgress<string>
    {
        public void Report(string value) => Console.WriteLine($"{DateTime.Now:T}  {value}");
    }

    public override void Initialize()
    {
        RequestedThemeVariant = ThemeVariant.Dark;
        var theme = new FluentTheme();
        theme.Palettes[ThemeVariant.Dark] = new ColorPaletteResources
        {
            RegionColor = Avalonia.Media.Color.Parse(Design.Night),
            Accent = Avalonia.Media.Color.Parse(Design.Accent),
            BaseHigh = Avalonia.Media.Color.Parse(Design.Bright),
            BaseMedium = Avalonia.Media.Color.Parse(Design.Muted)
        };
        Styles.Add(theme);
        Resources["ContentControlThemeFontFamily"] = new Avalonia.Media.FontFamily("avares://D3TownPortal/Assets/Fonts#Figtree");
        Resources["ControlCornerRadius"] = new CornerRadius(6);
        Resources["ComboBoxBackground"] = Design.Ink(Design.Field);
        Resources["ComboBoxBorderBrush"] = Design.Ink(Design.Line);
        Resources["TextControlBackground"] = Design.Ink(Design.Rail);
        Resources["TextControlBackgroundFocused"] = Design.Ink(Design.Field);
        Resources["TextControlBorderBrush"] = Design.Ink(Design.Line);
        Resources["TextControlBorderBrushFocused"] = Design.Ink(Design.Accent);
    }

    public override void OnFrameworkInitializationCompleted()
    {
        var home = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "D3TownPortal");
        if (ApplicationLifetime is IClassicDesktopStyleApplicationLifetime desktop)
        {
            var window = new MainWindow(new Setup(home));
            if (desktop.Args is [var result, var id] && result is "--updated" or "--update-failed" && Guid.TryParseExact(id, "N", out _))
            {
                window.UpdateResult(result == "--updated");
                window.Opened += (_, _) => UpdateInstaller.ReportOpened(id);
                _ = UpdateInstaller.CleanHelper(id, result == "--updated");
            }
            desktop.MainWindow = window;
            var shutdown = new CancellationTokenSource();
            var listener = DesktopActivation.Listen(DesktopActivation.Channel,
                () => Avalonia.Threading.Dispatcher.UIThread.Post(window.BringForward), shutdown.Token);
            desktop.Exit += (_, _) =>
            {
                shutdown.Cancel();
                listener.GetAwaiter().GetResult();
                shutdown.Dispose();
            };
        }
        base.OnFrameworkInitializationCompleted();
    }
}
