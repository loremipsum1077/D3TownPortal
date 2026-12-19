# D3TownPortal

A Windows desktop launcher for D3Sanctuary's management CLI v1. Use it to build the CLI, set up one local instance and check that it starts and stops. The offline tests need no game installation.

**Play stays disabled.** A synthetic process reports a heartbeat. The CLI cannot yet verify a retail client or report a ready world. This launcher does not run the separate loopback listener or headless probe, manage saves or connect to online services.

## First run

1. Install Python 3.10+ with Tcl/Tk and the `python` command on PATH. There are no pip dependencies.
2. Keep trusted D3TownPortal and D3Sanctuary checkouts side by side, or have a trusted management executable available.
3. Double-click **Launch.cmd** or run `python portal.py`. The launcher automatically runs **Check** on a discovered executable.
4. The data wizard opens on first launch. For a quick demo clear the PC field, select **None**, choose [examples/packs](examples/packs) and click **View records** on the review page. Search for `patrol` to see the summer override. **Finish** saves choices locally. **Cancel** leaves the previous profile untouched.
5. If needed, choose **Browse** for an existing `d3sanctuary.exe` or **Build from source** for the sibling checkout. Building needs CMake 3.20+ and a C++17 compiler. Visual Studio 2022 Build Tools with Desktop development with C++ and CMake tools works. The build targets only `d3sanctuary` under `build/sanctuary`. Look in that directory for `build.log` on failure.
6. Choose **Set up instance** when prompted, then **Start synthetic**. Expect “Synthetic process running”. **Stop** requests an orderly shutdown. Closing the window stops a process started here. An instance discovered already running stays up unless you explicitly select **Stop**.

## Data setup

Reopen **Data setup** to edit or recheck sources. The wizard saves paths in `%LOCALAPPDATA%\D3TownPortal\sources.json`. Use private folders outside Git. Keep game data, custom files, logs and profiles private.

| Source | What to select | What TownPortal checks |
| --- | --- | --- |
| Windows (optional) | Installation containing `.build.info` | Suggests standard install locations. Runs the sibling's `tools/data_inventory.py` to check build metadata and storage. |
| Switch | Updated 2.7.7 `romfs` or its parent | Requires nonempty `CPKs/Common.cpk` and `Update/CPKs/Patch2_7_7.cpk`. Tested with synthetic folders only. |
| PS4 | Merged folder, or a base plus its matching 2.7.7 update | For split folders both have `CPKs` and the update also has `Update/CPKs`. Browse suggests adjacent `-patch` or `-UPDATE` folders. Different CUSA IDs in the two folder names are rejected. |
| Custom | A folder of [data packs](PACKS.md) | Checks structure and conflicts, resolves records and previews the result. Works without either console. |

Use already prepared folders. The wizard does not extract game images. The marker is a layout check only. It cannot authenticate the platform, patch contents or exact version. The PS4 path follows the base/update precedence documented in NSD3Recomp's `docs/PS4-ONLY.md`. No Recomp code is required.

**Test console server** runs the sibling's optional `tools/local_server_smoke.py` against the full host. See D3Sanctuary's `docs/LOCAL-SERVER-TEST.md` for the separate host build. Split PS4 input uses a temporary directory of links with updates taking precedence. Use a merged folder if symlinks are unavailable and the files and temporary folder cannot share hard links. The host reads these inputs in place. Custom packs and PC data are excluded from this check.

Local PS4 testing found 50 base archives after merging and 85 patch archives. Both merged and split runs failed the full smoke test. The merged host reported `AppInitialize` with code `c000001d`. These counts are observations, not requirements. A failed test still allows saving paths. Neither saving nor a successful smoke test enables Play.

Try **Run marker test** or **Run walk test** before or after setup. Each runs a separate 120-tick simulation. The marker ends at [5, 1] after four moves. The walk ends at [3, 0] after seven moves and five rejections.

## Local state and recovery

Browse and Build remember the executable in `%LOCALAPPDATA%\D3TownPortal\executable.txt`. Otherwise discovery checks the launcher build first, then the sibling's staged, Release and single-configuration builds. Rebuild after changing the sibling source. Only use checkouts and executables you trust.

Management data lives in `%LOCALAPPDATA%\D3TownPortal\instances\default`. Only the CLI manages its files. The launcher reads JSON events from the foreground process and checks status every two seconds while running. After a failure, use **Check** to refresh health before restarting. Never remove lock files to recover an instance.

## Development

Run `python -m unittest -v` from this directory. The protocol test runs independently. The integration tests require a discoverable build and a desktop with Tk. They use temporary directories, exercise the real process and drive a hidden window. They skip if no build is discovered.

The sibling checkout documents the launcher contract in `docs/MANAGEMENT.md` and project boundaries in `docs/PLAN.md`. Keep binaries, private data, build logs and game assets out of Git.
