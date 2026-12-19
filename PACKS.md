# Bring your own data

A pack can supply any category and record ID. No category list is built into the loader. Use JSON values for structured data or a relative file reference for another format. Packs are data only. TownPortal never runs scripts from them.

The working features are resolution, validation of the pack structure and inspection. Gameplay requires a consumer that interprets each category. The current full host expects console archives and its experimental replacement interface expects native definitions. A JSON pack cannot replace that dependency today. A behavior record can describe decisions, but it takes a server implementation to execute them.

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

Open **Data setup**, select the folder under **Custom data packs**, then **View records**. Search by category, record ID or provider. See [examples/packs](examples/packs) for a complete two-pack example.

- All top-level JSON files are packs. Use unique pack names. Loading follows case-sensitive filename order. Use numeric prefixes to make order clear.
- Each dataset maps record IDs to entries. Pack names, categories and IDs are case-sensitive. Use 1–128 ASCII letters, digits, dots, underscores or hyphens, starting with a letter or digit.
- Each entry supplies exactly one of `value` (any finite JSON data, including null) or `file` (for example `{"file":"resources/terrain.dat"}`). Put external resources in subdirectories. Use forward slashes and the same naming rules for path components. Files must exist, be nonempty and resolve inside the pack folder. Contents remain opaque.
- A later entry for the same category and ID must identify the current provider, for example `{"replaces":"garden","value":"sun"}` for `weather/valley`. This replaces the entire record. The loader rejects accidental collisions, missing replacements and duplicate JSON keys.
- The profile stores a folder path. Reopen the wizard to review edits. The CLI rereads packs on each invocation.

## Inspect or consume records

```sh
python packs.py examples/packs
python packs.py examples/packs --get behavior patrol
python packs.py --get weather valley
```

The last command uses the folder saved by the wizard. The API supports custom category validators and a fallback provider for records absent from the custom catalog.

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
