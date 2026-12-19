"""Portable data providers. A record is addressed by (category, id)."""
from dataclasses import dataclass, field
import json
import math
from pathlib import Path
import re

NAME = re.compile(r"[a-zA-Z0-9][a-zA-Z0-9_.-]{0,127}")


def unique(pairs):
    result = {}
    for key, value in pairs:
        if key in result:
            raise ValueError(f"Duplicate JSON key: {key[:80]}")
        result[key] = value
    return result


def number(value):
    parsed = float(value)
    if not math.isfinite(parsed):
        raise ValueError("Numbers must be finite.")
    return parsed


def read_json(path):
    try:
        return json.loads(path.read_text(encoding="utf-8-sig"), object_pairs_hook=unique,
                          parse_constant=number, parse_float=number)
    except (RecursionError, json.JSONDecodeError, UnicodeError) as error:
        raise ValueError(f"Invalid JSON in {path.name}.") from error


def name(value):
    if not isinstance(value, str) or not NAME.fullmatch(value):
        raise ValueError("Use letters, digits, underscores, dots or hyphens for names and IDs.")
    return value


@dataclass(frozen=True)
class Resource:
    """Reference to a private, user-authored file. The consumer owns its format."""
    path: Path

    @classmethod
    def inside(cls, folder, relative):
        if not isinstance(relative, str) or not relative or ":" in relative or "\\" in relative:
            raise ValueError("Use a relative resource path with forward slashes.")
        for part in relative.split("/"):
            name(part)
        path = (folder / relative).resolve()
        if not path.is_relative_to(folder.resolve()) or not path.is_file() or not path.stat().st_size:
            raise ValueError("Resources must be nonempty files inside the pack folder.")
        return cls(path)


@dataclass
class Catalog:
    records: dict = field(default_factory=dict)
    owners: dict = field(default_factory=dict)
    overrides: int = 0

    def resolve(self, category, key, fallback=None):
        """Explicit overrides win. Ask a base provider only for missing records."""
        address = (category, key)
        if address in self.records:
            return self.records[address]
        if fallback is not None:
            return fallback(category, key)
        raise KeyError(address)

    def summary(self):
        counts = {}
        for category, _ in self.records:
            counts[category] = counts.get(category, 0) + 1
        return ", ".join(f"{key} ({counts[key]})" for key in sorted(counts))


def load_packs(folder, validators=None, *, order=None):
    """Read the launcher's highest-first choices or validate a standalone folder."""
    catalog = Catalog()
    seen = set()
    files = {path.name: path for path in Path(folder).glob("*.json")}
    if order:
        enabled = [row["File"] for row in reversed(order) if row["Enabled"]]
        if any(filename not in files for filename in enabled):
            raise ValueError("An enabled pack is missing. Review Data Packs.")
        paths = [files[filename] for filename in enabled]
    else:
        paths = [files[filename] for filename in sorted(files)]
    for path in paths:
        doc = read_json(path)
        if (not isinstance(doc, dict) or set(doc) != {"schema", "pack", "datasets"}
                or type(doc["schema"]) is not int or doc["schema"] != 1):
            raise ValueError(f"{path.name} requires schema 1, pack and datasets.")
        pack = name(doc["pack"])
        if pack in seen:
            raise ValueError(f"Duplicate pack name: {pack}")
        seen.add(pack)
        datasets = doc["datasets"]
        if not isinstance(datasets, dict) or not datasets:
            raise ValueError(f"{pack} needs at least one dataset.")
        for category, entries in datasets.items():
            name(category)
            if not isinstance(entries, dict) or not entries:
                raise ValueError(f"{category} needs at least one record.")
            for key, entry in entries.items():
                address = (category, name(key))
                if not isinstance(entry, dict) or set(entry) - {"replaces"} not in ({"value"}, {"file"}):
                    raise ValueError(f"{category}/{key} needs value or file and optionally replaces.")
                previous = catalog.owners.get(address)
                if "replaces" in entry:
                    name(entry["replaces"])
                if not order and entry.get("replaces") != previous:
                    raise ValueError(f"{category}/{key} has a conflict. Current provider: {previous or 'none'}.")
                if previous:
                    catalog.overrides += 1
                value = entry["value"] if "value" in entry else Resource.inside(path.parent, entry["file"])
                if validators and category in validators:
                    validators[category](key, value)
                catalog.records[address] = value
                catalog.owners[address] = pack
    if not catalog.records and not order:
        raise ValueError("Choose a folder with one or more JSON packs.")
    return catalog


if __name__ == "__main__":
    import argparse
    parser = argparse.ArgumentParser(description="Inspect custom datasets or resolve one record.")
    parser.add_argument("folder", type=Path, nargs="?", help="Defaults to the wizard's saved pack folder")
    parser.add_argument("--get", nargs=2, metavar=("CATEGORY", "ID"))
    args = parser.parse_args()
    try:
        order = None
        if args.folder is None:
            from sanctuary import HOME
            profile = HOME / "setup-v1.json"
            if not profile.exists():
                profile = HOME / "sources.json"
            selected = read_json(profile) if profile.exists() else {}
            order = selected.get("PackOrder")
            folder = selected.get("Packs", selected.get("packs"))
            if not folder:
                raise ValueError("Choose custom packs in Data setup or pass a folder.")
            args.folder = Path(folder)
        data = load_packs(args.folder, order=order)
        if args.get:
            value = data.resolve(*args.get)
            if isinstance(value, Resource):
                print(f"File resource ({value.path.stat().st_size} bytes)")
            else:
                print(json.dumps(value, indent=2))
        else:
            print(data.summary() or "No packs enabled.")
    except (ValueError, OSError, KeyError) as error:
        parser.error(str(error))
