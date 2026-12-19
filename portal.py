"""D3TownPortal desktop launcher."""
from concurrent.futures import ThreadPoolExecutor
from pathlib import Path
import tkinter as tk
from tkinter import filedialog, messagebox, ttk
import time

from sanctuary import HOME, SOURCE, Instance, build, discover
from sources import PROFILE, Selection
from wizard import Wizard

SETTING = HOME / "executable.txt"


def selected():
    try:
        path = Path(SETTING.read_text(encoding="utf-8").strip())
        if path.is_file():
            return path
    except OSError:
        pass
    return discover()


class Portal:
    def __init__(self, root):
        self.root = root
        root.title("D3TownPortal")
        root.configure(bg="#101926")
        root.resizable(False, False)
        root.protocol("WM_DELETE_WINDOW", self.close)
        self.pool = ThreadPoolExecutor(1)
        self.job = self.instance = None
        self.state = "unknown"
        self.next_check = 0
        self.closing = False

        def label(text, size=10, color="#bfcede"):
            widget = tk.Label(root, text=text, bg="#101926", fg=color, anchor="w",
                              justify="left", wraplength=520, font=("Segoe UI", size))
            widget.pack(fill="x", padx=26, pady=4)
            return widget

        def row(*actions):
            panel = tk.Frame(root, bg="#101926")
            panel.pack(fill="x", padx=24, pady=9)
            buttons = []
            for title, callback in actions:
                button = ttk.Button(panel, text=title, command=callback, padding=7)
                button.pack(side="left", expand=True, fill="x", padx=3)
                buttons.append(button)
            return buttons

        label("D3TownPortal", 23, "#f1cd8a")
        label("D3SANCTUARY    /    LOCAL INSTANCE", 9)
        self.status = label("Choose an executable or build from the sibling checkout.", 14, "#8de0db")
        self.path = label("No executable selected")
        self.sources = label("No data sources configured")
        try:
            if PROFILE.exists():
                self.describe(Selection.load())
        except (OSError, ValueError):
            self.sources.config(text="Open Data setup to repair the saved profile.")
        self.wizard_button, = row(("Data setup…", self.open_wizard))
        self.browse, self.build, self.check = row(
            ("Browse…", self.choose), ("Build from source", lambda: self.submit("Build", build)),
            ("Check", lambda: self.submit("Check", self.health)))
        self.setup, self.start, self.stop, self.play = row(
            ("Set up instance", lambda: self.submit("Setup", self.configure)),
            ("Start synthetic", lambda: self.submit("Start", self.instance.start)),
            ("Stop", lambda: self.submit("Stop", self.instance.stop)), ("Play", None))
        label("Synthetic mode checks process health only. Play requires a verified client and a ready world.")
        label("OFFLINE TESTS", 9, "#f1cd8a")
        self.marker, self.walk = row(
            ("Run marker test", lambda: self.submit("Marker", lambda: self.instance.run("simulate"))),
            ("Run walk test", lambda: self.submit("Walk", lambda: self.instance.run("simulate", "--walk"))))
        self.result = label("Tests run independently of the local instance.")
        self.notice = label("", 10, "#f1cd8a")
        root.minsize(580, 475)
        path = selected()
        if path:
            self.attach(path)
        self.refresh()
        root.after(100, self.tick)

    def describe(self, selection):
        labels = []
        if selection.pc:
            labels.append("Windows")
        if selection.platform != "None":
            labels.append(selection.platform)
        if selection.packs:
            labels.append("Custom packs")
        self.sources.config(text="Saved sources  ·  " + (" + ".join(labels) or "Synthetic only"))

    def open_wizard(self):
        Wizard(self.root, self.pool, self.describe)

    def choose(self):
        path = filedialog.askopenfilename(title="Choose a trusted D3Sanctuary executable",
                                          filetypes=[("D3Sanctuary", "d3sanctuary.exe"), ("All", "*")])
        if path:
            self.attach(Path(path), save=True)

    def attach(self, path, save=False):
        self.instance = Instance(path)
        self.path.config(text=str(path))
        self.state = "unknown"
        if save:
            try:
                SETTING.parent.mkdir(parents=True, exist_ok=True)
                SETTING.write_text(str(path), encoding="utf-8")
            except OSError:
                messagebox.showwarning("D3TownPortal", "Could not remember this selection.")
        self.submit("Check", self.health)

    def configure(self):
        self.instance.run("setup")
        return self.health()

    def health(self):
        return self.instance.run("doctor")

    def refresh(self):
        idle = self.job is None
        available = bool(self.instance)
        owned = available and self.instance.child is not None
        running = owned or self.state == "running"
        for button, enabled in (
                (self.browse, not running), (self.build, not running and (SOURCE / "CMakeLists.txt").exists()),
                (self.check, available), (self.setup, self.state == "setup_required"),
                (self.start, self.state == "stopped" and not owned), (self.stop, running),
                (self.play, False), (self.marker, available), (self.walk, available)):
            button.config(state="normal" if idle and enabled else "disabled")

    def submit(self, name, action):
        self.name = name
        self.job = self.pool.submit(action)
        if name != "Monitor":
            self.notice.config(text=f"{name}…")
        self.refresh()

    def monitor(self):
        return self.instance.poll() or self.instance.run("status")

    def finish(self):
        job, self.job = self.job, None
        self.next_check = time.monotonic() + 2
        try:
            data = job.result()
            if self.name == "Build":
                self.attach(data, save=True)
                return
            self.notice.config(text="")
            if data["command"] == "simulate":
                self.result.config(text=f"{self.name} passed  ·  {data['ticks']} ticks  ·  "
                                   f"{data['moves']} moves  ·  {data.get('rejected', 0)} rejected  ·  "
                                   f"final cell {data['finalCell']}")
                return
            code = data["code"]
            self.state = "running" if code == "started" else code
            title = {"running": "Synthetic process running", "stopped": "Stopped",
                     "setup_required": "Setup required"}[self.state]
            self.status.config(text=f"{title}   ·   v{data['version']}")
            if self.closing:
                self.root.destroy()
        except Exception as error:
            self.closing = False
            if self.name in ("Walk", "Marker"):
                self.result.config(text=f"{self.name} test failed")
            elif self.name != "Build":
                self.state = "unknown"
                self.status.config(text="Health unknown")
            self.notice.config(text=str(error))

    def tick(self):
        if self.job is not None and self.job.done():
            self.finish()
            if self.closing:
                return
            self.refresh()
        if self.job is None and self.instance and time.monotonic() >= self.next_check:
            if self.instance.child or self.state == "running":
                self.submit("Monitor", self.monitor)
        self.root.after(100, self.tick)

    def close(self):
        if self.closing:
            return
        if self.job is not None:
            self.root.after(150, self.close)
        elif self.instance and self.instance.child:
            if self.state == "unknown":
                if not messagebox.askyesno(
                        "D3TownPortal", "Health unknown. End only the synthetic process started here and exit?"):
                    return
                self.instance.abort()
                self.root.destroy()
                return
            self.closing = True
            self.submit("Stop", self.instance.stop)
        else:
            self.root.destroy()


if __name__ == "__main__":
    window = tk.Tk()
    app = Portal(window)
    if not PROFILE.exists():
        window.after(150, app.open_wizard)
    window.mainloop()
