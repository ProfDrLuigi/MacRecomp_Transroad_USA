"""Format the supplied cover for Finder, the Dock and the Windows launcher."""
from pathlib import Path
import subprocess
import tempfile

from PIL import Image, ImageOps

def make_icons(cover: Path, destination: Path, windows: bool = False):
    with Image.open(cover) as image:
        source = image.convert("RGBA")
    size = max(source.size)
    square = ImageOps.pad(source, (size, size), color=(0, 0, 0, 0))
    destination.mkdir(parents=True, exist_ok=True)
    if windows:
        square.save(destination / "AppIcon.ico", sizes=[(i, i) for i in (16, 24, 32, 48, 64, 128, 256)])
        return
    with tempfile.TemporaryDirectory(dir=destination) as tmp:
        folder = Path(tmp) / "AppIcon.iconset"
        folder.mkdir()
        for points in (16, 32, 128, 256, 512):
            for scale, suffix in ((1, ""), (2, "@2x")):
                edge = points * scale
                icon = square.resize((edge, edge), Image.Resampling.LANCZOS)
                icon.save(folder / f"icon_{points}x{points}{suffix}.png")
        subprocess.run(["/usr/bin/iconutil", "-c", "icns", folder, "-o", destination / "AppIcon.icns"], check=True)
    source.save(destination / "Cover.png")
