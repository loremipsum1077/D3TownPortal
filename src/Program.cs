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
        if (args is ["--verify-package"])
        {
            // Exercise the embedded payload without opening or changing a user profile.
            var temp = Directory.CreateTempSubdirectory("TownPortalCheck");
            try
            {
                var setup = new Setup(temp.FullName);
                var plan = new Plan();
                setup.Prepare(plan, new Progress<string>(), CancellationToken.None).GetAwaiter().GetResult();
                return setup.Verify(setup.Load(), CancellationToken.None).GetAwaiter().GetResult() == "stopped" ? 0 : 1;
            }
            catch { return 1; }
            finally { temp.Delete(true); }
        }
        using var mutex = new Mutex(true, "Local\\D3TownPortal.Desktop", out var first);
        if (!first) return 0;
        return AppBuilder.Configure<App>().UsePlatformDetect().StartWithClassicDesktopLifetime(args);
    }

    public override void Initialize()
    {
        RequestedThemeVariant = ThemeVariant.Dark;
        var theme = new FluentTheme();
        theme.Palettes[ThemeVariant.Dark] = new ColorPaletteResources
        {
            Accent = Avalonia.Media.Color.Parse(Design.UiGold),
            BaseHigh = Avalonia.Media.Color.Parse(Design.Ivory),
            BaseMedium = Avalonia.Media.Color.Parse(Design.Muted)
        };
        Styles.Add(theme);
        Resources["TextControlBackground"] = Design.Ink(Design.Rail);
        Resources["TextControlBackgroundFocused"] = Design.Ink(Design.Shadow);
        Resources["TextControlBorderBrush"] = Design.Ink(Design.Bronze);
        Resources["TextControlBorderBrushFocused"] = Design.Ink(Design.UiGold);
    }

    public override void OnFrameworkInitializationCompleted()
    {
        var home = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "D3TownPortal");
        if (ApplicationLifetime is IClassicDesktopStyleApplicationLifetime desktop)
            desktop.MainWindow = new MainWindow(new Setup(home));
        base.OnFrameworkInitializationCompleted();
    }
}
