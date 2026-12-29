"""Create the two release archives from signed and tested wrappers."""
from pathlib import Path
import argparse
import hashlib
import subprocess
import zipfile

DEV = Path(__file__).resolve().parent
PROJECT = DEV.parent
APP = "TransRoad USA.app"
EXE = "TransRoad USA.exe"
MAC = "TransRoad-USA-1.0.0-macos-arm64.zip"
WIN = "TransRoad-USA-1.0.0-windows-x64.zip"


def sha256(file):
    with file.open("rb") as source:
        return hashlib.file_digest(source, "sha256").hexdigest()


def package(mac, exe, out):
    if mac.name != APP or exe.name != EXE:
        raise ValueError("Unexpected launcher name")
    if (mac / "Contents/Resources/GameData").exists():
        raise ValueError("This is a full local build. Use the wrapper.")
    if (mac / "Contents/Resources/inputs.json").read_bytes() != (DEV / "inputs.json").read_bytes():
        raise ValueError("Stale Mac import manifest")
    if any(f.name == "work.zip" or f.suffix.lower() == ".loca" for f in mac.rglob("*")):
        raise ValueError("Unexpected language files in the Mac wrapper")
    binary = exe.read_bytes()
    with zipfile.ZipFile(PROJECT / "work.zip") as pack:
        if any(pack.read(name) in binary for name in pack.namelist()):
            raise ValueError("Unexpected language files in the Windows launcher")
    subprocess.run(["codesign", "--verify", "--deep", "--strict", mac], check=True)
    out.mkdir(exist_ok=True, parents=True)
    maczip = out / MAC
    with zipfile.ZipFile(maczip, "x", zipfile.ZIP_DEFLATED, compresslevel=5) as archive:
        for path in sorted(mac.rglob("*")):
            if path.is_symlink() or path.suffix.lower() in {".dll", ".exe", ".assets", ".ress", ".resource"}:
                raise ValueError(f"Unexpected wrapper file {path.name}")
            if path.is_file() and path.name != ".DS_Store":
                archive.write(path, path.relative_to(mac.parent))
        archive.write(PROJECT / "recomplauncher.json", "recomplauncher.json")
        archive.write(PROJECT / "QUIVER.md", "QUIVER.md")
        archive.write(PROJECT / "README.md", "README.md")
    with zipfile.ZipFile(out / WIN, "x", zipfile.ZIP_DEFLATED, compresslevel=5) as archive:
        archive.write(exe, EXE)
        for name in ("README.md", "LICENSE"):
            archive.write(PROJECT / name, name)
        for name in ("prepare_windows.py", "WindowsFix.cs", "inputs.json", "languages.inc", "README.md"):
            archive.write(DEV / name, "dev/" + name)
    for name in (MAC, WIN):
        path = out / name
        with zipfile.ZipFile(path) as archive:
            if archive.testzip() is not None:
                raise ValueError("Damaged archive")
        (out / (name + ".sha256")).write_text(f"{sha256(path)}  {name}\n")
        print(name, path.stat().st_size)


if __name__ == "__main__":
    cli = argparse.ArgumentParser(description=__doc__)
    cli.add_argument("mac", type=Path)
    cli.add_argument("windows", type=Path)
    cli.add_argument("out", type=Path)
    args = cli.parse_args()
    package(args.mac.resolve(strict=True), args.windows.resolve(strict=True), args.out.resolve())
