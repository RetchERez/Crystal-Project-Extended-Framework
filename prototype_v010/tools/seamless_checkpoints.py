"""Place native save/home crystals without changing native bookmark or heal rules.

By RetchERezzed. HomePointData is the stock save/warp crystal, not a job
CrystalData record. Native chosen bookmark slots and the multiple-home-points option are preserved.
No destination is preactivated, no title teleport is rewritten, and ordinary
inn/healing rules are preserved.
"""
from __future__ import annotations

import json

from campaign_data import CANON, FINALE_OPEN

FIRST_ID = 113000
COUNT = 11
SPARK_CLEARANCE = 8
SEARCH_RADIUS = 28
COMMENT = "The Hollow Star native save/warp crystal. Uses native chosen bookmarks and healing settings."


def _xyz(point):
    return dict(zip("XYZ", point))


def _seeds(world):
    destinations = {row["name"]: row["destinations"] for row in json.loads((CANON / "WORLD_PREVIEW.json").read_text(encoding="utf-8"))["realms"]}
    yield "town", "Lantern Court", "Lantern Court", tuple(world.start), None, None
    # The first outward doorway crossing gives the free Quintar. Put this
    # crystal beyond that scene, so returning to an earlier bookmark cannot
    # bypass the handoff from inside the newly inhabited tree.
    gaia = getattr(world, 'gaia_design', {})
    gaia_anchor = gaia.get('door', world.anchors["Gaia's Spear"]["town"])
    yield "town", "Gaia's Spear", "Gaia's Spear", tuple(gaia_anchor), None, None
    for region, sites in world.poi.items():
        yield "town", region, destinations[region][0], tuple(sites["town"]), None, None
    yield "castle_inner", "Hollow Crown Castle", "Hollow Crown Castle Inner Threshold", tuple(world.castle["arrival"]), tuple(world.castle["gate"]), FINALE_OPEN


def _clear(world, point, occupied):
    if point in occupied:
        return False
    try:
        if tuple(world.clear_spot(point, occupied, radius=0)) != point:
            return False
    except ValueError:
        return False
    x, y, z = point
    if not (1 <= x < 1023 and 1 <= z < 1022 and 1 <= y < 253):
        return False
    # Native crystal radius(.375,.5,.375) and the player landing both fit.
    return ((world.voxel(x, y - 1, z) & 255) not in (0, 141, 142, 246, 247)
            and all((world.voxel(x, y + dy, z) & 255) == 0 for dy in (0, 1, 2)))


def _place(world, anchor, gate, occupied, sparks):
    # Keep crystals to one side of the main approach, with a clear native +Z landing.
    seed = anchor[0] + (4 if gate is None else 0), anchor[1], anchor[2] + (7 if gate is None else 4)
    direction = (1 if anchor[0] > gate[0] else -1) if gate else 0
    for distance in range(SEARCH_RADIUS + 1):
        for dx in range(-distance, distance + 1):
            for dz in range(-distance, distance + 1):
                if max(abs(dx), abs(dz)) != distance:
                    continue
                point = seed[0] + dx, seed[1], seed[2] + dz
                landing = point[0], point[1], point[2] + 1
                if gate and (point[0] - gate[0]) * direction < 2:
                    continue
                if not all(_clear(world, p, occupied) for p in (point, landing)):
                    continue
                # A full level 3x3 ring leaves a no-jump bypass around this
                # player-solid crystal. It cannot plug a one-cell entrance.
                if not all(_clear(world, (point[0] + ox, point[1], point[2] + oz), occupied)
                           for ox in (-1, 0, 1) for oz in (-1, 0, 1)):
                    continue
                if any(sum((a - b) ** 2 for a, b in zip(p, spark)) <= SPARK_CLEARANCE ** 2
                       for p in (point, landing) for spark in sparks):
                    continue
                return point, landing
    raise ValueError(f"No safe native crystal and +Z landing near {anchor}; gate={gate}")


def add_checkpoints(mod, world):
    """Append eleven native HomePoint records after other actors; return placement manifest.

    All placement is staged before mutation. Call once per built mod. Native
    home bookmarks store the visited entity's own ID/name/physical coordinate;
    System.TeleportPoints and assist flags are intentionally not edited.
    """
    existing = mod.setdefault("Entities", [])
    if any(FIRST_ID <= row["ID"] < FIRST_ID + COUNT or row.get("Comments") == COMMENT for row in existing):
        raise ValueError("Native save/warp checkpoints are already present or IDs113000..113010 are occupied")
    occupied = {tuple(row["Coord"][axis] for axis in "XYZ") for row in existing}
    occupied.add(tuple(world.start))
    occupied.update(tuple(row["Coord"][axis] for axis in "XYZ") for row in mod.get("System", {}).get("TeleportPoints", []) if row)
    occupied.update(tuple(building["door"]) for building in getattr(world, "buildings", []))
    occupied.update(tuple(point) for sites in world.poi.values() for key, point in sites.items() if key.endswith("gate"))
    occupied.update(tuple(world.castle[key]) for key in ("gate", "entrance"))
    sparks = [tuple(row["Coord"][axis] for axis in "XYZ") for row in existing if row.get("SparkData") is not None]
    manifest, records = [], []
    seeds = list(_seeds(world))
    if len(seeds) != COUNT:
        raise ValueError("Native crystal placement requires ten town hubs and one final castle threshold")
    for offset, (kind, region, name, anchor, gate, gate_flag) in enumerate(seeds):
        point, landing = _place(world, anchor, gate, occupied, sparks)
        identifier = FIRST_ID + offset
        records.append({"ID": identifier, "Coord": _xyz(point), "BiomeID": world.biome_at(*point), "EntityType": 4,
                        "Comments": COMMENT, "NpcData": None, "SignData": None, "SparkData": None, "DoorData": None,
                        "HomePointData": {"Name": name}, "TreasureData": None, "CrystalData": None, "MarkerData": None})
        manifest.append({"entity_id": identifier, "name": name, "kind": kind, "region": region,
                         "coord": point, "landing": landing, "gate_flag": gate_flag, "bookmark_slots": 3,
                         "blocks_player": True, "level_bypass_ring": 3})
        occupied.update((point, landing))
    existing.extend(records)
    return manifest
