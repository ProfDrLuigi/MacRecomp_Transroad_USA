from pathlib import Path
import hashlib
import struct
import zipfile


def index_pack(archive: Path, output: Path, languages: dict):
    """Index the stored ZIP entries once at build time for both native launchers."""
    # Pin the GitHub revision so the offsets remain valid after future releases.
    revision = "9979efca470e20ea1d7b876fa60613d9d98d99b6"
    path = f"/ProfDrLuigi/MacRecomp_Transroad_USA/{revision}/work.zip"
    metadata = [
        f'#define PACK_PATH "{path}"',
        f'#define PACK_SIZE {archive.stat().st_size}',
        f'#define PACK_SHA256 "{hashlib.sha256(archive.read_bytes()).hexdigest()}"',
    ]
    (output / "pack_info.h").write_text("\n".join(metadata) + "\n")
    rows = []
    with zipfile.ZipFile(archive) as pack:
        if sorted(pack.namelist()) != sorted("Localization/" + name for name in languages):
            raise ValueError("Unexpected work.zip contents")
        for name, expected in sorted(languages.items()):
            entry = pack.getinfo("Localization/" + name)
            if entry.compress_type != zipfile.ZIP_STORED or entry.flag_bits & 1:
                raise ValueError(f"Expected an uncompressed language bundle: {name}")
            data = pack.read(entry)
            if hashlib.sha256(data).hexdigest() != expected:
                raise ValueError(f"Unexpected language bundle: {name}")
            with archive.open("rb") as stream:
                stream.seek(entry.header_offset + 26)
                name_length, extra_length = struct.unpack("<HH", stream.read(4))
                start = entry.header_offset + 30 + name_length + extra_length
                stream.seek(start)
                if stream.read(len(data)) != data:
                    raise ValueError(f"Invalid data offset: {name}")
            rows.append(f'PACK("{name}", {start}, {len(data)}, "{expected}")')
    (output / "packs.inc").write_text("\n".join(rows) + "\n")
