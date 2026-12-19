"""Local D3Sanctuary management v1 adapter. Serialize calls per instance."""
import json
import os
from pathlib import Path
from queue import Queue, Empty
import shutil
import subprocess as sp
import time
from threading import Thread

ROOT = Path(__file__).resolve().parent
SOURCE = ROOT.parent / "D3Sanctuary"
HOME = Path(os.environ.get("LOCALAPPDATA") or Path.home() / ".local/share") / "D3TownPortal"
EXE = "d3sanctuary.exe" if os.name == "nt" else "d3sanctuary"
BUILD = ROOT / "build" / "sanctuary"
FLAGS = getattr(sp, "CREATE_NO_WINDOW", 0)


class PortalError(Exception):
    pass


class Busy(PortalError):
    pass


def discover():
    for folder in (BUILD / "Release", BUILD, SOURCE / "build/stage/bin",
                   SOURCE / "build/Release", SOURCE / "build"):
        if (folder / EXE).is_file():
            return folder / EXE


def cmake():
    tool = shutil.which("cmake")
    if tool:
        return tool
    finder = Path(os.environ.get("ProgramFiles(x86)", "")) / "Microsoft Visual Studio/Installer/vswhere.exe"
    if finder.is_file():
        result = sp.run([finder, "-latest", "-products", "*", "-find",
                         "Common7/IDE/CommonExtensions/Microsoft/CMake/CMake/bin/cmake.exe"],
                        capture_output=True, text=True, timeout=10, creationflags=FLAGS)
        if result.stdout.strip():
            return result.stdout.splitlines()[0]
    raise PortalError("Install CMake and the Visual Studio Desktop development with C++ tools.")


def build():
    tool = cmake()
    BUILD.mkdir(parents=True, exist_ok=True)
    with (BUILD / "build.log").open("wb") as log:
        for args in (["-S", SOURCE, "-B", BUILD, "-DBUILD_TESTING=OFF", "-DCMAKE_BUILD_TYPE=Release"],
                     ["--build", BUILD, "--config", "Release", "--target", "d3sanctuary"]):
            if sp.run([tool, *args], stdout=log, stderr=sp.STDOUT, creationflags=FLAGS).returncode:
                raise PortalError("Build failed. See build/sanctuary/build.log.")
    for folder in (BUILD / "Release", BUILD):
        if (folder / EXE).is_file():
            return folder / EXE
    raise PortalError("Select the built executable with Browse.")


def decode(line, command, expected, exit_code=None):
    try:
        item = json.loads(line)
    except ValueError:
        raise PortalError("Missing or invalid JSON from D3Sanctuary.") from None
    if not (isinstance(item, dict) and type(item.get("schema")) is int and item["schema"] == 1
            and item.get("command") == command and type(item.get("ok")) is bool
            and isinstance(item.get("version"), str) and isinstance(item.get("code"), str)
            and item.get("playable") is False):
        raise PortalError("Incompatible response. Select a management v1 executable.")
    if not item["ok"]:
        code = item["code"]
        if code == "setup_required" and command == "doctor" and exit_code == 3:
            return item
        if code == "busy":
            raise Busy("Instance busy. Retry after the other operation finishes.")
        raise PortalError(f"{command} failed ({code}). Run Check to refresh.")
    if exit_code not in (None, 0) or item["code"] not in expected:
        raise PortalError(f"Unexpected {command} result.")
    return item


class Instance:
    def __init__(self, exe, data=HOME / "instances/default"):
        self.exe = Path(exe).resolve()
        self.data = Path(data).resolve()
        self.child = None

    def args(self, command, *options):
        args = [str(self.exe), command, *options, "--json"]
        if command != "simulate":
            args.extend(["--data-dir", str(self.data)])
        return args

    def run(self, command, *options):
        expected = {"doctor": ("running", "stopped"), "status": ("running", "stopped"),
                    "setup": ("configured",), "stop": ("stopped",),
                    "simulate": ("simulation_complete",)}
        for attempt in range(3):
            result = sp.run(self.args(command, *options), capture_output=True,
                            timeout=8, creationflags=FLAGS)
            try:
                return decode(result.stdout, command, expected[command], result.returncode)
            except Busy:
                if attempt == 2:
                    raise
                time.sleep(0.25)

    def start(self):
        if self.child is not None:
            raise PortalError("Already supervising an instance.")
        child = sp.Popen(self.args("start", "--synthetic"), stdout=sp.PIPE,
                         stderr=sp.DEVNULL, creationflags=FLAGS)
        self.child = child
        events = self.events = Queue()

        def read():
            try:
                with child.stdout:
                    for line in child.stdout:
                        events.put(line)
            finally:
                events.put(None)

        Thread(target=read, daemon=True).start()
        try:
            try:
                line = events.get(timeout=8)
            except Empty:
                raise PortalError("Start timed out.") from None
            return decode(line or b"", "start", ("started",))
        except Exception:
            self.abort()
            raise

    def abort(self):
        if self.child is not None:
            self.child.kill()
            self.child.wait()
            self.child = None

    def poll(self, wait=False):
        if self.child is None:
            return
        try:
            line = self.events.get(timeout=4 if wait else 0)
        except Empty:
            if wait:
                raise PortalError("Waiting for the foreground process to exit.") from None
            return
        try:
            if not line:
                raise PortalError("Lost the foreground process. Run Check before restarting.")
            return decode(line, "start", ("stopped",), self.child.wait(timeout=3))
        finally:
            self.abort()

    def stop(self):
        result = self.run("stop")
        self.poll(wait=True)
        return result
