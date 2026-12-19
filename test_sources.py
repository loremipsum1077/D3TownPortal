from concurrent.futures import ThreadPoolExecutor
import json
from pathlib import Path
import subprocess
import tempfile
import time
import tkinter as tk
import unittest
from unittest.mock import patch

from packs import load_packs, Resource
from sources import Selection, console, review, smoke, suggested_update
from wizard import Wizard


EXAMPLES = Path(__file__).parent.resolve() / "examples/packs"


class Scratch(unittest.TestCase):
    def setUp(self):
        tmp = tempfile.TemporaryDirectory(prefix="wizard test ")
        self.addCleanup(tmp.cleanup)
        self.root = Path(tmp.name)

    def write(self, name, content=b"synthetic"):
        path = self.root / name
        path.parent.mkdir(parents=True, exist_ok=True)
        path.write_bytes(content)
        return path


class Sources(Scratch):
    def test_ps4_title_pairing(self):
        self.write("CUSA00001/CPKs/Common.cpk")
        self.write("CUSA00001-patch/Update/CPKs/Patch2_7_7.cpk")
        self.write("CUSA00002-patch/CPKs/Other.cpk")
        base = str(self.root / "CUSA00001")
        self.assertEqual(suggested_update(base), str(self.root / "CUSA00001-patch"))
        with self.assertRaisesRegex(ValueError, "title IDs"):
            console(Selection("PS4", base=base, update=str(self.root / "CUSA00002-patch")))

    def test_switch_and_merged(self):
        self.write("romfs/CPKs/Common.cpk")
        self.write("romfs/Update/CPKs/Patch2_7_6.cpk")
        switch = Selection("Switch", base=str(self.root))
        with self.assertRaisesRegex(ValueError, "Patch2_7_7"):
            console(switch)
        self.write("romfs/Update/CPKs/Patch2_7_7.cpk")
        self.assertIn("2.7.7 marker", review(switch))
        merged = Selection("PS4", base=str(self.root / "romfs"))
        self.assertEqual(console(merged).root, console(switch).root)
        self.write("romfs/CPKs/Common.cpk", b"")
        with self.assertRaisesRegex(ValueError, "Empty"):
            console(merged)

    def test_split_and_cleanup(self):
        common = self.write("base/CPKs/Common.cpk")
        self.write("base/CPKs/Other.cpk")
        self.write("patch/CPKs/Other.cpk", b"updated")
        self.write("patch/Update/CPKs/Patch2_7_7.cpk")
        selection = Selection("PS4", base=str(self.root / "base"), update=str(self.root / "patch"))
        with console(selection).view() as path:
            self.assertEqual((path / "CPKs/Other.cpk").read_bytes(), b"updated")
            self.assertTrue((path / "Update/CPKs/Patch2_7_7.cpk").is_file())
        self.assertFalse(path.exists())
        self.assertTrue(common.exists())
        self.assertEqual((self.root / "base/CPKs/Other.cpk").read_bytes(), b"synthetic")

    def test_smoke(self):
        self.write("CPKs/Common.cpk")
        self.write("Update/CPKs/Patch2_7_7.cpk")
        selection = Selection("Switch", base=str(self.root), packs=str(EXAMPLES))
        with patch("sources.HOST", Path(__file__)), patch("sources.RUNNER", Path(__file__)), \
                patch("sources.subprocess.run") as run:
            run.return_value = subprocess.CompletedProcess([], 0, b"server_smoke: passed\n")
            self.assertIn("guest check passed", smoke(selection))
            self.assertNotIn(str(EXAMPLES), map(str, run.call_args.args[0]))
            run.return_value = subprocess.CompletedProcess([], 1, b"private output")
            with self.assertRaisesRegex(ValueError, "Server check failed"):
                smoke(selection)

    def test_pc(self):
        with patch("sources.INVENTORY", Path(__file__)), patch("sources.subprocess.run") as run:
            run.return_value = subprocess.CompletedProcess([], 1, b'{"status":"unsupported_build"}')
            with self.assertRaisesRegex(ValueError, "unsupported_build"):
                review(Selection(pc=str(self.root)))


class Packs(Scratch):
    def pack(self, filename, value):
        self.write(filename + ".json", json.dumps({"schema": 1, "pack": filename,
                   "datasets": {"new.kind": {"42": value}}}).encode())

    def test_extension_and_resolution(self):
        seen = []
        data = load_packs(EXAMPLES, {"weather": lambda key, value: seen.append((key, value))})
        self.assertEqual(seen, [("grove", "sunny")])
        self.assertEqual(data.resolve("behavior", "patrol")["radius"], 9)
        self.assertEqual(data.owners["behavior", "patrol"], "summer")
        self.assertEqual(data.resolve("other", "id", lambda *_: 17), 17)
        self.assertEqual(data.overrides, 1)

    def test_conflicts(self):
        self.pack("a", {"value": 1})
        self.pack("b", {"value": 2})
        with self.assertRaisesRegex(ValueError, "conflict"):
            load_packs(self.root)
        self.pack("b", {"value": 2, "replaces": "a"})
        self.assertEqual(load_packs(self.root).resolve("new.kind", "42"), 2)

    def test_saved_priority(self):
        self.pack("a", {"value": 1})
        self.pack("b", {"value": 2})
        self.write("extra.json", b"invalid")
        order = [{"File": "a.json", "Enabled": True}, {"File": "b.json", "Enabled": True}]
        self.assertEqual(load_packs(self.root, order=order).resolve("new.kind", "42"), 1)
        order[0]["Enabled"] = False
        self.assertEqual(load_packs(self.root, order=order).resolve("new.kind", "42"), 2)
        order[1]["Enabled"] = False
        self.assertFalse(load_packs(self.root, order=order).records)

    def test_resources(self):
        self.write("files/new.dat")
        self.pack("a", {"file": "files/new.dat"})
        self.assertIsInstance(load_packs(self.root).resolve("new.kind", "42"), Resource)
        for value in ("../other", "missing", "/absolute", "X:/test", "files/new.dat:extra"):
            self.pack("a", {"file": value})
            with self.assertRaises(ValueError):
                load_packs(self.root)

    def test_bad_input(self):
        for raw in (b'{"schema":1,"schema":1}', b'{"schema":2}', b'{"bad":NaN}', b'[]'):
            self.write("a.json", raw)
            with self.assertRaises(ValueError):
                load_packs(self.root)


class Window(Scratch):
    def test_review_save_and_cancel(self):
        profile = self.root / "choice.json"
        root = tk.Tk()
        root.withdraw()
        self.addCleanup(root.destroy)
        saved = []
        with ThreadPoolExecutor(1) as pool:
            wizard = Wizard(root, pool, saved.append, profile)
            wizard.fields["pc"].set("")
            wizard.next.invoke()
            wizard.fields["platform"].set("PS4")
            wizard.show(1)
            wizard.next.invoke()
            wizard.next.invoke()

            def settle():
                deadline = time.monotonic() + 5
                while wizard.job:
                    root.update()
                    self.assertLess(time.monotonic(), deadline)
                    time.sleep(.01)

            settle()
            self.assertTrue(wizard.next.instate(["disabled"]))
            self.assertFalse(profile.exists())
            wizard.back.invoke()
            wizard.back.invoke()
            wizard.fields["platform"].set("None")
            wizard.next.invoke()
            wizard.fields["packs"].set(str(EXAMPLES))
            wizard.next.invoke()
            settle()
            browser = wizard.browse_records()
            entry = next(w for w in browser.winfo_children() if w.winfo_class() == "TEntry")
            entry.insert(0, "summer")
            root.update()
            panel = next(w for w in browser.winfo_children() if w.winfo_class() == "TFrame")
            names = next(w for w in panel.winfo_children() if isinstance(w, tk.Listbox))
            self.assertEqual(names.get(0, "end"), ("behavior/patrol", "weather/grove"))
            entry.insert("end", "zzz")
            self.assertEqual(names.size(), 0)
            browser.destroy()
            wizard.next.invoke()
            self.assertEqual(saved, [Selection(packs=str(EXAMPLES))])
            self.assertEqual(Selection.load(profile), saved[0])
            reopened = Wizard(root, pool, saved.append, profile)
            reopened.fields["packs"].set("")
            reopened.cancel()
            self.assertEqual(Selection.load(profile), saved[0])
