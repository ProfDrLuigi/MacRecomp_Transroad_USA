"""Prepare the local terrain layers and shoreline for the converted player."""

import hashlib
import math
import mmap
import re
import struct
from collections import defaultdict


TERRAIN_HASH = "ec685e06a9385e84d2f8d7cbec43d85a9970307095883dc4bada96ad8c6e336e"
VERTEX = struct.Struct("<6f")
OUTPUT = struct.Struct("<6fI2f")
SUBMESH = struct.Struct("<6I6f")


def land_meshes(data):
    # The converted scene uses static batches. They are GPU-only in the player.
    # Read the pinned layout here so no mesh needs to be read back at runtime.
    for match in re.finditer(rb"Combined Mesh \(root: scene\)", data):
        base = match.start() - 4
        if base < 0 or base % 4:
            continue
        length, = struct.unpack_from("<I", data, base)
        if not 27 <= length <= 32:
            continue
        header = (base + length + 7) & ~3
        count, = struct.unpack_from("<I", data, header)
        if not 1 <= count <= 64:
            continue
        start = header + 4
        indices = start + count * SUBMESH.size + 48
        for i in range(count):
            byte, size, mode, offset, first, n, x, y, z, dx, dy, dz = SUBMESH.unpack_from(
                data, start + i * SUBMESH.size)
            if not (19000 <= n < 22000 and abs(dx - 750) < .2 and abs(dz - 750) < .2):
                continue
            index_bytes, = struct.unpack_from("<I", data, indices - 4)
            attributes = (indices + index_bytes + 3) & ~3
            total, channels = struct.unpack_from("<II", data, attributes)
            positions = attributes + 12 + 4 * channels
            length, = struct.unpack_from("<I", data, positions - 4)
            stride = length // total
            if (mode or offset or size % 3 or stride not in (36, 40) or channels != 14 or
                    first + n > total or byte + 2 * size > index_bytes or
                    data[attributes + 8:attributes + 16] != bytes.fromhex("00000003000c0003")):
                raise ValueError("Unexpected terrain vertex or index format")
            yield round(x), round(z), positions, stride, indices + byte, size, first, n, y - dy


# ARGB32 data starts for the highest mip of SplatAlpha 0 in sharedassets23.
# The 60 high-detail meshes cover four quadrants of each of these 15 maps.
CONTROL_HASH = "8d90f86b33fa038c1e43ceac2d9a83731505d00329086e66e346e670d5d3505d"
CONTROL = (
    (110401924, 206873124, 132772036),
    (127179508, 155142148, 195688068),
    (178910484, 115994452, 143957092),
    (166327204, 212465652, 82439284),
    (190095540, 76846756, 93624340),
)
GROUND = struct.Struct("<3fI2f")
TRIANGLE = struct.Struct("<3H")


def ground_detail(stream, data, masks, tile):
    """Sample the four original terrain weights on the actual LOD0 mesh."""
    x, z, positions, stride, indices, size, first, n, _ = tile
    col, row = (x + 7500) // 3000, (z + 4500) // 3000
    base = CONTROL[col][row]
    vertex = []
    opacity = []
    for i in range(first, first + n):
        px, y, pz, nx, ny, nz = VERTEX.unpack_from(data, positions + i * stride)
        # World coordinates avoid quantization of half-precision mesh UVs.
        u = max(0, min(1023, int((px + 7500 - 3000 * col) * 1024 / 3000)))
        v = max(0, min(1023, int((pz + 4500 - 3000 * row) * 1024 / 3000)))
        rock, grass, sand, desert = struct.unpack_from("4B", masks, base + 4 * (v * 1024 + u))
        # Fade out on the intertidal surfaces rendered separately below.
        land = min(1., max(0., (y - 14.5) / 2.48))
        inland = min(1., max(0., (y - 16.8) / 3.2))
        # On the flat city platforms the coarse mask often ends one vertex
        # short of the cliff. Carry the turf to the lip, away from desert.
        shelf = min(1., max(0., (ny - .58) * 4), max(0., 1.25 - abs(y - 17.5) * .75))
        grass = max(grass, (255 - desert - sand) * shelf)
        opacity.append((int(land * grass * .94), int(inland * sand * .57),
                        int(inland * desert * .56), int(inland * rock * .5)))
        shade = max(125, min(255, round(165 + 76 * ny + 95 * nx - 48 * nz)))
        vertex.append((px, y + .021, pz, shade * 0x010101))
    # Share vertices within a tile. Omit completely transparent triangles
    # instead of drawing four full terrain passes for every visible section.
    remap = [{} for _ in range(4)]
    points = [bytearray() for _ in range(4)]
    faces = [bytearray() for _ in range(4)]
    for i, j, k in TRIANGLE.iter_unpack(data[indices:indices + size * 2]):
        a, b, c = i - first, j - first, k - first
        for layer, period in enumerate((13., 11., 19., 32.)):
            if not (opacity[a][layer] or opacity[b][layer] or opacity[c][layer]):
                continue
            lookup = remap[layer]
            for idx in (a, b, c):
                if idx in lookup:
                    continue
                lookup[idx] = len(lookup)
                px, py, pz, tint = vertex[idx]
                color = tint | (opacity[idx][layer] << 24)
                points[layer].extend(GROUND.pack(px, py, pz, color, px / period, pz / period))
            faces[layer].extend(TRIANGLE.pack(lookup[a], lookup[b], lookup[c]))
    for layer, (verts, tris) in enumerate(zip(points, faces)):
        if verts:
            stream.write(struct.pack("<5i", x, z, 3 + layer, len(verts), len(tris)))
            stream.write(verts)
            stream.write(tris)


def clip(poly, height, above):
    result = []
    prev = poly[-1]
    inside = (prev[1] >= height) == above
    for v in poly:
        keep = (v[1] >= height) == above
        if keep != inside:
            t = (height - prev[1]) / (v[1] - prev[1])
            result.append(tuple(a + (b - a) * t for a, b in zip(prev, v)))
        if keep:
            result.append(v)
        prev, inside = v, keep
    return result


def surface(out, triangle, bottom, top, layer):
    poly = clip(triangle, bottom, True)
    if poly:
        poly = clip(poly, top, False)
    if len(poly) < 3:
        return
    packed = []
    for x, y, z, nx, ny, nz in poly:
        if layer == 2:
            # Project the swash onto the local depth of the beach. The horizontal
            # coordinate runs along the coastline, with a second period for bends.
            u = (z + .67 * x) / 21 + .07 * math.sin(.19 * x + .27 * z)
            packed.append(OUTPUT.pack(x, max(y, 0.) + .058, z, 0, 1, 0,
                                      0xffffffff, u, (1.05 - y) / 5.85))
        elif layer == 1:
            # Fade the outcrop into the surrounding ground as the slope levels off.
            edge = min(1., max(0., (17.7 - y) / 1.13)) * min(1., max(0., (y - 4.3) / 1.8))
            light = int(min(255, max(96, 84 + 127 * ny + 100 * nx - 53 * nz)))
            tint = light | (int(.975 * light) << 8) | (int(.81 * light) << 16) | (int(255 * edge) << 24)
            packed.append(OUTPUT.pack(x, y + .054, z, nx, ny, nz, tint,
                                      (x + .62 * y - .18 * z) / 42, (z + .19 * y) / 39))
        else:
            packed.append(OUTPUT.pack(x, y + .028, z, nx, ny, nz, 0xffffffff, x / 11, z / 11))
    for j in range(2, len(packed)):
        out.extend(packed[0])
        out.extend(packed[j - 1])
        out.extend(packed[j])


def shoreline(data, tile):
    x, z, positions, stride, indices, size, first, n, minimum = tile
    if minimum > 1:
        return
    vertices = [VERTEX.unpack_from(data, positions + i * stride) for i in range(first, first + n)]
    groups = defaultdict(lambda: (bytearray(), bytearray(), bytearray()))
    for i, j, k in struct.iter_unpack("<3H", data[indices:indices + size * 2]):
        a, b, c = vertices[i - first], vertices[j - first], vertices[k - first]
        if min(a[1], b[1], c[1]) > 18 or max(a[1], b[1], c[1]) < -4.8:
            continue
        if min(a[4], b[4], c[4]) > .982 and min(a[1], b[1], c[1]) > 1.5:
            continue
        # Small groups allow normal camera frustum culling along long coasts.
        sand, rock, water = groups[int((a[0] - x + 750) // 250), int((a[2] - z + 750) // 250)]
        tri = (a, b, c)
        surface(sand, tri, -.04, 6.1, 0)
        surface(rock, tri, 4.3, 6.1, 1)
        surface(rock, tri, 6.1, 15.5, 1)
        surface(rock, tri, 15.5, 17.7, 1)
        if min(a[1], b[1], c[1]) < 1.05:
            for lo, hi in ((-4.8, -1.35), (-1.35, -.55), (-.55, -.17), (-.17, 0.), (0., .32), (.32, 1.05)):
                surface(water, tri, lo, hi, 2)
    for group in groups.values():
        for layer, section in enumerate(group):
            if section:
                yield x, z, layer, section


def write_surf(stream, data_dir):
    # The original shoreline material uses two Alpha8 textures. Use the
    # highest mip of each, with wrap along the beach and clamp across it.
    raw = (data_dir / "sharedassets24.assets.resS").read_bytes()
    if hashlib.sha256(raw).hexdigest() != "60fb9e6ffa6487bf4ac82169abe9a252e595cf898e46898878ba7d4adeb08040":
        raise ValueError("Unexpected shoreline texture stream")
    mask = raw[:256 * 512]
    foam = raw[174764:174764 + 512 * 512]
    width, height, count = 256, 64, 72
    stream.write(struct.pack("<3I", width, height, count))
    # Periodic noise moves with each crest, keeping the small bubbles
    # coherent from one frame to the next, including across the loop seam.
    noise = hashlib.shake_256(b"coast-spray").digest(256 * 128)
    for frame in range(count):
        data = bytearray(width * height * 4)
        t = math.tau * frame / count
        for col in range(width):
            x = math.tau * col / width
            a = math.sin(t + x + .45 * math.sin(3 * x))
            b = math.sin(2 * t - 3 * x)
            edge = .256 + .066 * a + .044 * b + .022 * math.sin(9 * x + t)
            along = round(2 * col + 11 * a)
            sweep = round(32 * a - 15 * b)
            drift = round(4 * a + 1.5 * b)
            for row in range(height):
                v = row / (height - 1)
                # Independent drift and backwash break up the leading edge.
                first = foam[((row * 5 + sweep) & 511) * 512 + (along & 511)]
                second = foam[((row * 3 - sweep) & 511) * 512 + ((4 * col - along) & 511)]
                profile = mask[min(511, max(0, round(512 * (.64 + v - edge)))) * 256 + col]
                swell = (first * .55 + second * .45 - 82) / 82
                q = row - drift
                grain = noise[((q * 3) & 127) * 256 + ((col + drift) & 255)]
                clumps = noise[((q // 2) & 127) * 256 + ((col // 3 + 32) & 255)]
                spray = (grain + .65 * clumps) / 255. - .82
                distance = v - edge + .045 * swell + .078 * spray
                crest = max(0., 1 - abs(distance) / (.34 + .054 * b))
                bubbles = min(1., max(0., crest * (.44 + .65 * swell + .53 * profile / 150) + spray * 1.45))
                fade = min(1., v * 13, (1 - v) * 2.4)
                wash = min(1., max(0., (distance + .19) * 8))
                alpha = min(1., .41 * wash * (1 - v) + .94 * bubbles * min(1., 2 * crest)) * fade
                offset = 4 * (row * width + col)
                struct.pack_into("4B", data, offset, int(32 + 185 * bubbles), int(154 + 87 * bubbles),
                                 int(154 + 88 * bubbles), int(255 * alpha))
        stream.write(data)


def build_coast(data_dir):
    with (data_dir / "level23").open("rb") as source, mmap.mmap(source.fileno(), 0, access=mmap.ACCESS_READ) as data:
        if hashlib.sha256(data).hexdigest() != TERRAIN_HASH:
            raise ValueError("Unexpected converted player landscape")
        tiles = list(land_meshes(data))
        if len(tiles) != 60 or len({t[:2] for t in tiles}) != 60:
            raise ValueError(f"Expected 60 high-detail terrain sections, found {len(tiles)}")
        with (data_dir / "sharedassets23.assets").open("rb") as source_masks, \
                mmap.mmap(source_masks.fileno(), 0, access=mmap.ACCESS_READ) as masks, \
                (data_dir / "Coast.bin").open("wb") as stream:
            if hashlib.sha256(masks).hexdigest() != CONTROL_HASH:
                raise ValueError("Unexpected converted player terrain controls")
            write_surf(stream, data_dir)
            for tile in tiles:
                ground_detail(stream, data, masks, tile)
                for x, z, layer, section in shoreline(data, tile):
                    stream.write(struct.pack("<4i", x, z, layer, len(section)))
                    stream.write(section)
