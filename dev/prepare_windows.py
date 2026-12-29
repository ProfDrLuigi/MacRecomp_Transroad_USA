"""Prepare a private Windows game folder from the user's local conversion."""
import argparse
import hashlib
import json
from pathlib import Path
import shutil
import subprocess
import tempfile

DEV = Path(__file__).resolve().parent
MANIFEST = json.loads((DEV / "inputs.json").read_text())
ES2 = "TransRoadUSA_Data/Managed/ES2.dll"
CECIL = "831dca77470d85cb6ffbea3072daa7a3df5b7c9fcfd9c3f43674a9be99d4bfcf"


def digest(file):
    with file.open("rb") as stream:
        return hashlib.file_digest(stream, "sha256").hexdigest()


def fix_save(data, cecil, work):
    if digest(cecil) != CECIL:
        raise ValueError("Expected the pinned Mono.Cecil.dll")
    tools = work / "tools"
    tools.mkdir()
    shutil.copyfile(DEV / "WindowsFix.cs", tools / "WindowsFix.cs")
    shutil.copyfile(cecil, tools / "Mono.Cecil.dll")
    sdk = int(subprocess.check_output(["dotnet", "--version"], text=True).split(".")[0])
    if sdk < 8:
        raise ValueError("A .NET SDK of version 8 or later is required")
    (tools / "WindowsFix.csproj").write_text(f"""<Project Sdk="Microsoft.NET.Sdk">
  <PropertyGroup>
    <TargetFramework>net{sdk}.0</TargetFramework>
    <OutputType>Exe</OutputType>
    <RollForward>Major</RollForward>
  </PropertyGroup>
  <ItemGroup>
    <Reference Include="Mono.Cecil"><HintPath>Mono.Cecil.dll</HintPath></Reference>
  </ItemGroup>
</Project>""")
    (tools / "NuGet.Config").write_text("<configuration><packageSources><clear /></packageSources></configuration>")
    output = work / "ES2.dll"
    subprocess.run(["dotnet", "run", "--project", "WindowsFix.csproj", "-c", "Release",
                    "--", str(data / ES2), str(output)], cwd=tools, check=True)
    if digest(output) != MANIFEST["windows_es2"]:
        raise ValueError("The save utility differs from the tested build")
    output.replace(data / ES2)


def prepare(source, target, cecil):
    if source.suffix.lower() == ".app":
        source = source / "Contents/Resources/GameData"
    if target.exists() or target.is_relative_to(source):
        raise ValueError("Use a new folder outside the local game")
    target.parent.mkdir(exist_ok=True, parents=True)
    with tempfile.TemporaryDirectory(dir=target.parent) as tmp:
        work = Path(tmp)
        stage = work / "GameData"
        for name, sha in MANIFEST["files"]["converted"].items():
            if name in {"dxgi.dll", "d3d11.dll", "winemetal.dll"}:
                continue
            file = source / name
            if not file.is_file() or file.resolve() != file:
                raise ValueError(f"Missing file or link: {name}")
            dest = stage / name
            dest.parent.mkdir(parents=True, exist_ok=True)
            shutil.copyfile(file, dest)
            if digest(dest) != sha:
                raise ValueError(f"Input mismatch: {name}")
        # Include additional language bundles supplied with this local installation.
        locales = (DEV / "languages.inc").read_text().splitlines()
        for row in locales:
            if not row.startswith("LANGUAGE("):
                continue
            name = row.split("(", 1)[1].split(",", 1)[0] + ".loca"
            relative = Path("TransRoadUSA_Data/Localization") / name
            file = source / relative
            if (stage / relative).exists() or not file.exists():
                continue
            if file.resolve() != file or not file.is_file():
                raise ValueError(f"Invalid language file: {name}")
            with file.open("rb") as stream:
                if stream.read(8) != b"UnityFS\0":
                    raise ValueError(f"Invalid language bundle: {name}")
            shutil.copyfile(file, stage / relative)
        fix_save(stage, cecil, work)
        stage.rename(target)


if __name__ == "__main__":
    cli = argparse.ArgumentParser(description=__doc__)
    cli.add_argument("source", type=Path)
    cli.add_argument("target", type=Path)
    cli.add_argument("--cecil", type=Path, required=True)
    args = cli.parse_args()
    prepare(args.source.resolve(strict=True), args.target.resolve(), args.cecil.resolve(strict=True))
