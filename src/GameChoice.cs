using Avalonia;
using Avalonia.Controls;
using Avalonia.Platform.Storage;
using static TownPortal.Design;

namespace TownPortal;

// The versions of Diablo III that a player can choose, and the folders each one
// needs. Kept free of UI so the checks can test it.
public static class GameChoice
{
    public const string UnpackHelp = "https://github.com/loremipsum1077/D3TownPortal#unpack-your-switch-game";

    // One folder that a version needs. Check and Choose throw words for the player.
    public sealed record GameFile(string Label, string Missing, Func<Plan, string> Folder, Func<Plan, string> Check, Action<Plan, string> Choose);

    const string NotSwitch = "Play needs the Switch 2.7.7 game. A PS4 game or a loose export only works with data packs.";

    static readonly GameFile[] Current =
    [
        new("PC game", "Diablo III for Windows, version 2.8.0. Choose the folder that Battle.net installed it in.",
            p => p.Pc, p => CheckPc(p.Pc), (p, folder) =>
            {
                folder = LocatePc(folder);
                CheckPc(folder);
                p.Pc = folder;
            }),
        new("Switch game", "Version 2.7.7, already unpacked. Choose the folder that holds exefs and romfs.",
            p => p.Platform == "None" ? "" : p.Base, CheckSwitch, (p, folder) =>
            {
                var chosen = p.Copy();
                chosen.Platform = "Switch";
                chosen.Base = LocateSwitch(folder);
                CheckSwitch(chosen);
                (p.Platform, p.Base, p.Update, p.ConsoleIndex) = (chosen.Platform, chosen.Base, "", "");
            })
    ];

    public static GameFile[] Files(Edition edition) => Current;

    // Joining a friend runs only the client, which is the first file.
    public static bool Ready(Plan plan, bool joining = false) =>
        (joining ? Files(plan.Edition)[..1] : Files(plan.Edition)).All(file => Problem(file, plan) == null);

    // Why a folder cannot be used yet, or null.
    public static string? Problem(GameFile file, Plan plan)
    {
        if (file.Folder(plan) == "") return file.Missing;
        try { file.Check(plan); return null; }
        catch (InvalidDataException e) { return e.Message; }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or ArgumentException)
        {
            return "This folder could not be read. Check that the drive is connected, then choose it again.";
        }
    }

    static string LocatePc(string folder)
    {
        folder = Path.TrimEndingDirectorySeparator(folder);
        return new[] { folder, Path.GetDirectoryName(folder) ?? folder, Path.Combine(folder, "Diablo III") }
            .FirstOrDefault(f => File.Exists(Path.Combine(f, ".build.info"))) ?? folder;
    }

    static string CheckPc(string folder)
    {
        var result = Sources.CheckPc(folder);
        if (!File.Exists(PlayRun.ClientExe(folder)))
            throw new InvalidDataException("The 64-bit game (x64\\Diablo III64.exe) is missing. Use Scan and Repair in Battle.net, then choose it again.");
        return result;
    }

    // People also choose the folders inside the game, or the folder around it.
    static string LocateSwitch(string folder)
    {
        folder = Path.TrimEndingDirectorySeparator(folder);
        var name = Path.GetFileName(folder);
        if (name.Equals("CPKs", StringComparison.OrdinalIgnoreCase) || name.Equals("exefs", StringComparison.OrdinalIgnoreCase))
            folder = Path.GetDirectoryName(folder) ?? folder;
        var found = Sources.LocateGame(folder);
        string? platform = null;
        try { platform = Sources.DetectPlatform(found); }
        catch (InvalidDataException) { }  // The checks below say more.
        if (platform == "PS4") throw new InvalidDataException(NotSwitch);
        var packed = Directory.EnumerateFiles(found).Select(Path.GetFileName)
            .FirstOrDefault(f => Path.GetExtension(f)!.ToLowerInvariant() is ".nsp" or ".xci" or ".nsz" or ".xcz" or ".nca");
        if (packed != null && MainWindow.GameData(new Plan { Base = found }) == found && !Directory.Exists(Path.Combine(found, "CPKs")))
            throw new InvalidDataException($"This game is still packed ({packed}). Unpack it first, then choose the folder that holds exefs and romfs.");
        return found;
    }

    static string CheckSwitch(Plan plan)
    {
        if (plan.Platform != "Switch") throw new InvalidDataException(NotSwitch);
        var result = Sources.CheckConsole(new Plan { Platform = "Switch", Base = plan.Base });
        if (GameServer.Program(MainWindow.GameData(plan)) == null)
            throw new InvalidDataException("The exefs folder is missing. Choose the folder that holds both exefs and romfs of the 2.7.7 game.");
        return result;
    }
}

public sealed partial class MainWindow
{
    // Why the last chosen folder was refused, by its label.
    readonly Dictionary<string, string> refused = [];

    // The folders that the chosen version needs, each with one button.
    // Returns true when every folder can be used.
    bool GameFiles(bool enabled, bool joining = false)
    {
        var rows = Stack(0);
        var ready = true;
        foreach (var file in GameChoice.Files(plan.Edition)[..(joining ? 1 : ^0)])
        {
            var folder = file.Folder(plan);
            var problem = GameChoice.Problem(file, plan);
            ready &= problem == null;
            var good = problem == null && !refused.ContainsKey(file.Label);
            var detail = refused.GetValueOrDefault(file.Label) ?? problem ?? folder;
            var choose = folder == "" ? Button("Choose folder…", () => ChooseGameFile(file)) : Link("Change", () => ChooseGameFile(file));
            choose.IsEnabled = enabled;
            Avalonia.Automation.AutomationProperties.SetName(choose, "Choose folder for " + file.Label);
            var text = Stack(2, Text(file.Label, 15, Bright, true), Text(detail, 13, good ? Muted : Warning));
            if (!good && folder != "") text.Children.Add(Text(folder, 13, Faint));
            if (rows.Children.Count > 0) rows.Children.Add(new Border { Height = 1, Background = Ink(Line) });
            rows.Children.Add(new Border { Padding = new Thickness(18, 12, 12, 12), Child = GridOf("30,*,12,Auto",
                Text(good ? "✓" : "!", 17, good ? Good : Warning, true), text, new Border(), choose) });
        }
        var panel = Panel(rows);
        panel.Padding = default;
        body.Children.Add(panel);
        return ready;
    }

    async void ChooseGameFile(GameChoice.GameFile file)
    {
        try
        {
            var folder = (await StorageProvider.OpenFolderPickerAsync(new FolderPickerOpenOptions { Title = file.Label }))
                .FirstOrDefault()?.TryGetLocalPath();
            if (folder != null) UseGameFile(file, folder);
        }
        catch (Exception ex) { message.Text = ex.Message; }
    }

    void UseGameFile(GameChoice.GameFile file, string folder)
    {
        var draft = plan.Copy();
        var guide = plan.Page != Step.Home;
        string? refusal = null;
        Run(Operation.DataSelection, "Checking your folder…", token => Task.Run(() =>
        {
            try { file.Choose(draft, folder); }
            catch (Exception e) when (e is InvalidDataException or IOException or UnauthorizedAccessException)
            {
                // The row says what is wrong, next to the button that fixes it.
                refusal = e is InvalidDataException ? e.Message : "This folder could not be read. Choose another one.";
                setup.Log.Fail(Operation.DataSelection, e);
                return;
            }
            token.ThrowIfCancellationRequested();
            if (!guide) setup.Save(draft);
        }, token), () =>
        {
            refused.Remove(file.Label);
            if (refusal != null) refused[file.Label] = refusal;
            else
            {
                plan = draft;
                if (guide) Changed();
            }
            ShowPage(plan.Page);
        });
    }
}
