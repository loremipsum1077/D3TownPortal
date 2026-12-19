# D3TownPortal

A Windows x64 desktop setup guide for D3Sanctuary. The packaged app includes Avalonia, the .NET runtime and a local development build of Sanctuary's management CLI. It can set up and test a private instance offline. Gameplay is still in development.

## First run

1. Open **D3TownPortal.exe**. In a locally packaged checkout it lives in `dist\`. You can copy that one file to another folder. No terminal, Python, Git, compiler or separate .NET installation is needed to use Express.
2. Choose **Review Express setup**. Check the proposed location. Use **Edit** to add optional data or **Fix** to correct a problem.
3. Choose **Finish setup**. TownPortal verifies the installed file, runs the management setup and health checks, then tests a 120-tick offline simulation. **Setup complete** means the local workspace is configured. It does not indicate a playable game.

Choose **Step by step** for a guided walkthrough. Closing the guide saves your current page and choices on this computer. Reopening it returns to that point. If you cancel during installation, retry from Review. Setup rechecks completed work and reuses an identical installed executable.

## Installation choices

| Option | What happens |
| --- | --- |
| Express | Uses the included management build under `%LOCALAPPDATA%\D3TownPortal\Server`. |
| Custom | Installs the same build in a dedicated writable folder you choose. |
| Existing | Runs a trusted `d3sanctuary.exe` in place after confirmation. |
| Developer (Advanced mode) | Builds the management target from a trusted local D3Sanctuary checkout with CMake and Visual Studio C++ tools. |

Express and Custom compare SHA-256 hashes of the embedded and installed files. This checks copy integrity. It does not authenticate the publisher. TownPortal refuses to overwrite an unrelated executable. When repairing a changed copy of the same managed build, it first preserves the old file with a `.bak` suffix. If a different build is present, choose Existing or install into another folder.

The current package is an unsigned development build. It does not contact a release feed or automatically update. No game data is bundled.

## Optional sources

Console users supply an already unpacked 2.7.7 game folder. Finish any required decryption and unpacking outside TownPortal. TownPortal never requests keys or unpacks console packages. Leave the game’s internal CPK archives in place. Custom packs work independently.

- **PC client** checks default Windows installation folders, the active 2.8.0.99920 manifest, storage configuration, indexes and archives. Skip if you have another version.
- **Switch** accepts a prepared 2.7.7 `romfs` or its parent.
- **PS4** accepts a merged folder or separate matching base and update folders. You can select the parent if it contains a single CUSA title folder. Setup detects adjacent `-patch` and `-UPDATE` directories. The update takes precedence for overlapping archive names.
- **Custom packs** work with or without console folders. Select a directory containing [schema 1 packs](PACKS.md). Use **Data Packs → View sources** to inspect the resolved values. Try [the examples](examples/packs) and search for `patrol`.

## Automatic preparation

Use **Choose folder** during setup or under **Data Sources → Console data**. TownPortal recognizes common Switch and PS4 layouts, including a single PS4 base game beside its update. If the platform is ambiguous, select Switch or PS4 manually. Setup recognizes a direct archive layout, `romfs` or `game/romfs`. It looks for the matching external `coretoc.dat` in the update, game and selected folders, including their `metadata` subfolders. You can also choose an index manually. **Home → Browse game files** searches the plain file directories of the selected archives even without an external index. Search for a name or category such as `Monster/`, `AIBehavior/` or `TreasureClass/`. Each result identifies its archive and directory entry. Multiple archives can list the same file. Names alone cannot establish IDs, effective patch priority or gameplay values.

### Import an existing loose export

Select **Choose folder** and point at the category folders, their parent, or a project containing `save/2.7.7/loose`. The importer also checks `metadata`, `definitions`, `pack`, `loose` and `2.7.7/loose` under the chosen folder. Use **Loose** to select this mode explicitly. Both platforms use the same reader. No checkout, external program, game archive or keys are required for a loose import.

Gameplay records such as `Monster/10.mon`, `Worlds/102100.wrl` and `GameBalance/*.gam` are stored as compressed binary data under their embedded IDs. Numbered media files stay linked by filename ID. Language variants such as `Font/enUS/72350.fnt` remain separate and count once in ID coverage. Later folders in the search order take priority for the same ID and language. Enabled custom packs take priority over the imported data.

**Home → Browse game files** shows built and linked files. An optional matching `coretoc.dat` enables comparisons against the complete list of indexed IDs. Missing means no matching loose file or enabled pack was found. Without an index, importing still works and coverage stays unknown. A project checkout with only source, symbols or archives does not supply loose records. Keep prepared catalogs private.

**Finish setup**, **Save source** and **Save packs** prepare selected data. TownPortal checks available space, verifies each temporary file and replaces the previous catalog for that source only after verification. Retry rechecks inputs and reuses completed matching catalogs. After editing files elsewhere, use **Home → Recheck → Prepare data** if prompted.

Keep `%LOCALAPPDATA%\D3TownPortal\prepared` private. It holds local paths, indexed names and IDs, and winning pack values in separate console and pack JSON files. Archives and external resources stay in place and are tracked by path, size and modification time. Disconnecting a source leaves its inactive catalog on disk. Data Coverage reads the current sources directly.

Console checks cover nonempty archives, `CPKs/Common.cpk` and `Update/CPKs/Patch2_7_7.cpk`. Setup reads file directories, loose gameplay definitions and any supplied index. It does not decode archive payloads, launch the retail game or test the console host. The simulation still uses synthetic data. Sanctuary can load individual saved records through its data provider.

### Test a record in Sanctuary

After saving, open **Diagnostics → Check data**. Leave the field empty to see totals, or enter a record key such as `behavior/patrol` or `sno.25/10`. The bundled management executable reads the selected record and reports its source type and size. A missing winning file raises an error. Disable that provider to use the next source. An indexed ID alone supplies no bytes.

The private `prepared` folder includes `console.d3p` and `packs.d3p`. They contain absolute file references and pack values. Keep the original folders connected. If you have an earlier managed build, use **Setup → Custom** with an empty installation folder to install the new executable. Use **Home → Recheck → Prepare data** to update an existing workspace.

## Local workspace

After the first setup, TownPortal opens **Home**. The sidebar stays available as you move between workspace pages.

| Page | Actions |
| --- | --- |
| Home | **Recheck** verifies the installed server, local instance and selected sources. Both required checks can pass with no optional data. **Fix** opens the affected page. **Restore** runs instance setup again if the configuration is missing. |
| Setup | Change or repair the installation without reselecting optional data. |
| Data Sources | Save PC and console selections independently. Select a matching 2.7.7 `coretoc.dat` to enable record-level comparisons. |
| Data Packs | Toggle packs, move higher priorities to the top and preview winning records, console archives and overrides before saving. |
| Data Coverage | Compare enabled packs with your console index. Filter by category, review remaining IDs and inspect the winning provider for each replacement. |
| Diagnostics | Run the checks again or copy a status summary without paths and error messages. |
| Settings | Review the current mode and open the local settings folder. |

Save changes before leaving an editor. Switching pages discards unapplied edits. Clearing a source disconnects the folder and keeps its files.

**Advanced mode** is off by default. The switch at the bottom of the sidebar is available on the welcome page and in the workspace. It remembers your choice and reveals the Developer installation option and **Developer tools** page. The tools include the marker and walk simulations and synthetic process controls. Stop a process started here before hiding the tools or changing installation paths. Closing the app requests shutdown of a process it started.

Settings are under `%LOCALAPPDATA%\D3TownPortal`. The guide saves a single workspace in `setup-v1.json`. The instance uses `instances\default`. The first run imports earlier `sources.json` and `executable.txt` choices when available. Keep this folder private. Never remove instance lock files to force a restart.

## Build from source

This repository contains source code. Packaging requires Windows x64, the .NET 10 SDK, CMake 3.20+, Visual Studio Desktop development with C++, and a trusted D3Sanctuary checkout. Place the two repositories side by side or pass `-Source` to the script.

```powershell
.\Build.ps1 -Test
```

The script builds only the independent management target with the static MSVC runtime, restores Avalonia dependencies, runs the requested tests and publishes `dist\D3TownPortal.exe`. It checks the packaged executable with `--verify-package` in a temporary profile. Exit code 0 means installation and diagnostics passed. Use `-NoRestore` only after restoring packages. Build outputs are ignored by Git.

The C# checks exercise synthetic source fixtures, collision protection, repair, resume, pack resolution, management commands and the Avalonia controls in a headless window. Run the compiled checks with `--pc` to inspect a locally detected PC client or `--developer` to exercise a real CMake build from the sibling checkout.

The original Python prototype is retained for comparison and optional full-host diagnostics. Its independent **Test console server** action requires the sibling's `tools/local_server_smoke.py` and full host. The last PS4 checks failed during initialization. The packaged desktop application has no Python dependency.
