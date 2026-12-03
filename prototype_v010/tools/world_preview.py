#!/usr/bin/env python3
"""Generate the original eight-realm overworld, atlas, and location list."""
from __future__ import annotations

import argparse
import csv
import hashlib
import itertools
import json
import struct
from collections import deque
from html import escape
from math import sin
from pathlib import Path

from world_hall_patch import AIR_WORD, EXPECTED_BASE_SHA256, make_chunk, write_world
from travel_overworld import TRAVEL_BIOME, TRAVEL_FLOOR, TravelMap
from terrain_art import edge_tiles, palette_map
from map_polish import BASALT, SANDSTONE, STARSTONE, TIDALSTONE, polish_details

CANON = Path(__file__).resolve().parents[2] / "canon"
LAYOUT = json.loads((CANON / "WORLD_PREVIEW.json").read_text(encoding="utf-8"))
REALMS = LAYOUT["realms"]
SIZE = LAYOUT["size"]
FLOOR = 132
HALL = (15, 20)
STARTING_TOWN_NAME = "Lantern Court"
STARTING_TOWN_KEY = "starting_town"
STARTING_TOWN_BIOME = 183
STARTING_TOWN_GATE = (15, 55)
STARTING_TOWN_HOUSES = ((7, 39), (24, 39), (7, 51), (24, 51))
HEADQUARTERS = tuple(LAYOUT["headquarters"])
HEADQUARTERS_NAME = "Gaia's Spear"
FINALE_POINT = (128, 110)
FINALE_NAME = "Hollow Crown Castle"
FINALE_INTERVAL = (110, 82, 146, 108)
FINALE_MAP_KEY = "heart_below"
FINALE_BIOME = 184

BANK_STYLES = {
    "Thornwake": (1, 17), "Glasswind": (9, 19), "Astravale": (STARSTONE, 68),
    "Bellsunder": (9, 17), "Sunchasm": (SANDSTONE, 2), "Emberfall": (BASALT, 34),
    "Gloamfen": (1, 20), "Duskwater": (TIDALSTONE, 2),
}
KINDS = ("Town", "Expedition", "Dungeon", "Landmark", "Landmark")
SITE_OFFSETS = ((0, 0), (5, 17), (22, 0), (15, -16), (-11, 17))
START_OFFSETS = ((-8, -12), (-12, 8), (1, -15))
PALETTE = {
    1: "#c5a373", 2: "#d4b778", 7: "#956642", 9: "#777780", 12: "#75adbc",
    14: "#a3ced5", 16: "#426c69", 17: "#779d52", 19: "#e2e9db", 20: "#4e784d",
    21: "#a18255", 24: "#a9aa9b", 28: "#54556c", 29: "#3d6656", 34: "#906357",
    36: "#8d4d41", 37: "#77716b", 40: "#c2c8c1", 49: "#694d3a", 50: "#385d3b",
    56: "#557745", 68: "#ad809d", 80: "#65894b", 81: "#c47b8c", 82: "#517153", 83: "#b86554",
    86: "#967355", 97: "#a59a79", 102: "#a06b43", 104: "#b47870", 119: "#bc9163",
    122: "#98939d", 126: "#b3ab8d", 129: "#815551", 130: "#8c775e", 134: "#ad7773",
    136: "#cfaa6e", 143: "#d2c8a7", 158: "#af6f60", 160: "#996f49", 168: "#9c9cc3",
    182: "#75a890", 190: "#416238",
    193: "#744d42", 216: "#bc9163", 217: "#98939d", 242: "#b08483", 246: "#3e728d",
}

PALETTE.update(palette_map(PALETTE))

# The first point on each artery is an arch in the hollow trunk. The outer
# circuit and narrower local trails give cross-realm travel a second route.
ARTERIES = (
    ((128, 114), (148, 114), (153, 108), (153, 86), (147, 76),
     (130, 76), (122, 66), (128, 56), (128, 40)),
    ((144, 128), (161, 132), (178, 123), (192, 124), (211, 128)),
    ((128, 144), (125, 164), (132, 178), (130, 192), (128, 211)),
    ((112, 128), (98, 132), (84, 124), (64, 123), (42, 128)),
)
CIRCUIT_BENDS = (
    ((83, 66), (97, 55), (111, 50)), ((149, 43), (162, 53), (179, 53)),
    ((207, 78), (205, 93), (214, 109)), ((211, 147), (201, 159), (198, 178)),
    ((176, 201), (151, 204), (143, 211)), ((109, 207), (95, 198), (79, 202)),
    ((49, 181), (48, 159), (42, 147)), ((51, 111), (51, 97), (61, 82)),
)

# Local dungeon coordinates use (depth from the existing door, side).
# Each layout supplies a threshold, room shapes, corridor centerlines,
# encounter anchors, and an optional set of pillars between the anchors.
DUNGEONS = {
    "Thornwake": {
        "materials": (29, 49, 20, 56),
        "rooms": ((3, 0, 3, 4, "oval"), (8, -6, 4, 4, "oval"), (13, 5, 5, 5, "oval"),
                  (17, -5, 4, 5, "oval"), (13, -11, 2, 2, "round")),
        "halls": (((0, 0), (4, 0), (6, -3), (8, -6), (12, -5), (17, -5)),
                  ((8, -6), (10, 0), (13, 5)), ((8, -6), (10, -9), (13, -11))),
        "enemies": ((5, 0), (8, -6), (13, 5)), "boss": (17, -5), "treasure": (13, -11),
        "pillars": ((13, 2), (16, -7), (16, -3)),
    },
    "Glasswind": {
        "materials": (24, 122, 19, 12),
        "rooms": ((3, 0, 2, 5, "round"), (7, -8, 4, 4, "diamond"), (8, 8, 4, 4, "diamond"),
                  (12, 0, 4, 5, "round"), (13, 10, 2, 2, "round")),
        "halls": (((0, 0), (3, 0), (3, -6), (7, -8), (9, -6), (12, 0)),
                  ((3, 0), (3, 6), (8, 8), (11, 4), (12, 0)), ((8, 8), (13, 10))),
        "enemies": ((7, -8), (8, 8)), "boss": (12, 0), "treasure": (13, 10),
        "pillars": ((11, -3), (11, 3), (14, -2), (14, 2)),
    },
    "Astravale": {
        "materials": (28, 122, 68, 182),
        "rooms": ((4, 0, 3, 4, "oval"), (9, -6, 3, 4, "oval"), (11, 8, 3, 3, "oval"),
                  (15, 0, 5, 7, "oval"), (19, -8, 2, 2, "oval")),
        "halls": (((0, 0), (5, 0), (7, -5), (9, -6), (15, 0), (19, -8)),
                  ((5, 0), (6, 5), (11, 8), (15, 0))),
        "enemies": ((6, 0), (9, -6), (11, 8)), "boss": (15, 0), "treasure": (19, -8),
        "pillars": ((12, -3), (12, 3), (17, -5), (17, 5), (18, 0)),
    },
    "Bellsunder": {
        "materials": (143, 122, 134, 168),
        "rooms": ((3, 0, 2, 4, "rect"), (7, 0, 3, 4, "rect"), (9, -7, 3, 4, "rect"),
                  (9, 7, 3, 4, "rect"), (15, 0, 4, 5, "round"), (14, 10, 2, 2, "rect")),
        "halls": (((0, 0), (15, 0)), ((9, -7), (9, 8), (14, 10))),
        "enemies": ((7, 0), (9, -7), (9, 7)), "boss": (15, 0), "treasure": (14, 10),
        "pillars": ((5, -2), (5, 2), (8, -2), (8, 2), (12, -3), (12, 3)),
    },
    "Sunchasm": {
        "materials": (126, 129, 136, 14),
        "rooms": ((3, 0, 2, 3, "round"), (7, -6, 4, 3, "rect"), (7, 6, 4, 3, "rect"),
                  (12, 0, 3, 5, "diamond"), (17, 0, 4, 7, "round"), (17, -10, 2, 2, "round")),
        "halls": (((0, 0), (4, 0), (4, -6), (8, -6), (12, 0), (17, 0), (17, -10)),
                  ((4, 0), (4, 6), (8, 6), (12, 0))),
        "enemies": ((7, -6), (7, 6), (12, 0)), "boss": (17, 0), "treasure": (17, -10),
        "pillars": ((7, -8), (7, -4), (7, 4), (7, 8), (15, -4), (15, 4), (19, -2)),
    },
    "Emberfall": {
        "materials": (34, 28, 129, 193),
        "rooms": ((4, 0, 3, 4, "rect"), (8, 7, 3, 5, "rect"), (12, -6, 3, 4, "rect"),
                  (16, 2, 4, 5, "round"), (17, 11, 2, 2, "rect")),
        "halls": (((0, 0), (4, 0), (4, 7), (8, 7), (8, 0), (12, 0), (12, -6), (16, -6),
                   (16, 2), (16, 11), (17, 11)),),
        "enemies": ((6, 0), (8, 7), (12, -6)), "boss": (16, 2), "treasure": (17, 11),
        "pillars": ((6, 2), (8, 4), (9, 9), (11, -8), (14, 4), (18, 4)),
    },
    "Gloamfen": {
        "materials": (119, 49, 182, 29),
        "rooms": ((4, 0, 3, 3, "diamond"), (9, 6, 4, 5, "diamond"), (12, -4, 4, 4, "diamond"),
                  (16, 6, 4, 5, "diamond"), (18, -4, 2, 2, "round")),
        "halls": (((0, 0), (4, 0), (4, 5), (9, 6), (9, -4), (12, -4), (18, -4)),
                  ((12, -4), (15, 0), (16, 6))),
        "enemies": ((6, 0), (9, 6), (12, -4)), "boss": (16, 6), "treasure": (18, -4),
        "pillars": ((8, 7), (10, 7), (11, -5), (13, -5), (15, 7), (17, 7)),
    },
    "Duskwater": {
        "materials": (122, 49, 12, 242),
        "rooms": ((3, 0, 2, 4, "round"), (6, -7, 3, 4, "oval"), (9, 6, 4, 4, "oval"),
                  (13, -1, 4, 6, "oval"), (14, -9, 2, 2, "oval")),
        "halls": (((0, 0), (4, 0), (5, -4), (6, -7), (10, -5), (13, -1), (14, -9)),
                  ((4, 0), (5, 4), (9, 6), (13, -1))),
        "enemies": ((6, -7), (9, 6)), "boss": (13, -1), "treasure": (14, -9),
        "pillars": ((12, -4), (12, 3), (14, -4), (14, 3)),
    },
}

# Eight sealed sanctums. The portals and their return NPCs are provided by the
# quest builder. The second pair rotates the chamber around its entrance axis.
INNER_SANCTUMS = {
    "Thornwake": ((67, 22), (0, -1)), "Glasswind": ((157, 14), (0, -1)),
    "Astravale": ((240, 16), (1, 0)), "Bellsunder": ((245, 163), (1, 0)),
    "Sunchasm": ((242, 243), (0, 1)), "Emberfall": ((99, 243), (0, 1)),
    "Gloamfen": ((13, 243), (-1, 0)), "Duskwater": ((13, 94), (-1, 0)),
}
# Depths are measured from the threshold. These fixtures sit off the main
# aisle, with different silhouettes in each room and two walkable bypasses.
SANCTUM_FIXTURES = {
    "Thornwake": ((-4, -4), (-3, -3), (-2, -2), (1, 2), (2, 4), (3, 4)),
    "Glasswind": ((-4, -4), (-4, 4), (0, -4), (0, 4), (4, -4), (4, 4)),
    "Astravale": ((-3, -4), (-3, 4), (0, -5), (0, 5), (3, -4), (3, 4)),
    "Bellsunder": ((-4, -2), (-4, 2), (-1, -2), (-1, 2), (3, -2), (3, 2)),
    "Sunchasm": ((-4, -3), (-4, 3), (-2, 4), (0, -4), (2, 4), (4, -4)),
    "Emberfall": ((-4, -4), (-4, -3), (-4, -2), (0, 3), (0, 4), (3, -3)),
    "Gloamfen": ((-5, -3), (-3, -4), (0, -4), (0, 4), (3, 4), (5, 3)),
    "Duskwater": ((-4, -3), (-4, 3), (-1, -4), (1, 4), (4, -3), (4, 3)),
}

TOWN_STYLES = {
    "Thornwake": (102, 49, 119, 17), "Astravale": (104, 122, 126, 68),
    "Bellsunder": (104, 122, 143, 17), "Sunchasm": (129, 126, 136, 2),
    "Emberfall": (130, 28, 122, 34), "Duskwater": (130, 49, 119, 2),
}
# Footing, window, eaves, roof crest, and lamp. Match each settlement's
# construction to its role while keeping its doors and floor at road grade.
TOWN_ARCHITECTURE = {
    "Thornwake": (9, 155, 119, 102, 201),
    "Astravale": (28, 168, 122, 126, 204),
    "Bellsunder": (122, 168, 143, 104, 215),
    "Sunchasm": (126, 176, 129, 126, 202),
    "Emberfall": (34, 14, 28, 129, 202),
    "Duskwater": (49, 155, 119, 130, 208),
}
# Road sections crossing the coastal inlet and fen ribbon use lumber at the
# same grade as the paths. These spans need no steps at either end.
BOARDWALKS = (
    ((37, 114), (4, 5), ((34, 110), (39, 110), (33, 118), (39, 118))),
    ((60, 191), (5, 3), ((57, 187), (63, 187), (57, 194), (63, 194))),
    ((77, 202), (4, 3), ((74, 200), (80, 200), (74, 206), (80, 206))),
)
TOWN_BUILDINGS = {
    "Thornwake": ((-8, -8, 3, 3), (9, -8, 3, 3), (8, 8, 3, 3), (-9, 7, 3, 4), (-11, -1, 3, 3), (5, 15, 3, 3, "west")),
    "Astravale": ((-10, -2, 3, 5), (-7, -9, 3, 2, "south", 1), (7, -9, 3, 2), (10, 4, 3, 5), (0, -11, 3, 3), (-5, 11, 3, 3)),
    "Bellsunder": ((-7, -9, 2, 3), (7, -9, 2, 3), (-8, 7, 3, 4), (8, 7, 3, 4), (-14, -10, 3, 3), (13, -5, 3, 3)),
    "Sunchasm": ((-10, -7, 5, 2), (8, -9, 4, 3), (-7, 7, 3, 3), (8, 7, 4, 3), (-6, -13, 3, 3, "east"), (12, 0, 3, 3)),
    "Emberfall": ((-8, -8, 4, 3), (8, -8, 3, 3), (-9, 7, 4, 3), (9, 7, 3, 4), (8, -15, 3, 3, "west"), (-5, 14, 3, 3)),
    "Duskwater": ((-10, -7, 2, 4), (-10, 7, 2, 4), (7, -8, 4, 3), (7, 8, 4, 3), (-12, 13, 3, 3, "west"), (15, 3, 3, 3)),
}
WAYSTATION_ROOMS = {
    "Glasswind": ((-5, -11, 3, 3), (5, -11, 3, 3)),
    "Gloamfen": ((-1, 11, 3, 3), (5, -11, 3, 3)),
}
WAYSTATION_STYLES = {
    "Glasswind": (122, 9, 143, 9, 176, 126, 122, 215),
    "Gloamfen": (102, 49, 119, 49, 155, 119, 102, 208),
}
GROUND_STYLES = {
    "Thornwake": (17, 20, 29), "Glasswind": (9, 19, 24), "Astravale": (68, STARSTONE, 9),
    "Bellsunder": (17, 9, 21), "Sunchasm": (2, SANDSTONE, 21), "Emberfall": (34, BASALT, 9),
    "Gloamfen": (20, 29, 17), "Duskwater": (2, 21, TIDALSTONE),
}

# Built silhouettes standing alongside each destination. Radius pairs shape
# the groves, shelves, outcrops, and dunes independently of the region edges.
RIDGES = {
    "Thornwake": ((52, 56, 8, 5), (69, 46, 8, 4), (81, 85, 11, 4),
                  (88, 31, 11, 8), (53, 90, 8, 6)),
    "Glasswind": ((105, 18, 8, 9), (115, 50, 6, 4), (148, 53, 10, 6),
                  (172, 22, 9, 8), (124, 69, 10, 4), (91, 19, 6, 7)),
    "Astravale": ((180, 23, 10, 4), (228, 60, 8, 5), (217, 88, 8, 4),
                  (165, 76, 8, 5), (188, 100, 6, 5)),
    "Bellsunder": ((232, 102, 16, 6), (231, 145, 9, 5), (194, 107, 6, 7),
                   (201, 157, 12, 5), (236, 182, 11, 8), (248, 91, 6, 10)),
    "Sunchasm": ((220, 179, 11, 5), (200, 218, 8, 4), (234, 221, 5, 10),
                 (247, 205, 5, 16), (178, 227, 11, 5), (172, 165, 12, 5)),
    "Emberfall": ((148, 218, 12, 9), (114, 227, 5, 7), (155, 241, 8, 7),
                  (139, 183, 6, 8), (103, 181, 7, 8), (85, 232, 6, 10)),
    "Gloamfen": ((59, 205, 8, 4), (64, 234, 10, 7), (29, 194, 8, 6),
                 (75, 184, 7, 5), (30, 244, 7, 6)),
    "Duskwater": ((13, 74, 9, 7), (28, 109, 8, 5), (19, 161, 13, 5),
                  (32, 174, 7, 9), (65, 123, 7, 6)),
}


def coord(point):
    return {"X": point[0], "Y": FLOOR + 1, "Z": point[1]}


def offset(realm, forward, side):
    x, z = realm["center"]
    dx, dz = realm["outward"]
    return x + forward * dx - side * dz, z + forward * dz + side * dx


def dungeon_position(entrance, realm, depth, side):
    dx, dz = realm["outward"]
    if dz:
        dx = 0
    x, z = entrance
    return x + depth * dx - side * dz, z + depth * dz + side * dx


def locations():
    origins = json.loads((CANON / "HERO_ORIGIN_STARTS.json").read_text(encoding="utf-8"))
    result = [
        {"kind": "Headquarters", "realm": "", "name": HEADQUARTERS_NAME, "point": HEADQUARTERS},
        {"kind": "Hub", "realm": "", "name": STARTING_TOWN_NAME, "point": HALL},
    ]
    for realm in REALMS:
        for kind, name, placement in zip(KINDS, realm["destinations"], SITE_OFFSETS, strict=True):
            if kind == "Town":
                kind = realm.get("hub_kind", kind)
            result.append({"kind": kind, "realm": realm["name"], "name": name, "point": offset(realm, *placement)})
        local_origins = [origin for origin in origins if origin["realm"] == realm["name"]]
        for origin, placement in zip(local_origins, START_OFFSETS, strict=True):
            result.append({"kind": "Origin", "realm": realm["name"], "name": origin["name"],
                           "site": origin["site"], "job_id": origin["job_id"], "point": offset(realm, *placement)})
    return result


def line(a, b):
    """Grid path with a cardinal step at every turn."""
    x, z = a
    tx, tz = b
    dx, dz = abs(tx - x), abs(tz - z)
    step_x, step_z = (1 if tx > x else -1), (1 if tz > z else -1)
    ix = iz = 0
    yield x, z
    while ix < dx or iz < dz:
        if ix < dx and (iz == dz or (2 * ix + 1) * dz <= (2 * iz + 1) * dx):
            x += step_x
            ix += 1
        else:
            z += step_z
            iz += 1
        yield x, z


def in_hall(x, z):
    return 0 <= x < 32 and 0 <= z < 64


def area(center, x_radius, z_radius, shape="rect"):
    """Inclusive grid footprint around a center with cardinal connectivity."""
    x, z = center
    for dx, dz in itertools.product(range(-x_radius, x_radius + 1), range(-z_radius, z_radius + 1)):
        u, v = abs(dx) / x_radius, abs(dz) / z_radius
        if ((shape == "oval" and u * u + v * v > 1) or (shape == "diamond" and u + v > 1)
                or (shape == "round" and u + v > 1.6)):
            continue
        yield x + dx, z + dz


def neighbors(point):
    x, z = point
    return (x - 1, z), (x + 1, z), (x, z - 1), (x, z + 1)


def reachable(start, walkable):
    seen = {start}
    queue = deque(seen)
    while queue:
        for point in neighbors(queue.popleft()):
            if point in walkable and point not in seen:
                seen.add(point)
                queue.append(point)
    return seen


class Overworld:
    def __init__(self):
        self.sites = locations()
        self.routes = set()
        self.road_materials = {}
        self.props = {}
        self.canopy = {}
        self.wall_details = {}
        self.courtyards = set()
        self.paving = {}
        self.room_centers = set()
        self.realm_centers = {realm["name"]: tuple(realm["center"]) for realm in REALMS}
        self.realm_biome_ids = {realm["name"]: 175 + index for index, realm in enumerate(REALMS)}
        self.settlement_rooms = {}
        self.house_fronts = []
        self.crossings = []
        self.orientations = {}
        self.dungeon_encounters = {}
        self.inner_floors = {}
        self.local_maps = {}
        self.finale_point = FINALE_POINT
        self.reserved = {self.finale_point, (128, 131)}
        for site in self.sites:
            self.reserved.update(area(site["point"], 2, 2, "diamond"))
        self.build_roads()
        self.build_starting_town()
        self.build_boardwalks()
        for realm in REALMS:
            if realm.get("hub_kind", "Town") == "Town":
                self.build_town(realm)
            else:
                self.build_waystation(realm)
            sites = [site for site in self.sites if site["realm"] == realm["name"]]
            for site in sites:
                kind, point = site["kind"], site["point"]
                if kind == "Dungeon":
                    self.build_dungeon(point, realm)
                elif kind in ("Landmark", "Expedition", "Origin"):
                    self.decorate_site(site, realm)
        self.build_headquarters()
        self.build_finale()
        for name, deck, incline in (
            ("The Deer King's Hollow", 119, 216),
            ("The Weeping Wreck", 119, 62),
            ("The Lost Caravan of Glass", 122, 217),
        ):
            site = next(site for site in self.sites if site["name"] == name)
            self.add_raised_crossing(site["point"], deck, incline)
        self.build_landscape()
        self.assign_biomes()
        self.surface = {}
        for x, z in itertools.product(range(SIZE), repeat=2):
            self.surface[x, z] = self.terrain(x, z, self.realm_at(x, z))
        ground = edge_tiles({point: tile for point, (_, tile) in self.surface.items()},
                            size=SIZE, blocked=self.props.keys() | self.routes)
        self.surface = {point: (height, ground[point]) for point, (height, _) in self.surface.items()}
        polish_details(self, FLOOR)
        self.validate_walk()
        self.travel = TravelMap(self, SIZE, line)

    def build_roads(self):
        for artery in ARTERIES:
            self.road((HEADQUARTERS, *artery), 2, 122)
        # Central roads converge at the causeway. Both banks also carry
        # through traffic north to Glasswind.
        self.road(((128, 115), (109, 115), (103, 108), (103, 85), (110, 76), (130, 76)), 1, 122)
        self.road(((128, 115), (128, 111)), 2, 122)
        for index, (realm, bends) in enumerate(zip(REALMS, CIRCUIT_BENDS, strict=True)):
            center = tuple(realm["center"])
            next_center = tuple(REALMS[(index + 1) % len(REALMS)]["center"])
            self.road((center, *bends, next_center), 1, 1)
            for site in self.sites:
                if site["realm"] != realm["name"] or site["point"] == center:
                    continue
                x, z = site["point"]
                if site["kind"] == "Dungeon":
                    approach = dungeon_position((x, z), realm, -5, 0)
                    self.road((center, approach, (x, z)), 1, 24)
                else:
                    cx, cz = center
                    bend = ((cx + x) // 2 + (z - cz) // 6, (cz + z) // 2 - (x - cx) // 6)
                    self.road((center, bend, (x, z)), 0, 21)

    def road(self, points, half_width, material):
        for start, end in itertools.pairwise(points):
            for x, z in line(start, end):
                for dx, dz in itertools.product(range(-half_width, half_width + 1), repeat=2):
                    spot = x + dx, z + dz
                    if abs(dx) + abs(dz) <= half_width:
                        self.routes.add(spot)
                        self.road_materials.setdefault(spot, material)

    def pave(self, points, material):
        for point in points:
            self.courtyards.add(point)
            self.paving[point] = material

    def build_boardwalks(self):
        for center, (width, length), posts in BOARDWALKS:
            deck = self.routes.intersection(area(center, width, length, "oval"))
            if not deck:
                raise ValueError(f"Boardwalk at {center} needs to connect to a road")
            for point in deck:
                self.road_materials[point] = 119
            for point in posts:
                self.place_lamp(point, 201, base=49)

    def place_lamp(self, point, lamp, base):
        if point in self.props:
            return
        self.place(point, base)
        if self.props.get(point) == (base, 1):
            self.canopy[(*point, FLOOR + 2)] = 154
            self.canopy[(*point, FLOOR + 3)] = lamp

    def place(self, point, material, height=1, preserve_courtyard=False):
        x, z = point
        if (1 <= x < SIZE - 1 and 1 <= z < SIZE - 1 and not in_hall(x, z) and point not in self.reserved
                and point not in self.routes and (not preserve_courtyard or point not in self.courtyards)):
            self.props.setdefault(point, (material, height))

    def register_area(self, key, name, points):
        xs, zs = zip(*points, strict=True)
        self.local_maps[key] = (name, max(1, min(xs) - 1), max(1, min(zs) - 1),
                                min(SIZE - 2, max(xs) + 1), min(SIZE - 2, max(zs) + 1))

    def build_starting_town(self):
        # The opening district has no walking connection to the world chart.
        # Its gate uses a native field transition in either direction.
        self.local_maps[STARTING_TOWN_KEY] = (STARTING_TOWN_NAME, 0, 0, 31, 63)
        for x, z in itertools.product(range(32), range(64)):
            point = x, z
            if x in (0, 31) or z in (0, 63):
                self.props[point] = (9, 9)
            elif (12 <= x <= 18 and 4 <= z <= 57) or (5 <= x <= 26 and 17 <= z <= 22):
                self.paving[point] = 9 if z < 28 else 122
        for (cx, cz), building in zip(STARTING_TOWN_HOUSES, (102, 104, 102, 130), strict=True):
            for x, z in area((cx, cz), 4, 4):
                point = x, z
                self.paving[point] = 119
                side = x - cx
                front = side == (4 if cx < 16 else -4)
                if front and z - cz in (0, 1):
                    continue
                if abs(side) == 4 or abs(z - cz) == 4:
                    self.props[point] = (building if not front else 49, 2 if z > cz else 3)
                    if z <= cz:
                        self.canopy[(*point, FLOOR + 4)] = 119
        for x, z in ((10, 29), (20, 29), (11, 55), (19, 55), (5, 31), (26, 31)):
            self.props[x, z] = (49, 1)
            self.canopy[x, z, FLOOR + 2] = 154
            self.canopy[x, z, FLOOR + 3] = 201

    def assign_biomes(self):
        self.local_map_ids = {key: 150 + index for index, key in enumerate(
            sorted(set(self.local_maps) - {STARTING_TOWN_KEY, FINALE_MAP_KEY}))}
        self.local_map_ids[STARTING_TOWN_KEY] = STARTING_TOWN_BIOME
        self.local_map_ids[FINALE_MAP_KEY] = FINALE_BIOME
        self.safe_biomes = {id_value for key, id_value in self.local_map_ids.items()
                            if key in (STARTING_TOWN_KEY, "headquarters")
                            or key.startswith(("town_", "waystation_"))}
        claimed = {}
        # The native loader assigns one biome to each 8Ã-8Ã-8 octant. When two
        # local rectangles meet within an octant, use its largest intersection.
        for key, biome in self.local_map_ids.items():
            _, x0, z0, x1, z1 = self.local_maps[key]
            for ox, oz in itertools.product(range(x0 // 8, x1 // 8 + 1), range(z0 // 8, z1 // 8 + 1)):
                width = min(x1, 8 * ox + 7) - max(x0, 8 * ox) + 1
                depth = min(z1, 8 * oz + 7) - max(z0, 8 * oz) + 1
                coverage = width * depth
                if coverage > claimed.get((ox, oz), (0, 0))[0]:
                    claimed[ox, oz] = coverage, biome
        self.biome_cells = {point: biome for point, (_, biome) in claimed.items()}
        for ox, oz in itertools.product(range(SIZE // 8), repeat=2):
            realm = self.realm_at(ox * 8 + 4, oz * 8 + 4)
            self.biome_cells.setdefault((ox, oz), self.realm_biome_ids[realm["name"]])
        for site in self.sites:
            kind = site["kind"].lower()
            key = "headquarters" if kind == "headquarters" else f'{kind}_{site["realm"].lower()}'
            if key in self.local_map_ids and self.biome_at(*site["point"]) != self.local_map_ids[key]:
                raise ValueError(f"Local biome misses {site['name']}")
        for name, dungeon in self.dungeon_encounters.items():
            for key, positions in ((f"dungeon_{name.lower()}", (dungeon["boss"], dungeon["inner_gate"])),
                                   (f"inner_{name.lower()}", (dungeon["inner_arrival"], dungeon["inner_boss"]))):
                if any(self.biome_at(*point) != self.local_map_ids[key] for point in positions):
                    raise ValueError(f"Local biome misses encounters in {key}")

        if any(self.biome_at(*point) != FINALE_BIOME for point in self.finale_floor):
            raise ValueError("The Heart Below needs a dedicated biome")

    def safe_settlement(self, point, margin=0):
        x, z = point
        if self.biome_at(x, z) in self.safe_biomes:
            return True
        return any(x0 - margin <= x <= x1 + margin and z0 - margin <= z <= z1 + margin
                   for key, (_, x0, z0, x1, z1) in self.local_maps.items()
                   if self.local_map_ids[key] in self.safe_biomes)

    def biome_at(self, x, z):
        return STARTING_TOWN_BIOME if in_hall(x, z) else self.biome_cells.get((x // 8, z // 8), 1)

    @staticmethod
    def realm_at(x, z):
        # Biome edges follow the warped watershed used by the ground palette.
        tx = x + 11 * sin(z / 17) + 5 * sin((x + z) / 9)
        tz = z + 13 * sin(x / 20) + 4 * sin((x - z) / 8)
        return min(REALMS, key=lambda item: (tx - item["center"][0]) ** 2 + (tz - item["center"][1]) ** 2)

    def biome_octants(self, cx, cz, layer):
        if layer == TRAVEL_FLOOR // 16:
            return (TRAVEL_BIOME,) * 8
        if layer != FLOOR // 16:
            return (1,) * 8
        return tuple(self.biome_at(cx * 16 + dx + 4, cz * 16 + dz + 4)
                     for dx, _, dz in itertools.product((0, 8), repeat=3))

    def build_headquarters(self):
        hx, hz = HEADQUARTERS
        self.register_area("headquarters", HEADQUARTERS_NAME, area(HEADQUARTERS, 16, 16))
        for dx, dz in itertools.product(range(-16, 17), repeat=2):
            point = hx + dx, hz + dz
            distance = dx * dx + dz * dz
            if distance <= 12 * 12:
                self.courtyards.add(point)
            if 7 * 7 <= distance <= 10 * 10:
                if point in self.routes:
                    # A tall arch directly above the walking entrance.
                    for y in range(FLOOR + 5, FLOOR + 8):
                        self.canopy[(*point, y)] = 49
                else:
                    self.props[point] = (49, 7)
            # The foliage wraps the outside. The hollow core stays open
            # overhead so the camera can see people and furniture inside.
            outer_radius = 14 + ((dx * 7 + dz * 11) % 3)
            if 8 * 8 <= distance <= outer_radius * outer_radius:
                for y in range(FLOOR + 8, FLOOR + 10 + (distance <= 13 * 13)):
                    self.canopy[(*point, y)] = 50 if (dx - dz) % 5 else 56
        for dx, dz in itertools.product((-4, 4), repeat=2):
            self.props[hx + dx, hz + dz] = (9, 1)
        for dx, dz in ((-6, -3), (-6, 3), (6, -3), (6, 3)):
            self.place_lamp((hx + dx, hz + dz), 201, base=49)
        for dx, dz in ((-11, -3), (-11, 3), (11, -3), (11, 3), (-3, -11), (3, 11)):
            self.place_lamp((hx + dx, hz + dz), 70, base=49)
        self.room_centers.add(HEADQUARTERS)

    def build_town(self, realm):
        name = realm["name"]
        center = tuple(realm["center"])
        building, trim, paving, garden = TOWN_STYLES[name]
        footing, window, eaves, crest, lamp = TOWN_ARCHITECTURE[name]
        self.pave(area(center, 7, 7, "round"), paving)
        self.pave(area(center, 3, 3, "diamond"), trim)
        x, z = center
        town_area = set(area(center, 7, 7))
        for geometry in TOWN_BUILDINGS[name]:
            town_area.update(self.build_house(name, center, geometry, (building, trim, paving, footing, window, eaves, crest)))
        for sx, sz in itertools.product((-1, 1), repeat=2):
            self.pave(area((x + sx * 5, z + sz * 5), 1, 2), garden)
            self.place((x + sx * 5, z + sz * 5), 158)
        # Market tables or ornamental planters around the free plaza.
        for dx, dz in ((-4, 0), (4, 0), (0, -5), (0, 5)):
            self.place((x + dx, z + dz), 160)
        for dx, dz in ((-6, -3), (-6, 3), (6, -3), (6, 3)):
            self.place_lamp((x + dx, z + dz), lamp, base=footing)
        self.register_area(f"town_{name.lower()}", realm["destinations"][0], town_area)

    def build_waystation(self, realm):
        name = realm["name"]
        center = tuple(realm["center"])
        *materials, lamp = WAYSTATION_STYLES[name]
        grounds = set(area(center, 2, 2))
        for ox, oz, width, length in WAYSTATION_ROOMS[name]:
            grounds.update(self.build_house(name, center, (ox, oz, width, length), materials))
            x, z = center
            doorway_bank = z + oz - (length + 1) * (1 if oz > 0 else -1)
            self.place_lamp((x + ox - 2, doorway_bank), lamp, base=materials[3])
        self.register_area(f"waystation_{name.lower()}", realm["destinations"][0], grounds)

    def build_house(self, name, center, geometry, materials):
        building, trim, paving, footing, window, eaves, crest = materials
        ox, oz, width, length, *override = geometry
        if override:
            entrance = override[0]
        elif abs(ox) > abs(oz):
            entrance = "east" if ox < 0 else "west"
        else:
            entrance = "south" if oz < 0 else "north"
        # An explicit offset lets a doorway avoid a neighboring house corner
        # without moving either footprint or cutting through the shared wall.
        door_offset = override[1] if len(override) > 1 else 0
        bx, bz = center[0] + ox, center[1] + oz
        footprint = set(area((bx, bz), width, length))
        self.pave(footprint, paving)
        self.room_centers.add((bx, bz))
        self.settlement_rooms.setdefault(name, []).append(
            tuple(sorted(area((bx, bz), width - 1, length - 1)))
        )
        for px, pz in footprint:
            dx, dz = px - bx, pz - bz
            if entrance in ("east", "west"):
                frontage = dx == (width if entrance == "east" else -width)
                across = dz
            else:
                frontage = dz == (length if entrance == "south" else -length)
                across = dx
            door = frontage and across in (door_offset, door_offset + 1)
            wall = abs(dx) == width or abs(dz) == length
            corner = abs(dx) == width and abs(dz) == length
            if wall and not door:
                point = px, pz
                material = trim if corner else building
                height = 2 if dz == length else 4 if corner else 3
                self.place(point, material, height)
                if self.props.get(point) == (material, height):
                    self.wall_details[px, pz, FLOOR + 1] = footing
                    if frontage and not corner and across in (-2, 2):
                        self.wall_details[px, pz, FLOOR + 2] = window
            if door:
                direction = {"north": (0, -1), "south": (0, 1), "east": (1, 0), "west": (-1, 0)}[entrance]
                self.house_fronts.append(((px, pz), direction, footing))
            # The camera sees the occupied center through this open roof.
            if wall and dz < length:
                self.canopy[px, pz, FLOOR + 5] = eaves
            if dz < length - 1 and (dz == 1 - length or abs(dx) == width - 1) and abs(dx) + abs(dz) > 2:
                self.canopy[px, pz, FLOOR + 6] = crest
        return footprint

    def build_dungeon(self, entrance, realm):
        layout = DUNGEONS[realm["name"]]
        floor, wall, detail, accent = layout["materials"]
        convert = lambda point: dungeon_position(entrance, realm, *point)
        room_floor = set()
        for depth, side, rd, rs, shape in layout["rooms"]:
            room_floor.update(area((depth, side), rd, rs, shape))
            self.room_centers.add(convert((depth, side)))
        corridor = set()
        for hall in layout["halls"]:
            for start, end in itertools.pairwise(hall):
                for point in line(start, end):
                    corridor.update(area(point, 1, 1, "diamond"))
        floor_cells = (room_floor | corridor) - {(-1, 0)}
        edge = {point for cell in floor_cells for point in area(cell, 1, 1)} - floor_cells

        # Any wedge between the walls is part of the solid shell. This keeps
        # both the maze interior and its surroundings free of closed pits.
        d0, d1 = min(d for d, _ in edge), max(d for d, _ in edge)
        s0, s1 = min(s for _, s in edge), max(s for _, s in edge)
        exterior = {(d, s) for d, s in itertools.product(range(d0 - 1, d1 + 2), range(s0 - 1, s1 + 2))
                    if (d, s) not in floor_cells and (d, s) not in edge}
        exterior = reachable((d0 - 1, s0 - 1), exterior)
        shell = {(d, s) for d, s in itertools.product(range(d0, d1 + 1), range(s0, s1 + 1))
                 if (d, s) not in exterior and (d, s) not in floor_cells}
        self.register_area(f'dungeon_{realm["name"].lower()}', realm["destinations"][2],
                           map(convert, floor_cells | shell))
        self.pave(map(convert, floor_cells), floor)
        self.pave(map(convert, corridor & floor_cells), detail)
        for local in shell:
            depth, side = local
            if depth < 1 and abs(side) <= 1:
                continue
            self.place(convert(local), wall, 5 if (depth + side) % 5 == 0 else 4)
        for local in layout["pillars"]:
            self.place(convert(local), accent, 4)
        self.pave((convert(p) for p in area(layout["boss"], 2, 2, "diamond")), detail)

        boss_depth, boss_side = layout["boss"]
        gate = convert((boss_depth + 2, boss_side))
        positions = {
            "enemies": tuple(map(convert, layout["enemies"])),
            "boss": convert(layout["boss"]), "treasure": convert(layout["treasure"]), "inner_gate": gate,
        }
        self.dungeon_encounters[realm["name"]] = positions
        self.room_centers.update((*positions["enemies"], positions["boss"], positions["treasure"], gate))
        self.reserved.update(self.room_centers)
        self.build_inner_sanctum(realm, layout["materials"], positions)

        # Open threshold and lintel flanked by matching stone or root piers.
        for side in range(-2, 3):
            x, z = convert((0, side))
            self.canopy[x, z, FLOOR + 5] = accent
            self.canopy[x, z, FLOOR + 6] = wall
            if abs(side) == 2:
                self.place((x, z), wall, 5)

    def build_inner_sanctum(self, realm, materials, encounter):
        name = realm["name"]
        floor, wall, detail, accent = materials
        (x, z), (dx, dz) = INNER_SANCTUMS[name]

        def spot(depth, side):
            return x + dx * depth - dz * side, z + dz * depth + dx * side

        encounter.update(inner_arrival=spot(-6, 0), inner_exit=spot(-6, 2),
                         inner_enemies=(spot(-2, -3), spot(2, 3)),
                         inner_boss=spot(5, 0), inner_treasure=spot(5, -3))
        interior = set()
        for depth, side in itertools.product(range(-8, 9), range(-7, 8)):
            point = spot(depth, side)
            if point in self.routes or point in self.reserved or point in self.props:
                raise ValueError(f"{name} inner sanctum overlaps site geometry at {point}")
            ring = depth * depth + side * side
            if name in ("Astravale", "Duskwater"):
                design = accent if 22 <= ring <= 34 else detail if side == 0 else floor
            elif name in ("Bellsunder", "Glasswind"):
                design = detail if abs(side) <= 1 else accent if depth in (-5, 3) else floor
            elif name in ("Thornwake", "Gloamfen"):
                design = detail if abs(side - depth // 2) <= 1 else floor
            else:
                design = detail if side in (-3, 0, 3) else floor
            self.pave((point,), design)
            if abs(depth) >= 7 or abs(side) >= 6:
                height = 9 + int(abs(depth) == 8 and (side + depth) % 4 == 0)
                self.place(point, wall, height)
            else:
                interior.add(point)
            # The outside shell keeps this a portal-only room. The open
            # center gives the field camera a clear view of the arena.
            if abs(depth) >= 6 or abs(side) >= 5:
                self.canopy[(*point, FLOOR + 8)] = accent if (depth - side) % 4 == 0 else wall
                self.canopy[(*point, FLOOR + 9)] = wall

        for depth, side in SANCTUM_FIXTURES[name]:
            self.place(spot(depth, side), accent, 2 if name in ("Duskwater", "Emberfall") else 3)
        for depth, side in ((-6, -4), (-6, 4), (6, -5), (6, 5), (6, 0)):
            self.place(spot(depth, side), accent, 5)
        self.inner_floors[name] = interior - self.props.keys()
        self.reserved.update(interior)
        self.register_area(f"inner_{name.lower()}", f'{realm["destinations"][2]} Sanctum',
                           (spot(d, s) for d, s in area((0, 0), 8, 7)))

    def build_finale(self):
        x0, z0, x1, z1 = FINALE_INTERVAL
        shell = set(itertools.product(range(x0, x1 + 1), range(z0, z1 + 1)))
        if shell & (self.routes | self.reserved | self.props.keys()):
            raise ValueError(f"{FINALE_NAME} overlaps the central road or another destination")
        self.finale_arrival = (128, 105)
        self.finale_exit = (125, 105)
        self.finale_return = (128, 114)
        self.finale_boss = (128, 86)
        self.finale_patrols = ((128, 100), (118, 95), (130, 92))
        self.finale_zones = (
            ("Siege Court", (128, 103)), ("West Barracks", (118, 96)),
            ("East Archive", (139, 96)), ("Heart Below", self.finale_boss),
        )
        self.finale_moat = set()
        for x, z in itertools.product(range(x0 - 4, x1 + 5), range(z0 - 3, z1 + 4)):
            point = x, z
            distance = max(x0 - x, x - x1, z0 - z, z - z1)
            if point in shell or point in self.routes or distance <= 0:
                continue
            if (x < x0 - 2 or x > x1 + 2) and (z < z0 - 1 or z > z1 + 1):
                continue
            self.finale_moat.add(point)
        self.pave(self.finale_moat, 246)
        self.reserved.update(self.finale_moat)

        def masonry(point, height, body=28):
            self.place(point, body, height)
            if height < 3:
                return
            self.wall_details[(*point, FLOOR + 2)] = 122
            self.wall_details[(*point, FLOOR + height)] = 9
            if height > 7:
                self.wall_details[(*point, FLOOR + height - 2)] = 129

        floor = set()
        for point in sorted(shell):
            x, z = point
            dx = x - 128
            self.pave((point,), 9)
            outside = x in (x0, x0 + 1, x1 - 1, x1) or z in (z0, z0 + 1, z1 - 1, z1)
            northwest = x <= x0 + 4 and z <= z0 + 4
            northeast = x >= x1 - 4 and z <= z0 + 4
            southwest = x <= x0 + 3 and z >= z1 - 3
            southeast = x >= x1 - 3 and z >= z1 - 3
            parapet = (x + z) % 3 == 0
            if northwest or northeast or southwest or southeast:
                masonry(point, (10 if z <= z0 + 4 else 7) + int(parapet))
                continue
            if outside:
                # The sealed postern has a dark iron face inside the brighter stone piers.
                if z >= z1 - 1 and abs(dx) <= 3:
                    masonry(point, 5 if abs(dx) <= 1 else 7, 28)
                else:
                    height = (8 if z <= z0 + 1 else 5) + int(parapet)
                    masonry(point, height)
                continue
            if z in (98, 99) and not (abs(dx) <= 2 or 8 <= abs(dx) <= 11):
                masonry(point, 4, 9)
                continue
            if abs(dx) in (5, 6) and z in (92, 93, 96, 97):
                masonry(point, 3, 9)
                continue
            if z == 90 and abs(dx) > 3 and not 9 <= abs(dx) <= 11:
                masonry(point, 5)
                continue
            if abs(dx) <= 2 or (z in (92, 94, 100) and abs(dx) <= 11):
                self.pave((point,), 122)
            elif z <= 89:
                self.pave((point,), 129 if 3 <= abs(dx) <= 9 else 28)
            elif z <= 97 and abs(dx) >= 7:
                self.pave((point,), 28 if dx < 0 else 24)
            floor.add(point)

        # Pools of warm light mark junctions. Keep the walkable rooms open
        # overhead so the field camera can show the party and each doorway.
        for point in ((121, 104), (135, 104), (123, 101), (133, 101),
                      (115, 95), (140, 95), (124, 94), (132, 94),
                      (123, 88), (133, 88), (123, 85), (133, 85)):
            if point not in floor:
                raise ValueError(f"Castle light obstructs intersecting construction at {point}")
            self.place_lamp(point, 204 if point[1] < 97 else 202, 122)
        for point in ((125, 112), (131, 113)):
            self.place_lamp(point, 202, 122)
        for x, z in self.routes:
            if 109 <= z <= 115 and abs(x - 128) <= 2:
                self.road_materials[x, z] = 122 if x == 128 or z == 115 else 24
        for point in ((115, 97), (115, 93), (141, 97), (141, 93)):
            self.place(point, 9, 1)
            self.canopy[(*point, FLOOR + 2)] = 98
        self.finale_floor = floor - self.props.keys()
        self.finale_shell = shell
        self.reserved.update(shell)
        self.register_area(FINALE_MAP_KEY, FINALE_NAME, shell)

    def decorate_site(self, site, realm):
        center, kind = site["point"], site["kind"]
        x, z = center
        name = realm["name"]
        floor, wall, detail, accent = DUNGEONS[name]["materials"]
        if kind == "Origin":
            self.pave(area(center, 2, 2, "diamond"), detail)
            self.place((x - 2, z - 2), wall, 2)
            self.place((x + 2, z - 2), wall, 2)
            return
        if center == tuple(realm["center"]):
            self.pave(area(center, 9, 7, "round"), floor)
            for bx, bz in itertools.product((-6, 6), (-4, 4)):
                self.place((x + bx, z + bz), wall, 6)
            for dx in range(-5, 6):
                self.canopy[(x + dx, z - 4, FLOOR + 6)] = accent
        elif kind == "Expedition":
            self.pave(area(center, 4, 3, "oval"), detail)
            for dx, dz in ((-3, 2), (3, 2), (-3, -2), (3, -2)):
                self.place((x + dx, z + dz), 7 if name in ("Duskwater", "Emberfall", "Sunchasm") else wall, 2)
        else:
            self.pave(area(center, 4, 4, "oval"), detail)
            if name in ("Astravale", "Sunchasm", "Glasswind"):
                # Observatory arcs, mirrored fins, and split sky pinnacles.
                for dx, dz in ((-4, -1), (-3, -3), (-1, -4), (1, -4), (3, -3), (4, -1)):
                    self.place((x + dx, z + dz), accent, 2 + abs(dx))
            elif name in ("Bellsunder", "Emberfall"):
                for dx in (-4, 4):
                    self.place((x + dx, z - 2), wall, 7)
                for dx in range(-3, 4):
                    self.canopy[x + dx, z - 2, FLOOR + 6] = accent
            else:
                # Close-set pillars suggest a wreck's ribs, standing stones,
                # or tangled roots depending on the surrounding floor.
                for dx, dz in ((-4, -1), (-3, -3), (0, -4), (3, -3), (4, -1)):
                    self.place((x + dx, z + dz), wall, 2 + abs(dx) % 3)

    def build_landscape(self):
        # Keep the rise shallow and join the exposed soil or rock to a matching cap.
        self.relief = set()
        target = round(0.15 * (SIZE * SIZE - 32 * 64))
        protected = {point for _, x0, z0, x1, z1 in self.local_maps.values()
                     for point in itertools.product(range(x0 - 2, x1 + 3), range(z0 - 2, z1 + 3))}
        banks = {}
        for name, ridges in RIDGES.items():
            for x, z, rx, rz in ridges:
                for point in area((x, z), rx + 6, rz + 6, "oval"):
                    px, pz = point
                    distance = ((px - x) / rx) ** 2 + ((pz - z) / rz) ** 2
                    if point not in banks or distance < banks[point][0]:
                        banks[point] = distance, name
        for point, (distance, name) in sorted(banks.items(), key=lambda entry: (entry[1][0], entry[0])):
            if len(self.relief) == target:
                break
            if point in protected or point in self.props or any(neighbor in self.courtyards for neighbor in neighbors(point)):
                continue
            if not 0 < point[0] < SIZE - 1 or not 0 < point[1] < SIZE - 1:
                continue
            px, pz = point
            coast = 29 + 6 * sin(pz / 10) + 5 * sin(pz / 19)
            if px < min(21, coast - 8) and 99 < pz < 154 and self.realm_at(px, pz)["name"] == "Duskwater":
                continue
            base, cap = BANK_STYLES[name]
            rise = 2 if distance < 0.55 else 1
            self.place(point, base, rise, preserve_courtyard=True)
            if point in self.props:
                self.relief.add(point)
                self.wall_details[(*point, FLOOR + rise)] = cap

        # Full silhouettes instead of scattered single cubes. The top edges
        # of each canopy are irregular; the trunks and paths stay separate.
        woods = ((41, 61), (43, 65), (45, 68), (46, 73), (50, 63), (55, 47), (60, 51),
                 (57, 82), (68, 91), (73, 39), (77, 35), (81, 40), (84, 46), (89, 51),
                 (91, 53), (99, 67), (72, 76), (76, 85), (95, 79), (93, 84),
                 (47, 173), (37, 186), (51, 194), (53, 203), (48, 202), (66, 184),
                 (74, 196), (75, 220), (80, 225), (61, 231), (66, 232), (57, 218),
                 (89, 126), (101, 107), (103, 113), (115, 104), (110, 153), (147, 140),
                 (148, 150), (147, 101), (152, 111), (162, 138))
        for x, z in woods:
            point = (x, z)
            if point in self.props:
                continue
            height = 4 + (x + z) % 3
            self.place(point, 49, height + 2, preserve_courtyard=True)
            if self.props.get(point) != (49, height + 2):
                continue
            for px, pz in area(point, 3, 3, "oval"):
                if in_hall(px, pz) or (px, pz) in self.courtyards or (px, pz) in self.routes or (px, pz) in self.reserved:
                    continue
                self.canopy[px, pz, FLOOR + height] = 56 if (px + 3 * pz) % 4 == 0 else 50
                if abs(px - x) + abs(pz - z) <= 2:
                    self.canopy[px, pz, FLOOR + height + 1] = 50

    def add_raised_crossing(self, center, deck, incline):
        x, z = center
        blocked = self.routes | self.props.keys() | self.reserved | self.paving.keys()
        for dx, dz in ((0, 5), (5, 0), (0, -5), (-5, 0), (0, 7), (7, 0), (0, -7), (-7, 0)):
            px, pz = x + dx, z + dz
            ux, uz = (1, 0) if dz else (0, 1)
            lanes = [[(px + k * ux - lane * uz, pz + k * uz + lane * ux) for k in range(-2, 3)]
                     for lane in range(2)]
            footprint = {point for lane in lanes for point in lane}
            if footprint & blocked or any(in_hall(*point) for point in footprint):
                continue
            # Orientation bits in VoxelInstance.Params point to the high edge.
            faces = (1, 3) if ux else (2, 0)
            for approach, ascent, top, descent, exit_point in lanes:
                self.props.update({ascent: (incline, 1), top: (deck, 1), descent: (incline, 1)})
                self.orientations.update({ascent: faces[0], descent: faces[1]})
                self.crossings.append((approach, ascent, top, descent, exit_point))
            self.reserved.update(footprint)
            return
        raise ValueError(f"No place for a shallow crossing by {center}")

    def terrain(self, x, z, realm):
        point = x, z
        if in_hall(x, z):
            return FLOOR, self.paving.get(point, 17)
        if x in (0, SIZE - 1) or z in (0, SIZE - 1):
            self.props[point] = (9, 8)
            return FLOOR, 9
        if point in self.road_materials:
            return FLOOR, self.road_materials[point]
        if point in self.paving:
            return FLOOR, self.paving[point]
        if point in self.courtyards:
            return FLOOR, 9

        name = realm["name"]
        cx, cz = realm["center"]
        light = sin(x / 11 + z / 22) + sin(z / 13 - x / 24)
        texture = sin(x / 4.3 - z / 6) + sin(z / 5.6)
        main, fringe, fleck = GROUND_STYLES[name]
        tile = main if light < 0.7 else fringe
        if light < -0.8 and texture > 1.35:
            tile = fleck

        distance_to_basin = ((x - 128) / 29) ** 2 + ((z - 128) / 25) ** 2
        if distance_to_basin < 1.25:
            return FLOOR, 17 if distance_to_basin < 0.8 else 20

        if name == "Duskwater":
            coast = 29 + 6 * sin(z / 10) + 5 * sin(z / 19)
            if x < min(21, coast - 8) and 99 < z < 154 and point not in self.props:
                tile = 246
            elif x < coast:
                tile = 2
            elif x < coast + 4:
                tile = TIDALSTONE
        elif name == "Gloamfen":
            bank = abs(z - (202 + 12 * sin(x / 12)))
            if bank < 2.6 or ((x - 34) / 16) ** 2 + ((z - 219) / 12) ** 2 < 1.05:
                tile = 20 if light > -0.5 else 29
            elif bank < 6:
                tile = 29
        elif name == "Astravale":
            crater = ((x - 202) / 32) ** 2 + ((z - 60) / 27) ** 2
            if 0.84 + light / 13 < crater < 1.15 + light / 11:
                tile = STARSTONE
            elif crater < 0.62 and texture > 0.2:
                tile = 68
        elif name == "Emberfall":
            seam = abs(x - (122 + 23 * sin((z - 190) / 20)))
            if seam < 3:
                tile = BASALT
            elif seam < 8:
                tile = BASALT
        elif name == "Sunchasm":
            wash = abs(x - (207 + 16 * sin(z / 18)))
            if wash < 3.2:
                tile = SANDSTONE
            elif wash < 6:
                tile = 21
            elif ((x - 161) / 10) ** 2 + ((z - 211) / 6) ** 2 < 1.1:
                tile = 20
        elif name == "Glasswind":
            exposed_ridge = abs(z - (23 + 15 * sin(x / 16)))
            if exposed_ridge < 5:
                tile = 19
        elif name == "Bellsunder":
            valley = abs(x - (222 + 6 * sin(z / 13) + (z - 130) / 5))
            if valley < 4:
                tile = 122
            elif valley < 9:
                tile = 24

        if max(abs(x - cx), abs(z - cz)) > 8:
            scatter = (x * 1327 + z * 839 + x * z * 109) % 97
            decoration = 37 if name == "Sunchasm" else realm["plant"]
            if texture > 0.3 and scatter < 2:
                self.place(point, decoration)
        return FLOOR, tile

    def voxel(self, x, y, z):
        if y >= TRAVEL_FLOOR - 3:
            return self.travel.voxel(x, y, z)
        top, tile = self.surface[x, z]
        if y == top:
            return AIR_WORD | tile
        if top - 3 <= y < top:
            return AIR_WORD | 1
        prop = self.props.get((x, z))
        if prop and top < y <= top + prop[1]:
            return AIR_WORD | (self.orientations.get((x, z), 0) << 12) | self.wall_details.get((x, z, y), prop[0])
        return AIR_WORD | self.canopy.get((x, z, y), 0)

    def validate_walk(self):
        all_walkable = {
            point for point, (height, material) in self.surface.items()
            if height == FLOOR and material != 246 and point not in self.props
            and all((*point, y) not in self.canopy for y in range(FLOOR + 1, FLOOR + 4))
        }
        town = {point for point in all_walkable if in_hall(*point)}
        town_landings = {HALL, STARTING_TOWN_GATE, (15, 15), *STARTING_TOWN_HOUSES}
        if not town_landings <= town or reachable(HALL, all_walkable) != town:
            raise ValueError("Lantern Court needs a separate, level route to its gate and houses")
        walkable = all_walkable - town
        if HEADQUARTERS not in walkable or self.finale_point not in walkable:
            raise ValueError("Gaia's Spear needs a clear floor and finale point")
        seen = reachable(HEADQUARTERS, walkable)
        for site in self.sites:
            if site["point"] != HALL and site["point"] not in seen:
                raise ValueError(f"No level walking route to {site['name']}")
        if not {point for point in self.routes if not in_hall(*point)} <= seen:
            raise ValueError("One or more roads have an obstruction")
        if not self.room_centers <= seen:
            raise ValueError(f"One or more rooms need a level doorway: {sorted(self.room_centers - seen)}")
        if self.finale_point not in seen:
            raise ValueError("No level walking route to the finale point")
        for before, _, _, _, after in self.crossings:
            if before not in seen or after not in seen:
                raise ValueError("A raised crossing needs clear landings and a level route around it")

        remaining = walkable - seen
        for name, positions in self.dungeon_encounters.items():
            floor = self.inner_floors[name]
            safe = {positions[key] for key in ("inner_arrival", "inner_exit", "inner_boss", "inner_treasure")}
            safe.update(positions["inner_enemies"])
            arrival = positions["inner_arrival"]
            if not safe <= floor <= remaining or reachable(arrival, walkable) != floor:
                raise ValueError(f"{name} inner sanctum needs a sealed, level walk to each encounter and the return portal")
            remaining -= floor
        required = {self.finale_boss, self.finale_exit, *self.finale_patrols,
                    *(point for _, point in self.finale_zones)}
        if self.finale_return not in seen or not self.finale_moat:
            raise ValueError(f"{FINALE_NAME} needs a walkable causeway and a moat")
        if not required <= self.finale_floor <= remaining or reachable(self.finale_arrival, walkable) != self.finale_floor:
            raise ValueError("The Heart Below needs a sealed, level route through its encounters")
        remaining -= self.finale_floor
        if remaining:
            raise ValueError(f"Unreachable ground tiles: {sorted(remaining)[:12]}")
        self.walkable_tiles = len(seen)
        self.inner_walkable_tiles = sum(len(floor) for floor in self.inner_floors.values())

    def atlas(self):
        result = self.atlas_area("map/map_world", -1, 0, 0, SIZE - 1, SIZE - 1)
        for key, biome in self.local_map_ids.items():
            _, x0, z0, x1, z1 = self.local_maps[key]
            result.update(self.atlas_area(f"map/map_biome{biome}", biome, x0, z0, x1, z1))
        return result

    def atlas_area(self, prefix, biome, x0, z0, x1, z1):
        width, depth = x1 - x0 + 1, z1 - z0 + 1
        region = 32
        nx, nz = (width + region - 1) // region, (depth + region - 1) // region
        result = {f"{prefix}/meta.dat": struct.pack("<B9i", 2, biome, x0, z0, width, depth, region, region, nx, nz)}
        for rx, rz in itertools.product(range(nx), range(nz)):
            data = bytearray((2,))
            xs = range(x0 + rx * region, min(x0 + (rx + 1) * region, x1 + 1))
            zs = range(z0 + rz * region, min(z0 + (rz + 1) * region, z1 + 1))
            for x, z in itertools.product(xs, zs):
                if biome == -1:
                    height, tile = TRAVEL_FLOOR, self.travel.surface[x, z]
                    if (x, z) in self.travel.props:
                        tile, rise = self.travel.props[x, z]
                        height += rise
                else:
                    height, tile = self.surface[x, z]
                    if (x, z) in self.props:
                        tile, rise = self.props[x, z]
                        height += rise
                        tile = self.wall_details.get((x, z, height), tile)
                data += bytes((tile, height + 1, 0))
            result[f"{prefix}/region_{rx}_{rz}.dat"] = bytes(data)
        return result

    def export(self, directory):
        directory.mkdir(parents=True, exist_ok=True)
        with (directory / "World_Locations.csv").open("w", newline="", encoding="utf-8-sig") as handle:
            writer = csv.writer(handle)
            writer.writerow(("Type", "Realm", "Name", "Origin scene", "X", "Y", "Z", "Job ID"))
            for site in self.sites:
                x, z = site["point"]
                writer.writerow((site["kind"], site["realm"], site["name"], site.get("site", ""),
                                 x, FLOOR + 1, z, site.get("job_id", "")))
            for name, (x, z), stage in (
                ("The Crown Gate", self.finale_point, "Follow the north road from Gaia's Spear"),
                (FINALE_NAME, self.finale_arrival, "Return all eight Star-Seals to Nan to open the gate"),
                ("Heart Below", self.finale_boss, "Vardrek, the Forgotten, waits in the castle's throne hall"),
            ):
                writer.writerow(("Finale", "", name, stage, x, FLOOR + 1, z, ""))
        with (directory / "World_Local_Maps.csv").open("w", newline="", encoding="utf-8-sig") as handle:
            writer = csv.writer(handle)
            writer.writerow(("Key", "Biome ID", "Name", "Min X", "Min Z", "Max X", "Max Z"))
            for key, biome in self.local_map_ids.items():
                writer.writerow((key, biome, *self.local_maps[key]))

        self.export_travel_chart(directory)

    def export_travel_chart(self, directory):
        paths = {}

        coast = {point for point, tile in self.travel.surface.items()
                 if tile == 246 and any(self.travel.surface.get(neighbor, 246) != 246
                                        for neighbor in neighbors(point))}
        shallows = {neighbor for point in coast for neighbor in neighbors(point)
                    if self.travel.surface.get(neighbor) == 246} - coast

        def visible_color(point):
            if point in coast:
                return "#518796"
            if point in shallows:
                return "#477d90"
            if point in self.travel.props:
                return PALETTE.get(self.travel.props[point][0], "#605562")
            return PALETTE[self.travel.surface[point]]

        for z in range(SIZE):
            for color, run in itertools.groupby(range(SIZE), key=lambda x: visible_color((x, z))):
                columns = list(run)
                paths.setdefault(color, []).append(f"M{columns[0]} {z}h{len(columns)}v1h-{len(columns)}z")
        shapes = [f'<path fill="{color}" d="{"".join(commands)}"/>' for color, commands in sorted(paths.items())]
        colors = {
            "Headquarters": "#afe08f", "Castle": "#e4b7e5", "Town": "#f1bf59",
            "Waystation": "#cd9b64", "Dungeon": "#fff4d0", "Field": "#77ddd0",
        }
        for entry in self.travel.entries:
            x, z = entry.pin
            name = escape(entry.name)
            fill = colors[entry.kind]
            tooltip = f"<title>{name} · {escape(entry.realm or entry.kind)}</title>"
            if entry.kind == "Castle":
                shapes.append(f'<path d="M{x-2.4} {z+1.6}v-5h1.2v1.1h2.4v-1.1h1.2v5Z" fill="{fill}">{tooltip}</path>')
            elif entry.kind in ("Town", "Waystation"):
                shapes.append(f'<rect x="{x-1.5}" y="{z-1.5}" width="3" height="3" rx=".4" fill="{fill}">{tooltip}</rect>')
            elif entry.kind == "Dungeon":
                shapes.append(f'<path d="M{x} {z-2}l2 2-2 2-2-2Z" fill="{fill}">{tooltip}</path>')
            else:
                shapes.append(f'<circle cx="{x}" cy="{z}" r="{2.2 if entry.kind == "Headquarters" else 1.1}" fill="{fill}">{tooltip}</circle>')
            if entry.kind in ("Headquarters", "Castle", "Town", "Waystation"):
                offset = -7 if entry.kind in ("Castle", "Headquarters") else 7
                shapes.append(f'<text x="{x}" y="{z+offset}" text-anchor="middle">{name}</text>')
        for name, ((x, z), _, _) in self.travel.docks.items():
            shapes.append(f'<circle cx="{x}" cy="{z}" r="1.6" fill="#85d4e9"><title>{name}</title></circle>')
            anchor, offset = ("end", -5) if name in ("East Harbor", "West Harbor") else ("start", 5)
            shapes.append(f'<text x="{x+offset}" y="{z+1}" text-anchor="{anchor}" class="pier">{name}</text>')
        for x, z in self.travel.roosts:
            shapes.append(f'<path d="M{x-1.8} {z}l1.8-1.8 1.8 1.8-1.8 1.8Z" fill="#d1afe6"><title>Owl roost</title></path>')
        atlas_image = (
            '<svg xmlns="http://www.w3.org/2000/svg" viewBox="-6 -23 268 296" width="1072" height="1184" '
            'role="img" aria-label="Hollow Star travel map">'
            '<rect x="-6" y="-23" width="268" height="296" fill="#182935"/>'
            '<style>text{font:bold 3.7px Georgia;fill:#fff6df;paint-order:stroke;stroke:#20282d;stroke-width:1.25px;'
            'stroke-linejoin:round}.pier{fill:#b6edf4;font-size:3.4px}.key{font-size:3.45px;fill:#dcedf2}</style>'
            '<text x="1" y="-11" style="font-size:8px">The Hollow Star</text>'
            '<text x="255" y="-10" text-anchor="end">N ↑</text>'
            '<text x="1" y="-4" class="key">Overworld travel chart</text>' + "".join(shapes) +
            '<rect x="0" y="0" width="256" height="256" fill="none" stroke="#8faeb6" stroke-width=".45"/>'
            '<text class="key" x="1" y="264">Gold: settlements · Ivory: strongholds · Teal: field trails · Blue: harbors · Lilac: owl roosts</text>'
            '<text class="key" x="1" y="270">The surrounding ocean wraps east to west and north to south.</text></svg>'
        )
        (directory / "World_Atlas.svg").write_text(atlas_image, encoding="utf-8")
        with (directory / "Travel_Destinations.csv").open("w", newline="", encoding="utf-8-sig") as handle:
            writer = csv.writer(handle)
            writer.writerow(("Type", "Realm", "Destination", "Overworld X", "Overworld Y",
                             "Overworld Z", "Local X", "Local Y", "Local Z"))
            for entry in self.travel.entries:
                writer.writerow((entry.kind, entry.realm, entry.name, entry.pin[0], TRAVEL_FLOOR + 1,
                                 entry.pin[1], entry.local[0], FLOOR + 1, entry.local[1]))
            for name, (pier, _, _) in self.travel.docks.items():
                writer.writerow(("Pier", "", name, pier[0], TRAVEL_FLOOR + 1, pier[1], "", "", ""))


def build_world(source, output, export):
    if source.resolve() == output.resolve():
        raise ValueError("Input overwrite prohibited")
    if hashlib.sha256(source.read_bytes()).hexdigest() != EXPECTED_BASE_SHA256:
        raise ValueError("Unsupported original field.dat")
    world = Overworld()
    count = SIZE // 16
    config = (f"Wrap=True\r\nBounds.Left=0\r\nBounds.Right={count - 1}\r\n"
              f"Bounds.Top=0\r\nBounds.Bottom={count - 1}\r\n"
              "InitialFocusPos.X=15.5\r\nInitialFocusPos.Y=133.0\r\nInitialFocusPos.Z=20.5\r\nDatGenID=Empty\r\n").encode()
    chunks = {(x, z): make_chunk(x, z, world.voxel, TRAVEL_FLOOR // 16 + 1, world.biome_octants)
              for x, z in itertools.product(range(count), repeat=2)}
    result = write_world(output, config, chunks, world.atlas())
    world.export(export)
    return {"sha256": hashlib.sha256(result).hexdigest(), "chunks": len(chunks), "locations": len(world.sites),
            "local_maps": len(world.local_maps), "level_walkable_tiles": world.walkable_tiles,
            "inner_walkable_tiles": world.inner_walkable_tiles, "finale_level_walkable_tiles": len(world.finale_floor),
            "raised_bank_tiles": len(world.relief), "raised_crossings": len(world.crossings) // 2,
            "travel_destinations": len(world.travel.entries), "bridge_tiles": len(world.travel.bridges),
            "sea_tiles": sum(tile == 246 for tile in world.travel.surface.values()),
            "ground_height_range": [
                min(height for height, _ in world.surface.values()), max(height for height, _ in world.surface.values())]}


if __name__ == "__main__":
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("source", type=Path)
    parser.add_argument("output", type=Path)
    parser.add_argument("export", type=Path)
    args = parser.parse_args()
    print(json.dumps(build_world(args.source, args.output, args.export), indent=2))
