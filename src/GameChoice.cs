using Avalonia;
using Avalonia.Controls;
using Avalonia.Platform.Storage;
using static TownPortal.Design;

namespace TownPortal;

// The versions of Diablo III that a player can choose, and the folders each one
// needs. Kept free of UI so the checks can test it.
public static class GameChoice
{
    const string Readme = "https://github.com/loremipsum1077/D3TownPortal#";
    public const string UnpackHelp = Readme + "unpack-your-switch-game";
    public const string OriginalHelp = Readme + "prepare-the-original-games";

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

    static readonly GameFile[] Original =
    [
        new("PC game 1.0.8", "Diablo III for Windows, version 1.0.8.16603. Choose the folder that holds Diablo III.exe.",
            p => p.OriginalPc, p => VanillaServer.CheckPc(p.OriginalPc), (p, folder) =>
            {
                folder = Around(folder, f => File.Exists(Path.Combine(f, "Diablo III.exe")));
                VanillaServer.CheckPc(folder);
                p.OriginalPc = folder;
            }),
        new("PS3 game", "The European disc, BLES01921, unpacked and decrypted. Choose the folder that holds PS3_GAME.",
            p => p.OriginalPs3, p => VanillaServer.CheckPs3(p.OriginalPs3), (p, folder) =>
            {
                folder = Path.TrimEndingDirectorySeparator(folder);
                var image = Directory.EnumerateFiles(folder).Select(Path.GetFileName)
                    .FirstOrDefault(f => Path.GetExtension(f)!.ToLowerInvariant() is ".iso" or ".pkg");
                if (image != null && !Directory.Exists(Path.Combine(folder, "PS3_GAME")))
                    throw new InvalidDataException($"This game is still packed ({image}). Unpack it first, then choose the folder that holds PS3_GAME.");
                VanillaServer.CheckPs3(folder);
                p.OriginalPs3 = folder;
            })
    ];

    public static readonly (Edition Edition, string Title, string Detail)[] Editions =
    [
        (Edition.Current, "Current Diablo III", "The Battle.net game, 2.8.0. Needs your PC game and your Switch 2.7.7 game."),
        (Edition.Original, "Original Diablo III", "The 2013 game before Reaper of Souls, 1.0.8. Needs your PC 1.0.8 game and your PS3 game.")
    ];

    public static GameFile[] Files(Edition edition) => edition == Edition.Original ? Original : Current;

    // Joining a friend runs only the client, which is the first file. The original game cannot join yet.
    public static bool Ready(Plan plan, bool joining = false) =>
        (joining && plan.Edition == Edition.Current ? Files(plan.Edition)[..1] : Files(plan.Edition)).All(file => Problem(file, plan) == null);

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

    // People also choose a folder inside the game, or the folder around it.
    static string Around(string folder, Func<string, bool> isGame)
    {
        folder = Path.TrimEndingDirectorySeparator(folder);
        return new[] { folder, Path.GetDirectoryName(folder) ?? folder, Path.Combine(folder, "Diablo III") }.FirstOrDefault(isGame) ?? folder;
    }

    static string LocatePc(string folder) => Around(folder, f => File.Exists(Path.Combine(f, ".build.info")));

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

    void EditionTiles(bool enabled) => body.Children.Add(Tiles("Versions", GameChoice.Editions, plan.Edition, enabled, edition =>
    {
        plan.Edition = edition;
        refused.Clear();
        playError = null;
        playLines.Clear();
        if (plan.Page == Step.Home) Navigate(Section.Play);
        else { Changed(); ShowPage(plan.Page); }
    }));

    // How to get the folders that are still missing.
    void GameHelp() => body.Children.Add(plan.Edition == Edition.Original
        ? Row(8, Link("How to prepare these two games", () => Open(GameChoice.OriginalHelp)))
        : Row(8, FindGames(), Link("How to unpack the Switch game", () => Open(GameChoice.UnpackHelp))));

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
