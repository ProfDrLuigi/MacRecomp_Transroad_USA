from pathlib import Path
import hashlib
import shutil
import struct
import zipfile


def stage_pack(source: Path, output: Path, languages: dict):
    """Index the stored ZIP entries once at build time for both native launchers."""
    archive = output / "work.zip"
    shutil.copyfile(source, archive)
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
