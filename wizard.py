"""First-run source wizard. Only Finish changes the saved profile."""
import json
import tkinter as tk
from tkinter import filedialog, ttk
import tkinter.scrolledtext as scrolled
from packs import Resource

from sources import PROFILE, Selection, review, smoke, suggested_pc, suggested_update


class Wizard(tk.Toplevel):
    def __init__(self, parent, pool, saved, profile=PROFILE):
        super().__init__(parent)
        self.title("D3TownPortal  ·  Data setup")
        self.transient(parent)
        self.grab_set()
        self.resizable(False, False)
        self.pool, self.saved, self.profile = pool, saved, profile
        self.job = None
        self.protocol("WM_DELETE_WINDOW", self.cancel)
        self.heading = ttk.Label(self, font=("Segoe UI", 16))
        self.heading.pack(anchor="w", padx=22, pady=15)
        self.body = ttk.Frame(self, width=585, height=305)
        self.body.pack(padx=22)
        self.body.pack_propagate(False)
        self.note = ttk.Label(self, wraplength=565, foreground="#794017")
        self.note.pack(anchor="w", padx=22, pady=7)
        bar = ttk.Frame(self)
        bar.pack(fill="x", padx=22, pady=15)
        self.cancel_button = ttk.Button(bar, text="Cancel", command=self.cancel)
        self.cancel_button.pack(side="left")
        self.next = ttk.Button(bar, command=self.advance)
        self.next.pack(side="right")
        self.back = ttk.Button(bar, text="Back", command=lambda: self.show(self.page - 1))
        self.back.pack(side="right", padx=6)
        self.test = ttk.Button(bar, text="Test console server", command=lambda: self.run(smoke))
        self.inspect = ttk.Button(bar, text="View records", command=self.browse_records)
        try:
            current = Selection.load(profile)
        except (OSError, ValueError):
            current = Selection()
            self.note.config(text="Could not read saved choices. Finish to replace them.")
        self.fields = {key: tk.StringVar(self, value=value) for key, value in vars(current).items()}
        if not profile.exists():
            self.fields["pc"].set(suggested_pc())
        self.show(0)

    def text(self, value):
        ttk.Label(self.body, text=value, wraplength=555, justify="left").pack(anchor="w", pady=6)

    def folder(self, field, title):
        self.text(title)
        row = ttk.Frame(self.body)
        row.pack(fill="x", pady=2)
        var = self.fields[field]

        def choose():
            path = filedialog.askdirectory(parent=self, title=title, mustexist=True)
            if path:
                var.set(path)
                if field == "base" and self.fields["platform"].get() == "PS4":
                    self.fields["update"].set(suggested_update(path))

        ttk.Entry(row, textvariable=var).pack(side="left", fill="x", expand=True)
        ttk.Button(row, text="Browse…", command=choose).pack(side="left", padx=4)
        ttk.Button(row, text="Clear", width=6, command=lambda: var.set("")).pack(side="left")

    def selection(self):
        values = {key: var.get().strip() for key, var in self.fields.items()}
        if values["platform"] != "PS4":
            values["update"] = ""
        if values["platform"] == "None":
            values["base"] = ""
        return Selection(**values)

    def show(self, page):
        for child in self.body.winfo_children():
            child.destroy()
        self.page = page
        self.test.pack_forget()
        self.inspect.pack_forget()
        self.back.config(state="normal" if page else "disabled")
        self.next.config(text="Finish" if page == 3 else "Next", state="normal")
        title = ["Windows installation", "Console data", "Custom data packs", "Review sources"][page]
        self.heading.config(text=f"{page + 1} of 4    {title}")
        if page == 0:
            self.text("Optional. Check your installation using D3Sanctuary’s metadata tool. "
                      "Clear the field to continue without a PC client.")
            self.folder("pc", "Installation folder containing .build.info")
            self.text("Choose your own local files. TownPortal saves folder locations on this computer. "
                      "You can change these choices later in Data setup.")
        elif page == 1:
            row = ttk.Frame(self.body)
            row.pack(fill="x")
            for option in ("None", "Switch", "PS4"):
                ttk.Radiobutton(row, text=option, variable=self.fields["platform"], value=option,
                                command=lambda: self.show(1)).pack(side="left", padx=8)
            platform = self.fields["platform"].get()
            if platform == "None":
                self.text("Use synthetic tests or bring your own datasets. The full server still needs console data.")
            else:
                self.text("Choose extracted 2.7.7 folders. Leave the update blank if already merged."
                          if platform == "PS4" else "Choose an updated 2.7.7 romfs or its parent folder.")
                self.folder("base", "Base folder containing CPKs")
                if platform == "PS4":
                    self.folder("update", "Separate update containing CPKs and Update/CPKs")
                self.text("The setup checks for Common.cpk and the 2.7.7 patch marker.")
        elif page == 2:
            self.text("Optional. Use your own data alone or alongside console sources. "
                      "Any category is allowed, including AI, encounters, items and balance.")
            self.folder("packs", "Folder of JSON packs")
            self.text("Try the examples/packs folder in D3TownPortal. Files load in filename order. "
                      "Only explicit replacements can override another pack.")
            self.text("You can inspect and resolve custom records locally. The server does not yet consume JSON packs.")
        else:
            self.report = scrolled.ScrolledText(self.body, wrap="word", font=("Segoe UI", 10))
            self.report.pack(fill="both", expand=True)
            self.catalog = []
            self.run(review)

    def run(self, action):
        self.note.config(text="Checking sources…" if action is review else "Testing console data only (up to 3 minutes)…")
        for button in (self.back, self.next, self.test, self.cancel_button, self.inspect):
            button.config(state="disabled")
        args = (self.selection(), self.catalog.append) if action is review else (self.selection(),)
        self.job = self.pool.submit(action, *args)
        self.after(80, self.complete, action)

    def complete(self, action):
        if not self.job.done():
            self.after(80, self.complete, action)
            return
        job, self.job = self.job, None
        self.back.config(state="normal")
        self.cancel_button.config(state="normal")
        self.note.config(text="")
        try:
            result = job.result()
        except Exception as error:
            result = str(error)
            if action is review:
                self.note.config(text="Go back to correct your choices.")
        self.report.config(state="normal")
        self.report.insert("end", result + "\n\n")
        self.report.see("end")
        self.report.config(state="disabled")
        if not job.exception() or action is smoke:
            self.next.config(state="normal")
            if self.catalog:
                self.inspect.pack(side="left", padx=5)
                self.inspect.config(state="normal")
            if self.selection().platform != "None":
                self.test.pack(side="left", padx=8)
                self.test.config(state="normal")

    def browse_records(self):
        catalog = self.catalog[0]
        window = tk.Toplevel(self)
        window.transient(self)
        window.title("Custom records  ·  Resolved values")
        window.grab_set()
        window.protocol("WM_DELETE_WINDOW", lambda: (window.destroy(), self.grab_set()))
        search = tk.StringVar(window)
        ttk.Label(window, text="Filter by category, record ID or pack").pack(anchor="w", padx=12, pady=6)
        ttk.Entry(window, textvariable=search).pack(fill="x", padx=12)
        panel = ttk.Frame(window, padding=12)
        panel.pack(fill="both", expand=True)
        names = tk.Listbox(panel, width=34, height=18, exportselection=False)
        names.pack(side="left", fill="y")
        scroll = ttk.Scrollbar(panel, command=names.yview)
        scroll.pack(side="left", fill="y")
        names.config(yscrollcommand=scroll.set)
        detail = scrolled.ScrolledText(panel, width=47, height=18, wrap="word")
        detail.pack(fill="both", expand=True, padx=8)
        keys = sorted(catalog.records)
        matches = []

        def display(event=None):
            text = "No matching records"
            if names.curselection():
                key = matches[names.curselection()[0]]
                value = catalog.resolve(*key)
                preview = (f"File reference · {value.path.name}" if isinstance(value, Resource)
                           else json.dumps(value, indent=2))
                text = f"Pack · {catalog.owners[key]}\n\n{preview}"
            detail.config(state="normal")
            detail.delete("1.0", "end")
            detail.insert("end", text)
            detail.config(state="disabled")

        def filter_records(*_):
            term = search.get().casefold()
            matches[:] = [key for key in keys if term in " ".join((*key, catalog.owners[key])).casefold()]
            names.delete(0, "end")
            if matches:
                names.insert("end", *("/".join(key) for key in matches))
                names.selection_set(0)
            display()

        search.trace_add("write", filter_records)
        names.bind("<<ListboxSelect>>", display)
        filter_records()
        return window

    def advance(self):
        self.note.config(text="")
        if self.page < 3:
            self.show(self.page + 1)
            return
        selection = self.selection()
        try:
            selection.save(self.profile)
        except OSError:
            self.note.config(text="Could not write the local setup profile.")
            return
        self.saved(selection)
        self.destroy()

    def cancel(self):
        if not self.job:
            self.destroy()
