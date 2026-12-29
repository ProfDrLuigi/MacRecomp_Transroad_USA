"""Adapt incompatible programs in the private, staged player only."""
import copy
import gc
import sys
from pathlib import Path

import UnityPy
from UnityPy.helpers.TypeTreeHelper import write_typetree
from UnityPy.streams import EndianBinaryWriter

# Check both the asset ID and the original shader name before changing anything.
# Templates are read locally from this player's own built-ins, never distributed.
PROGRAMS = {
    "globalgamemanagers.assets": {4: "Sprites/Default"},
    "resources.assets": {
        1566: "Legacy Shaders/Transparent/VertexLit",
        1568: "Legacy Shaders/Transparent/Cutout/VertexLit",
        1570: "Particles/Alpha Blended Premultiply",
        1577: "Hidden/TonemappingColorGrading",
        1590: "Deck13HH/Geometry/PBR-RoadsDecal-Standard",
        1594: "TextMeshPro/Sprite",
        1598: "Deck13HH/Geometry/PBR-RoadsPavement-Standard",
        1602: "Hidden/Image Effects/Cinematic/Bloom",
        1603: "Deck13HH/Geometry/PBR-RoadsPavement-GVS-Standard",
        1621: "FX/Water (Basic)",
        1629: "EasyRoads3D/Transparent/VertexLit-2sided",
        1631: "Hidden/Image Effects/Cinematic/AmbientOcclusion",
    },
    "sharedassets0.assets": {18: "TextMeshPro/Mobile/Distance Field"},
    "sharedassets4.assets": {
        33: "Deck13HH/ImageEffect/CloudShadows",
        36: "Deck13HH/VFX/Unlit-LineRenderer",
    },
    "sharedassets8.assets": {20: "Deck13HH/UI/DefaultMaskTint"},
    "sharedassets21.assets": {
        309: "Particles/Additive",
        310: "Particles/Additive (Soft)",
        311: "Particles/Alpha Blended",
        312: "Particles/Multiply",
        313: "Unlit/Color",
    },
    "sharedassets23.assets": {
        983: "Hidden/Relief Pack/ReliefTerrain-FarOnly",
        984: "Relief Pack - GeometryBlend/ Standard (Specular setup)",
        986: "Relief Pack - GeometryBlend/ Basic",
        987: "Relief Pack - GeometryBlend/2 Layers/HeightBlend",
        988: "Hidden/Relief Pack/ReliefTerrainBlendBaseCutout",
    },
    "sharedassets25.assets": {10: "Relief Pack - GeometryBlend/ Standard"},
    "sharedassets26.assets": {
        119: "Particles/Anim Alpha Blended",
        120: "Deck13HH/VFX/Unlit-LaserBeam",
    },
}


def compatible_program(original, templates):
    name = original["m_ParsedForm"]["m_Name"]
    if name.startswith(("Deck13HH/ImageEffect/", "Hidden/Image Effects/", "Hidden/Tonemapping")):
        # Legacy screen effects have no equivalent passes in this player.
        # A plain copy preserves the input frame if a script requests one.
        template = "Hidden/BlitCopy"
    elif name.startswith(("Deck13HH/Geometry/PBR-RoadsPavement", "Relief Pack", "FX/Water", "Hidden/Relief")):
        template = "Legacy Shaders/Diffuse"
    else:
        template = "UI/Default"
    tree = copy.deepcopy(templates[template])
    for key in ("m_Name", "m_AssetGUID", "m_AssetLocalIdentifierInFile"):
        tree[key] = original[key]
    form = tree["m_ParsedForm"]
    form["m_Name"] = name
    # A built-in fallback pointer (0, 6) would resolve to an unrelated object
    # in the destination file. The concrete diffuse program is sufficient.
    if template == "Legacy Shaders/Diffuse":
        form["m_FallbackName"] = ""
        tree["m_Dependencies"] = []
    elif tree["m_Dependencies"] or tree["m_NonModifiableTextures"]:
        raise ValueError(f"Unexpected dependencies for {template}")
    props = form["m_PropInfo"]["m_Props"]
    keys = {p["m_Name"] for p in props}
    props.extend(p for p in original["m_ParsedForm"]["m_PropInfo"]["m_Props"] if p["m_Name"] not in keys)
    if name.startswith(("Particles/", "Deck13HH/VFX/", "Legacy Shaders/", "EasyRoads3D/", "Unlit/",
                        "Deck13HH/Geometry/PBR-RoadsDecal")):
        state = form["m_SubShaders"][0]["m_Passes"][0]["m_State"]
        state["zTest"] = {"name": "<noninit>", "val": 4.0}  # LEqual in world space
        # The player UI program already premultiplies RGB by alpha.
        blend = state["rtBlend0"]
        if "Additive" in name or "LaserBeam" in name:
            blend["destBlend"]["val"] = 1.0
        elif name == "Particles/Multiply":
            blend["srcBlend"]["val"] = 2.0
    return tree


def adapt(data):
    builtin = UnityPy.load(str(data / "Resources/unity_builtin_extra")).file
    templates = {}
    for key, name in [(7, "Legacy Shaders/Diffuse"), (66, "Hidden/BlitCopy"), (10770, "UI/Default")]:
        tree = builtin.objects[key].read_typetree()
        if tree["m_ParsedForm"]["m_Name"] != name or not tree["compressedBlob"]:
            raise ValueError(f"Unknown converted player template {name}")
        templates[name] = tree
    for filename, programs in PROGRAMS.items():
        path = data / filename
        if path.is_symlink() or path.stat().st_nlink != 1:
            raise ValueError(f"Not a private staging file: {path}")
        file = UnityPy.load(str(path)).file
        for key, name in programs.items():
            obj = file.objects[key]
            if obj.type.name != "Shader":
                raise ValueError(f"Expected shader {filename}/{key}")
            original = obj.read_typetree()
            if original["m_ParsedForm"]["m_Name"] != name or original["platforms"] != [4]:
                raise ValueError(f"Unknown shader {filename}/{key}")
            tree = compatible_program(original, templates)
            writer = EndianBinaryWriter(endian=obj.reader.endian)
            write_typetree(tree, obj._get_typetree_node(), writer, file)
            obj.set_raw_data(writer.bytes)
        path.write_bytes(file.save())
        del file, obj
        gc.collect()
    print("converted player program replacements:", sum(map(len, PROGRAMS.values())))


if __name__ == "__main__":
    adapt(Path(sys.argv[1]))
