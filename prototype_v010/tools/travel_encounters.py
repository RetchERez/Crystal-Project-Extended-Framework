"""Overworld encounter zones and private field sprites for authored patrols."""
from pathlib import Path
from struct import pack

from terrain_art import SEA, decode_rgba, encode_rgba, read_pack, write_pack

FIRST_TROOP = 2120
SEA_ZONE = 9
SPRITE_PREFIX = "HS_Patrol_"


def encounter_grid(travel, realms=None):
    if realms is None:
        from campaign_data import lore
        realms = lore()["realms"]
    zones = {name: index for index, name in enumerate(realms, 1)}
    shelters = [entry.pin for entry in travel.entries]
    shelters += list(travel.roosts)
    shelters += [pier for pier, _, _ in travel.docks.values()]
    safe = travel.bridges | travel.props.keys()
    for x, z in shelters:
        safe.update(((x + dx) % travel.size, (z + dz) % travel.size)
                    for dx in range(-6, 7) for dz in range(-6, 7)
                    if dx * dx + dz * dz <= 36)
    grid = bytearray(b"a" * travel.size ** 2)
    for (x, z), tile in travel.surface.items():
        if (x, z) in safe:
            continue
        region = travel.region_at.get((x, z))
        if tile == SEA:
            zone = SEA_ZONE
        elif region in zones:
            zone = zones[region]
        else:
            region = min(travel.realm_centers, key=lambda name:
                         (x - travel.realm_centers[name][0]) ** 2 + (z - travel.realm_centers[name][1]) ** 2)
            zone = zones[region]
        grid[z * travel.size + x] += zone
    return bytes(grid)


def create_travel_troops(data, monsters, story):
    from campaign_data import monster_record, troop

    variants = [
        [(mob["name"], mob["texture_source_id"]) for mob in realm["enemies"]]
        for realm in story["realms"].values()
    ]
    variants.append([("Drift Jelly", 21), ("Reef Shark", 164)])
    for zone, entries in enumerate(variants):
        for variant, (name, source) in enumerate(entries):
            encounter_id = FIRST_TROOP + zone * 2 + variant
            record = monster_record(monsters[source], encounter_id, name, 0, None)
            record.update(Comments="Hollow Star overworld encounter.", LocationBiomeID=185,
                          HP=46 + 9 * variant, PAtk=22 + 3 * variant,
                          Exp=28 + 6 * variant, JP=4 + variant, Money=6 + 2 * variant + 2 * (zone + 1 == SEA_ZONE))
            data["Monsters"].append(record)
            data["Troops"].append(troop(encounter_id, name, (encounter_id,)))


def field_sprite(png, *, halo=None):
    width, height, pixels = decode_rgba(png)
    occupied = [(i % width, i // width) for i, alpha in enumerate(pixels[3::4]) if alpha]
    if not occupied:
        raise ValueError("Encounter sprite is fully transparent")
    left, top = min(x for x, _ in occupied), min(y for _, y in occupied)
    source_w = max(x for x, _ in occupied) - left + 1
    source_h = max(y for _, y in occupied) - top + 1
    cell_limit = 28 if halo else 24
    scale = min(cell_limit / source_w, cell_limit / source_h)
    target_w, target_h = max(1, round(source_w * scale)), max(1, round(source_h * scale))
    result = bytearray(96 * 128 * 4)
    for row in range(4):
        for column, bob in enumerate((0, 1, 0)):
            if halo:
                paint_halo(result, row, column, halo)
            for y in range(target_h):
                sy = top + min(source_h - 1, (2 * y + 1) * source_h // (2 * target_h))
                for x in range(target_w):
                    dx = target_w - x - 1 if row == 3 else x
                    sx = left + min(source_w - 1, (2 * dx + 1) * source_w // (2 * target_w))
                    source = (sy * width + sx) * 4
                    target = ((row * 32 + 28 - target_h + bob + y) * 96 + column * 32
                              + (32 - target_w) // 2 + x) * 4
                    result[target:target + 4] = pixels[source:source + 4]
    return encode_rgba(96, 128, result)


def paint_halo(pixels, row, column, color):
    # Narrow at the tips and strongest where the flame hugs the floor.
    for y in range(1, 31):
        rise = 30 - y
        half_width = 15 - rise * 2 // 5
        sway = ((rise // 3 + column + row) % 5) - 2
        center = max(half_width, min(31 - half_width, 15 + sway))
        for x in range(center - half_width, center + half_width + 1):
            distance = abs(x - center)
            alpha = 60 + 7 * (half_width - distance)
            if y >= 26 or distance >= half_width - 1:
                alpha = max(alpha, 155)
            target = ((row * 32 + y) * 96 + column * 32 + x) * 4
            pixels[target:target + 4] = bytes((*color, alpha))


def install_patrol_sprites(game, destination, mod):
    _, source = read_pack(game / "Content/Textures/Monster.dat")
    target = destination / "Content/Textures/Actor.dat"
    header, actors = read_pack(target)
    monsters = {record["ID"]: record for record in mod["Monsters"]}
    troops = {record["ID"]: record for record in mod["Troops"]}
    patrols = {page["TroopID"] for record in mod["Entities"] if record["EntityType"] == 2
               for page in record["SparkData"]["TroopPages"]}
    bosses = {int(outfit["TextureKey"].rsplit("_", 1)[1])
              for record in mod["Entities"] if record["NpcData"] is not None
              for outfit in record["NpcData"]["Outfits"]
              if (outfit["TextureKey"] or "").startswith("Actor/HS_Boss_")}
    for troop_id in sorted(patrols | bosses):
        lead = monsters[troops[troop_id]["Members"][0]["MonsterID"]]
        key = lead["TexturePath"].removeprefix("Monster/")
        if troop_id in bosses:
            halo = (230, 85, 75) if troop_id == 1990 else (164, 100, 226)
            actors[f"HS_Boss_{troop_id}"] = field_sprite(source[key], halo=halo)
        else:
            actors[f"{SPRITE_PREFIX}{troop_id}"] = field_sprite(source[key])
    version = header[:2]
    timestamps = header[6:] + pack("<HBBBBB", 2026, 11, 16, 0, 0, 0) * (len(patrols) + len(bosses))
    write_pack(target, version + pack("<I", len(actors)) + timestamps, actors)
    return len(patrols) + len(bosses)


if __name__ == "__main__":
    import sys
    from world_preview import Overworld

    Path(sys.argv[1]).write_bytes(encounter_grid(Overworld().travel))
