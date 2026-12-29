"""Rebalance the converted city atlas in the private staging tree only."""

import hashlib
import struct
from functools import lru_cache


OFFSET = 211656040
SIZE = 22369648
DIGEST = "268b9382b48e709ffc18f10a35c0fa04ba2a24d60d2c8cd13e1305ad316b25ce"
RGB565 = struct.Struct("<HH")


@lru_cache(maxsize=65536)
def facade_color(color):
    r, g, b = color >> 11, (color >> 5) & 63, color & 31
    # The fallback material omits the vertex palette. Limit correction to
    # warm masonry. Preserve neutral trim, cool glazing and dark details.
    if r < 8 or r > 29 or g < 12 or b >= r * .79 or g >= 2 * r or g <= 2 * b:
        return color
    warmth = min(1., (2 * r - g) / 5, (r - b) / 7, (g - 2 * b) / 5)
    red = min(31, round(r * (1 + .14 * warmth)))
    green = round(g + (r * .84 - g) * warmth)
    blue = round(b + (r * .29 - b) * warmth)
    return (red << 11) | (green << 5) | blue


def adjust_facades(data_dir):
    # TR_city_atlas_Albedo is a mipmapped BC3 texture. Each 16-byte block
    # contains two RGB565 endpoints. Leave alpha and the index bits untouched.
    path = data_dir / "resources.assets.resS"
    if path.is_symlink() or path.stat().st_nlink != 1:
        raise ValueError("Expected a private copy of the city atlas")
    with path.open("r+b") as output:
        output.seek(OFFSET)
        atlas = bytearray(output.read(SIZE))
        if hashlib.sha256(atlas).hexdigest() != DIGEST:
            raise ValueError("Unexpected converted player city atlas")
        for i in range(8, SIZE, 16):
            light, dark = RGB565.unpack_from(atlas, i)
            RGB565.pack_into(atlas, i, facade_color(light), facade_color(dark))
        output.seek(OFFSET)
        output.write(atlas)
