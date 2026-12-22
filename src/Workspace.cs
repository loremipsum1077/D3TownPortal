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
    string? activeSources;

    void CheckRow(string title, string detail, Step page, bool valid)
    {
        var edit = Button(valid ? "Edit" : "Fix", () => ShowPage(page));
        edit.IsEnabled = child == null;
        body.Children.Add(Panel(GridOf("30,*,Auto", Text(valid ? "✓" : "!", 19, valid ? Good : Danger, true),
            new Border { Padding = new Thickness(0, 0, 12, 0), Child = Stack(4,
                Text(title, 15, Bright, true), Text(detail, 13, valid ? Muted : Warning)) }, edit)));
    }

    bool Checklist()
    {
        bool passed = true;
        void CheckOne(string title, Step step, Func<string> check)
        {
            try { CheckRow(title, check(), step, true); }
            catch (Exception ex)
            {
                var task = step == Step.Client ? Operation.PcClient :
                    step == Step.Data ? Operation.DataSelection : Operation.ServerFiles;
                setup.Log.Fail(task, ex);
                passed = false;
                CheckRow(title, ex.Message, step, false);
            }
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
            "We’ll save selected sources, configure the server and run an offline test. You can safely repeat these steps.");
        body.Children.Add(FindGames());
        var ready = Checklist();
        body.Children.Add(Text("The included server supports local tests only. Setup can finish without a playable game.", 14, Muted));
        var install = Button(ready ? "Finish setup" : "Check again", () =>
        {
            if (!ready) { ShowPage(Step.Review); return; }
            plan.Complete = false;
            Save();
            var reporter = new Progress<string>(text => { if (busy != null) message.Text = text; });
            Run(Operation.Setup, "Preparing your workspace…", token => Task.Run(() => setup.Prepare(plan, reporter, token), token),
                () => ShowPage(Step.Home));
        }, true);
        Footer(Button("Back", () => ShowPage(plan.QuickReview ? Step.Welcome : Step.Data)), install);
    }

    void Simulate(bool walk) => Run(Operation.SanctuarySimulation, "Running offline test…", async token =>
    {
        await setup.Verify(plan, token);
        await Processes.Cli(plan.Installed, setup.Instance, "simulate", token, walk);
    }, () => message.Text = (walk ? "Walk" : "Marker") + " test passed  ·  120 ticks");

    async Task Start(CancellationToken token)
    {
        await setup.Verify(plan, token);
        await Task.Run(() => PackVersion.Check(setup.Load()), token);
        var process = Processes.Start(plan.Installed, ["start", "--synthetic", "--data-dir", setup.Instance, "--json"]);
        try
        {
            process.BeginErrorReadLine();
            var line = await process.StandardOutput.ReadLineAsync(token).AsTask().WaitAsync(TimeSpan.FromSeconds(90), token);
            var reply = Processes.Decode(line ?? "", "start", 0);
            if (reply.Code != "started") throw new IOException("Start failed.");
            activeSources = reply.Sources;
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
            setup.Log.Write(Operation.SanctuaryStop, Outcome.Stopped);
        }
        catch { setup.Log.Write(Operation.SanctuaryStart, Outcome.Failed, Cause.UnexpectedExit); message.Text = "The synthetic process exited unexpectedly. Check the instance again."; }
        finally
        {
            child = null;
            activeSources = null;
            process.Dispose();
            if (!closing && busy == null && section is Section.Home or Section.Developer) ShowPage(Step.Home);
        }
    }

    async Task Stop(CancellationToken token)
    {
        await setup.Verify(plan, token);
        if (playing) await Processes.StopPlay(plan.Installed, setup.Instance, token);
        else await Processes.Cli(plan.Installed, setup.Instance, "stop", token);
        if (child is { } process) await process.WaitForExitAsync(token).WaitAsync(TimeSpan.FromSeconds(5), token);
    }

    async void StopOwnedAndClose()
    {
        if (closing) return;
        closing = true;
        try { await Stop(CancellationToken.None); }
        catch (Exception e) { setup.Log.Fail(Operation.SanctuaryStop, e); if (child is { HasExited: false }) child.Kill(); }
        child = null;
        Close();
    }

    async void Run(Operation operation, string label, Func<CancellationToken, Task> work, Action done)
    {
        if (busy != null) return;
        Save();
        using var cancel = new CancellationTokenSource();
        busy = cancel;
        var log = setup.Log;
        log.Write(operation, Outcome.Started);
        message.Text = label;
        progress.IsVisible = true;
        progress.IsIndeterminate = !preferences.ReduceMotion;
        progress.Value = preferences.ReduceMotion ? progress.Maximum : 0;
        selector.IsEnabled = rail.IsEnabled = sidebarBottom.IsEnabled = body.IsEnabled = false;
        var previous = footer.Children.FirstOrDefault();
        Footer(new Border(), Button("Cancel", cancel.Cancel));
        var success = false;
        try
        {
            await work(cancel.Token);
            success = true;
            if (operation != Operation.WorkspaceCheck) log.Write(operation, Outcome.Passed);
            message.Text = "";
        }
        catch (OperationCanceledException) { log.Write(operation, Outcome.Canceled); message.Text = "Stopped. Retry when ready."; }
        catch (Exception ex) { log.Fail(operation, ex); message.Text = ex.Message; }
        finally
        {
            busy = null;
            progress.IsVisible = progress.IsIndeterminate = false;
            selector.IsEnabled = rail.IsEnabled = sidebarBottom.IsEnabled = body.IsEnabled = true;
            footer.Children.Clear();
            if (previous != null) footer.Children.Add(previous);
        }
        if (closing)
        {
            if (success && plan.Page == Step.Home)
            {
                if (operation is Operation.Setup or Operation.DataSelection or Operation.PackInstall) EndEdit();
                plan = setup.Load();
            }
            closing = false;
            Close();
            return;
        }
        if (success) done();
        else if (plan.Page == Step.Home && previous == null)
            Footer(new Border(), Button("Retry", () => ShowPage(Step.Home)));
    }
}
