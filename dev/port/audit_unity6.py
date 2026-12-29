"""Compare serialized contents of an installed game with a local Unity 6 conversion.

Requires UnityPy. The output contains aggregate counts and local object identifiers,
never texture data, script bytecode or scene payloads.
"""
import argparse
import gc
import json
import re
import struct
from collections import Counter, defaultdict
from pathlib import Path

import UnityPy


FILES = re.compile(r"level\d+|sharedassets\d+\.assets|resources\.assets|globalgamemanagers\.assets")
COMPONENTS = {"Animator", "MonoBehaviour", "Camera", "Light", "Canvas",
              "MeshRenderer", "SkinnedMeshRenderer", "ParticleSystemRenderer",
              "LODGroup", "AudioSource", "Animation"}
INSPECT = COMPONENTS | {"Transform", "RectTransform", "GameObject", "Material"}
POINTER = struct.Struct("<iq")


def read_state(obj, kind):
    data = obj.get_raw_data()
    if kind == "GameObject":
        count, = struct.unpack_from("<I", data)
        start = 4 + 12 * count
        layer, length = struct.unpack_from("<II", data, start)
        end = (start + 8 + length + 3) & ~3
        return dict(active=data[end + 2], layer=layer,
                    name=data[start + 8:start + 8 + length].decode("utf-8"), components=count)
    if kind in COMPONENTS:
        state = dict(enabled=data[12], owner=POINTER.unpack_from(data)[1])
        if kind == "Animator":
            state["controller"] = POINTER.unpack_from(data, 28)
        if kind == "MonoBehaviour":
            state["script"] = POINTER.unpack_from(data, 16)
        return state
    if kind in ("RectTransform", "Transform"):
        return dict(pose=struct.unpack_from("<10f", data, 12))
    if kind == "Material":
        material = obj.read_typetree(check_read=False)
        shader = material["m_Shader"]
        maps = material["m_SavedProperties"]["m_TexEnvs"]
        return dict(name=material["m_Name"], shader=(shader["m_FileID"], shader["m_PathID"]),
                    textures={k: (v["m_Texture"]["m_FileID"], v["m_Texture"]["m_PathID"])
                              for k, v in maps if v["m_Texture"]["m_PathID"]})
    return {}


def references(folder, names):
    # File IDs are indices into a per-file table and need not be stable.
    result = {"Animator": {}, "Material": {}, "AnimatorController": {}, "Shader": {}, "AnimationClip": {}}
    for name in sorted(names):
        file = UnityPy.load(str(folder / name)).file
        external = [name] + [e.path.replace("\\", "/").split("/")[-1] for e in file.externals]

        def resolve(pointer):
            i, key = pointer
            if not key:
                return None
            return (external[i] if 0 <= i < len(external) else "invalid", key)

        for key, obj in file.objects.items():
            kind = obj.type.name
            if kind not in result:
                continue
            if kind == "Animator":
                state = read_state(obj, kind)
                state["target"] = resolve(state["controller"])
                state["offset"] = obj.byte_start
                state["lookup"] = external
                owner = file.objects.get(state["owner"])
                state["name"] = read_state(owner, "GameObject")["name"] if owner else ""
            elif kind == "Material":
                state = read_state(obj, kind)
                state["target"] = resolve(state["shader"])
                del state["textures"]
                state["offset"] = obj.byte_start
                state["lookup"] = external
            elif kind == "Shader":
                tree = obj.read_typetree(check_read=False)
                state = dict(name=tree.get("m_ParsedForm", {}).get("m_Name") or tree.get("m_Name"),
                             platforms=tree.get("platforms", []))
            elif kind == "AnimatorController":
                tree = obj.read_typetree(check_read=False)
                machines = tree["m_Controller"]["m_StateMachineArray"]
                layers = tree["m_Controller"]["m_LayerArray"]
                counts = [s["data"]["m_MotionSetCount"] for s in machines if "m_MotionSetCount" in s["data"]]
                if counts and (counts != [1] * len(machines) or any(
                        layer["data"]["m_StateMachineMotionSetIndex"] for layer in layers)):
                    raise ValueError(f"Unknown motion sets at {name}/{key}")
                state = dict(name=tree["m_Name"], clips=[
                    resolve((item["m_FileID"], item["m_PathID"])) for item in tree["m_AnimationClips"]])
            else:
                state = dict(name=obj.peek_name())
            result[kind][(name, key)] = state
        del file
        gc.collect()
    return result


def audit(source, target):
    def files(folder):
        return {p.name for p in folder.iterdir() if FILES.fullmatch(p.name)}
    a, b = files(source), files(target)
    counts, differences = defaultdict(Counter), defaultdict(list)
    for name in sorted(a | b):
        left = UnityPy.load(str(source / name)).file.objects if name in a else {}
        right = UnityPy.load(str(target / name)).file.objects if name in b else {}
        for key in left.keys() | right.keys():
            old, new = left.get(key), right.get(key)
            kind = (old or new).type.name
            row = counts[kind]
            if old:
                row["original"] += 1
            if new:
                counts[new.type.name]["converted"] += 1
            if not old or not new or old.type.name != new.type.name:
                delta = "missing" if not new else "added" if not old else "type"
                row[delta] += 1
                differences[name].append([key, kind, delta])
                continue
            row["matched"] += 1
            if kind not in INSPECT:
                continue
            before, after = read_state(old, kind), read_state(new, kind)
            if before == after:
                continue
            changed = []
            for field, value in before.items():
                if after[field] == value:
                    continue
                row[field] += 1
                changed.append(field)
                if field == "textures":
                    row["removed_texture_slots"] += len(value.keys() - after[field].keys())
            differences[name].append([key, kind, before.get("name", before.get("owner")), changed])
        print(name, len(left), len(right), len(differences[name]), flush=True)
        del left, right
        gc.collect()
    return dict(files=len(a | b), missing_files=sorted(a - b), added_files=sorted(b - a),
                counts=counts, differences=differences)


if __name__ == "__main__":
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("original", type=Path)
    parser.add_argument("converted", type=Path)
    parser.add_argument("report", type=Path)
    args = parser.parse_args()
    result = audit(args.original, args.converted)
    args.report.write_text(json.dumps(result, indent=2, sort_keys=True) + "\n")
