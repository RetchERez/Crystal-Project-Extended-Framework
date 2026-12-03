"""Material and visibility pass for the authored world, with no route changes."""
from terrain_art import catalog

BASALT, SANDSTONE, STARSTONE, TIDALSTONE = 166, 199, 200, 219
NATURAL_MATERIALS = {1, 9, 21, 24, BASALT, SANDSTONE, STARSTONE, TIDALSTONE}
TRANSITION_FAMILIES = {"snowline", "dune", "ashline", "starlight", "mossbank", "meadowstone"}
REGION_LIGHTS = {
    "Thornwake": 201, "Glasswind": 215, "Astravale": 204, "Bellsunder": 215,
    "Sunchasm": 202, "Emberfall": 202, "Gloamfen": 208, "Duskwater": 204,
}


def polish_details(world, floor):
    # Stained glass belongs in walls. It is a thin native primitive and
    # cannot support a walking floor across the Bellsunder boss arena.
    world.surface = {point: (height, 122 if tile == 168 else tile)
                     for point, (height, tile) in world.surface.items()}
    world.porches = set()
    for (x, z), (dx, dz), footing in world.house_fronts:
        material = {49: 119, 28: 122, 34: BASALT}.get(footing, footing)
        for distance in (1, 2):
            point = x + dx * distance, z + dz * distance
            if (point not in world.surface or point in world.props or point in world.routes
                    or point in world.reserved or world.surface[point][1] == 246):
                continue
            world.surface[point] = floor, material
            world.porches.add(point)

    # Ground-only inlays leave every actor position and collision footprint intact.
    for (x, z), (height, tile) in list(world.surface.items()):
        point = x, z
        if point in world.props or tile == 246:
            continue
        if 1 <= x <= 30 and 1 <= z <= 62:
            beds = ((5, 10), (25, 10), (5, 25), (25, 25))
            bed = next(((cx, cz) for cx, cz in beds if abs(x - cx) <= 2 and abs(z - cz) <= 2), None)
            if bed:
                cx, cz = bed
                world.surface[point] = height, 1 if abs(x - cx) <= 1 and abs(z - cz) <= 1 else 20
                if x == cx and abs(z - cz) == 1:
                    world.canopy[x, z, floor + 1] = 81
            elif 10 <= (x - 15) ** 2 + (z - 20) ** 2 <= 16:
                world.surface[point] = height, 122
        elif point in world.finale_floor and abs(x - 128) <= 1 and 85 <= z <= 98:
            world.surface[point] = height, 134
        elif 22 <= (x - 128) ** 2 + (z - 128) ** 2 <= 29:
            world.surface[point] = height, 119
    world.dungeon_lights = {}
    for realm, encounter in world.dungeon_encounters.items():
        lamp = REGION_LIGHTS[realm]
        fixtures = []
        for prefix, anchors in (
            ("dungeon_", (*encounter["enemies"], encounter["treasure"], encounter["boss"])),
            ("inner_", (encounter["inner_arrival"], *encounter["inner_enemies"], encounter["inner_boss"])),
        ):
            _, x0, z0, x1, z1 = world.local_maps[prefix + realm.lower()]
            walls = {point for point, (_, height) in world.props.items()
                     if x0 <= point[0] <= x1 and z0 <= point[1] <= z1 and height >= 3}
            used = set()
            for ax, az in anchors:
                choices = walls - used
                if not choices:
                    raise ValueError(f"No wall lighting location in {prefix}{realm}")
                x, z = min(choices, key=lambda p: (abs(p[0] - ax) + abs(p[1] - az), p))
                used.add((x, z))
                # Recessed fixture, with the solid wall footing retained.
                world.wall_details[x, z, floor + 3] = lamp
                fixtures.append((x, floor + 3, z, lamp))
        world.dungeon_lights[realm] = fixtures


def transition_counts(surface):
    families = {row["id"]: row["family"] for row in catalog() if row["mask"]}
    counts = {}
    for tile in surface.values():
        if tile in families:
            family = families[tile]
            counts[family] = counts.get(family, 0) + 1
    return counts
