#!/usr/bin/env python3
"""Build a private Hall world without vanilla terrain, entities, or map tiles.

The source is checked for compatibility but none of its geometry enters the
output. Native rendering and collision still need gameplay validation.
"""
from __future__ import annotations

import hashlib
import io
import json
import pathlib
import struct
import zipfile

from voxel_world import WorldVoxelData

EXPECTED_BASE_SHA256 = "1ceb8aa08207046221f5b23db1dfef1d056479281859c88d181bd7dc125bc9bc"
AIR_WORD = 0x000F0000
STONE_WORD = 0x000F0009
CHUNKS = tuple((x, z) for x in range(6) for z in range(6))
REGION_FLOORS = {
    (0, 0): 9,   # Hall of Companions
    (0, 1): 17,  # Thornwake grass
    (0, 2): 2,   # Glasswind sand
    (1, 0): 20,  # Duskwater dark grass
    (1, 1): 34,  # Emberfall ash
    (1, 2): 28,  # Astravale metal
    (2, 0): 21,  # Gloamfen brown grass
    (2, 1): 2,   # Sunchasm sand
    (2, 2): 9,   # Bellsunder stone
}
CONFIG = (
    "Wrap=True\r\n"
    "Bounds.Left=0\r\nBounds.Right=5\r\n"
    "Bounds.Top=0\r\nBounds.Bottom=5\r\n"
    "InitialFocusPos.X=15.5\r\nInitialFocusPos.Y=133.0\r\n"
    "InitialFocusPos.Z=20.5\r\nDatGenID=Empty\r\n"
).encode("utf-8")


def fixed_entry(name: str) -> zipfile.ZipInfo:
    entry = zipfile.ZipInfo(name, (2026, 11, 12, 0, 0, 0))
    entry.compress_type = zipfile.ZIP_DEFLATED
    entry.external_attr = 0o644 << 16
    return entry


def shared_room_wall(x: int, z: int) -> bool:
    """One open recruitment room, with no internal partition."""
    return (x in (3, 28) and 4 <= z <= 28) or (z in (4, 28) and 3 <= x <= 28)


def voxel(x: int, y: int, z: int) -> int:
    if not (0 <= x < 96 and 0 <= z < 96):
        return AIR_WORD
    cell_x, cell_z = x // 32, z // 32
    if 130 <= y <= 132:
        return 0x000F0000 | REGION_FLOORS[(cell_x, cell_z)]
    if 133 <= y <= 137 and (x % 32 in (0, 31) or z % 32 in (0, 31)):
        return STONE_WORD
    if (cell_x, cell_z) == (0, 1) and 133 <= y <= 137 and shared_room_wall(x % 32, z % 32):
        return STONE_WORD
    return AIR_WORD


def make_chunk(cx: int, cz: int, sample=voxel, layer_count: int = 9, biome_octants=None) -> bytes:
    stream = io.BytesIO()
    with zipfile.ZipFile(stream, "w", compression=zipfile.ZIP_DEFLATED, compresslevel=9) as archive:
        for layer in range(layer_count):
            # VoxelChunk.IO_ReadStreamVoxelData reads x, then y, then z.
            # The old test used x,z,y and put the floor on a vertical plane.
            words = [
                sample(16 * cx + x, 16 * layer + y, 16 * cz + z)
                for x in range(16)
                for y in range(16)
                for z in range(16)
            ]
            # Version 7, expected primitive count, eight biome octant bytes.
            # -1 tells VoxelChunkMesh.Build to rebuild the mesh from voxels.
            expected_primitives = -1 if any(word & 0xFF for word in words) else 0
            biomes = biome_octants(cx, cz, layer) if biome_octants else (1,) * 8
            header = struct.pack("<Bi8B", 7, expected_primitives, *biomes)
            archive.writestr(fixed_entry(f"y{layer}.dat"), header + struct.pack("<4096I", *words), compresslevel=9)
    return stream.getvalue()


def make_map_entries() -> dict[str, bytes]:
    # VoxelMapData.LoadHeaderStream reads version 2 followed by nine int32s.
    # The Atlas expects a world map even for a small private field. Its
    # absence made GetMapAt fail when the user opened the map menu.
    meta = struct.pack("<B9i", 2, -1, 0, 0, 96, 96, 32, 32, 3, 3)
    entries = {"map/map_world/meta.dat": meta}
    for cell_x in range(3):
        for cell_z in range(3):
            region = bytearray((2,))
            for x in range(32):
                for z in range(32):
                    region += bytes((REGION_FLOORS[(cell_x, cell_z)], 133, 0))
            entries[f"map/map_world/region_{cell_x}_{cell_z}.dat"] = bytes(region)
    return entries


def write_world(output: pathlib.Path, config: bytes, chunk_data: dict, map_entries: dict):
    payload = bytearray()
    index = bytearray()
    for (cx, cz), data in chunk_data.items():
        index += struct.pack("<4i", cx, cz, len(payload), len(data))
        payload += data
    record = bytearray()
    record += struct.pack("<I", len(config)) + config
    record += struct.pack("<I", 0)  # no vanilla entity index text
    record += struct.pack("<I", len(chunk_data)) + index
    record += struct.pack("<2I", len(record), len(payload)) + payload
    outer = io.BytesIO()
    with zipfile.ZipFile(outer, "w", compression=zipfile.ZIP_DEFLATED, compresslevel=9) as archive:
        archive.writestr(fixed_entry(output.name), record, compresslevel=9)
        for name, data in map_entries.items():
            archive.writestr(fixed_entry(name), data, compresslevel=9)
    final = b"\x05\x00" + outer.getvalue()
    output.parent.mkdir(parents=True, exist_ok=True)
    output.write_bytes(final)

    check = WorldVoxelData(output)
    assert set(check.index) == set(chunk_data)
    assert set(check.zip.namelist()) == {output.name, *map_entries}
    assert check.index_text == b""
    assert all(check.chunk_bytes(*coord) == data for coord, data in chunk_data.items())
    return final


def make_world(source, output):
    source, output = pathlib.Path(source), pathlib.Path(output)
    if source.resolve() == output.resolve():
        raise ValueError("Input overwrite prohibited")
    source_hash = hashlib.sha256(source.read_bytes()).hexdigest()
    if source_hash != EXPECTED_BASE_SHA256:
        raise ValueError("Unsupported original field.dat; refusing world build")
    baseline = WorldVoxelData(source)
    if baseline.count != 4565 or not set(CHUNKS).issubset(baseline.index):
        raise ValueError("Unexpected source world index")

    chunk_data = {coord: make_chunk(*coord) for coord in CHUNKS}
    map_entries = make_map_entries()
    final = write_world(output, CONFIG, chunk_data, map_entries)
    return {
        "source_sha256": source_hash,
        "target_sha256": hashlib.sha256(final).hexdigest(),
        "chunk_count": len(CHUNKS),
        "vanilla_chunks": 0,
        "vanilla_map_entries": 0,
        "generated_map_entries": len(map_entries),
        "changed_voxel_count": 0,
        "bytes": len(final),
        "structural_validation": True,
        "in_game_validated": False,
    }


if __name__ == "__main__":
    import argparse

    parser = argparse.ArgumentParser()
    parser.add_argument("source")
    parser.add_argument("output")
    args = parser.parse_args()
    print(json.dumps(make_world(args.source, args.output), indent=2))
