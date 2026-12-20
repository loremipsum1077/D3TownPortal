# Bring your own data

A pack can supply any category and record ID. No category list is built into the loader. Use JSON values for structured data or a relative file reference for another format. Packs are data only. TownPortal never runs scripts from them.

The working features are resolution, pack structure validation, inspection and on-demand record loading in Sanctuary through **Diagnostics → Check data**. Gameplay requires a consumer that interprets each category. The current full host expects console archives and its experimental replacement interface expects native definitions. A JSON pack cannot replace that dependency today. A behavior record can describe decisions, but it takes a server implementation to execute them.

## Browse community packs

After setup, open **Data Packs → Browse Packs**. Five original examples ship inside TownPortal. They exercise data handling without a console folder. They have no effect on gameplay in the current development server.

1. Select **Check catalog** to verify every file in temporary storage. This stops at the first error.
2. Filter by **Loot**. Open **Amber Cache → Details → Review installation** and choose **Install now**.
3. Repeat with **Moonlit Cache**. The preview shows both providers of `loot/grove-cache`. Choose a winner or cancel to keep Amber Cache unchanged.
4. **My Packs** controls enabled status and priority. **Details → Remove from workspace…** removes all copies with the selected ID after confirmation. Remaining packs are copied into private storage. **Backups** can restore the previous folder and order.

### Try an update and rollback offline

1. In **Browse Packs**, choose **Earlier samples**. Open **Ember Watch → Details → Review installation**. Confirm **Install now** to install Ember Watch and its required Quiet Trails pack at v1.0.0.
2. Return to **Data Packs** and choose **Review 2 updates**. Use **Details → Review update** on Ember Watch to include the required Quiet Trails upgrade automatically. Or choose **Update all** to review the batch. Both routes preview v1.1.0 before you commit.
3. In **My Packs**, try disabling Quiet Trails while Ember Watch is enabled. Save is blocked until both are enabled or Ember Watch is disabled. Remove dependents before removing their requirements.
4. Choose **Roll back packs → Review packs → Restore packs**. This restores a complete earlier selection, including priority and enabled states. It keeps your current server, console and PC selections. Rollback uses available workspace backups and their referenced folders, so keep those folders. An external folder can change after a backup.
5. Open **Glass Marsh** on Sanctuary 0.1.0 to see a compatibility block. This sample requires Sanctuary 0.2.0 or newer.

TownPortal tracks verified catalog versions and their record and resource fingerprints in `versions.townportal` beside managed packs. Keep this file with its folder. Older installations and manually added packs have unknown versions until you explicitly replace them from a trusted catalog. A matching ID alone never qualifies for bulk updates. Local catalogs are matched by catalog ID or, when omitted, by folder. IDs identify a source but do not authenticate its author.

Updates preserve existing priority and enabled states unless an enabled pack requires a disabled dependency. The preview lists any dependencies that will be enabled. New packages appear above existing packs. Review the full selection before saving. An incompatible requirement, missing dependency, cycle, failed integrity check or unresolved local copy stops the transaction. Update all covers the selected catalog, independent of search filters. One transaction accepts up to 64 incoming packages including dependencies.

### Recover a pack selection

| What you see | What to do |
| --- | --- |
| Local version unknown or Different catalog | Review the individual replacement. Update all only selects newer versions from the same catalog. |
| A required pack cannot be disabled or removed | Disable its dependents first. Remove the dependents before removing the requirement. |
| A version file or managed record changed | Cancel the preview and reopen the catalog. For an installed selection, restore an intact backup or select a different folder. |
| An earlier folder is unavailable | Reconnect the original drive or import a portable backup that includes pack files. A settings snapshot alone cannot recreate missing files. |

Use **Backups** to export a ZIP with custom packs before deleting an old folder. The export includes disabled packs, declared resources and catalog version information. Import creates a backup for review. **Roll back packs** changes only the pack selection, while a full workspace restore also applies the saved workspace settings.

## Test a local repository

Copy [examples/community](examples/community) to a working folder. In **Browse Packs**, select **Open catalog…** and choose that folder. Use **Refresh** after edits or **Use samples** to return to the embedded catalog. The folder choice lasts for the current session. Keep the catalog separate from the active pack folder, where Sanctuary treats every JSON file as a pack.

The [example index](examples/community/catalog.json) is the schema 1 template. Use UTF-8 JSON, a display `name`, and a `packs` array. Each entry requires all the fields below.

| Field | Meaning |
| --- | --- |
| `id` | Exact value of the manifest’s `pack` field. Unique across the catalog ignoring case. |
| `title`, `author`, `category` | Short labels used in search and filtering. |
| `summary`, `description` | One-line card summary and details text. |
| `version` | Three numeric parts, for example `1.0.0`. |
| `file` | A single JSON or ZIP filename beside the index. Each file contains exactly one pack. |
| `sha256` | SHA-256 of the exact file bytes. Recalculate after any edit, including line ending changes. |

Give the index a stable `catalogId` when moving it between folders. Use unique IDs and three-part numeric versions. An entry can declare optional `minServer` and `maxServer` bounds (inclusive), a short `changes` note and a `requires` array. This example shows optional fields for an entry.

```json
{
  "minServer": "0.1.0",
  "maxServer": "0.2.0",
  "changes": "Use updated trail pacing.",
  "requires": [{"id": "quiet-trails", "minimum": "1.1.0"}]
}
```

A catalog has one current package per ID. Dependencies refer to that catalog and can themselves declare requirements. **Check catalog** validates the graph and packages independently of the server installed in the current workspace. Compatibility is checked when choosing a pack.

Use PowerShell to calculate a package digest from the catalog folder.

```powershell
(Get-FileHash -LiteralPath ./amber-cache.json -Algorithm SHA256).Hash
```

The index limit is 1 MiB and 1,000 listings. Package limits below also apply. A matching hash checks consistency with the local index. Anyone who can edit that index can replace its hashes, so only use trusted folders. No remote repository is configured.

## Install a pack

Open **Data Packs**. Drop one or more JSON or ZIP files on the drop area, or click **Install pack…**. Check the incoming names and shared records, then choose **Install now**. **Cancel** leaves the saved selection alone.

- Use standalone JSON for inline values. To include resources, ZIP the JSON files together with their resource subfolders. Put the manifests at the archive root or inside one enclosing folder. Every JSON at that level is treated as a pack.
- An import accepts up to 64 files, 256 MiB unpacked in total, 16 MiB per JSON and 4,096 ZIP entries. Use simple relative paths with no links.
- Incoming packs start enabled at the top of the list. An incoming name replaces existing copies of that exact name in this workspace. To keep the old one, cancel the import. Two incoming copies with the same name are rejected.
- TownPortal creates a private copy of the selected packs and their referenced files. The workspace stops following changes to the original folder. Unavailable disabled packs are omitted with a notice. Fix or disable broken enabled packs first.
- Each installation retains the previous folder for other workspaces and backups. Restore **Before settings change** in **Backups** to undo an installation. Keep the original folder if you were using it directly. Managed copies live under the TownPortal settings folder in `packs`.
- To keep using an external folder directly, use **Browse…** and **Save packs** instead.

## Author a pack

Create a private folder outside both repositories. Save a file named `01-garden.json` in it.

```json
{
  "schema": 1,
  "pack": "garden",
  "datasets": {
    "behavior": {
      "scout": {"value": {"radius": 6, "waitTicks": 10}}
    },
    "loot": {
      "basket": {"value": [{"item": "pear", "weight": 2}]}
    },
    "weather": {
      "valley": {"value": "rain"}
    }
  }
}
```

Open **Data Packs** after setup. Browse to the folder, or type its path and click **Scan folder**. Try [examples/packs](examples/packs) to see two packs sharing a behavior record.

## Choose which pack wins

Use **Review conflicts** to see overlapping records across enabled packs. Search for a record or provider. The winner is marked on each record. **Prefer pack** moves a provider just above the current winner. When that changes several winners, the button shows how many. Priority applies to the whole pack. Check other affected records before saving. Console matches are listed separately under **View sources → Overrides**.

1. Toggle each pack on or off. Use **Up** and **Down** to prioritize enabled packs. Position 1 has the highest priority.
2. Choose **View sources** to preview the current choices. **Overrides** shows shared IDs. Select a record to see the winning value and the other providers in priority order. With the example packs, search for `behavior/patrol`. Moving orchard above summer changes the radius from 9 to 5.
3. Choose **Save packs** to save the order in Sanctuary’s instance configuration. Restart a running server to apply changes. **Cancel** discards edits. Your JSON and console files are never rewritten.

The manager saves filenames, enabled states and order in the local profile. After the first save, new files start disabled. An enabled file that disappears or becomes invalid needs attention. Disable it or restore the file. Two enabled packs cannot share a pack name. Disabling all packs is valid.

## Compare console and custom sources

Under **Data Sources → Console data**, select the prepared console folders. If you have a matching 2.7.7 `coretoc.dat`, select it under **Matching console index**. Otherwise TownPortal looks in the update and base roots and their `metadata` subfolders. Use an index from the same installation. The launcher checks its structure but cannot authenticate its origin or completeness.

Under **Data Packs → View sources**, the **Archives** tab lists the selected console's base, update and patch archives. Without an index, the launcher cannot determine individual console records. With an index, **Console** lists records left to the console after custom overrides. **Packs** shows custom winners. **Overrides** includes both custom collisions and exact console matches. The counts describe the proposed configuration only.

Use the exact key shown in the browser for matching. A synthetic example with group 25 and ID 10 is `"datasets": {"sno.25": {"10": {"value": {"health": 42}}}}`. Disabling its only provider reveals the console entry if that ID is indexed. Arbitrary custom names like `monsters/beetle` are separate keys. The manager never guesses matches from display names. An ID match does not guarantee payload compatibility.

## Measure coverage

Save your pack choices, then open **Data Coverage**. Use **Refresh** after changing files on disk. The percentage divides the number of distinct indexed IDs supplied by an enabled pack by the number of IDs in the selected index. Each ID counts once, regardless of how many packs define it. The dashboard measures record matches only. It cannot verify gameplay compatibility, archive contents or completeness of the reference.

- **Replaced** shows exact ID matches and their winning packs.
- **Still on console** shows indexed records that still depend on the selected console archives.
- **Missing** appears in place of **Still on console** when no usable console source is selected. To assess a pack-only workspace, choose **None** under **Data Sources → Console data** and save a reference `coretoc.dat` without archives.
- **Custom extras** are records outside the index. They cannot increase the percentage.

Use **Remaining only** and **View** to inspect individual gaps by category. If the index declares more records than it lists, the unlisted count appears separately. There are no IDs to compare for those records. Missing or invalid enabled packs and unreadable indexes block the percentage until corrected.

## Pack format

- All top-level JSON files are packs. Use unique pack names. Before a workspace order is saved, later filenames take precedence in case-sensitive filename order.
- Each dataset maps record IDs to entries. Pack names, categories and IDs are case-sensitive. Use 1–128 ASCII letters, digits, dots, underscores or hyphens, starting with a letter or digit.
- Each entry supplies exactly one of `value` (any finite JSON data, including null) or `file` (for example `{"file":"resources/terrain.dat"}`). Put external resources in subdirectories. Use forward slashes and the same naming rules for path components. Files must exist, be nonempty and resolve inside the pack folder. Contents remain opaque.
- For standalone validation and first-run import, a later entry for an existing category and ID must identify the current provider, for example `{"replaces":"garden","value":"sun"}` for `weather/valley`. This replaces the entire record. To resolve conflicts interactively, skip packs during first run and select the folder in Data Packs. The explicitly saved order takes precedence over `replaces` declarations.

## Inspect or consume records

```sh
python packs.py examples/packs
python packs.py examples/packs --get behavior patrol
python packs.py --get weather valley
```

The last command uses the saved workspace folder, priority and enabled states. Supplying a folder explicitly keeps strict filename-order validation. The Python CLI inspects custom data only. The API supports custom category validators and a fallback provider for records absent from the custom catalog.

```python
from packs import load_packs

def validate_weather(key, value):
    if value not in ("sunny", "rain"):
        raise ValueError(f"Unknown weather for {key}")

catalog = load_packs("examples/packs", validators={"weather": validate_weather})
record = catalog.resolve("behavior", "patrol")
assert record["radius"] == 9
assert catalog.owners["behavior", "patrol"] == "summer"
assert catalog.resolve("other", "missing", fallback=lambda category, key: 0) == 0
```

File entries return a `Resource` with a `path`. Consumers must validate file contents before use. Without a fallback, missing records raise `KeyError`. The wizard does not check gameplay semantics or cross-record references. A future server adapter needs to define those rules and report missing required categories before it can support a custom-only world.
