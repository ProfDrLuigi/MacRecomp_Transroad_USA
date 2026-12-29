"""Compile the managed changes against the supplied, verified game installation."""

import hashlib
import json
import os
from pathlib import Path
import runpy
import shutil
import subprocess
import tempfile

PORT = Path(__file__).resolve().parent

# Keep the six in-game variants for each make, including the original trailer and axle data.
MAKES = {
    "Cargoliner": "Freightliner",
    "Peters": "Peterbilt",
    "KNW": "Kenworth",
    "Economy Cars": "International",
    "Zed Hauler": "Mack",
}


def apply_names(data):
    path = data / "DB/StaticTruckData.db"
    original = path.read_bytes()
    if hashlib.sha256(original).hexdigest() != "f029337a7d1887996c0864edb1b9bc332755f2d52fbd00e8e310b85ef75a9012":
        raise ValueError("Unexpected truck database")
    for old, new in MAKES.items():
        key = ("\t" + old + " ").encode("ascii")
        if original.count(key) != 6:
            raise ValueError(f"Unexpected model count for {old}")
        original = original.replace(key, ("\t" + new + " ").encode("ascii"))
    path.write_bytes(original)


def apply_gameplay(game, deps):
    data = game / "TransRoadUSA_Data"
    managed = data / "Managed"
    assembly = managed / "Assembly-CSharp.dll"
    if hashlib.sha256(assembly.read_bytes()).hexdigest() != "353ee3c985189e3957bd6137a24233abfa97811685c28ca9bc4f9fee1eb41088":
        raise ValueError("Expected TransRoad USA 1.2.1 with the single-interval VSync fix")
    helper = managed / "GameplayFixes.dll"
    if helper.exists():
        raise FileExistsError(helper)

    patch_assembly(managed, deps, converted=False)
    apply_names(data)


def patch_assembly(managed, deps, converted):
    assembly = managed / "Assembly-CSharp.dll"
    pcnative = Path(os.environ["PCNATIVE_ROOT"]).resolve(strict=True)
    tools = runpy.run_path(str(pcnative / "ports/pharaoh-a-new-era/local_profile.py"))
    cecil = deps / tools["CECIL_RELATIVE"]
    if tools["digest"](cecil) != tools["CECIL_SHA256"]:
        raise ValueError("Unexpected Mono.Cecil build")
    dotnet = shutil.which("dotnet")
    if not dotnet:
        raise RuntimeError("The .NET SDK is required to build the local game patch")
    with tempfile.TemporaryDirectory(prefix="transroad-patch-", dir=deps) as directory:
        work = Path(directory)
        env = os.environ | {"DOTNET_CLI_HOME": str(work), "DOTNET_NOLOGO": "1",
                            "DOTNET_CLI_TELEMETRY_OPTOUT": "1", "DOTNET_SKIP_FIRST_TIME_EXPERIENCE": "1"}
        compiler, refs, tfm, runtime = tools["sdk_paths"](dotnet, env)
        helper = managed / "GameplayFixes.dll"
        libraries = ("mscorlib", "System", "System.Core", "UnityEngine", "UnityEngine.CoreModule",
                     "UnityEngine.PhysicsModule", "UnityEngine.ParticleSystemModule", "UnityEngine.UIModule",
                     "UnityEngine.UI", "UnityEngine.AnimationModule", "UnityEngine.InputModule",
                     "UnityEngine.TextRenderingModule", "Assembly-CSharp", "Assembly-CSharp-firstpass", "ES2")
        defines = ["-define:PCNATIVE_CONVERTED"] if converted else []
        if converted:
            libraries = tuple("UnityEngine.InputLegacyModule" if name == "UnityEngine.InputModule" else name
                              for name in libraries) + ("netstandard", "WorldCompat")
        subprocess.run([dotnet, compiler, "-nologo", "-target:library", "-nostdlib+", "-nowarn:0618", *defines,
                        f"-out:{helper}", *[f"-reference:{managed / (name + '.dll')}" for name in libraries],
                        PORT / "GameplayFixes.cs", *([PORT / "ConvertedPresentation.cs", PORT / "ConvertedDispatcher.cs"] if converted else [])], env=env, cwd=work, check=True)
        tool = work / ("ConvertedFleet.dll" if converted else "GameplayPatch.dll")
        shutil.copy2(cecil, work / cecil.name)
        subprocess.run([dotnet, compiler, "-nologo", "-target:exe", "-nostdlib+", f"-out:{tool}",
                        f"-reference:{cecil}", *[f"-reference:{path}" for path in sorted(refs.glob("*.dll"))],
                        PORT / tool.with_suffix(".cs").name], env=env, cwd=work, check=True)
        tool.with_suffix(".runtimeconfig.json").write_text(json.dumps({
            "runtimeOptions": {"tfm": tfm, "framework": {"name": "Microsoft.NETCore.App", "version": runtime}}
        }))
        patched = work / "Assembly-CSharp.dll"
        subprocess.run([dotnet, tool, assembly if converted else managed, patched], env=env, cwd=work, check=True)
        shutil.copy2(patched, assembly)
        if converted:
            shutil.copy2(work / "ES2.dll", managed / "ES2.dll")
