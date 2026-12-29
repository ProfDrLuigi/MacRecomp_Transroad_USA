#!/usr/bin/env python3
"""Package the hash-pinned local TransRoad USA build as a relocatable ARM64 app."""

import argparse
import hashlib
import json
import os
from pathlib import Path
import plistlib
import re
import runpy
import shutil
import subprocess
import tempfile
from types import SimpleNamespace

PORT = Path(__file__).resolve().parent
REPO = Path(os.environ["PCNATIVE_ROOT"]).resolve(strict=True)
DEPS = Path(os.environ.get("PCNATIVE_DEPS_ROOT", "/Volumes/Swap/Recomp-Stuff/PCNative"))
PROFILE = json.loads((PORT / "inputs.json").read_text())
APP_NAME = "TransRoad USA"
APP_VERSION = "1.1.0"
APP_ID = "org.pcnative.transroad-usa"
DEPLOYMENT_TARGET = "26.6"
DXMT_LIBRARIES = ("PCNativeDXMT.dylib", "PCNativeDXMTSystem.dylib", "PCNativeDXMTWindow.dylib")


def digest(path):
    with path.open("rb") as stream:
        return hashlib.file_digest(stream, "sha256").hexdigest()


def require_arm64(path):
    architectures = subprocess.check_output(["/usr/bin/lipo", "-archs", path], text=True).split()
    if "arm64" not in architectures:
        raise ValueError(f"Missing ARM64 architecture: {path}")


def verify_game(game):
    for name, expected in PROFILE["images"].items():
        if digest(game / name) != expected:
            raise ValueError(f"Unrecognized game or renderer image: {name}")
    data = game / "TransRoadUSA_Data"
    for name, expected in PROFILE["metadata"].items():
        path = data / "Managed" / name
        if name == "globalgamemanagers":
            path = data / name
        elif name == "level0":
            path = data / name
            expected = "d069eab4166f11bc5ce7ff9a27a7918b27c1900c95238d00214cb6b5152289f6"
        elif name == "steam_api64.dll":
            path = data / "Plugins" / name
        elif name == "german.loca":
            path = data / "Localization" / name
        if digest(path) != expected:
            raise ValueError(f"Unrecognized game metadata: {name}")


def apply_vsync(game):
    """Use one display refresh per frame in Cargo.OptionsManager.ActivateVSync."""
    path = game / "TransRoadUSA_Data/Managed/Assembly-CSharp.dll"
    original = path.read_bytes()
    if hashlib.sha256(original).hexdigest() != PROFILE["metadata"][path.name]:
        raise ValueError("Unsupported TransRoad USA assembly")
    # The enabled branch loads 2, the disabled branch loads 0.
    # Both call QualitySettings.set_vSyncCount. Only change the enabled branch.
    method = bytes.fromhex("03 39 0b000000 18 28 0508000a 38 06000000 16 28 0508000a 2a")
    if original.count(method) != 1:
        raise ValueError("Unexpected ActivateVSync implementation")
    index = original.index(method) + 6
    patched = original[:index] + b"\x17" + original[index + 1:]
    if hashlib.sha256(patched).hexdigest() != "353ee3c985189e3957bd6137a24233abfa97811685c28ca9bc4f9fee1eb41088":
        raise ValueError("Unexpected result of VSync adjustment")
    path.write_bytes(patched)


def copy_payload_file(source, destination):
    """Clone large files where APFS supports it. Staging must never share inodes."""
    path = Path(source).resolve(strict=True)
    if path.stat().st_size >= 2 ** 20 and path.stat().st_dev == Path(destination).parent.stat().st_dev:
        if subprocess.run(["/bin/cp", "-cp", path, destination], check=False).returncode == 0:
            return destination
    return shutil.copy2(path, destination)


def copy_converted(game, payload):
    """Select the converted player and live data, excluding diagnostic backups."""
    data = game / "TransRoadUSA_Data"
    managed = data / "Managed"
    required = (
        game / "TransRoadUSA.exe", game / "UnityPlayer.dll", game / "dxgi.dll",
        game / "d3d11.dll", data / "FieldCells.bin", data / "AirRoutes.txt",
        managed / "Assembly-CSharp.dll", managed / "GameplayFixes.dll",
        managed / "WorldCompat.dll", data / "globalgamemanagers", data / "level0",
    )
    for file in required:
        if not file.is_file():
            raise FileNotFoundError(file)
    if digest(data / "globalgamemanagers") != "45554303b53c4be98fccd6acbb92a43a76dde03939eb50153de42235d1637725":
        raise ValueError("Unexpected Unity player data version")
    if b"DepotTrial" in (managed / "WorldCompat.dll").read_bytes():
        raise ValueError("The fleet test driver is present")

    def ignore(directory, names):
        source = Path(directory)
        if source == game:
            return set(names) - {"TransRoadUSA_Data", "MonoBleedingEdge", "DB", "Localization"} - {
                name for name in names if name.endswith((".dll", ".exe"))
            }
        if source == data:
            keep = {"Managed", "Resources", "DB", "Localization", "FieldCells.bin", "AirRoutes.txt",
                    "RuntimeInitializeOnLoads.json", "ScriptingAssemblies.json", "app.info", "boot.config"}
            keep.update(name for name in names if re.fullmatch(
                r"(globalgamemanagers|resources|level\d+|sharedassets\d+)(\.assets)?(\.resS|\.resource)?", name))
            return set(names) - keep
        if source == managed:
            return {name for name in names if not name.endswith(".dll")}
        return {name for name in names if name == ".DS_Store"}

    shutil.copytree(game, payload, ignore=ignore, copy_function=copy_payload_file)


def package(build, output, deps, converted=False):
    if output.exists():
        raise FileExistsError(output)
    if converted:
        game = build / "ConvertedWorld"
        host = build / "ConvertedHost/coi-arm64"
        bundle_name, version, identifier = APP_NAME, "1.0.0", APP_ID + ".native"
    else:
        game = build / "GameData"
        verify_game(game)
        host = build / "transroad-arm64"
        bundle_name, version, identifier = APP_NAME, APP_VERSION, APP_ID
    require_arm64(host)
    framework_sources = host.parent / "Frameworks"
    for name in DXMT_LIBRARIES:
        library = framework_sources / name
        require_arm64(library)
        if digest(library) != PROFILE["dxmt_host"][name]:
            raise ValueError(f"Unexpected renderer library {name}")

    shared = runpy.run_path(str(REPO / "tools/package_app.py"))
    run = shared["run"]
    output.parent.mkdir(parents=True, exist_ok=True)
    with tempfile.TemporaryDirectory(prefix=".transroad-build-", dir=output.parent) as temp:
        app = Path(temp) / output.name
        contents = app / "Contents"
        macos = contents / "MacOS"
        resources = contents / "Resources"
        frameworks = contents / "Frameworks"
        for directory in (macos, resources, frameworks):
            directory.mkdir(parents=True)

        binary = macos / "transroad-arm64"
        launcher = macos / "TransRoadLauncher"
        shutil.copy2(host, binary)
        # The relocated diagnostic host resolves its runtime through
        # @executable_path/Frameworks. Keep that path available while the
        # shared packager copies the tested libraries into Contents/Frameworks.
        bootstrap_frameworks = macos / "Frameworks"
        bootstrap_frameworks.symlink_to(framework_sources, target_is_directory=True)
        try:
            libraries = shared["bundle_dylibs"](
                str(binary), str(frameworks),
                [str(framework_sources / name) for name in DXMT_LIBRARIES],
                search_paths=(framework_sources, deps / "native-deps/install/lib",
                              deps / "wintomac/third_party/vkd3d/install/lib",
                              deps / "wintomac/third_party/spirv-cross/install/lib"),
            )
        finally:
            bootstrap_frameworks.unlink()
        run(["/usr/bin/clang", "-arch", "arm64", f"-mmacosx-version-min={DEPLOYMENT_TARGET}",
             "-O2", "-fobjc-arc", f"-DPCNATIVE_CONVERTED={int(converted)}", str(PORT / "launcher.m"),
             "-framework", "QuartzCore", "-framework", "AppKit",
             "-framework", "CoreGraphics", "-o", str(launcher)])

        payload = resources / "GameData"
        if converted:
            copy_converted(game, payload)
            runpy.run_path(str(PORT / "coast.py"))["build_coast"](payload / "TransRoadUSA_Data")
            runpy.run_path(str(PORT / "facades.py"))["adjust_facades"](payload / "TransRoadUSA_Data")
            staging = game.resolve().parent
            source = Path(os.environ.get("TRANSROAD_ORIGINAL", staging / "GameData"))
            alignment_env = os.environ.copy()
            if (staging / "unpack/UnityPy").is_dir():
                alignment_env["PYTHONPATH"] = str(staging / "unpack")
            subprocess.run([os.environ.get("TRANSROAD_UNITY_PYTHON", "python3.11"), "-B",
                            PORT / "align_converted.py", source / "TransRoadUSA_Data",
                            game / "TransRoadUSA_Data", payload / "TransRoadUSA_Data"],
                           check=True, env=alignment_env)
            subprocess.run([os.environ.get("TRANSROAD_UNITY_PYTHON", "python3.11"), "-B",
                            PORT / "converted_shaders.py", payload / "TransRoadUSA_Data"],
                           check=True, env=alignment_env)
            runpy.run_path(str(PORT / "gameplay.py"))["patch_assembly"](
                payload / "TransRoadUSA_Data/Managed", deps, converted=True)
        else:
            shutil.copytree(game, payload, ignore=shutil.ignore_patterns(
                ".DS_Store", "Player.log", "wintomac_*.txt", "frames.tsv", "tmp"))
            verify_game(payload)
            apply_vsync(payload)
            runpy.run_path(str(PORT / "gameplay.py"))["apply_gameplay"](payload, deps)
        icon = resources / "AppIcon.icns"
        cover = os.environ.get("TRANSROAD_COVER")
        if cover:
            make_icons = runpy.run_path(str(PORT / "cover.py"))["make_icons"]
            make_icons(Path(cover).resolve(strict=True), resources)
            icon_result = icon.is_file()
        else:
            icon_result = shared["install_icon"](
                SimpleNamespace(icon=None),
                str(game / "TransRoadUSA.exe"), str(icon), temp,
            )
        notices = resources / "Licenses"
        notices.mkdir()
        for source in (REPO / "LICENSE", REPO / "THIRD_PARTY_NOTICES.md", REPO / "licenses/LGPL-2.1.txt"):
            shutil.copyfile(source, notices / source.name)

        for name, relative in {
            "SDL3.txt": "native-deps/src/SDL3-3.4.20/LICENSE.txt",
            "FAudio.txt": "native-deps/intel-26.6/FAudio-26.11/LICENSE",
            "Vulkan.txt": "native-deps/src/Vulkan-Loader-vulkan-sdk-1.4.363.0/LICENSE.txt",
            "vkd3d.txt": "wintomac/third_party/vkd3d/work/vkd3d-1.19/COPYING",
            "SPIRV-Cross.txt": "wintomac/third_party/spirv-cross/src/LICENSE",
            "Zydis.txt": "third_party/zydis/zydis-4.1.1/LICENSE",
            "Zycore.txt": "third_party/zydis/zycore-c-0b2432ced0884fd152b471d97ecf0258ff4d859f/LICENSE",
        }.items():
            shutil.copyfile(deps / relative, notices / name)
        binaries = [binary, launcher, *(frameworks / name for name in libraries)]
        for executable in binaries:
            require_arm64(executable)
        target = shared["min_macos"]([str(executable) for executable in binaries])
        if target != DEPLOYMENT_TARGET:
            raise ValueError(f"Unexpected minimum macOS version {target}")

        info = {
            "CFBundleName": bundle_name,
            "CFBundleDisplayName": bundle_name,
            "CFBundleIdentifier": identifier,
            "CFBundleExecutable": launcher.name,
            "CFBundlePackageType": "APPL",
            "CFBundleVersion": version,
            "CFBundleShortVersionString": version,
            "PCNativeGameVersion": PROFILE["game_version"],
            "PCNativeDirectMetal": True,
            "LSMinimumSystemVersion": DEPLOYMENT_TARGET,
            "LSApplicationCategoryType": "public.app-category.games",
            "NSHighResolutionCapable": True,
        }
        if not icon_result:
            raise ValueError("Missing game icon")
        info["CFBundleIconFile"] = icon.name
        (contents / "Info.plist").write_bytes(plistlib.dumps(info))

        entitlements = Path(temp) / "jit.plist"
        entitlements.write_bytes(plistlib.dumps({"com.apple.security.cs.allow-jit": True}))
        for executable in binaries:
            command = ["/usr/bin/codesign", "--force", "--sign", "-"]
            if executable == binary:
                command.extend(["--entitlements", str(entitlements)])
            run([*command, str(executable)])
        run(["/usr/bin/codesign", "--force", "--sign", "-", str(app)])
        run(["/usr/bin/codesign", "--verify", "--deep", "--strict", str(app)])
        app.rename(output)


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("build", type=Path)
    parser.add_argument("output", type=Path)
    parser.add_argument("--deps", type=Path, default=DEPS)
    parser.add_argument("--converted", action="store_true", help="package the local ConvertedWorld and ConvertedHost build")
    args = parser.parse_args()
    package(args.build.resolve(strict=True), args.output.resolve(), args.deps.resolve(strict=True), args.converted)
    print(args.output)


if __name__ == "__main__":
    main()
