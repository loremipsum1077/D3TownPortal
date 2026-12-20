using Sanctuary.Data;
using TownPortal;

static class InstallationChecks
{
    public static void Run(string root, Action<bool, string> expect, Action<Action, string> fails)
    {
        var setup = new Setup(root);
        var packs = Path.GetFullPath("examples/packs");
        var first = new Plan { Packs = packs, Advanced = true };
        setup.Prepare(first, new Progress<string>(), default).GetAwaiter().GetResult();
        var old = first.Installed;
        var oldFolder = Path.GetDirectoryName(old)!;
        var other = Path.Combine(oldFolder, "user notes.txt");
        File.WriteAllText(other, "keep this");
        var save = Path.Combine(setup.Instance, "character.fixture");
        File.WriteAllText(save, "save-data");
        var config = Path.Combine(setup.Instance, DataConfig.Filename);
        var hash = Setup.Hash(config);
        var destination = Directory.CreateDirectory(Path.Combine(root, "second drive")).FullName;
        void Change(InstallAction action, string folder = "", CancellationToken token = default) =>
            setup.ChangeInstallation(action, folder, true, token).GetAwaiter().GetResult();
        using (File.Open(Path.Combine(setup.Instance, "instance.lock"), FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None))
        {
            fails(() => Change(InstallAction.Uninstall), "running instance blocks uninstall");
            fails(() => Change(InstallAction.Move, destination), "running instance blocks relocation");
        }
        try { Change(InstallAction.Move, destination, new CancellationToken(true)); throw new Exception("Expected cancellation"); }
        catch (OperationCanceledException) { expect(File.Exists(old), "cancel leaves original installation"); }
        var collision = Directory.CreateDirectory(Path.Combine(root, "collision", "Sanctuary"));
        fails(() => Change(InstallAction.Move, collision.Parent!.FullName), "move refuses existing destination");
        expect(setup.Load().Installed == old && setup.BackupCount == 0, "failed move preserves workspace state");

        Change(InstallAction.Move, destination);
        var moved = setup.Load();
        expect(moved.OwnsFiles && moved.Installed == Path.Combine(destination, "Sanctuary", "d3sanctuary.exe") &&
            !File.Exists(old) && !File.Exists(Path.Combine(oldFolder, "d3data.exe")) &&
            File.ReadAllText(other) == "keep this", "move retires only verified managed files");
        expect(setup.Verify(moved, default).Result == "stopped" && Setup.Hash(config) == hash, "moved build works with original config");
        setup.Restore(setup.Backups().Single());
        expect(setup.Load().Installed == moved.Installed, "pre-move backup follows verified relocated build");

        var missing = Path.Combine(root, "manually moved");
        Directory.Move(moved.Folder, missing);
        var wrong = Directory.CreateDirectory(Path.Combine(root, "wrong")).FullName;
        File.Copy(Path.Combine(missing, "d3sanctuary.exe"), Path.Combine(wrong, "d3sanctuary.exe"));
        File.AppendAllText(Path.Combine(wrong, "d3sanctuary.exe"), "wrong");
        fails(() => Change(InstallAction.Locate, wrong), "locate rejects mismatched server before running");
        expect(setup.Load().Installed == moved.Installed, "failed locate retains original path");
        Change(InstallAction.Locate, missing);
        var linked = setup.Load();
        expect(linked.Mode == Route.Existing && !linked.OwnsFiles && setup.Verify(linked, default).Result == "stopped",
            "locate reconnects exact build as external");
        Change(InstallAction.Uninstall);
        expect(setup.Load().Detached && File.Exists(linked.Installed), "uninstall disconnects external installation without deleting files");
        fails(() => setup.CheckExecutable(setup.Load()), "disconnected installation stays inactive across reload");
        Change(InstallAction.Repair);
        var restored = setup.Load();
        expect(!restored.Detached && restored.OwnsFiles && setup.Verify(restored, default).Result == "stopped",
            "reinstall works with original workspace");
        File.WriteAllText(restored.Installed, "changed");
        Change(InstallAction.Repair);
        var repaired = setup.Load();
        expect(File.ReadAllText(restored.Installed) == "changed" && setup.Verify(repaired, default).Result == "stopped",
            "repair validates fresh build and keeps damaged files");
        setup.Create("Shared test", true, default).GetAwaiter().GetResult();
        var copy = setup.Current.Id;
        setup.Switch("default");
        setup.SetRemoved(copy, true);
        Change(InstallAction.Uninstall);
        expect(setup.Load().Detached && File.Exists(repaired.Installed), "removed workspace still protects shared installation");
        setup.SetRemoved(copy, false);
        setup.Switch(copy);
        expect(setup.Verify(setup.Load(), default).Result == "stopped", "shared copy still works after uninstall");
        setup.Switch("default");
        Change(InstallAction.Repair);
        var final = setup.Load();
        var sibling = Path.Combine(final.Folder, "d3data.exe");
        File.WriteAllText(sibling, "keep");
        Change(InstallAction.Uninstall);
        expect(!File.Exists(final.Installed) &&
            File.ReadAllText(sibling) == "keep", "uninstall removes managed server only");
        expect(Setup.Hash(config) == hash && File.ReadAllText(save) == "save-data" && setup.Load().Packs == packs &&
            setup.Load().Advanced && setup.Load().Complete && setup.BackupCount >= 6,
            "settings, packs, instance data and backups survive installation changes");

        File.WriteAllText(config, "broken");
        Change(InstallAction.Repair);
        expect(setup.Verify(setup.Load(), default).Result == "stopped" && File.ReadAllText(config) == "broken",
            "repair keeps a damaged optional configuration available for recovery");
        Change(InstallAction.Uninstall);
        expect(setup.Load().Detached && File.ReadAllText(config) == "broken",
            "damaged sources do not prevent disconnecting the server");
    }
}
