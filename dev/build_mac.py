from pathlib import Path
import argparse
import hashlib
import json
import plistlib
import shutil
import subprocess
import tempfile

from cover import make_icons
from pack import stage_pack

DEV = Path(__file__).resolve().parent
PROJECT = DEV.parent
ART = DEV / "assets/Cover.png"
INPUTS = DEV / "inputs.json"
MANIFEST = json.loads(INPUTS.read_text())
APP = "TransRoad USA.app"
HOST = "transroad-arm64"
VERSION = "1.0.0"


def digest(file):
    with file.open("rb") as stream:
        return hashlib.file_digest(stream, "sha256").hexdigest()


def run(*args, **kw):
    subprocess.run(args, check=True, **kw)


def sign(bundle):
    run("/usr/bin/codesign", "--force", "--sign", "-", bundle)
    run("/usr/bin/codesign", "--verify", "--deep", "--strict", bundle)


def build_mac(source, destination, full):
    run("/usr/bin/codesign", "--verify", "--deep", "--strict", source)
    contents = source / "Contents"
    info = plistlib.loads((contents / "Info.plist").read_bytes())
    if (digest(contents / "Resources/GameData/TransRoadUSA_Data/globalgamemanagers") !=
            MANIFEST["files"]["converted"]["TransRoadUSA_Data/globalgamemanagers"] or
            info["PCNativeGameVersion"] != MANIFEST["game"] or
            info["CFBundleShortVersionString"] != VERSION or
            info["CFBundleExecutable"] != "TransRoadLauncher"):
        raise ValueError("Unexpected local player or app version")
    info.pop("PCNativeUnityVersion", None)
    info.update(CFBundleName="TransRoad USA", CFBundleDisplayName="TransRoad USA",
                CFBundleIdentifier="org.pcnative.transroad-usa.native")
    if digest(ART) != MANIFEST["cover"]:
        raise ValueError("The cover differs from the release artwork")
    target = destination / APP
    if target.exists():
        raise FileExistsError(target)
    destination.mkdir(parents=True, exist_ok=True)
    with tempfile.TemporaryDirectory(dir=destination) as tmp:
        bundle = Path(tmp) / APP
        base = bundle / "Contents"
        resources = base / "Resources"
        mac = base / "MacOS"
        launcher = mac / "TransRoadLauncher"
        mac.mkdir(parents=True)
        for directory in ("Frameworks", "Resources/Licenses"):
            shutil.copytree(contents / directory, base / directory)
        shutil.copy2(contents / "MacOS" / HOST, mac / HOST)
        if full:
            run("/bin/cp", "-cR", contents / "Resources/GameData", resources / "GameData")
        else:
            info["CFBundleIdentifier"] = "org.pcnative.transroad-usa.wrapper"
            shutil.copyfile(INPUTS, resources / INPUTS.name)
        stage_pack(PROJECT / "work.zip", Path(tmp), MANIFEST["languages"])
        shutil.move(Path(tmp) / "work.zip", resources / "work.zip")
        make_icons(ART, resources)
        info["CFBundleIconFile"] = "AppIcon.icns"
        (base / "Info.plist").write_bytes(plistlib.dumps(info))
        sources = [DEV / "port/launcher.m"] if full else [DEV / "launcher.m", DEV / "importer.m"]
        run("/usr/bin/clang", "-arch", "arm64", "-mmacosx-version-min=26.6", "-O2",
            "-fobjc-arc", "-DPCNATIVE_CONVERTED=1", "-DTRANSROAD_PACKS=1", "-I", tmp,
            "-framework", "AppKit",
            "-framework", "CoreGraphics", "-framework", "QuartzCore", *sources, "-o", launcher)
        run("/usr/bin/codesign", "--force", "--sign", "-", launcher)
        sign(bundle)
        bundle.rename(target)
    print(target)


if __name__ == "__main__":
    cli = argparse.ArgumentParser(description="Build a wrapper from a local PCNative build")
    cli.add_argument("source", type=Path)
    cli.add_argument("destination", type=Path)
    cli.add_argument("--full", action="store_true", help="Private local app with GameData included")
    args = cli.parse_args()
    build_mac(args.source.resolve(strict=True), args.destination.resolve(), args.full)
