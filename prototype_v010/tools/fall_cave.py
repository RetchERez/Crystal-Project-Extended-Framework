"""A physical, scripted-encounter opening below Lantern Court's west outskirts.

By RetchERezzed. This module owns terrain and anchors only. Battle flags,
supplies, healing, dialogue and new-game placement belong to campaign data.
"""
from __future__ import annotations

import json
from pathlib import Path

OPENING_CAVE_BIOME = 186


def build_fall_cave(world):
    # Keep the whole complex outside all existing building projections. The
    # two battle rooms turn a corner, so the next passage is readable from the
    # normal camera and the start is sheltered from both encounter anchors.
    from seamless_world import AIR_WORD, FLOOR, word

    floor = FLOOR - 16
    tile = 29
    before = set(world.underground_walk)
    old_blocks = set(world.blocks)
    old_routes = set(world.routes)
    world._room(300, 564, floor, 8, 6, tile=tile)
    world._tunnel((300, 564), (321, 564), floor, width=1, tile=tile)
    world._room(321, 564, floor, 7, 7, tile=tile)
    world._tunnel((321, 564), (321, 586), floor, width=1, tile=tile)
    # A broad right-hand resting bay leaves the recovery actor clear of the
    # main passage. Its entire south face opens into a supported foreground
    # gallery, through the far edge of the next room. No wall is left just
    # south of the spring to hide it from the normal camera. Both carves keep
    # their indoor-cutaway ceilings and leave the town surface intact.
    world._room(327, 575, floor, 4, 3, kind='rect', tile=tile)
    world._room(327, 586, floor, 4, 7, kind='rect', tile=tile)
    world._room(321, 586, floor, 8, 7, tile=tile)
    world._tunnel((321, 586), (334, 586), floor, width=1, tile=tile)

    # Sole final threshold: enough room for the native two-voxel actor and a
    # campaign-authored3-part blocker, with stone jambs preventing a side
    # bypass. Keep the native door's two-high lintel to prevent an overhead
    # jump-through gap while providing a broad three-tile passage.
    for z in range(584, 589):
        for y in range(floor + 1, floor + 6):
            world.blocks[332, y, z] = (
                AIR_WORD if abs(z-586) <= 1 and y <= floor + 2
                else word(9, indoor=True))

    # The engine's existing cardinal 45-degree stair family, ascending east.
    # Deep treads retain natural rock overhead; only the last six rows open
    # into daylight. No teleport, jump or one-way fall is needed to leave.
    world._site_stairs((334, floor + 1, 586), (1, 0), 16, ascending=True)
    stairs = []
    for t in range(17):
        x, y = 334 + t, floor + t
        for z in range(585, 588):
            if t < 16:
                stairs.append((x, y + 1, z))
            if t >= 10:
                for h in range(y + 2, max(y + 5, world.surface[x, z][0] + 3)):
                    world.blocks[x, h, z] = AIR_WORD
        # Retaining cheeks keep the stair opening legible at ground level.
        if t >= 10:
            for z in (584, 588):
                for h in range(y, FLOOR + 2):
                    world.blocks[x, h, z] = word(9, indoor=h <= FLOOR)

    # Reserve the daylight landing and Nan's greeting through the town road.
    # Existing town structures and roads are never carved or repainted.
    for x in range(350, 361):
        for z in range(583, 590):
            if (x, z) in world.building_footprint:
                raise ValueError('Opening cave landing intersects a building')
            world.surface[x, z] = (FLOOR, 21)
            for y in range(FLOOR + 1, FLOOR + 4):
                world.blocks[x, y, z] = AIR_WORD
            world.routes.add((x, z))

    cave_walk = world.underground_walk - before
    footprint_set = {(x, z) for x, _, z in cave_walk}
    footprint = sorted(footprint_set)
    if footprint_set & world.building_footprint:
        raise ValueError('Opening cave intersects an existing building')
    if footprint_set & old_routes:
        raise ValueError('Opening cave intersects an existing road')
    # Existing explicit subterranean construction would be a real conflict,
    # even if it happens to use the same floor height or native material.
    if any(p in old_blocks for p in world.blocks
           if (p[0], p[2]) in footprint_set and floor <= p[1] <= floor + 6):
        raise ValueError('Opening cave intersects existing authored geometry')

    point = lambda x, z: (x, floor + 1, z)
    world.opening_spawn = point(300, 564)
    world.local_map_ids['opening_cave'] = OPENING_CAVE_BIOME
    world.fall_cave = {
        'name': 'Fallen Star Cavern',
        'spawn': world.opening_spawn,
        'supply_chest': point(297, 566),
        'encounter1': point(321, 564),
        'recovery': point(324, 575),
        'recovery_alcove_bounds': (323, 572, 331, 578),
        'recovery_south_open_bounds': (323, 579, 331, 593),
        'encounter2': point(321, 586),
        'encounters': [point(321, 564), point(321, 586)],
        'exit_gate': point(332, 586),
        'exit_gate_cells': [point(332,z) for z in (585,586,587)],
        'exit': (350, FLOOR + 1, 586),
        'greeting': (356, FLOOR + 1, 586),
        'waypoints': [point(300, 564), point(321, 564), point(321, 575),
                      point(324, 575), point(321, 586), point(332, 586),
                      point(334, 586), (350, FLOOR + 1, 586),
                      (356, FLOOR + 1, 586), (380, FLOOR + 1, 580)],
        'stairs': stairs,
        'floor_y': floor,
        'ceiling_y': floor + 6,
        'floor_tile': tile,
        'ceiling_tile': 9,
        'biome': OPENING_CAVE_BIOME,
        'biome_bounds': (288, 552, 352, 600),
        'footprint': footprint,
        'encounter_policy': 'scripted_only',
        'connection': 'continuous_native_stairs',
        'native_validation': 'Pending Windows camera and collision checks',
    }
    return world.fall_cave


def cave_biome(world, x, y, z):
    """Use a cave palette below ground without assigning it to town actors."""
    cave = getattr(world, 'fall_cave', None)
    if cave:
        xmin, zmin, xmax, zmax = cave['biome_bounds']
        if xmin <= x <= xmax and zmin <= z <= zmax and y < 128:
            return cave['biome']
    return None


def export_fall_cave(world, directory):
    path = Path(directory) / 'fall_cave_geometry.json'
    path.write_text(json.dumps(world.fall_cave, indent=2), encoding='utf-8')
    return path


def fall_cave_chart(world):
    """Sample the walked cave floor, rather than the soil above its ceiling."""
    cave = world.fall_cave
    footprint = set(cave['footprint'])
    candidates = {p for p in world.underground_walk
                  if (p[0], p[2]) in footprint and world.is_walkable(p)}
    for x in range(cave['exit'][0], cave['greeting'][0] + 3):
        for z in range(583, 590):
            p = (x, cave['exit'][1], z)
            if world.is_walkable(p):
                candidates.add(p)
    columns = {}
    for x, y, z in candidates:
        p = (x, y, z)
        tile, height = world.voxel(x, y - 1, z) & 255, y
        if p in world.ramps:
            tile, height = world.voxel(*p) & 255, y + 1
        if (x, z) not in columns or columns[x, z][1] < height:
            columns[x, z] = (tile, height)
    x0 = (min(x for x, _ in columns) - 4) // 32 * 32
    z0 = (min(z for _, z in columns) - 4) // 32 * 32
    x1 = ((max(x for x, _ in columns) + 5 + 31) // 32) * 32
    z1 = ((max(z for _, z in columns) + 5 + 31) // 32) * 32
    return x0, z0, x1 - x0, z1 - z0, columns
