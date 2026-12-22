using Avalonia;
using Avalonia.Controls;
using static TownPortal.Design;

namespace TownPortal;

public sealed partial class MainWindow
{
    Control InstallationCard()
    {
        var missing = !File.Exists(plan.Installed) || (plan.ToolDigest != "" &&
            !File.Exists(Path.Combine(Path.GetDirectoryName(plan.Installed) ?? "", "d3data.exe")));
        var title = plan.Detached ? "Sanctuary uninstalled" : missing ? "Sanctuary files missing" : $"D3Sanctuary {plan.Version}";
        var actions = Row(6, Button("Locate…", () => InstallationAction(InstallAction.Locate), missing && !plan.Detached),
            Button(plan.Detached ? "Reinstall…" : "Repair…", () => InstallationAction(InstallAction.Repair), plan.Detached));
        if (!plan.Detached)
        {
            if (!missing) actions.Children.Add(Button("Move…", () => InstallationAction(InstallAction.Move)));
            actions.Children.Add(Button("Uninstall…", () => InstallationAction(InstallAction.Uninstall)));
        }
        actions.IsEnabled = child == null;
        var card = Stack(8, Text(title, 17, missing || plan.Detached ? Warning : Bright, true), Text(plan.Installed, 14, Muted));
        if (missing || plan.Detached)
            card.Children.Add(Text("Locate your previous copy or install a fresh one. Your workspace, packs and backups are still here.", 14));
        card.Children.Add(actions);
        return Panel(card);
    }

    void InstallationAction(InstallAction action)
    {
        if (busy != null || child != null || Guard(() => InstallationAction(action))) return;
        EndEdit();
        validation?.Cancel();
        if (action is InstallAction.Move or InstallAction.Uninstall)
        {
            string? reason = null;
            Run(Operation.ServerFiles, "Checking which workspaces use this installation…",
                token => Task.Run(() => reason = setup.KeepReason(plan), token),
                () => ConfirmInstallation(action, reason));
        }
        else ConfirmInstallation(action, null);
    }

    void ConfirmInstallation(InstallAction action, string? reason)
    {
        body.Children.Clear();
        message.Text = "";
        scroll.Offset = default;
        var folder = "";
        var (title, description, button, operation) = action switch
        {
            InstallAction.Locate => ("Find Sanctuary", "Choose the original installation folder. The server must match your saved build. TownPortal will use it in place.",
                "Verify & reconnect", Operation.ServerLocate),
            InstallAction.Move => ("Move Sanctuary", "Choose a destination. TownPortal creates a new Sanctuary subfolder, verifies the build and switches only this workspace.",
                "Confirm move", Operation.ServerMove),
            InstallAction.Repair => (plan.Detached ? "Reinstall Sanctuary" : "Repair Sanctuary",
                $"Install the bundled version {Setup.Bundle?.Version} in a fresh folder under TownPortal’s local storage. Previous files stay where they are.",
                plan.Detached ? "Confirm reinstall" : "Confirm repair", Operation.ServerRepair),
            _ => ("Uninstall Sanctuary?", "Disconnect the server from this workspace. You can reinstall or reconnect later.",
                "Confirm uninstall", Operation.ServerUninstall)
        };
        Heading(setup.Current.Name, title, description);
        body.Children.Add(Panel(Stack(5, Text("Current location", 14, Bright, true), Text(plan.Installed, 14))));
        if (action is InstallAction.Locate or InstallAction.Move)
            Field(action == InstallAction.Move ? "Destination folder" : "Sanctuary folder", folder, v => folder = v);
        if (action is InstallAction.Move or InstallAction.Uninstall)
            body.Children.Add(Text(reason ?? "Only verified Sanctuary executables will be removed from the original location. The folder and its other files will stay.", 14, Warning));
        body.Children.Add(Text("TownPortal backs up your settings first. Your instance, game files, pack selection and backups stay in place.", 14, Muted));
        Footer(Button("Cancel", () => Navigate(Section.Setup)), Button(button, () =>
        {
            var destination = folder;
            Run(operation, "Updating the installation…", token => Task.Run(async () =>
            {
                upgradeNotice = await setup.ChangeInstallation(action, destination, reason == null, token);
            }, token), () => ReloadWorkspace(Section.Home));
        }, true));
    }
}
