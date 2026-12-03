"""Compact, wraparound travel surface above the detailed local maps."""
from dataclasses import dataclass
from math import cos, sin

from entity_authoring import action, ask, branch, cond_flag, cond_number, entity, say, teleport_from
from terrain_art import CLEAR_PLAIN, SEA, catalog, edge_tiles
from map_polish import BASALT, SANDSTONE, STARSTONE, TIDALSTONE
from world_hall_patch import AIR_WORD

TRAVEL_FLOOR = 228
TRAVEL_BIOME = 185
SKY_UNLOCKED = "THS_SKY_OWL_UNLOCKED"
ANSWER = "THS_TravelChoice"


@dataclass(frozen=True)
class Destination:
    name: str
    kind: str
    realm: str
    pin: tuple[int, int]
    local: tuple[int, int]
    chart: str | None = None


def travel_coord(point):
    return dict(zip(("X", "Y", "Z"), (point[0], TRAVEL_FLOOR + 1, point[1])))


REGIONAL_PINS = {
    "Thornwake": ((77, 69), (60, 55), (92, 49)),
    "Glasswind": ((136, 52), (118, 55), (130, 36)),
    "Astravale": ((183, 74), (205, 89), (203, 60)),
    "Bellsunder": ((200, 138), (179, 116), (216, 147)),
    "Sunchasm": ((178, 189), (198, 183), (166, 211)),
    "Emberfall": ((123, 196), (103, 195), (137, 215)),
    "Gloamfen": ((74, 170), (53, 174), (87, 203)),
    "Duskwater": ((46, 119), (55, 91), (34, 108)),
}

# The coast follows headlands, river mouths, bays, and two broad peninsulas.
COAST = (
    (44, 65), (67, 49), (83, 36), (99, 37), (114, 24), (134, 27),
    (148, 39), (166, 36), (183, 41), (207, 53), (228, 76),
    (225, 94), (214, 107), (217, 121), (230, 133), (237, 151),
    (228, 168), (214, 172), (217, 190), (203, 206), (180, 211),
    (161, 225), (141, 233), (121, 225), (107, 213), (87, 219),
    (66, 207), (53, 193), (33, 181), (37, 158), (49, 140),
    (37, 131), (23, 122), (23, 107), (33, 88), (49, 80),
)


def inside_polygon(x, z, outline):
    inside = False
    for (ax, az), (bx, bz) in zip(outline, outline[1:] + outline[:1]):
        if (az > z) != (bz > z) and x < ax + (bx - ax) * (z - az) / (bz - az):
            inside = not inside
    return inside


class TravelMap:
    def __init__(self, field, size, line):
        self.size = size
        self.entries = [
            Destination("Gaia's Spear", "Headquarters", "", (128, 143), (128, 128), "headquarters"),
            Destination("Hollow Crown Castle", "Castle", "", (128, 124), field.finale_return),
        ]
        tree, castle = (entry.pin for entry in self.entries)
        self.realm_centers = {}
        self.roads = set()
        self.props = {}
        protected = set()

        def flatten(close_to, radius):
            x, z = close_to
            protected.update((x + dx, z + dz)
                             for dx in range(-radius, radius + 1) for dz in range(-radius, radius + 1))

        def road(points, width=1):
            for start, end in zip(points, points[1:]):
                for x, z in line(start, end):
                    for dx in range(-width, width + 1):
                        for dz in range(-width, width + 1):
                            if abs(dx) + abs(dz) <= width:
                                self.roads.add((x + dx, z + dz))

        for realm, center in field.realm_centers.items():
            hub_pin, field_pin, dungeon_pin = REGIONAL_PINS[realm]
            self.realm_centers[realm] = hub_pin
            regional_sites = [site for site in field.sites if site["realm"] == realm]
            hub = next(site for site in regional_sites if site["point"] == center)
            field_site = next(site for site in regional_sites if site["kind"] == "Expedition")
            dungeon = next(site for site in regional_sites if site["kind"] == "Dungeon")
            hub_kind = "Town" if hub["kind"] == "Town" else "Waystation"
            for site, pin, kind, chart in (
                    (hub, hub_pin, hub_kind, f"{hub_kind.lower()}_{realm.lower()}"),
                    (field_site, field_pin, "Field", None),
                    (dungeon, dungeon_pin, "Dungeon", f"dungeon_{realm.lower()}")):
                self.entries.append(Destination(site["name"], kind, realm, pin, site["point"], chart))
                flatten(pin, 3)
                road((hub_pin, pin))

        highways = (
            ("Duskwater", ((56, 106), (74, 94), (78, 82)), "Thornwake"),
            ("Thornwake", ((93, 69), (111, 72), (132, 67)), "Glasswind"),
            ("Glasswind", ((151, 60), (164, 66)), "Astravale"),
            ("Astravale", ((189, 94), (191, 108), (201, 121)), "Bellsunder"),
            ("Bellsunder", ((199, 150), (187, 164), (181, 175)), "Sunchasm"),
            ("Sunchasm", ((162, 182), (144, 189)), "Emberfall"),
            ("Emberfall", ((109, 182), (93, 177)), "Gloamfen"),
            ("Gloamfen", ((62, 158), (61, 140), (50, 131)), "Duskwater"),
        )
        for west, bends, east in highways:
            road((self.realm_centers[west], *bends, self.realm_centers[east]))
        road((tree, castle), 2)
        road((castle, (123, 104), (115, 95), (113, 79), (111, 72)))
        road((tree, (105, 149), (90, 161), self.realm_centers["Gloamfen"]))
        road((tree, (151, 145), (174, 136), self.realm_centers["Bellsunder"]))
        road((tree, (137, 170), (143, 186)))

        self.docks = {
            "North Harbor": ((113, 27), (113, 26), "South Harbor"),
            "South Harbor": ((143, 228), (143, 229), "North Harbor"),
            "East Harbor": ((233, 150), (234, 150), "West Harbor"),
            "West Harbor": ((27, 123), (26, 123), "East Harbor"),
        }
        harbor_realms = ("Glasswind", "Emberfall", "Bellsunder", "Duskwater")
        for ((pier, _, _), realm) in zip(self.docks.values(), harbor_realms, strict=True):
            road((self.realm_centers[realm], pier), 0)
            flatten(pier, 2)
        self.roosts = ((139, 149), (164, 123))
        for pin in self.roosts:
            flatten(pin, 3)
        for entry in self.entries[:2]:
            flatten(entry.pin, 3)

        terrain = {}
        self.region_at = {}
        paints = {
            "Thornwake": (20, 17), "Glasswind": (9, 19), "Astravale": (17, 68),
            "Bellsunder": (17, 9), "Sunchasm": (2, 21), "Emberfall": (34, BASALT),
            "Gloamfen": (29, 20), "Duskwater": (17, 20),
        }
        central_plains = set()
        for x in range(size):
            for z in range(size):
                xwarp = x + 2.4 * sin(z / 7.0) + 1.2 * cos((x + z) / 3.8)
                zwarp = z + 2.7 * sin(x / 9.0) + 1.1 * sin((x - z) / 4.5)
                point = x, z
                if not inside_polygon(xwarp, zwarp, COAST) and point not in protected:
                    terrain[point] = SEA
                    continue
                realm = min(self.realm_centers, key=lambda name:
                            ((self.realm_centers[name][0] - xwarp) / 1.1) ** 2 +
                            (self.realm_centers[name][1] - zwarp) ** 2)
                plains_core = ((x - 131) / 49) ** 2 + ((z - 124) / 50) ** 2 < 1
                self.region_at[point] = "Crownlands" if plains_core else realm
                texture = sin(x / 7 + z / 16) + cos(z / 8 + x / 17)
                primary, secondary = (17, 20) if plains_core else paints[realm]
                terrain[point] = secondary if texture > 0.9 else primary
                if plains_core or (realm in ("Bellsunder", "Duskwater", "Astravale") and terrain[point] == 17):
                    central_plains.add(point)

        waterways = (
            ((123, 53), (113, 81), (105, 94), (94, 101), (83, 112), (64, 118),
             (52, 127), (35, 132), (28, 133)),
            ((144, 154), (155, 157), (178, 152), (202, 158), (228, 160), (238, 161)),
        )
        self.rivers = set()
        for points in waterways:
            for start, end in zip(points, points[1:]):
                for x, z in line(start, end):
                    for point in ((x, z), (x + 1, z), (x, z + 1)):
                        if point not in protected:
                            terrain[point] = SEA
                            self.rivers.add(point)
        beach = {point for point, tile in terrain.items()
                 if tile != SEA and any(terrain.get((point[0] + dx, point[1] + dz)) == SEA
                                        for dx, dz in ((0, 1), (0, -1), (1, 0), (-1, 0)))}
        for point in beach:
            terrain[point] = 2
        for pier, launch, _ in self.docks.values():
            dx, dz = launch[0] - pier[0], launch[1] - pier[1]
            for length in range(8):
                for side in range(-min(length, 2), min(length, 2) + 1):
                    point = launch[0] + dx * length - dz * side, launch[1] + dz * length + dx * side
                    terrain[point] = SEA
                    self.roads.discard(point)
        self.bridges = {point for point in self.roads if terrain[point] == SEA}
        for point in self.roads:
            terrain[point] = 119 if point in self.bridges else 21
        for entry in self.entries:
            terrain[entry.pin] = 122
            self.build_landmark(entry)
        for pier, _, _ in self.docks.values():
            terrain[pier] = 119
        for (x, z), material, radius in (
            ((75, 55), 49, 6), ((68, 76), 49, 5), ((115, 40), 9, 6), ((142, 38), 24, 5),
            ((153, 56), 9, 4), ((188, 60), STARSTONE, 4), ((195, 104), 9, 5), ((184, 127), 9, 3),
            ((186, 208), SANDSTONE, 4), ((192, 197), 58, 5), ((112, 207), BASALT, 6), ((122, 211), 34, 4),
            ((63, 189), 49, 5), ((76, 204), 56, 4), ((36, 129), 242, 4),
        ):
            for dx in range(-radius, radius + 1):
                for dz in range(-radius, radius + 1):
                    point = x + dx, z + dz
                    if (dx * dx + dz * dz <= radius * radius and (dx + 7 * dz) % 7 in (1, 3, 4)
                            and point not in protected and point not in self.roads and terrain[point] != SEA):
                        self.props[point] = material, 1 + int(abs(dx) + abs(dz) < radius)
        terrain = edge_tiles(terrain, wrap=True, size=size, blocked=self.props.keys())
        excluded = protected | self.roads | self.props.keys() | beach
        landing_grass = {17} | {row["id"] for row in catalog() if row["family"] == "meadowstone"}
        for x, z in central_plains - excluded:
            if terrain[x, z] in landing_grass and all((x + dx, z + dz) not in excluded
                                          for dx, dz in ((0, 1), (0, -1), (1, 0), (-1, 0))):
                terrain[x, z] = CLEAR_PLAIN
        self.surface = terrain
        self.validate()

    def build_landmark(self, entry):
        x, z = entry.pin
        shapes = {
            "Headquarters": ((0, -3, 49, 4), (-1, -3, 50, 2), (1, -3, 50, 2),
                             (0, -4, 56, 3), (0, -2, 49, 2)),
            "Castle": ((-3, -2, 28, 5), (3, -2, 28, 5), (-2, -2, 9, 3), (2, -2, 9, 3),
                       (0, -4, 28, 7), (-1, -4, 28, 5), (1, -4, 28, 5),
                       (-1, -2, 129, 3), (1, -2, 129, 3), (0, -2, 28, 3)),
            "Town": ((-2, -2, 130, 2), (2, -2, 130, 2), (-3, -2, 119, 1), (3, -2, 119, 1)),
            "Waystation": ((-1, -2, 122, 2), (1, -2, 122, 2)),
            "Field": ((-1, -2, 49, 2), (1, -3, 50, 2)),
            "Dungeon": ((-1, -2, 24, 3), (1, -2, 24, 3), (0, -3, 28, 3)),
        }
        for dx, dz, material, rise in shapes[entry.kind]:
            position = x + dx, z + dz
            if position not in self.roads or entry.kind in ("Headquarters", "Castle") and dx:
                self.props[position] = material, rise

    def validate(self):
        def accessible(start, can_use):
            seen = {start}
            queue = [start]
            for x, z in queue:
                for spot in (((x + 1) % self.size, z), ((x - 1) % self.size, z),
                             (x, (z + 1) % self.size), (x, (z - 1) % self.size)):
                    if spot not in seen and can_use(spot):
                        seen.add(spot)
                        queue.append(spot)
            return seen

        solid_route = accessible(self.entries[0].pin,
                                 lambda point: self.surface[point] != SEA and point not in self.props)
        for entry in self.entries:
            if entry.pin not in solid_route or self.landing(entry.pin) not in solid_route:
                raise ValueError(f"Travel map has no walking route to {entry.name}")
        plains = {point for point, tile in self.surface.items() if tile == CLEAR_PLAIN}
        if len(plains) < 1000 or not plains <= solid_route:
            raise ValueError("Every landing plain needs a foot route back to the towns")
        if not set(self.roosts) <= solid_route:
            raise ValueError("The owl roosts need level walking routes")
        if not self.bridges or not {point for name, (pier, _, _) in self.docks.items() for point in (pier, self.dock_landing(name))} <= solid_route:
            raise ValueError("Travel map needs reachable piers and at least one bridge")
        ocean = accessible((0, 0), lambda point: self.surface[point] == SEA)
        if not {launch for _, launch, _ in self.docks.values()} <= ocean:
            raise ValueError("Every launch needs access to the same ocean")
        for coordinate in range(self.size):
            seam = ((0, coordinate), (self.size - 1, coordinate),
                    (coordinate, 0), (coordinate, self.size - 1))
            if not all(point in ocean and point not in self.props for point in seam):
                raise ValueError("Ocean has an obstacle at a wrap seam")

    @staticmethod
    def landing(pin):
        return pin[0], pin[1] + 2

    def dock_landing(self, name):
        (x, z), (lx, lz), _ = self.docks[name]
        return x + 2 * (x - lx), z + 2 * (z - lz)

    def voxel(self, x, y, z):
        tile = self.surface[x, z]
        if y == TRAVEL_FLOOR:
            return AIR_WORD | tile
        if TRAVEL_FLOOR - 3 <= y < TRAVEL_FLOOR:
            if tile == SEA and y == TRAVEL_FLOOR - 1:
                return AIR_WORD
            return AIR_WORD | (24 if tile == SEA else 1)
        material, rise = self.props.get((x, z), (0, 0))
        return AIR_WORD | (material if TRAVEL_FLOOR < y <= TRAVEL_FLOOR + rise else 0)


def travel_entities(world, records, issue_chart, coord, npc):
    travel = world.travel
    used = {(record["Coord"]["X"], record["Coord"]["Z"]) for record in records}
    anchors = {site["point"] for site in world.sites} | {entry.local for entry in travel.entries}
    guides = {
        "Headquarters": "Npc_ShrineMan", "Castle": "Npc_Knight", "Town": "Npc_WandererFemaleA",
        "Waystation": "Npc_OldWomanA", "Field": "Npc_WandererMaleC", "Dungeon": "Npc_WizardB",
    }

    def travel_npc(id_value, position, key, name, steps, outfit):
        return entity(id_value, tuple(travel_coord(position).values()), key, name,
                      [action(0), *steps, action(2)], f"Actor/{outfit}", biome=TRAVEL_BIOME)

    def choose(message, choices):
        return ask(message, choices, ANSWER)

    def chosen(value, steps):
        return branch(cond_number(ANSWER, value), steps)

    def mount(kind):
        return action(26, {"MountType": kind, "DisableSetHomePoint": True,
                           "DisableSetSafeCoord": True, "PlaySound": True})

    entries = []
    for index, entry in enumerate(travel.entries):
        ax, az = entry.local
        candidates = ((ax + dx, az + dz) for dx, dz in ((-2, 2), (2, 2), (-3, 1), (3, 1),
                                                          (-2, -2), (2, -2), (0, 3), (0, -3)))
        exit_point = next(point for point in candidates if point not in used and point not in anchors and
                          world.surface[point][1] != SEA and point not in world.props
                          and all(world.voxel(point[0], y, point[1]) & 255 == 0
                                  for y in range(coord(point)["Y"], coord(point)["Y"] + 3)))
        used.add(exit_point)
        pin = travel_coord(entry.pin)
        visit = [mount(0)]
        if entry.chart:
            visit.append(issue_chart(world, entry.chart))
        visit.append(teleport_from(pin, coord(entry.local)))
        entries.append(travel_npc(103000 + 2 * index, entry.pin, f"THS_TravelEntry_{index}", entry.name,
                                  [choose(f"Enter {entry.name}?", [("Enter", 1), ("Keep traveling", 0)]),
                                   chosen(1, visit)], guides[entry.kind]))
        entries.append(npc(103001 + 2 * index, exit_point, f"THS_TravelExit_{index}", "World Road",
                           [choose("Return to the overworld?", [("Leave", 1), ("Stay", 0)]),
                            chosen(1, [teleport_from(coord(exit_point), travel_coord(travel.landing(entry.pin)))])],
                           "Npc_WandererMaleC"))

    for index, (name, (pier, launch, opposite)) in enumerate(travel.docks.items()):
        ferry_arrival = travel.dock_landing(opposite)
        beach = travel.dock_landing(name)
        entries.append(travel_npc(103100 + index, pier, f"THS_TravelPier_{index}", name, [
            choose("The coastal ship can moor at any harbor. Approach the pier to disembark.",
                   [("Board the coastal ship", 1), (f"Ferry to {opposite}", 2),
                    ("Moor here", 3), ("Stay", 0)]),
            chosen(1, [teleport_from(travel_coord(pier), travel_coord(launch)), mount(5)]),
            chosen(2, [teleport_from(travel_coord(pier), travel_coord(ferry_arrival)), mount(0)]),
            chosen(3, [teleport_from(travel_coord(pier), travel_coord(beach)), mount(0)]),
        ], "Npc_SailorCaptain"))
    for index, perch in enumerate(travel.roosts):
        entries.append(travel_npc(103110 + index, perch, f"THS_OwlRoost_{index}", "Owl Keeper", [
            branch(cond_flag(SKY_UNLOCKED), [
                choose("Take the owl? Choose Land from the field menu over open plains.",
                       [("Take flight", 1), ("Stay", 0)]),
                chosen(1, [mount(3)]),
            ], [say("The owl will carry a Concord rider once four Star-Seals are restored.")]),
        ], "Npc_WandererFemaleA"))
    from campaign_mounts import stable_steps
    stable_sites = [entry for entry in travel.entries if entry.kind in ('Headquarters', 'Town', 'Waystation')]
    occupied = {(row['Coord']['X'], row['Coord']['Z']) for row in entries if row['Coord']['Y'] > TRAVEL_FLOOR}
    occupied.update(travel.roosts)
    occupied.update(pier for pier, _, _ in travel.docks.values())
    for index, entry in enumerate(stable_sites):
        x, z = entry.pin
        point = next(((x + dx) % travel.size, (z + dz) % travel.size)
                     for dx, dz in ((4, 2), (-4, 2), (4, -2), (-4, -2), (2, 4), (-2, -4))
                     if ((x + dx) % travel.size, (z + dz) % travel.size) not in occupied
                     and travel.surface.get(((x + dx) % travel.size, (z + dz) % travel.size), SEA) != SEA
                     and ((x + dx) % travel.size, (z + dz) % travel.size) not in travel.props)
        occupied.add(point)
        record = travel_npc(103200 + index, point, f'THS_QuintarStable_{index}',
                            'Nera, Quintar Keeper' if entry.kind == 'Headquarters' else f'{entry.name} Stable',
                            stable_steps(entry.realm), 'Npc_WandererFemaleA' if index % 2 == 0 else 'Npc_OldManA')
        record['Comments'] = 'Safe overworld stable outside ' + entry.name
        entries.append(record)
    return entries
