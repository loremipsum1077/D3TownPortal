using Avalonia;
using Avalonia.Controls;
using Avalonia.Threading;
using Avalonia.VisualTree;
using TownPortal;

// Optional interactive Windows check. Use an isolated profile and an invisible
// native window so no personal workspace or real desktop shortcut is touched.
static class DesktopSmoke
{
    public static void Run(string home)
    {
        if (!OperatingSystem.IsWindows()) throw new PlatformNotSupportedException();
        Exception? failure = null;
        var thread = new Thread(() =>
        {
            try { Check(home); }
            catch (Exception error) { failure = error; }
        });
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        thread.Join();
        if (failure != null) throw new Exception("Desktop check failed", failure);
    }

    static void Check(string home)
    {
        AppBuilder.Configure<App>().UsePlatformDetect().SetupWithoutStarting();
        var setup = new Setup(home);
        setup.SavePreferences(new Preferences(MinimizeToTray: true));
        var window = new MainWindow(setup) { Opacity = 0, ShowActivated = false };
        using var stop = new CancellationTokenSource(TimeSpan.FromSeconds(12));
        var channel = "TownPortalTest." + Guid.NewGuid().ToString("N");
        var listener = DesktopActivation.Listen(channel, () => Dispatcher.UIThread.Post(window.BringForward), stop.Token);
        bool finished = false;
        var timer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(300) };
        int step = 0;
        bool HasSettings() => window.GetVisualDescendants().OfType<Button>().Any(b => b.Content as string == "Done");
        timer.Tick += (_, _) =>
        {
            if (step == 0)
            {
                var settings = window.GetVisualDescendants().OfType<Button>().Single(b => b.Content as string == "Settings");
                settings.RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(Button.ClickEvent));
                window.WindowState = WindowState.Minimized;
                step++;
            }
            else if (step == 1 && !window.IsVisible)
            {
                Console.WriteLine("PASS Windows tray minimize");
                if (!DesktopActivation.Notify(channel)) throw new Exception("Activation request failed");
                step++;
            }
            else if (step == 2 && window.IsVisible && window.WindowState == WindowState.Normal && HasSettings())
            {
                Console.WriteLine("PASS Windows activation restored original settings view");
                window.WindowState = WindowState.Maximized;
                step++;
            }
            else if (step == 3 && window.WindowState == WindowState.Maximized)
            {
                window.WindowState = WindowState.Minimized;
                step++;
            }
            else if (step == 4 && !window.IsVisible)
            {
                window.BringForward();
                step++;
            }
            else if (step == 5 && window.WindowState == WindowState.Maximized && window.IsVisible)
            {
                Console.WriteLine("PASS Windows restore maximized window");
                window.WindowState = WindowState.Minimized;
                step++;
            }
            else if (step == 6 && !window.IsVisible)
            {
                window.Close();
                step++;
            }
        };
        window.Closed += (_, _) => { finished = true; stop.Cancel(); };
        window.Show();
        timer.Start();
        try { Dispatcher.UIThread.MainLoop(stop.Token); }
        finally
        {
            timer.Stop();
            stop.Cancel();
            listener.GetAwaiter().GetResult();
            if (!finished) window.Close();
        }
        if (!finished || step != 7) throw new Exception($"Windows tray check stopped at step {step}");
        Console.WriteLine("PASS Windows exit from tray");
    }
}
