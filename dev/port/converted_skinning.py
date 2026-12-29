"""Preserve Unity 2017 bone influences when staging the converted player mesh streams."""
import math
import struct

import UnityPy
from UnityPy.helpers.TypeTreeHelper import write_typetree
from UnityPy.streams import EndianBinaryWriter


# All meshes with bone influences in the pinned player's skinned renderers.
# Blend-shape-only meshes have no skeleton and need no added vertex stream.
SKINNED = {
    "resources.assets": {
        1003: "BullL_VeryLP", 1057: "Telehandler_01", 1077: "Flatbed_Rope_01",
        1122: "Trailor2_LOD1", 1236: "Trailor2",
        1143: "Trailer_Car_Carrier_LOD0", 1175: "Trailer_Car_Carrier_LOD1",
        1205: "Trailer_Car_Carrier_LOD2", 1166: "Livestock_LOD1", 1249: "Livestock",
        1266: "DumpTube_LOD1", 1297: "DumpTube",
    },
    "sharedassets21.assets": {
        74: "LoadingZone_Crane_Elevator", 95: "LoadingZone_OilCrane",
        102: "LoadingZone_RollUpDoor_Large", 130: "LoadingZone_RollUpDoor_Small1",
        137: "Pump_Arm", 174: "Client_FurnitureFactory_ForkLift",
    },
    "sharedassets26.assets": {84: "OldManOfTheMountain_01"},
}
INFLUENCES = struct.Struct("<4f4I")


def restore_weights(original, converted, name):
    """converted player consumes BlendWeight and BlendIndices as vertex channels 12 and 13."""
    vertices = converted["m_VertexData"]
    channels = vertices["m_Channels"]
    skin = original["m_Skin"]
    poses = original["m_BindPose"]
    count = vertices["m_VertexCount"]
    if (original["m_Name"] != name or converted["m_Name"] != name or not poses or
            original["m_VertexData"]["m_VertexCount"] != count or len(skin) != count or
            original["m_VertexData"]["m_DataSize"] != vertices["m_DataSize"] or
            original["m_IndexBuffer"] != converted["m_IndexBuffer"] or
            poses != converted["m_BindPose"] or original["m_BoneNameHashes"] != converted["m_BoneNameHashes"]):
        raise ValueError(f"Different mesh or skeleton for {name}")
    if (len(channels) != 14 or any(c["dimension"] for c in channels[12:]) or
            max(c["stream"] for c in channels) != 1 or converted["m_MeshCompression"] or
            converted["m_StreamData"]["size"] or converted["m_VariableBoneCountWeights"]["m_Data"]):
        raise ValueError(f"Unexpected vertex layout for {name}")

    # Unity aligns the start of each stream to 16 bytes. Never interleave
    # these values into the existing position, tangent, colour or UV buffers.
    data = bytearray(vertices["m_DataSize"])
    data.extend(bytes(-len(data) % 16))
    for row in skin:
        weights = [row[f"weight[{i}]"] for i in range(4)]
        indices = [row[f"boneIndex[{i}]"] for i in range(4)]
        if (not math.isclose(sum(weights), 1.0, abs_tol=1e-5) or any(w < 0 for w in weights) or
                any(i < 0 or i >= len(poses) for i in indices)):
            raise ValueError(f"Invalid bone weights for {name}")
        data.extend(INFLUENCES.pack(*weights, *indices))
    channels[12].update(stream=2, offset=0, format=0, dimension=4)    # Float32
    channels[13].update(stream=2, offset=16, format=10, dimension=4)  # UInt32
    vertices["m_DataSize"] = bytes(data)
    return count


def restore_file(source, path, meshes):
    if path.is_symlink() or path.stat().st_nlink != 1 or source.samefile(path):
        raise ValueError(f"Expected a private staging file: {path}")
    old = UnityPy.load(str(source)).file
    new = UnityPy.load(str(path)).file
    vertices = 0
    for key, name in meshes.items():
        src, dst = old.objects[key], new.objects[key]
        if src.type.name != "Mesh" or dst.type.name != "Mesh" or dst.reader.endian != "<":
            raise ValueError(f"Unexpected mesh {path.name}/{key}")
        tree = dst.read_typetree()
        vertices += restore_weights(src.read_typetree(), tree, name)
        writer = EndianBinaryWriter(endian=dst.reader.endian)
        write_typetree(tree, dst._get_typetree_node(), writer, new)
        dst.set_raw_data(writer.bytes)
    path.write_bytes(new.save())
    return vertices


def restore_skinning(source, staging):
    total = sum(restore_file(source / file, staging / file, meshes) for file, meshes in SKINNED.items())
    print(f"Restored skinning for {sum(map(len, SKINNED.values()))} meshes and {total} vertices", flush=True)
