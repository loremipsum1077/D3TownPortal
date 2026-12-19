"""Local source selection and checks for the optional Sanctuary tools."""
from contextlib import contextmanager
from dataclasses import asdict, dataclass
import json
import os
from pathlib import Path
import re
import subprocess
import sys
import tempfile

from packs import load_packs, read_json
from sanctuary import FLAGS, HOME, SOURCE

PROFILE = HOME / "sources.json"
INVENTORY = SOURCE / "tools/data_inventory.py"
RUNNER = SOURCE / "tools/local_server_smoke.py"
HOST = SOURCE / "build/desktop/full/d3_full_server.exe"


@dataclass(frozen=True)
class Selection:
    platform: str = "None"
    pc: str = ""
    base: str = ""
    update: str = ""
    packs: str = ""

    def save(self, path=PROFILE):
        path.parent.mkdir(parents=True, exist_ok=True)
        with tempfile.NamedTemporaryFile(dir=path.parent, delete=False, mode="w", encoding="utf8") as out:
            json.dump({"schema": 1, **asdict(self)}, out, indent=2)
        temp = Path(out.name)
        try:
            temp.replace(path)
        finally:
            temp.unlink(missing_ok=True)

    @classmethod
    def load(cls, path=PROFILE):
        if not path.exists():
            return cls()
        doc = read_json(path)
        if (not isinstance(doc, dict) or doc.pop("schema", None) != 1
                or set(doc) != set(cls.__dataclass_fields__) or not all(isinstance(v, str) for v in doc.values())
                or doc["platform"] not in ("Switch", "PS4", "None")):
            raise ValueError("Invalid setup profile.")
        return cls(**doc)


def suggested_pc():
    for key in ("ProgramFiles(x86)", "ProgramFiles"):
        if os.environ.get(key):
            root = Path(os.environ[key]) / "Diablo III"
            if (root / ".build.info").is_file():
                return str(root)
    return ""


def suggested_update(value):
    root = Path(value)
    if (root / "Update/CPKs/Patch2_7_7.cpk").is_file():
        return ""
    for suffix in ("-patch", "-UPDATE"):
        candidate = root.with_name(root.name + suffix) if root.name else None
        if candidate and (candidate / "Update/CPKs/Patch2_7_7.cpk").is_file():
            return str(candidate)
    return ""


def directory(value, label):
    path = Path(value)
    if not value or not path.is_absolute() or not path.is_dir():
        raise ValueError(f"Choose an existing {label} folder using Browse.")
    return path.resolve()


def check_pc(value):
    if not INVENTORY.is_file():
        raise ValueError("PC checks require D3Sanctuary/tools/data_inventory.py. Clear PC to skip.")
    root = directory(value, "PC installation")
    result = subprocess.run([sys.executable, "-B", INVENTORY, root], capture_output=True,
                            timeout=30, creationflags=FLAGS)
    info = json.loads(result.stdout)
    if result.returncode or info.get("status") != "metadata_ready":
        raise ValueError(f"PC check failed ({info.get('status', 'unknown')}). Select another folder or clear it.")
    return f"Windows {info['version']} · {info['archives']} archives · metadata checked"


def archives(folder):
    files = {}
    for item in folder.iterdir() if folder.is_dir() else ():
        if item.suffix.lower() != ".cpk":
            continue
        if not item.is_file() or not item.stat().st_size:
            raise ValueError(f"Empty or invalid archive: {item.name}")
        key = item.name.lower()
        if key in files:
            raise ValueError("Ambiguous archive names.")
        files[key] = item
    if not files:
        raise ValueError(f"Missing archives in {folder.name}. Select the folder containing CPKs.")
    return files


@dataclass
class Console:
    root: Path
    base: dict
    patches: dict
    split: bool

    @contextmanager
    def view(self):
        if not self.split:
            yield self.root
            return
        # The full host takes a single root. Never modify or copy the original archives.
        with tempfile.TemporaryDirectory(prefix="townportal-") as tmp:
            root = Path(tmp)
            for sub, files in (("CPKs", self.base), ("Update/CPKs", self.patches)):
                folder = root / sub
                folder.mkdir(parents=True)
                for source in files.values():
                    target = folder / source.name
                    try:
                        target.symlink_to(source)
                    except OSError:
                        try:
                            target.hardlink_to(source)
                        except OSError:
                            raise ValueError("Cannot link PS4 data. Use a merged folder or enable symlinks.") from None
            yield root


def console(selection):
    base = directory(selection.base, "console data")
    if (base / "romfs/CPKs").is_dir() and not (base / "CPKs").is_dir():
        base = base / "romfs"
    if selection.platform not in ("Switch", "PS4"):
        raise ValueError("Choose a console.")
    split = selection.platform == "PS4" and bool(selection.update)
    update = directory(selection.update, "PS4 update") if split else base
    files = archives(base / "CPKs")
    if "common.cpk" not in files:
        raise ValueError("Missing CPKs/Common.cpk. Choose the base game first.")
    if split:
        if base == update:
            raise ValueError("Leave the update blank for a merged PS4 folder.")
        ids = [re.search(r"CUSA[0-9]{5}", path.name.upper()) for path in (base, update)]
        if all(ids) and ids[0].group() != ids[1].group():
            raise ValueError("PS4 folder title IDs differ. Choose the matching update.")
        files.update(archives(update / "CPKs"))
    patches = archives(update / "Update/CPKs")
    if "patch2_7_7.cpk" not in patches:
        raise ValueError("Missing Update/CPKs/Patch2_7_7.cpk. Select the 2.7.7 update.")
    return Console(base, files, patches, split)


def review(selection, on_catalog=None):
    lines = [check_pc(selection.pc) if selection.pc else "Windows client skipped"]
    if selection.platform != "None":
        source = console(selection)
        lines.append(f"{selection.platform} · {len(source.base)} base and {len(source.patches)} patch archives"
                     " · 2.7.7 marker found")
        lines.append("Folder layout only. Platform and archive contents are unverified.")
        if not RUNNER.is_file() or not HOST.is_file():
            lines.append("Server check unavailable. Build the full host and install local_server_smoke.py.")
    if selection.packs:
        data = load_packs(directory(selection.packs, "custom packs"))
        if on_catalog:
            on_catalog(data)
        lines.append(f"Custom records · {data.summary()} · {data.overrides} overrides")
        lines.append("Structure checked. The current server cannot load these JSON records.")
    if not selection.packs and selection.platform == "None":
        lines.append("Synthetic mode only. No console data required.")
    return "\n\n".join(lines)


def smoke(selection):
    if not RUNNER.is_file() or not HOST.is_file():
        raise ValueError("Missing full host or smoke tool. See D3Sanctuary/docs/LOCAL-SERVER-TEST.md.")
    with console(selection).view() as root:
        result = subprocess.run([sys.executable, "-B", RUNNER, "--data", root],
                                capture_output=True, creationflags=FLAGS, timeout=200)
    if result.returncode or not result.stdout.startswith(b"server_smoke: passed"):
        raise ValueError("Server check failed. See D3Sanctuary/docs/LOCAL-SERVER-TEST.md for diagnostics.")
    return "Console guest check passed. This does not test the retail client or custom packs."
