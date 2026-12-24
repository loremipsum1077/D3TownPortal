> [!CAUTION]
> Diablo is a registered trademark and Diablo III is the intellectual property of Blizzard Entertainment. D3TownPortal and its associated repositories are NOT affiliated with or endorsed by Blizzard Entertainment, Nintendo or Sony Interactive Entertainment, and we claim no rights to the game.
>
> **You must own every version of Diablo III that this project works with:** the Windows PC game from Battle.net, and the console releases whose data it reads (Nintendo Switch, PlayStation 4, or PlayStation 3 for the original game). TownPortal only points the server at your own copies. It never bundles, downloads or shares game files, game data or keys.

> [!IMPORTANT]
> This project is for fun and education only. It is intended for **local gameplay** with no internet, on your own computer, much like playing the game offline on a console. TownPortal does not offer, sponsor or support public servers.

# D3TownPortal

**Play Diablo III on your own PC, without the internet, with [D3Sanctuary](https://github.com/loremipsum1077/D3Sanctuary)**

TownPortal is one Windows program. You show it the games you own and press **Play**. It gets the server, builds what it needs on your PC, starts everything together with the game and stops it when the game closes. It never changes your games.

It does not bundle Diablo III, and it does not offer a public server.

## Quick start

1. Choose the Diablo III you want to play, and check that you have both of its games:

   | Version | On the PC | From a console | Free space |
   | --- | --- | --- | --- |
   | **Current Diablo III** | The Battle.net game, 2.8.0 (2.8.0.99920) | Your Switch game, 2.7.7, [unpacked](#unpack-your-switch-game) | A few GB |
   | **Original Diablo III**, before Reaper of Souls | The PC game 1.0.8 (1.0.8.16603) | Your PS3 disc BLES01921, [unpacked and decrypted](#prepare-the-original-games) | 13 GB |

   To join a friend's game of the current version you only need the PC game.
2. Download **D3TownPortal.exe** from [Releases](https://github.com/loremipsum1077/D3TownPortal/releases) and open it. There is nothing to install. The program is not signed, so Windows may say that it protected your PC. Choose **More info**, then **Run anyway**.
3. Choose the version and its two folders. A folder that cannot be used says why, next to its button. For the current version, **Find games…** can look for them. Then choose **Set up**.
4. On the **Play** page, choose **Set up and play**. If it asks for Microsoft's C++ build tools, choose **Install build tools** first. They are free, take several GB and are needed once.
5. The first start builds the server and takes several minutes. Later the button says **Play** and the game starts at once.
6. At the game's login page, type any made-up name and password. It is checked on your PC only. Never type your real Battle.net password. An account that you gave a password on the **Accounts** page needs that password.

Close the game to stop everything. Your heroes are saved on your PC. If something goes wrong, see [Troubleshooting](#troubleshooting-and-sharing-a-report).

### Unpack your Switch game

TownPortal needs the game's files, not the package from the console. You need the base game, its 2.7.7 update and the keys of your own Switch. TownPortal never asks for keys and cannot unpack the game for you.

Follow [Extract the 2.7.7 update with hactool](https://github.com/loremipsum1077/NSDiablo3Decomp/blob/HEAD/AGENTS.md#1-extract-the-277-update-with-hactool), including its last step for the RomFS, which takes about 16 GB. Stop there; TownPortal does the rest. You should have one folder like this, and that is the folder to choose:

```text
2.7.7\
  exefs\   main and a few small files
  romfs\   CPKs and other folders
```

### Prepare the original games

- **PC game 1.0.8.16603.** Battle.net installs only the current version, so you need an installation that you kept from that time. Choose the folder that holds `Diablo III.exe`. TownPortal plays a copy of it.
- **PS3 game.** It must be the European disc, BLES01921, version 01.00, without an update. Copy the files out of your disc, so that you have a folder with `PS3_GAME` in it. Then decrypt `PS3_GAME\USRDIR\EBOOT.BIN` with **Decrypt PS3 Binaries** in [RPCS3](https://rpcs3.net). It puts the result, `EBOOT.elf`, beside it, where TownPortal looks for it.

The original game has no **Host** or **Join** yet. You make its heroes on the Play page.

## What’s new in the next version

- **Set up** is one page: choose the version and its two games, then play.
- You can choose the **original Diablo III**, 1.0.8, beside the current one.

## Added in 0.2.1

- **Play** gets the server files and builds the game server on your PC, and builds it again when an update needs it. You only choose your PC client and your unpacked Switch 2.7.7 game.

## Added in 0.2.0

- **Play** starts the local servers and your PC client and stops them when the game closes. Choose **Host** or **Join** to play with friends on a home network or a private network such as Tailscale.
- **Accounts** lists the local accounts and heroes, and manages names and passwords. **Logs** shows each run and writes a bug report with paths and names taken out.
- **Seasons & events** and **Server rules** change the season, event buffs, experience and drop rates for your own server.

## Added in 0.1.4

- **Setup** can move, locate, repair, uninstall or reinstall Sanctuary while keeping the workspace and backups.
- **Data Packs** can review updates, install dependencies together and restore an earlier pack selection. [Try the offline update and rollback walkthrough](PACKS.md#try-an-update-and-rollback-offline).
- New installations use one native `d3sanctuary.exe` for management and data. TownPortal still verifies the companion file for older installations that recorded one.

## More setup options

**More setup options** in the guide is for another installation folder, your own server, or data for testing. It goes through the installation, the PC client, the game data and a review. **Finish setup** checks the installed server, runs its health checks and a short offline test. You can finish without games and add them later on the Play page.

Closing the guide saves your page and choices. If you cancel during installation, try again: finished work is checked and reused.

## Resume unfinished changes

The first-run guide saves each edit and remembers your step. In an existing workspace, **Setup**, **Data Sources** and **Data Packs** keep one local draft per workspace. A draft includes folder paths and pack choices. It stays separate from the active server settings, backups and support reports.

- When leaving an edited page, choose **Keep editing** to return or **Discard changes** to leave. On exit you can also choose **Keep draft & exit**.
- After an interruption, **Resume draft** reopens the editor for review. Save or apply when ready. **Discard draft** keeps your saved settings. If the workspace settings changed or the draft is unreadable, TownPortal uses your saved settings.
- A pack import that reached the review screen reopens as a pack folder. Review the order and choose **Save packs**. Copies retained across a restart may remain in local pack storage after discarding.
- Restart interrupted scans, builds and installs manually. Temporary searches, workspace names in progress and backup notes are outside draft recovery.

## Installation choices

| Option | What happens |
| --- | --- |
| Express | Installs the included native server under `%LOCALAPPDATA%\D3TownPortal\Server`. |
| Custom | Installs the same build in a dedicated writable folder you choose. |
| Existing | Runs a trusted `d3sanctuary.exe` with built-in data support in place. |
| Developer (Advanced mode) | Builds the management target from a trusted local D3Sanctuary checkout with CMake and Visual Studio C++ tools. |

Express and Custom compare SHA-256 hashes of the embedded and installed files. This checks copy integrity. It does not authenticate the publisher. TownPortal refuses to overwrite an unrelated executable. When repairing a changed copy of the same managed build, it first preserves the old file with a `.bak` suffix. For a managed installation use **Upgrade server** when offered. For an unrelated installation choose Existing or install into another folder.

The current development executable has no Windows Authenticode signature. Update manifests have a separate publisher signature. No game data is bundled.

## Manage or recover Sanctuary

Open **Setup** in the workspace you want to change. Stop Sanctuary first. If the installation disappears, **Home** also offers recovery actions. Your workspace remains available, including its data sources, pack selection and backups.

- **Move** creates a new `Sanctuary` subfolder in the destination you choose. Select a parent folder without an existing subfolder of that name. TownPortal copies the server, checks the saved hash and server health, then switches the workspace. A canceled or failed copy keeps the original selection.
- **Locate** reconnects an installation moved outside TownPortal. Choose the folder with `d3sanctuary.exe` or the installation root containing the saved versioned build. The server must match the recorded hash before launch. The reconnected copy is treated as external. For a different trusted build use **Existing** instead.
- **Repair** installs the bundled build in a fresh managed folder under TownPortal’s local storage. This can change the version. The old files remain available. To recover the exact previous build, use **Locate**. If Home also reports a missing instance, use **Restore** to initialize it.
- **Uninstall** disconnects this workspace and keeps it on Home. Use **Reinstall** or **Locate** to reconnect. This does not uninstall TownPortal.

**Move** and **Uninstall** remove the original `d3sanctuary.exe` only when TownPortal recorded creating it, verifies its hash and finds no other workspace that needs it. A neighboring `d3data.exe` is left alone unless the installation explicitly records and verifies that legacy file. Older installations without ownership records, shared copies, externally managed files and changed files stay in place. Other workspaces, including removed workspaces and their backups, can protect an installation. No containing folder, unrelated file, game installation, pack folder or instance data is removed. These actions do not move your instance or settings to the destination drive.

If the data configuration is damaged, you can still repair or disconnect the server. The configuration file stays in place. Review **Data Sources** and **Data Packs**, then save the correct selections.

TownPortal saves a settings snapshot before switching. When a backup points to a missing installation after a move, restoring it can reuse the current verified build with identical hashes. Settings backups contain references to installations and data. They cannot recover files lost outside TownPortal.

## Update TownPortal

Open **Settings → TownPortal updates**. The development build works offline. Choose **Choose update folder…** and select the folder containing both `update.json` and `D3TownPortal.exe`. **Check for updates** also looks in an `updates` folder beside the launcher when no public feed is configured.

Review the version and size, then choose **Update & restart**. Finish edits and stop an active server first. Keep TownPortal in a writable folder. You can cancel during download. The launcher verifies the signed version, length and SHA-256 digest, replaces the executable at its original path and runs an offline check in a temporary profile. If verification fails or the new app exits before opening, the helper attempts to restore and reopen the previous build. A live but unresponsive app is left running. The old executable remains beside the launcher as `*.previous` after success. Keep it for manual recovery or remove it once satisfied.

Profiles, packs, settings and the installed Sanctuary server stay in place. Use **Upgrade server** separately when ready. Builds with an HTTPS feed offer **Check at startup** in Settings. This optional check only looks for a newer version. Installation always needs confirmation.

## Upgrade Sanctuary

When a newer TownPortal package includes a newer Sanctuary server, **Home** and **Setup** offer **Upgrade server** for managed Express and Custom installations. Stop the instance first, then click once. Existing and Developer installations stay under your control. No release feed or separate download is needed.

TownPortal compares the Sanctuary version first, then the package revision for development builds with the same version. Identical server hashes suppress the offer. Earlier installations without revision metadata show **Different bundled build available** for a changed build at the same version because their exact age is unknown.

TownPortal backs up the open workspace and stages the server under `TownPortal-builds` in the installation folder. It checks the server hash, the reported version, instance health, the offline simulation and whether the new server can open your saved selection. Only then does it switch the workspace to the verified build. A failed or canceled check leaves the previous selection in place. Fix any reported folder or pack issue and retry.

The old files are retained for rollback. To undo a successful upgrade, open **Backups** and restore **Before server upgrade**. Other workspaces continue using their selected builds. Upgrading another workspace that shares the same installation reuses the verified files. Keep the build folders used by your workspaces and backups.

## Find games

Choose **Find games…** in the setup guide, on **Play** or under **Data Sources**. Browse to a parent folder such as `C:\Games` to start scanning. You can also type a path and choose **Scan folder**. Turn off **Include standard Windows PC locations** to omit the extra check in Program Files.

TownPortal shows separate PC, Switch and PS4 matches, including duplicate installations. Paths inside the games folder are shown relative to it. Hover over a result for the full path. A single compatible option is preselected for an empty slot. Choose up to one PC and one console per workspace, then **Use selection** during setup or **Save selection** in an existing workspace. Use separate workspaces to switch between console sources. Unselected saved sources and custom packs stay in place.

The scan checks file layouts without starting games or unpacking packages. The console layout check does not establish gameplay coverage. Home checks available definitions after setup. The search skips linked subfolders and stops at 24 levels, 20,000 folders or 100 results. Choose a narrower folder if a scan reaches a limit. For loose exports or ambiguous layouts, use the manual console options.

## Optional sources

Console users supply an already unpacked 2.7.7 game folder. Finish any required decryption and unpacking outside TownPortal. TownPortal never requests keys or unpacks console packages. Leave the game’s internal CPK archives in place. Custom packs work independently.

- **PC client** checks default Windows installation folders, the active 2.8.0.99920 manifest, storage configuration, indexes and archives. Skip if you have another version.
- **Switch** accepts a prepared 2.7.7 `romfs` or its parent.
- **PS4** accepts a merged folder or separate matching base and update folders. You can select the parent if it contains a single CUSA title folder. Setup detects adjacent `-patch` and `-UPDATE` directories. The update takes precedence for overlapping archive names.
- **Custom packs** work with or without console folders. Select a directory containing [schema 1 packs](PACKS.md). Use **Data Packs → View sources** to inspect the resolved values. Try [the examples](examples/packs) and search for `patrol`.

## Game data configuration

Use **Choose folder** during setup or under **Data Sources → Console data**. TownPortal recognizes common Switch and PS4 layouts, including a single PS4 base game beside its update. If the platform is ambiguous, select Switch or PS4 manually. Setup recognizes a direct archive layout, `romfs` or `game/romfs`. It looks for the matching external `coretoc.dat` in the update, game and selected folders, including their `metadata` subfolders. You can also choose an index manually. **Home → Browse game files** searches the plain file directories of the selected archives even without an external index. Search for a name or category such as `Monster/`, `AIBehavior/` or `TreasureClass/`. Each result identifies its archive and directory entry. Multiple archives can list the same file. Names alone cannot establish IDs, effective patch priority or gameplay values.

### Import an existing loose export

Select **Choose folder** and point at the category folders, their parent, or a project containing `save/2.7.7/loose`. The importer also checks `metadata`, `definitions`, `pack`, `loose` and `2.7.7/loose` under the chosen folder. Use **Loose** to select this mode explicitly. Both platforms use the same reader. No checkout, external program, game archive or keys are required for a loose import.

Gameplay records such as `Monster/10.mon`, `Worlds/102100.wrl` and `GameBalance/*.gam` are registered by embedded ID. Sanctuary opens the requested file on demand. Numbered media files stay linked by filename ID. Language variants such as `Font/enUS/72350.fnt` remain separate and count once in ID coverage. Later folders in the search order take priority for the same ID and language. Enabled custom packs take priority over the imported data.

**Home → Browse game files** shows the current files. An optional matching `coretoc.dat` enables comparisons against the complete list of indexed IDs. Missing means no matching loose file or enabled pack was found. Without an index, importing still works and coverage stays unknown. A project checkout with only source, symbols or archives does not supply loose records. Keep your configuration and runtime files private.

**Finish setup**, **Save source** and **Save packs** write the instance’s `data-sources.json`. TownPortal uses the launcher’s local readers for live previews. It no longer prepares private copies of game data or writes provider tables. Old files under `prepared` are left untouched and ignored.

At startup Sanctuary uses its native data reader to validate the selected sources, resolve enabled packs in saved priority order and register loose files. The server holds this selection until it stops. Restart to apply changes. Keep the original game and pack folders accessible.

Console checks include `CPKs/Common.cpk` and `Update/CPKs/Patch2_7_7.cpk`. Archive directories are searchable. Archive payloads do not supply gameplay values. The synthetic process loads the configured provider, while marker and walk simulations use their own fixtures.

### Check game data on Home

After you save console data or packs, Home checks the saved selection with Sanctuary. The two workspace requirements cover installation and instance setup. Game data is optional. If the server is running, restart it to apply changes.

Choose **Review issues** or **View report** to compare indexed IDs, readable records, decoded definitions and usable definitions. **View coverage** opens the category breakdown. Missing indexed IDs can include media. A raw-only record uses a format Sanctuary cannot decode yet. Neither case indicates a broken installation.

For an invalid or blocked record, the report shows up to 12 examples with the winning source and a dependency when relevant. **Review packs** highlights the pack to check. **Review folder** opens console selection. Save to recheck. Disabling a pack lets the next provider supply that record. Sanctuary checks the winning record only.

Home checks up to 2,048 selected records automatically. Larger selections offer **Check records** because a full scan opens every selected file, including media. You can stop a check or leave Home. For an older managed build choose **Upgrade server** when offered to enable detailed reports.

### Test a record in Sanctuary

After saving, open **Diagnostics → Check data**. Leave the field empty to see totals, or enter a record key such as `behavior/patrol` or `sno.25/10`. The same native server reads the selected record and reports its source type, size, definition status and row count when available. A missing winning file raises an error. Disable that provider to use the next source. An indexed ID alone supplies no bytes.

Diagnostics tests the latest saved configuration. **Developer tools** shows the counts from the running process at startup. For an older managed build, choose **Upgrade server** on Home when available. The first run imports existing source choices.

## Windows desktop

Open **Settings** during setup or in any workspace and scroll to **Windows desktop**.

- **Minimize to system tray** is off by default. Turn it on to keep TownPortal running without a taskbar button when minimized. Click its icon in the Windows notification area (check hidden icons too), or right-click for **Open TownPortal**, **Logs & support** and **Exit TownPortal**. Closing the main window still exits and stops any test server started by TownPortal.
- **Create desktop shortcut** adds D3TownPortal to your Windows desktop. Put the executable in its permanent folder first. If you move it later, remove the old shortcut and create a new one. An existing shortcut is never overwritten.
- Launching TownPortal again brings the running window back, including from the tray. Your current form and workspace stay open. The second copy sends only an activation request to the same Windows user and session.

## Application settings and accessibility

Open **Settings** during setup or from any workspace. **Done** returns to your previous form. Changes save immediately for your Windows user in `preferences-v1.json` and apply across workspaces. Restoring a backup leaves these preferences alone. **Reset app preferences** restores the defaults without changing your game data or workspace.

- **Interface size** ranges from 100% to 200% in addition to Windows display scaling. Scroll to reach offscreen controls at larger sizes. Settings switches to a compact layout when space is tight.
- **High contrast** uses dark surfaces, bright labels and stronger outlines. **Reduce motion** replaces the animated progress bar with a steady indicator during tasks.
- Pick a startup page or keep Home. Unfinished setup always resumes first. **Remember window size** restores the normal size or maximized state on launch. Advanced mode remains a separate choice in each workspace.

| Main window shortcut | Action |
| --- | --- |
| Ctrl + comma / Esc | Open Settings / return to the previous form |
| Ctrl + plus / Ctrl + minus | Increase / decrease interface size |
| Ctrl + 0 | Restore 100% zoom |
| Tab / Shift + Tab | Next / previous control |
| F6 / Shift + F6 | Move between navigation, content and action areas |
| F1 | Open Logs & support |

## Workspaces and backups

Click the workspace name at the top of the sidebar. The first workspace is **Default**. Existing installations keep their settings and original instance folder. TownPortal opens the last selected workspace when you return.

- **New workspace** starts without game data, a PC client or packs. **Duplicate** starts with the current saved selections and pack order. Both set up an independent Sanctuary instance using the current verified installation. You can select another installation under **Setup**.
- **Open** switches to another workspace. Stop a running instance first. **Rename** changes the display name. **Remove** hides an inactive workspace after confirmation. **Recover** returns it to the list with its backup history. Default stays available. Removal leaves all files in place.
- **Export** writes a JSON file with the workspace name, PC path, console and update folders, index and pack selections. Keep it private because it includes local paths. **Import** previews these references and creates a new workspace using your local server. Choose a unique name. Review any missing folders on Home after moving between computers.

Open **Backups** for the current workspace. **Back up now** takes a quick snapshot. **Backup options** lets you add a name and notes or set a history limit. **Restore** compares the saved settings with your current ones before you confirm. To undo a restore, select **Before restore**. **Delete** permanently removes one snapshot after confirmation.

- Local snapshots reference your server installation, game folders and pack files. They record settings and priority. Changes to shared files affect every workspace using them. Game files and character saves are excluded.
- TownPortal takes automatic snapshots before changes to sources or packs, setup, upgrades and restores. History is unlimited by default. A limit of 1–1,000 trims older settings and restore snapshots immediately and on future automatic backups. Manual and imported backups, setup and upgrade snapshots, and the latest undo survive trimming. Set 0 to stop trimming.
- **Export** on a snapshot creates a portable ZIP containing local paths, notes and pack choices. Optionally include the current contents of all selected folder packs including disabled packs and their declared resources. ZIP limits are 256 MiB compressed and unpacked, 4,096 entries, and 16 MiB per JSON file. Keep exports private.
- **Import ZIP** adds a snapshot to history using the destination workspace’s installed server. Included packs are copied into separate managed storage. Review paths before restoring and reselect any missing folders in Data Sources. Import only trusted files.
- **Storage** shows snapshot, managed pack and versioned server sizes across workspaces. It checks active, inactive and removed workspaces and their backups before offering to remove unused server builds, then checks again after confirmation. Only matching two-file builds in TownPortal-builds under known installation roots qualify. Unreadable history blocks cleanup. Base installations, external folders and pack files are left alone because exported settings can still reference them.

## Local workspace

After the first setup, TownPortal opens **Home**. The sidebar stays available as you move between workspace pages.

| Page | Actions |
| --- | --- |
| Play | Starts the login server, TLS front, game server, gateway and the PC client, shows each step as it starts, and stops them all when the game closes or you press **Stop**. It writes `play.json` in the workspace from the PC client and Switch game data in Data Sources. The first time, and after an update that needs it, it also [builds the game server](#the-game-server). **Players** picks who plays: just you; **Host**, where up to three friends join this PC at one of its private network addresses (home network, or a private network such as Tailscale, ZeroTier or WireGuard; nothing is opened to the internet, and everyone signs in with an account and password from Accounts); or **Join**, which runs only the game client, pointed at the host's address. |
| Accounts | Lists the local accounts and their heroes with class, level, hardcore and last played time. Reading is safe while the game runs. Creates, renames and deletes accounts and sets or removes their passwords, so friends can sign in on the game's login page as themselves. Passwords go to the server over standard input and are stored only as salted hashes. Deleting an account also deletes its heroes and waits until play has stopped. |
| Seasons & events | Turns on the game's own season and event switches for this workspace: the season number and state, the Darkening of Tristram, community event buffs (bonus experience, gold and legendary find, double goblins, bounty bags, blood shards and keystones, Royal Grandeur, Legacy of Nightmares) and season themes. They are saved by `d3sanctuary settings` and used the next time Play starts the game server. |
| Logs | Shows each play run's log per program (the ten newest runs are kept) and creates a bug report zip with paths and names replaced. Read the zip before you share it. |
| Backups | Name, compare, restore and transfer backups, set history limits or review unused builds. |
| Home | **Recheck** verifies the installed server, local instance and selected sources. Both required checks can pass with no optional data. **Fix** opens the affected page. **Restore** runs instance setup again if the configuration is missing. |
| Setup | Change or repair the installation without reselecting optional data. |
| Data Sources | Save PC and console selections independently. Select a matching 2.7.7 `coretoc.dat` to enable record-level comparisons. |
| Data Packs | Browse the [offline community catalog](PACKS.md#browse-community-packs), [update packs with dependencies and roll back](PACKS.md#try-an-update-and-rollback-offline) or drop JSON or ZIP files to [install packs](PACKS.md#install-a-pack), review conflicts, choose which pack wins and preview console overrides. |
| Data Coverage | Compare enabled packs with your console index. Filter by category, review remaining IDs and inspect the winning provider for each replacement. |
| Diagnostics | Run checks, view recent events, copy a status summary or preview a support report. |
| Settings | Adjust interface size, contrast, motion, startup page and window size. Manage tray behavior, desktop shortcuts and local storage. |

Save changes before leaving an editor. Switching pages discards unapplied edits. Clearing a source disconnects the folder and keeps its files.

**Advanced mode** is off by default. The switch at the bottom of the sidebar is available on the welcome page and in the workspace. It remembers your choice and reveals the Developer installation option and **Developer tools** page. The tools include the marker and walk simulations and synthetic process controls. Stop a process started here before hiding the tools or changing installation paths. Closing the app requests shutdown of a process it started.

Settings are under `%LOCALAPPDATA%\D3TownPortal`. The default workspace keeps `setup-v1.json` and `instances\default`. The workspace list and active ID live in `workspaces-v1.json`. Other profiles live under `instances\<id>` and configuration snapshots under `backups\<id>`. The first run imports earlier `sources.json` and `executable.txt` choices when available. Keep this folder private. Never remove instance lock files to force a restart.

## The game server

The game server is recovered game code, so it is never part of a download. TownPortal builds it on your PC, from public source and the tables in your own Switch game, when you press **Set up and play**. It needs:

- your unpacked Switch 2.7.7 game with both `exefs` and `romfs`,
- the internet and 2 GB of free disk space for the first build,
- Microsoft's free C++ build tools with Clang. If they are missing, Play shows **Install build tools**, which starts Microsoft's own signed installer. Windows asks for your permission, and the download is several GB.

TownPortal gets the NSDiablo3Decomp source at a fixed commit, Python and protoc from their public addresses and checks each one against an expected hash. The D3Sanctuary source and the guarded launcher come inside TownPortal. The build script also gets SIMDe and SQLite, with fixed hashes. When a TownPortal update brings a newer server, the next Play builds it again and compiles only what changed.

Everything is in `%LOCALAPPDATA%\D3TownPortal\game-server`, shared by all workspaces, with `build.log` for the last build. It holds files made from your game, so keep it private. You can delete the folder while TownPortal is closed; the next Play makes it again. Heroes are kept elsewhere.

In **Advanced mode**, **Use my own server folders** on the Play page runs a server you built in your own D3Sanctuary and NSDiablo3Decomp checkouts instead.

## Troubleshooting and sharing a report

Open **Logs & support** from the sidebar, including during first setup. Leave it open while retrying an action. Filter by severity or search the event titles and suggested fixes. Select a row and choose **Copy event** to share just that result.

Choose **Create support report** here or in **Diagnostics**. Review the text, then choose **Copy report** or **Save as file…**. The preview stays fixed while new events arrive. Go back to the log and create another preview to refresh it. Nothing is uploaded.

Reports contain numeric versions, installation and source types, latest recorded checks and up to 40 recent events from this workspace. TownPortal builds the text from known event codes. It excludes timestamps, personal names, paths, command output, exception messages, pack names and file contents. Share the reviewed text only. Workspace exports, screenshots of other pages and the separate developer build.log can contain personal information.

Each workspace keeps up to 500 events in the viewer. Local event files under `logs/<workspace-id>` rotate at 128 KiB with one previous file retained. If storage is unavailable, new events remain visible in memory. These are launcher and Sanctuary management events, not a transcript of a running game.

## Build from source

See [Windows releases](RELEASING.md) for GitHub Actions, required Sanctuary source, signing and draft releases.

This repository contains source code. Packaging requires PowerShell 7, Windows x64, the .NET 10 SDK, Git, CMake 3.20+, Visual Studio Desktop development with C++, and a trusted D3Sanctuary checkout. Place the two repositories side by side or pass `-Source` to the script.

```powershell
.\Build.ps1 -Test
```

The script packs the checkout's last commit and its guarded launcher as Play's server files, builds the native `d3sanctuary` target with the static MSVC runtime, restores Avalonia dependencies, runs the requested tests and publishes `dist\D3TownPortal.exe`. It checks the packaged executable with `--verify-package` in a temporary profile. Exit code 0 means installation and diagnostics passed. Use `-NoRestore` only after restoring packages. Build outputs are ignored by Git.

A local development build verifies `D3TownPortal.exe` and its signed `update.json` manifest and writes `SHA256SUMS` in `dist`. Keep a copy of an older launcher outside `dist` and build a newer one with `./Build.ps1 -AppVersion 0.2.2 -NoRestore` to exercise folder updates. Use three numeric version components and increase the version for each release. The development key is generated once at `local/update-dev.pk8` and ignored by Git. Keep it private. Replacing it changes which packages existing builds accept.

For public distribution use a dedicated RSA key of at least 3072 bits in PKCS#8 DER format outside the checkout. Provide its path via `-SigningKey` and a stable HTTPS directory ending in a slash via `-UpdateFeed`. Use direct HTTPS files or a public GitHub Releases download URL. Redirects are restricted to GitHub release hosts. Publish the executable first and the matching manifest last. Keep the same signing key for future versions. Distribute the initial trusted build separately when switching from development to public keys.

The C# suite uses scratch workspaces and synthetic sources to exercise installation recovery, pack dependencies, rollback, upgrades, backup imports, management commands and headless Avalonia controls. After a test build, run additional checks from the repository root.

```powershell
$checks = ".\tests\bin\Release\net10.0\win-x64\Checks.exe"
& $checks --installations  # Installation checks only
& $checks --developer      # Full suite plus a CMake build from the sibling checkout
& $checks --desktop-smoke  # Requires an interactive Windows desktop
python -B -m unittest discover  # Optional Python prototype tests
```

The optional `--pc` check inspects a locally detected client. The default checks require no game files.

The original Python prototype is retained for comparison and optional full-host diagnostics. Its independent **Test console server** action requires the sibling's `tools/local_server_smoke.py` and full host. The last PS4 checks failed during initialization. The packaged desktop application has no Python dependency.

## License

D3TownPortal is under the [MIT license](LICENSE). What a released `D3TownPortal.exe` carries of others' work, including the bundled D3Sanctuary server (GPL-3.0-or-later), is in [THIRD-PARTY-NOTICES.md](THIRD-PARTY-NOTICES.md).

The license covers only the code written in this repository. It grants nothing for Diablo III, its data or its assets, which stay the property of their owners.

This project is not affiliated with or endorsed by Blizzard Entertainment.
