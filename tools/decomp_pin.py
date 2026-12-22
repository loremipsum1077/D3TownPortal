"""Print the NSDiablo3Decomp commit and content digest for src/GameServer.cs."""
import argparse
import hashlib
import io
import subprocess
import zipfile

parser = argparse.ArgumentParser(description=__doc__)
parser.add_argument("checkout", help="an NSDiablo3Decomp checkout")
parser.add_argument("commit", nargs="?", default="HEAD")
options = parser.parse_args()


def git(*args):
    return subprocess.run(["git", "-C", options.checkout, "-c", "core.autocrlf=false", *args],
                          check=True, stdout=subprocess.PIPE).stdout


commit = git("rev-parse", options.commit + "^{commit}").decode().strip()
with zipfile.ZipFile(io.BytesIO(git("archive", "--format=zip", commit))) as package:
    lines = {name.encode("utf-16-be"): f"{name}\0{hashlib.sha256(package.read(name)).hexdigest()}\n"
             for name in package.namelist() if not name.endswith("/")}
print("DecompCommit =", commit)
print("DecompDigest =", hashlib.sha256("".join(lines[key] for key in sorted(lines)).encode()).hexdigest())
