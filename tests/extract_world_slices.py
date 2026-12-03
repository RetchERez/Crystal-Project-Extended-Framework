#!/usr/bin/env python3
"""Extract exact Hall binary slices for the native CLR parser tests."""

import argparse
import io
import pathlib
import sys
import zipfile

TOOLS = pathlib.Path(__file__).resolve().parents[1] / "prototype_v010" / "tools"
sys.path.insert(0, str(TOOLS))
from voxel_world import WorldVoxelData


def main():
    parser = argparse.ArgumentParser()
    parser.add_argument("world", type=pathlib.Path)
    parser.add_argument("output_dir", type=pathlib.Path)
    args = parser.parse_args()
    args.output_dir.mkdir(parents=True, exist_ok=True)
    blob = args.world.read_bytes()
    if blob[:2] != b"\x05\x00":
        raise ValueError("Unexpected Crystal Project outer world header")
    with zipfile.ZipFile(io.BytesIO(blob[2:])) as archive:
        if archive.testzip() is not None:
            raise ValueError("Hall ZIP CRC failure")
        for name, output in (
            ("map/map_world/meta.dat", "map_meta.dat"),
            ("map/map_world/region_0_0.dat", "map_region.dat"),
        ):
            (args.output_dir / output).write_bytes(archive.read(name))
    world = WorldVoxelData(args.world)
    (args.output_dir / "y8_chunk_0_1.dat").write_bytes(world.chunk_zip(0, 1).read("y8.dat"))
    print("PASS extracted Hall map metadata, region and voxel slice")


if __name__ == "__main__":
    main()
