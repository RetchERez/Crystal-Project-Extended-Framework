"""Write SHA256 and CRC32 hashes for an isolated Hollow Star test copy."""

import argparse
import hashlib
import json
import pathlib
import zlib


FILES = (
    "Crystal Project.exe",
    "Content/Worlds/hollowstar.dat",
    "HollowStarPatch/HERO_ROSTER.json",
)


def main():
    parser = argparse.ArgumentParser()
    parser.add_argument("private_root", type=pathlib.Path)
    parser.add_argument("output", type=pathlib.Path)
    args = parser.parse_args()
    manifest = {}
    mod = "Content/Mods/The Hollow Star v1.0.json"
    if not (args.private_root / mod).is_file():
        mod = "Content/Mods/The Hollow Star v0.10.json"
    for relative in (*FILES, mod):
        content = (args.private_root / relative).read_bytes()
        manifest[relative] = {
            "sha256": hashlib.sha256(content).hexdigest(),
            "crc32": f"{zlib.crc32(content):08x}",
            "bytes": len(content),
        }
    args.output.write_text(json.dumps(manifest, indent=2) + "\n", encoding="utf-8")
    print(args.output)


if __name__ == "__main__":
    main()
