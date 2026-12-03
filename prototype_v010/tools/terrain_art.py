"""Build private atlas transitions and the coastal ship from locally owned assets."""
from __future__ import annotations

import argparse
import json
import struct
import zlib
from pathlib import Path
from math import sin

PNG = b"\x89PNG\r\n\x1a\n"
CATALOG = Path(__file__).resolve().parents[2] / "canon/TERRAIN_EDGES.json"
SEA = 246
CLEAR_PLAIN = 218
DIRECTIONS = ((0, -1), (1, 0), (0, 1), (-1, 0))
GROUPS = ("shore", "trail", "woodland")


def catalog():
    return json.loads(CATALOG.read_text(encoding="utf-8"))


def palette_map(palette):
    colors = {"shore": "#b9a476", "trail": "#82945b", "woodland": "#568052"}
    return {tile["id"]: tile.get("color", colors.get(tile["family"])) for tile in catalog()} | {CLEAR_PLAIN: palette[17]}


def edge_tiles(surface, *, wrap=False, size=256, blocked=()):
    recipes = catalog()
    by_mask = {(row["family"], row["mask"]): row["id"] for row in recipes}
    by_source = {}
    for row in recipes:
        if row.get("targets"):
            by_source.setdefault(row["base"], []).append(row)
    blocked = set(blocked)
    result = surface.copy()
    for point, tile in surface.items():
        if point in blocked:
            continue
        x, z = point
        neighbors = [surface.get(((x + dx) % size, (z + dz) % size) if wrap else (x + dx, z + dz))
                     for dx, dz in DIRECTIONS]
        if tile == 2:
            family, targets = "shore", (SEA,)
        elif tile == 17 and any(neighbor in (1, 21) for neighbor in neighbors):
            family, targets = "trail", (1, 21)
        elif tile == 17:
            family, targets = "woodland", (20, 29)
        else:
            family, targets = "", ()
        mask = sum(1 << i for i, neighbor in enumerate(neighbors) if neighbor in targets)
        if mask:
            result[point] = by_mask[family, mask]
            continue
        matches = [row for row in by_source.get(tile, ()) if any(row["mask"] & (1 << i) and neighbor in row["targets"]
                                                for i, neighbor in enumerate(neighbors))]
        if matches:
            # Let the continuous outside edge lead at a corner. Alternating
            # equal corner choices avoids a repeated diagonal zipper.
            result[point] = matches[(x + z) % len(matches)]["id"]
    return result


def read_pack(path):
    raw = path.read_bytes()
    version, count = struct.unpack_from("<HI", raw)
    if version != 0:
        raise ValueError(f"Unknown texture pack version for {path}")
    offset = 6 + 7 * count
    header = raw[:offset]
    images = {}
    for _ in range(count):
        keylen, = struct.unpack_from("<I", raw, offset)
        offset += 4
        key = raw[offset:offset + keylen].decode("utf-8")
        offset += keylen
        imglen, = struct.unpack_from("<I", raw, offset)
        offset += 4
        images[key] = raw[offset:offset + imglen]
        offset += imglen
    if offset != len(raw) or len(images) != count:
        raise ValueError(f"Invalid texture stream {path}")
    return header, images


def write_pack(path, header, images):
    result = bytearray(header)
    for key, pixels in images.items():
        key = key.encode("utf-8")
        result += struct.pack("<I", len(key)) + key + struct.pack("<I", len(pixels)) + pixels
    path.write_bytes(result)


def decode_rgba(png):
    if png[:8] != PNG:
        raise ValueError("Expected a PNG image")
    width, height, depth, color, compression, filtering, interlace = struct.unpack_from(">IIBBBBB", png, 16)
    if (depth, color, compression, filtering, interlace) != (8, 6, 0, 0, 0):
        raise ValueError("Expected a noninterlaced RGBA texture")
    chunks = []
    offset = 8
    while offset < len(png):
        length, kind = struct.unpack_from(">I4s", png, offset)
        if kind == b"IDAT":
            chunks.append(png[offset + 8:offset + 8 + length])
        offset += length + 12
    raw = zlib.decompress(b"".join(chunks))
    stride = width * 4
    output = bytearray(stride * height)
    for y in range(height):
        start = (stride + 1) * y
        mode = raw[start]
        for x in range(stride):
            idx = y * stride + x
            left = output[idx - 4] if x >= 4 else 0
            up = output[idx - stride] if y else 0
            corner = output[idx - stride - 4] if x >= 4 and y else 0
            if mode == 4:
                p = left + up - corner
                guess = min((left, up, corner), key=lambda candidate: abs(p - candidate))
            else:
                guess = (0, left, up, (left + up) // 2)[mode]
            output[idx] = (raw[start + x + 1] + guess) & 255
    return width, height, output


def encode_rgba(width, height, pixels):
    def chunk(kind, data):
        return struct.pack(">I", len(data)) + kind + data + struct.pack(">I", zlib.crc32(kind + data))
    stride = width * 4
    raw = b"".join(b"\x00" + pixels[y:y + stride] for y in range(0, len(pixels), stride))
    return (PNG + chunk(b"IHDR", struct.pack(">IIBBBBB", width, height, 8, 6, 0, 0, 0)) +
            chunk(b"IDAT", zlib.compress(raw, level=9)) + chunk(b"IEND", b""))


def make_atlas(stock):
    width, height, pixels = decode_rgba(stock)
    if (width, height) != (432, 432):
        raise ValueError("Unexpected native atlas dimensions")
    original = bytes(pixels)

    def color(u, v, x, y):
        index = ((18 * v + 1 + y) * width + 18 * u + 1 + x) * 4
        return original[index:index + 4]

    for recipe in catalog():
        family, mask, u, v = (recipe[field] for field in ("family", "mask", "u", "v"))
        if any(color(u, v, x, y)[3] for x in range(16) for y in range(16)):
            raise ValueError(f"Atlas cell {u},{v} is used by the original art")
        base_u, base_v = recipe.get("base_uv", (0, 4 if family == "shore" else 2))
        for py in range(18):
            for px in range(18):
                x, y = min(15, max(0, px - 1)), min(15, max(0, py - 1))
                edge = min((distance for i, distance in enumerate((y, 15 - x, 15 - y, x)) if mask & (1 << i)), default=99)
                wave = sin((x + y) * 0.91) * 0.65 + sin((x - y) * 0.53) * 0.5
                mix = min(0.94, max(0.0, (5.1 - edge + wave) / 5.1))
                a = color(base_u, base_v, x, y)
                if "tint" in recipe:
                    a = tuple(min(255, round(channel * recipe["tint"][i])) if i < 3 else channel for i, channel in enumerate(a))
                if "blend_uv" in recipe:
                    b = color(*recipe["blend_uv"], x, y)
                    tint = recipe.get("blend_tint", (1, 1, 1))
                    b = tuple(min(255, round(channel * tint[i])) if i < 3 else channel for i, channel in enumerate(b))
                    mix = mix * mix * (3 - 2 * mix)
                elif family == "shore":
                    b = (184, 189, 157, 255) if edge < 1 and (x + 3 * y) % 7 < 3 else (123, 132, 111, 255)
                elif family == "trail":
                    b = color(0, 0, x, y)
                else:
                    b = color(3, 2, x, y)
                out = ((18 * v + py) * width + 18 * u + px) * 4
                pixels[out:out + 4] = bytes(round(p * (1 - mix) + q * mix) for p, q in zip(a, b))
    return encode_rgba(width, height, bytes(pixels))


def ship_sprite():
    width, height = 96, 128
    pixels = bytearray(width * height * 4)
    ink, dark, hull, wood = (26, 33, 42, 255), (69, 42, 40, 255), (106, 65, 46, 255), (169, 112, 65, 255)
    linen, shade, cord, flag = (242, 222, 174, 255), (183, 160, 120, 255), (117, 85, 58, 255), (158, 64, 62, 255)
    wakes = (107, 188, 197, 148)

    def polygon(column, row, vertices, color):
        for y in range(min(y for _, y in vertices), max(y for _, y in vertices) + 1):
            for x in range(min(x for x, _ in vertices), max(x for x, _ in vertices) + 1):
                if 0 <= x < 32 and 0 <= y < 32:
                    hit = False
                    for (ax, ay), (bx, by) in zip(vertices, vertices[1:] + vertices[:1]):
                        if (ay > y + 0.5) != (by > y + 0.5) and x + 0.5 < ax + (bx - ax) * (y + 0.5 - ay) / (by - ay):
                            hit = not hit
                    if hit:
                        index = ((32 * row + y) * width + 32 * column + x) * 4
                        pixels[index:index + 4] = bytes(color)

    for row in range(4):
        for column, bob in enumerate((0, 1, 0)):
            wide = row % 2 == 1
            def paint(points, color):
                if row == 3:
                    points = [(31 - x, y) for x, y in points]
                polygon(column, row, [(x, y + bob) for x, y in points], color)

            paint([(2, 24), (30, 24), (29, 26), (4, 27)], wakes)
            if wide:
                paint([(2, 17), (29, 17), (27, 22), (21, 25), (7, 23)], ink)
                paint([(4, 18), (27, 18), (23, 22), (8, 22)], hull)
                paint([(6, 18), (27, 18), (25, 19), (7, 20)], wood)
                paint([(14, 3), (16, 3), (16, 19), (14, 19)], cord)
                paint([(16, 5), (26, 15), (16, 16)], shade)
                paint([(17, 6), (24, 14), (17, 14)], linen)
                paint([(15, 3), (22, 4), (15, 6)], flag)
            else:
                paint([(6, 17), (26, 17), (25, 23), (17, 26), (8, 23)], ink)
                paint([(8, 18), (24, 18), (22, 22), (17, 24), (10, 22)], dark if row == 2 else hull)
                paint([(9, 18), (23, 18), (21, 20), (11, 20)], wood)
                paint([(14, 3), (16, 3), (16, 19), (14, 19)], cord)
                paint([(11, 6), (20, 6), (22, 15), (10, 15)], shade)
                paint([(12, 7), (19, 7), (20, 13), (12, 13)], linen)
                paint([(15, 3), (20, 3), (20, 5), (15, 5)], flag)
    return encode_rgba(width, height, bytes(pixels))


def install(game, destination):
    if game.resolve() == destination.resolve():
        raise ValueError("Texture build requires a separate private game copy")
    source = game / "Content/Textures"
    target = destination / "Content/Textures"
    for pack, key, builder in (("Voxel.dat", "VoxelAtlas", make_atlas),
                               ("Actor.dat", "Animal_SalmonD_Mount", lambda _: ship_sprite())):
        header, images = read_pack(source / pack)
        images[key] = builder(images[key])
        write_pack(target / pack, header, images)
        print(f"Updated private texture {key}")


if __name__ == "__main__":
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("game", type=Path)
    parser.add_argument("destination", type=Path)
    parser.add_argument("--mod", type=Path)
    args = parser.parse_args()
    install(args.game, args.destination)
    if args.mod:
        from travel_encounters import install_patrol_sprites
        count = install_patrol_sprites(args.game, args.destination, json.loads(args.mod.read_text(encoding="utf-8")))
        print(f"Generated {count} private monster and boss field atlases")
        from campaign_audio import install as install_audio
        install_audio(args.game, args.destination)
