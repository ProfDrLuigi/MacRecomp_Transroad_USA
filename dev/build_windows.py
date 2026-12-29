"""Compile the native x64 launcher in w64devkit or with a MinGW-w64 cross compiler."""
import argparse
import hashlib
import json
from pathlib import Path
import shutil
import subprocess
import tempfile

from cover import make_icons
from pack import stage_pack

DEV = Path(__file__).resolve().parent
PROJECT = DEV.parent
ART = DEV / "assets/Cover.png"
MANIFEST = json.loads((DEV / "inputs.json").read_text())
EXE = "TransRoad USA.exe"


def stage(work):
    if hashlib.sha256(ART.read_bytes()).hexdigest() != MANIFEST["cover"]:
        raise ValueError("Unexpected cover image")
    stage_pack(PROJECT / "work.zip", work, MANIFEST["languages"])
    make_icons(ART, work, windows=True)
    shutil.copyfile(ART, work / "Cover.png")
    shutil.copyfile(DEV / "windows.cpp", work / "windows.cpp")
    shutil.copyfile(DEV / "languages.inc", work / "languages.inc")
    shutil.copyfile(DEV / "port/launcher_text.inc", work / "launcher_text.inc")
    lines = ["struct Entry { const wchar_t *name; const char *hash; };"]
    lines.append("const std::vector<Entry> languageFiles = {")
    for path, digest in MANIFEST["languages"].items():
        lines.append(f'    {{L"{path}", "{digest}"}},')
    lines.append("};")
    lines.append(f'constexpr char windowsSaveHash[] = "{MANIFEST["windows_es2"]}";')
    for name in ("converted", "steam"):
        prefix = name
        entries = MANIFEST["files"][name]
        lines.append(f'constexpr char {prefix}Image[] = "{entries["TransRoadUSA.exe"]}";')
        lines.append(f"const std::vector<Entry> {prefix}Files = {{")
        for path, digest in entries.items():
            if path in ("d3d11.dll", "dxgi.dll", "winemetal.dll"):
                continue
            lines.append(f'    {{L"{path}", "{digest}"}},')
        lines.append("};")
    (work / "inputs.h").write_text("\n".join(lines)+"\n")
    (work / "launcher.rc").write_text("""1 ICON "AppIcon.ico"
10 RCDATA "Cover.png"
11 RCDATA "work.zip"
1 VERSIONINFO
FILEVERSION 1,0,0,0
PRODUCTVERSION 1,0,0,0
FILEOS 0x40004
FILETYPE 1
BEGIN
 BLOCK "StringFileInfo"
 BEGIN
  BLOCK "040904B0"
  BEGIN
   VALUE "FileDescription", "TransRoad USA Launcher"
   VALUE "FileVersion", "1.0.0"
   VALUE "ProductName", "TransRoad USA"
   VALUE "ProductVersion", "1.0.0"
  END
 END
 BLOCK "VarFileInfo"
 BEGIN
  VALUE "Translation", 0x409, 1200
 END
END
""")


def build(out, prefix):
    out.mkdir(parents=True, exist_ok=True)
    with tempfile.TemporaryDirectory(dir=out) as folder:
        work = Path(folder)
        stage(work)
        subprocess.run([prefix+"windres", "launcher.rc", "-O", "coff", "-o", "launcher.o"], cwd=work, check=True)
        subprocess.run([prefix+"g++", "-std=c++17", "-Wall", "-Wextra", "-O2", "-static", "-s",
                        "-municode", "-mwindows", "windows.cpp", "launcher.o", "-o", EXE,
                        "-lgdiplus", "-lbcrypt", "-lshell32", "-lole32", "-luuid", "-ladvapi32"],
                       cwd=work, check=True)
        shutil.copyfile(work / EXE, out / EXE)


if __name__ == "__main__":
    cli = argparse.ArgumentParser(description=__doc__)
    cli.add_argument("out", type=Path)
    cli.add_argument("--prefix", default="x86_64-w64-mingw32-")
    args = cli.parse_args()
    build(args.out, args.prefix)
