"""Render native world data and local textures into developer review sheets.

Requires Pillow. This is a top-down data preview, not an in-game screenshot.
All texture images are extracted only from the caller's owned game copy.
"""
from argparse import ArgumentParser
from functools import lru_cache
from pathlib import Path
import json

from PIL import Image, ImageDraw, ImageFont

from campaign_data import read_database
from terrain_art import catalog, decode_rgba, read_pack
from voxel_world import WorldVoxelData
from world_preview import FLOOR, Overworld


def render(game, world_path, output, texture_pack=None):
    output.mkdir(parents=True, exist_ok=True)
    world = WorldVoxelData(world_path)
    layout = Overworld()
    definitions = read_database(game, "voxel")
    tiles = {id_value: (round(row["TexTopU"]), round(row["TexTopV"]))
             for id_value, row in definitions.items()}
    tiles.update({216: tiles[119], 217: tiles[122], 218: tiles[17]})
    tiles.update({row["id"]: (row["u"], row["v"]) for row in catalog()})
    _, images = read_pack(texture_pack or game / "Content/Textures/Voxel.dat")
    width, height, pixels = decode_rgba(images["VoxelAtlas"])
    atlas = Image.frombytes("RGBA", (width, height), bytes(pixels))

    @lru_cache(maxsize=128)
    def values(cx, cz, layer):
        with world.chunk_zip(cx, cz) as chunk:
            if f"y{layer}.dat" not in chunk.namelist():
                return (0,) * 4096
        return world.slice_values(cx, cz, layer)[1]

    def voxel(x, y, z):
        return values(x // 16, z // 16, y // 16)[((x % 16) * 16 + y % 16) * 16 + z % 16] & 255

    @lru_cache(maxsize=256)
    def tile_image(material):
        u, v = tiles.get(material, (0, 0))
        return atlas.crop((u * 18 + 1, v * 18 + 1, u * 18 + 17, v * 18 + 17))

    def plan(x0, z0, x1, z1, floor):
        result = Image.new("RGBA", ((x1 - x0 + 1) * 16, (z1 - z0 + 1) * 16), "#17252c")
        for x in range(x0, x1 + 1):
            for z in range(z0, z1 + 1):
                px, py = (x - x0) * 16, (z - z0) * 16
                material = voxel(x, floor, z)
                result.alpha_composite(tile_image(material), (px, py))
                for y in range(floor + 12, floor, -1):
                    material = voxel(x, y, z)
                    if not material:
                        continue
                    result.alpha_composite(tile_image(material), (px, py))
                    draw = ImageDraw.Draw(result)
                    draw.line((px, py + 15, px + 15, py + 15), fill=(18, 25, 27, 200), width=2)
                    draw.line((px, py, px + 15, py), fill=(232, 227, 200, 90))
                    break
        return result.convert("RGB")

    font = ImageFont.truetype("C:/Windows/Fonts/segoeui.ttf", 16)
    small = ImageFont.truetype("C:/Windows/Fonts/segoeui.ttf", 12)
    keys = ["starting_town", "headquarters", "heart_below"]
    keys.extend(key for key in sorted(layout.local_maps) if key not in keys)
    sheet = Image.new("RGB", (1600, 70 + 340 * 7), "#18252d")
    draw = ImageDraw.Draw(sheet)
    draw.text((18, 12), "Hollow Star | Map review | All 27 local maps", font=font, fill="#f7e9cf")
    draw.text((18, 36), "Top-down native data preview. Wall-light dots show the added fixture positions. This is not an in-game camera render.", font=small, fill="#bed3d8")
    for index, key in enumerate(keys):
        name, x0, z0, x1, z1 = layout.local_maps[key]
        image = plan(x0, z0, x1, z1, FLOOR)
        for fixtures in layout.dungeon_lights.values():
            for x, y, z, material in fixtures:
                if x0 <= x <= x1 and z0 <= z <= z1 and voxel(x, y, z) == material:
                    px, py = (x - x0) * 16 + 8, (z - z0) * 16 + 8
                    ImageDraw.Draw(image).ellipse((px - 3, py - 3, px + 3, py + 3), fill="#ffdd92")
        image.thumbnail((374, 286), Image.Resampling.LANCZOS)
        x, y = (index % 4) * 400, 70 + (index // 4) * 340
        draw.rounded_rectangle((x + 5, y + 3, x + 394, y + 332), radius=8, fill="#22343c")
        draw.text((x + 14, y + 10), name[:45], font=small, fill="#f1e3c4")
        draw.text((x + 14, y + 29), key, font=small, fill="#91b5bd")
        sheet.paste(image, (x + (400 - image.width) // 2, y + 46 + (286 - image.height) // 2))
        image.save(output / (key + ".png"))
    sheet.save(output / "All_Local_Maps.png")
    plan(0, 0, 255, 255, 228).resize((1024, 1024), Image.Resampling.LANCZOS).save(output / "Overworld.png")
    (output / "Review.json").write_text(json.dumps({"world": str(world_path), "maps": keys,
        "preview": "Native world and owned texture data, software top-down projection", "native_visual_test": False}, indent=2))


if __name__ == "__main__":
    parser = ArgumentParser(description=__doc__)
    parser.add_argument("game", type=Path)
    parser.add_argument("world", type=Path)
    parser.add_argument("output", type=Path)
    parser.add_argument("--texture-pack", type=Path)
    args = parser.parse_args()
    render(args.game, args.world, args.output, args.texture_pack)
