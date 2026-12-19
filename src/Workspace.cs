using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Threading;
using System.Diagnostics;
using static TownPortal.Design;

namespace TownPortal;

public sealed partial class MainWindow
{
    Process? child;

    void CheckRow(string title, string detail, Step page, bool valid)
    {
        var edit = Button(valid ? "Edit" : "Fix", () => ShowPage(page));
        edit.IsEnabled = child == null;
        body.Children.Add(Panel(GridOf("30,*,Auto", Text(valid ? "✓" : "!", 19, valid ? Gold : Fire, true),
            new Border { Padding = new Thickness(0, 0, 12, 0), Child = Stack(4,
                Text(title, 15, Ivory, true), Text(detail, 13, valid ? Muted : Amber)) }, edit)));
    }

    bool Checklist()
    {
        bool passed = true;
        void CheckOne(string title, Step step, Func<string> check)
        {
            try { CheckRow(title, check(), step, true); }
            catch (Exception ex) { passed = false; CheckRow(title, ex.Message, step, false); }
        }
        CheckOne(plan.Mode + " installation", Step.Install, () =>
        {
            return setup.CheckInstall(plan) + "\n" + setup.Target(plan);
        });
        CheckOne("PC client", Step.Client, () => Sources.CheckPc(plan.Pc));
        CheckOne("Game data", Step.Data, () => Sources.CheckData(plan));
        return passed;
    }

    void Review()
    {
        Heading("Setup guide   /   05", "Review your setup",
            "We’ll prepare the server, configure your local instance and run an offline test. You can safely repeat these steps.");
        var ready = Checklist();
        body.Children.Add(Text("The included server supports local tests only. Setup can finish without a playable game.", 14, Muted));
        var install = Button(ready ? "Finish setup" : "Check again", () =>
        {
            if (!ready) { ShowPage(Step.Review); return; }
            plan.Complete = false;
            Save();
            var reporter = new Progress<string>(text => { if (busy != null) message.Text = text; });
            Run("Preparing your workspace…", token => Task.Run(() => setup.Prepare(plan, reporter, token), token),
                () => ShowPage(Step.Home));
        }, true);
        Footer(Button("Back", () => ShowPage(plan.QuickReview ? Step.Welcome : Step.Data)), install);
    }

    async void Records()
    {
        try
        {
            var records = Catalog.Load(plan.Packs);
            var filter = new TextBox { PlaceholderText = "Filter by category, ID or provider" };
            var list = new ListBox { Height = 220 };
            var preview = new TextBox { Height = 150, IsReadOnly = true, AcceptsReturn = true,
                TextWrapping = Avalonia.Media.TextWrapping.Wrap };
            var visible = records;
            void Refresh()
            {
                visible = records.Where(r => (r.Key + " " + r.Owner).Contains(filter.Text ?? "", StringComparison.OrdinalIgnoreCase)).ToList();
                preview.Text = "";
                list.ItemsSource = visible.Select(r => r.Key + "   ·   " + r.Owner).ToList();
                if (visible.Count != 0) list.SelectedIndex = 0;
            }
            filter.TextChanged += (_, _) => Refresh();
            list.SelectionChanged += (_, _) =>
            {
                if (list.SelectedIndex >= 0 && list.SelectedIndex < visible.Count) preview.Text = visible[list.SelectedIndex].Preview;
            };
            Refresh();
            var window = new Window { Title = "Resolved records", Icon = PortalIcon(), Background = Ink(Ash), Width = 600, Height = 570,
                WindowStartupLocation = WindowStartupLocation.CenterOwner, Content = new Border { Padding = new Thickness(24),
                    Child = Stack(12, Text("Custom records", 21, Ivory, true), filter, list, preview) } };
            await window.ShowDialog(this);
        }
        catch (Exception e) { message.Text = e.Message; }
    }

    void Simulate(bool walk) => Run("Running offline test…", async token =>
    {
        await setup.Verify(plan, token);
        await Processes.Cli(plan.Installed, setup.Instance, "simulate", token, walk);
    }, () => message.Text = (walk ? "Walk" : "Marker") + " test passed  ·  120 ticks");

    async Task Start(CancellationToken token)
    {
        await setup.Verify(plan, token);
        var process = Processes.Start(plan.Installed, ["start", "--synthetic", "--data-dir", setup.Instance, "--json"]);
        try
        {
            process.BeginErrorReadLine();
            var line = await process.StandardOutput.ReadLineAsync(token).AsTask().WaitAsync(TimeSpan.FromSeconds(10), token);
            if (Processes.Decode(line ?? "", "start", 0).Code != "started") throw new IOException("Start failed.");
            child = process;
            _ = Observe(process);
        }
        catch
        {
            if (!process.HasExited) process.Kill();
            process.Dispose();
            throw;
        }
    }

    async Task Observe(Process process)
    {
        try
        {
            var line = await process.StandardOutput.ReadLineAsync();
            await process.WaitForExitAsync();
            if (Processes.Decode(line ?? "", "start", process.ExitCode).Code != "stopped") throw new IOException();
        }
        catch { message.Text = "The synthetic process exited unexpectedly. Check the instance again."; }
        finally
        {
            child = null;
            process.Dispose();
            if (!closing && busy == null && section is Section.Home or Section.Developer) ShowPage(Step.Home);
        }
    }

    async Task Stop(CancellationToken token)
    {
        await setup.Verify(plan, token);
        await Processes.Cli(plan.Installed, setup.Instance, "stop", token);
        if (child is { } process) await process.WaitForExitAsync(token).WaitAsync(TimeSpan.FromSeconds(5), token);
    }

    async void StopOwnedAndClose()
    {
        if (closing) return;
        closing = true;
        try { await Stop(CancellationToken.None); }
        catch { if (child is { HasExited: false }) child.Kill(); }
        child = null;
        Close();
    }

    async void Run(string label, Func<CancellationToken, Task> work, Action done)
    {
        if (busy != null) return;
        Save();
        using var cancel = new CancellationTokenSource();
        busy = cancel;
        message.Text = label;
        progress.IsVisible = progress.IsIndeterminate = true;
        rail.IsEnabled = sidebarBottom.IsEnabled = body.IsEnabled = false;
        var previous = footer.Children.FirstOrDefault();
        Footer(new Border(), Button("Cancel", cancel.Cancel));
        var success = false;
        try
        {
            await work(cancel.Token);
            success = true;
            message.Text = "";
        }
        catch (OperationCanceledException) { message.Text = "Stopped. Retry when ready."; }
        catch (Exception ex) { message.Text = ex.Message; }
        finally
        {
            busy = null;
            progress.IsVisible = progress.IsIndeterminate = false;
            rail.IsEnabled = sidebarBottom.IsEnabled = body.IsEnabled = true;
            footer.Children.Clear();
            if (previous != null) footer.Children.Add(previous);
        }
        if (closing)
        {
            if (success && plan.Page == Step.Home) plan = setup.Load();
            closing = false;
            Close();
            return;
        }
        if (success) done();
        else if (plan.Page == Step.Home && previous == null)
            Footer(new Border(), Button("Retry", () => ShowPage(Step.Home)));
    }
}
