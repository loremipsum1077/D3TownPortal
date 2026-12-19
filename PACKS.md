# Bring your own data

A pack can supply any category and record ID. No category list is built into the loader. Use JSON values for structured data or a relative file reference for another format. Packs are data only. TownPortal never runs scripts from them.

The working features are resolution, pack structure validation, inspection and on-demand record loading in Sanctuary through **Diagnostics → Check data**. Gameplay requires a consumer that interprets each category. The current full host expects console archives and its experimental replacement interface expects native definitions. A JSON pack cannot replace that dependency today. A behavior record can describe decisions, but it takes a server implementation to execute them.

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

1. Toggle each pack on or off. Use **Up** and **Down** to prioritize enabled packs. Position 1 has the highest priority.
2. Choose **View sources** to preview the current choices. **Overrides** shows shared IDs. Select a record to see the winning value and the other providers in priority order. With the example packs, search for `behavior/patrol`. Moving orchard above summer changes the radius from 9 to 5.
3. Choose **Save packs** to apply the order to this workspace. **Cancel** discards edits. Your JSON and console files are never rewritten.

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
