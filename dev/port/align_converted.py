"""Reconcile animation and material links in a private, staged converted player payload."""

import argparse
import hashlib
import json
import struct
from collections import Counter, defaultdict
from pathlib import Path

import UnityPy
from UnityPy.helpers.TypeTreeHelper import write_typetree
from UnityPy.streams import EndianBinaryWriter

from audit_converted import FILES, POINTER, references
from converted_skinning import restore_skinning


AIRCRAFT_FILES = {
    "level20": ("9727f13be14dee050d7e10ab6052885e78832bb5acfd47307580da2227d786cd",
                "bd28b889c131b6d045ccba58f47b53f5867fac1c2ace1fabb1b9aa2793483d50"),
    "sharedassets20.assets": ("c737a210e53bf1b622c1f685c38d160f8a174ec0cfc81d1104c248f62933ce56",
                              "5b46773652a4454e5e33aaa741be3219c6dbb18e734b12b3b684fa083d55367e"),
}


def restore_aircraft(folder, template):
    # Keep the new spline followers and the converted renderer hierarchy. The
    # original flying and rotor clips only animate child rotations.
    counts = Counter()
    for name, hashes in AIRCRAFT_FILES.items():
        path = folder / name
        source = template / (name + ".preAnimator")
        if tuple(hashlib.sha256(p.read_bytes()).hexdigest() for p in (path, source)) != hashes:
            raise ValueError(f"Unknown aircraft conversion: {name}")
        live = UnityPy.load(str(path)).file
        saved = UnityPy.load(str(source)).file
        if [e.path for e in live.externals] != [e.path for e in saved.externals]:
            raise ValueError(f"Aircraft dependency mismatch: {name}")
        for key, obj in saved.objects.items():
            kind = obj.type.name
            if kind not in ("AnimatorController", "AnimationClip", "Avatar", "Animator"):
                continue
            if key in live.objects or live.types[obj.type_id].class_id != obj.class_id:
                raise ValueError(f"Aircraft type mismatch: {name}/{key}")
            if kind == "Animator":
                owner = obj.read_typetree()["m_GameObject"]["m_PathID"]
                game_object = live.objects[owner]
                tree = game_object.read_typetree()
                tree["m_Component"].insert(1, {"component": {"m_FileID": 0, "m_PathID": key}})
                game_object.save_typetree(tree)
            live.objects[key] = obj
            counts[kind] += 1
        pending = path.with_suffix(".aircraft.tmp")
        with pending.open("xb") as target:
            target.write(live.save())
        pending.replace(path)
    if counts != dict(AnimatorController=2, AnimationClip=2, Avatar=4, Animator=24):
        raise ValueError(f"Incomplete aircraft animation data: {counts}")


# Unity 2017 stores m_MotionSetCount and m_StateMachineMotionSetIndex.
# The converter did not rename these fields. The original uses one motion
# set at index zero for each state machine, including both two-layer assets.
def layer_fix(folder, original, converted, changes):
    files = defaultdict(list)
    for (name, key), descriptor in converted["AnimatorController"].items():
        if original["AnimatorController"].get((name, key)) != descriptor:
            raise ValueError(f"Different controller at {name}/{key}")
        files[name].append(key)
    fixed = 0
    for name, keys in files.items():
        current = UnityPy.load(str(folder / name)).file
        for key in keys:
            obj = current.objects[key]
            tree = obj.read_typetree()
            c = tree["m_Controller"]
            if any(layer["data"]["m_StateMachineSynchronizedLayerIndex"] for layer in c["m_LayerArray"]):
                raise ValueError(f"Unexpected layer index at {name}/{key}")
            for entry in c["m_StateMachineArray"]:
                machine = entry["data"]
                if machine["m_SynchronizedLayerCount"] != 0:
                    raise ValueError(f"Unexpected layer count at {name}/{key}")
                machine["m_SynchronizedLayerCount"] = 1
            w = EndianBinaryWriter(endian=obj.reader.endian)
            write_typetree(tree, obj._get_typetree_node(), w, current)
            old, new = obj.get_raw_data(), w.bytes
            diff = [i for i in range(len(old)) if old[i] != new[i]]
            if (len(diff) != len(c["m_StateMachineArray"]) or len(old) != len(new)
                    or any(i % 4 or old[i] != 0 or new[i] != 1 for i in diff)):
                raise ValueError(f"Unexpected controller layout at {name}/{key}")
            for i in diff:
                changes[name].append((obj.byte_start + i, bytes(4), struct.pack("<I", 1)))
            fixed += 1
        del current
    return fixed


# Do not drive the same transform from both an animator and its ported
# replacement. Sign transitions, HQ events, rank popups and camera motion have
# gameplay callbacks, so binding the controller and playing it are separate.
MANUAL = {"sign_controller", "Sign", "Mainscreen_Sign_Button", "Sign_ScaleTransition_MainMenu",
          "Main Camera",
          "LevelUp_Popup", "MenuStartChoices_Concessions", "LoadingScreenBlind ",
          "signature_window", "RankIcon", "LabelRankName", "Requirements", "BlackFade",
          "Splashscreens_Logo_Controller", "Headquarter", "Headquarter_Level_01",
          "Headquarter_Level_02", "Headquarter_Level_03"}

BUILTIN = "unity_builtin_extra"


def add_story_dependency(folder):
    # Two story materials need the built-in UI shader. Append the dependency
    # without renumbering the other files, then resolve pointers normally.
    path = folder / "sharedassets8.assets"
    if (path.is_symlink() or path.stat().st_nlink != 1 or
            hashlib.sha256(path.read_bytes()).hexdigest() !=
            "adeac201f63e0ea0f13c6a6fa7581b49932d0b22dc705d4b3e582032a7fe46bd"):
        raise ValueError("Unexpected story conversion")
    story = UnityPy.load(str(path)).file
    ref = UnityPy.load(str(folder / "sharedassets21.assets")).file
    builtin, = (external for external in ref.externals if external.path == "resources/unity_builtin_extra")
    story.externals.append(builtin)
    pending = path.with_suffix(".pending")
    pending.write_bytes(story.save())
    pending.replace(path)


# Serialized materials for which the converted player reports no supported
# subprogram. Keep their original texture and colour properties.
FALLBACKS = {
    "FX/Water (Basic)": 7,
    "Unlit/Color": 10770,
    "Deck13HH/VFX/Unlit-LaserBeam": 10770,
    "TextMeshPro/Mobile/Distance Field": 10770,
    "Deck13HH/UI/DefaultMaskTint": 10770,
}


def compatible_shader(old, current, shader):
    # These effects receive concrete, compatible passes in converted_shaders.py.
    # Preserve each original material's own additive, alpha or multiply mode.
    if (shader or "").startswith(("Particles/", "Deck13HH/VFX/")) or shader in (
            "Deck13HH/Geometry/PBR-RoadsDecal-Standard",
            "EasyRoads3D/Transparent/VertexLit-2sided", "Sprites/Default", "TextMeshPro/Sprite"):
        return old
    if old == current and shader in FALLBACKS:
        return (BUILTIN, FALLBACKS[shader])
    if old == (BUILTIN, 7) or shader == "EasyRoads3D/Diffuse":
        return (BUILTIN, 7)
    # Resolve exact built-in equivalents only. The custom shaders' compiled
    # subprograms cannot be loaded by this version of Unity.
    if shader == "Standard" and current in ((BUILTIN, 6), (BUILTIN, 7)):
        return (BUILTIN, 46)
    return current


def build_plan(original, converted):
    changes = defaultdict(list)
    details = {}
    for kind, library in (("Animator", "AnimatorController"), ("Material", "Shader")):
        rows = []
        for (name, key), old in sorted(original[kind].items()):
            new = converted[kind].get((name, key))
            ref = old["target"]
            asset = original[library].get(ref)
            label = asset["name"] if asset else None
            row = dict(file=name, id=key, name=old["name"], original=ref, resource=label,
                       converted=new["target"] if new else None)
            rows.append(row)
            if new is None:
                row["status"] = "missing-component"
                continue
            if old["name"] != new["name"]:
                raise ValueError(f"Different owner or material at {name}/{key}")
            if kind == "Animator":
                if ref is None:
                    row["status"] = "original-empty"
                    continue
                if (not asset or asset != converted[library].get(ref) or
                        any(clip and (clip not in converted["AnimationClip"] or
                            original["AnimationClip"][clip] != converted["AnimationClip"][clip])
                            for clip in asset["clips"])):
                    row["status"] = "incompatible"
                    continue
                target = ref
                enable = old["enabled"] if label not in MANUAL else 0
                row.update(enabledOriginal=old["enabled"], enabledFinal=enable)
                if new["enabled"] != enable:
                    changes[name].append((new["offset"] + 12, bytes([new["enabled"]]), bytes([enable])))
                offset = 28
                field = "controller"
            else:
                target = compatible_shader(ref, new["target"], label)
                offset = (4 + len(new["name"].encode("utf-8")) + 3) & ~3
                field = "shader"
            if target != new["target"]:
                pointer = POINTER.pack(new["lookup"].index(target[0]), target[1])
                changes[name].append((new["offset"] + offset, POINTER.pack(*new[field]), pointer))
            row["final"] = target
            if target == ref:
                row["status"] = "restored" if ref != new["target"] else "unchanged"
            elif target != new["target"]:
                row["status"] = "fallback" if label in FALLBACKS else "builtin-equivalent"
            else:
                row["status"] = "compatibility"
        details[kind] = rows
    return changes, details


def reconcile(source, template, folder):
    def files(root):
        return {p.name for p in root.iterdir() if FILES.fullmatch(p.name)}

    if folder.resolve() in (source.resolve(), template.resolve()):
        raise ValueError("A separate staging directory is required")
    meta = json.loads(Path(__file__).with_name("inputs.json").read_text())["metadata"]
    if hashlib.sha256((source / "Managed/Assembly-CSharp.dll").read_bytes()).hexdigest() != meta["Assembly-CSharp.dll"]:
        raise ValueError("Unrecognized original game assembly")
    names = files(source)
    if len(names) != 82 or names != files(folder):
        raise ValueError("Expected matching scene and resource files")
    restore_aircraft(folder, template)
    add_story_dependency(folder)
    original = references(source, names)
    converted = references(folder, names)
    for kind, count in (("Animator", 2396), ("AnimatorController", 73), ("AnimationClip", 191),
                        ("Material", 933), ("Shader", 129)):
        if len(original[kind]) != count or original[kind].keys() != converted[kind].keys():
            raise ValueError(f"Unexpected {kind} inventory")
    changes, rows = build_plan(original, converted)
    if layer_fix(folder, original, converted, changes) != 73:
        raise ValueError("Controller layer migration incomplete")
    for kind, group in rows.items():
        statuses = Counter(row["status"] for row in group)
        if statuses["missing-component"] or statuses["incompatible"]:
            raise ValueError(f"Invalid {kind} reference")
        print(kind, dict(statuses), flush=True)
    for name, edits in changes.items():
        path = folder / name
        if path.is_symlink() or path.stat().st_nlink != 1:
            raise ValueError(f"Shared staging file: {name}")
        with path.open("r+b") as stream:
            for offset, old, new in sorted(edits):
                stream.seek(offset)
                if len(old) != len(new) or stream.read(len(old)) != old:
                    raise ValueError(f"Unexpected bytes in {name} at {offset}")
                stream.seek(offset)
                stream.write(new)
    restore_skinning(source, folder)
    return rows


if __name__ == "__main__":
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("original", type=Path)
    parser.add_argument("template", type=Path)
    parser.add_argument("staging", type=Path)
    parser.add_argument("--report", type=Path)
    args = parser.parse_args()
    report = reconcile(args.original, args.template, args.staging)
    if args.report:
        args.report.write_text(json.dumps(report, indent=2, ensure_ascii=False) + "\n")
