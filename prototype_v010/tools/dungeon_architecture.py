"""Bounded regional dungeon architecture, preserving authored routes and content.

By RetchERezzed. Geometry-only; no entities, rewards, gates or traversal mechanics.
The pass accepts the cached ZonedWorld as well as a freshly constructed world.
"""
from __future__ import annotations

from collections import deque
import hashlib
import json
from pathlib import Path

CANON = Path(__file__).resolve().parents[2] / "canon"
VERSION = 3
# Full-cube native material IDs. Furniture and lamps are separately explicit.
SOLIDS = frozenset((2, 9, 24, 28, 29, 34, 49, 119, 122, 126, 129, 143, 150, 151, 193, 242))
LIGHTS = frozenset((201, 202, 204, 208, 215))
LEGAL = SOLIDS | LIGHTS | {156}
DIRECTIONS = ((1, 0), (-1, 0), (0, 1), (0, -1))


def _pocket_mask(grammar, room_id):
    """Eight non-color silhouettes within the same protected combat rectangle."""
    cells = set()
    def rect(a0, a1, b0, b1):
        cells.update((a, b) for a in range(a0, a1 + 1) for b in range(b0, b1 + 1))
    if grammar == 0:  # Branching root fingers plus a central hollow.
        for sign in (-1, 1):
            for offset in (-5, 5):
                rect(12 * sign if sign > 0 else -14, 14 if sign > 0 else -12,
                     offset - 2, offset + 2)
        for depth in range(3):
            rect(-6 + depth * 2, 6 - depth * 2, -10 - depth, -10 - depth)
    elif grammar == 1:  # Long wind slots separated by retained stone fins.
        for start, end in ((-10, -6), (-3, 2), (5, 10)):
            rect(start, end, -11, -10)
        rect(12, 14, -6, 2)
    elif grammar == 2:  # An offset, stepped crescent apse.
        offset = 2 if room_id % 3 else -2
        for depth in range(3):
            rect(offset - 5 + depth, offset + 5 - depth, -10 - depth, -10 - depth)
        rect(-14, -12, -3, 3)
    elif grammar == 3:  # Chapel transepts and a square choir apse.
        rect(-14, -12, -3, 3)
        rect(12, 14, -3, 3)
        rect(-4, 4, -12, -10)
    elif grammar == 4:  # Unequal shrine shoulders and a narrow side cell.
        for depth in range(3):
            rect(-8 + depth, 4 - depth, -10 - depth, -10 - depth)
        rect(12, 14, 4, 6)
    elif grammar == 5:  # Square forge service bays with an offset notch.
        rect(12, 14, -7, -1)
        rect(-13, -12, 2, 4)
        rect(-3, 3, -12, -10)
    elif grammar == 6:  # Three unequal clipped willow hollows.
        rect(-14, -12, -6, -2)
        rect(12, 14, 1, 7)
        rect(-3, 3, -12, -10)
        for p in ((-14, -6), (-14, -2), (14, 1), (14, 7), (-3, -12), (3, -12)):
            cells.discard(p)
    elif grammar == 7:  # One-sided comb of dry docking fingers.
        for center in (-7, 0, 7):
            rect(center - 1, center + 1, -12, -10)
        rect(12, 13, -5, 1)
    else:
        raise ValueError("Unknown dungeon architecture grammar")
    return cells


def _points(value):
    """Coordinates embedded in existing world anchor collections, never entities authored here."""
    if isinstance(value, dict):
        coord = value.get("Coord")
        if isinstance(coord, dict) and all(k in coord for k in "XYZ"):
            yield tuple(coord[k] for k in "XYZ")
        for child in value.values():
            yield from _points(child)
    elif isinstance(value, (list, tuple)):
        if len(value) == 3 and all(isinstance(v, (int, float)) for v in value):
            yield tuple(int(v) for v in value)
        else:
            for child in value:
                yield from _points(child)


def _connected(cells, seeds):
    seen = set(cells) & set(seeds)
    queue = deque(sorted(seen))
    while queue:
        x, z = queue.popleft()
        for dx, dz in DIRECTIONS:
            p = x + dx, z + dz
            if p in cells and p not in seen:
                seen.add(p)
                queue.append(p)
    return seen


def repair_architecture_width(world):
    """Open the proven Astravale pocket pinch, including a cached v1 model.

    This removes only one generated decorative column, never native geometry.
    Fresh generation invokes the same migration before returning its receipt.
    """
    from seamless_world import AIR_WORD
    from passage_width_audit import cross_section_width
    report = world.dungeon_architecture
    if report.get("version") == VERSION and "width_repair" in report:
        return report
    expedition = next(e for e in world.dungeon_expeditions["expeditions"] if e["region"] == "Astravale")
    if expedition.get("layout_version", 1) >= 2:
        report["version"] = VERSION
        report["width_repair"] = {"policy": "Legacy grid repair inapplicable to explicit room layout.", "removed_fixture_voxels": []}
        return report
    region = next(e for e in report["regions"] if e["region"] == "Astravale")
    room = region["rooms"][5]
    cx, _, cz = room["center"]
    witness, column = (cx - 3, 105, cz - 12), (cx - 3, cz - 11)
    before = cross_section_width(world, witness, (-1, 0))
    removed = [f for f in room["fixtures"] if (f["point"][0], f["point"][2]) == column]
    if before < 3:
        if not removed or any(world.voxel(*f["point"]) & 255 != f["tile_id"] for f in removed):
            raise ValueError("Astravale width repair does not match the authored fixture")
        # Its generated pocket already has supported floor104 and ceiling110.
        for f in removed:
            world.blocks[tuple(f["point"])] = AIR_WORD
        after = cross_section_width(world, witness, (-1, 0))
        if after < 3:
            raise ValueError("Astravale pocket remains narrower than three tiles")
        p = (column[0], 105, column[1])
        room["fixtures"] = [f for f in room["fixtures"] if f not in removed]
        room["added_floor"] = sorted({tuple(q) for q in room["added_floor"]} | {p})
        room["added_floor"] = [list(q) for q in room["added_floor"]]
        world.underground_walk.add(p)
        expedition["walkable_floor"] = sorted({tuple(q) for q in expedition["walkable_floor"]} | {p})
        region["added_floor_cells"] += 1
        region["fixture_cells"] -= len(removed)
    else:
        after = before
        removed = []
    repair = dict(witness=list(witness), before_width=before, after_width=after,
                  removed_fixture_voxels=[f["point"] for f in removed],
                  policy="Clear one generated apse cheek; existing cores, routes and native lights unchanged.")
    report["width_repair"] = repair
    report["mutation_sha256"] = hashlib.sha256((report["mutation_sha256"] +
        json.dumps(repair, sort_keys=True)).encode()).hexdigest()
    report["version"] = VERSION
    for e in world.dungeon_expeditions["expeditions"]:
        e["architecture_version"] = VERSION
    return report



def repair_gloamfen_width(world):
    """Version3: preserve the native lamp and widen its outer walking apron."""
    from seamless_world import AIR_WORD, DUNGEON_FLOORS, word
    from outdoor_exploration import _NONCOLLIDING, _VIEW_RAY
    from passage_width_audit import cross_section_width
    from world_secrets import source_view_clear
    report=world.dungeon_architecture
    if report.get("version")==VERSION and "gloamfen_width_repair" in report:return report
    expedition=next(e for e in world.dungeon_expeditions["expeditions"] if e["region"]=="Gloamfen")
    if expedition.get("layout_version",1)<2:
        report["gloamfen_width_repair"]={"policy":"Explicit-layout repair inapplicable to legacy grid."}
        report["version"]=VERSION
        return report
    region=next(e for e in report["regions"] if e["region"]=="Gloamfen")
    room=region["rooms"][7];cx,_,cz=room["center"]
    witness=(cx+11,105,cz-5);before=cross_section_width(world,witness,(0,1))
    native=expedition["rooms"][7]["native_lights"]
    lamp_words={tuple(light["point"]):world.voxel(*light["point"]) for light in native}
    changes={};added=set();tile=DUNGEON_FLOORS["Gloamfen"]
    if before<3:
        for x in range(cx+12,cx+14):
            for z in range(cz-7,cz-2):
                p=(x,105,z)
                if world.is_walkable(p):continue
                if any(world.voxel(x,y,z)&255!=9 for y in range(104,110)):
                    raise ValueError("Gloamfen width apron meets non-soil authored geometry")
                changes[x,104,z]=word(tile,indoor=True)
                for y in range(105,110):changes[x,y,z]=AIR_WORD
                changes[x,110,z]=word(tile,indoor=True)
                added.add(p)
        for x,y,z in added:
            for side in (0,1):
                for dy,dz in _VIEW_RAY:
                    q=x+side,y+dy,z+dz
                    old=changes.get(q,world.voxel(*q))
                    if old&255 not in _NONCOLLIDING and old&0x300!=0x300:
                        if old&255!=9:raise ValueError("Gloamfen camera apron meets non-soil geometry")
                        changes[q]=old|0x300
        world.blocks.update(changes)
        if cross_section_width(world,witness,(0,1))<3 or any(not source_view_clear(world,p) for p in added):
            raise ValueError("Gloamfen width apron failed width/view verification")
        world.underground_walk.update(added)
        expedition["walkable_floor"]=sorted({tuple(p) for p in expedition["walkable_floor"]}|added)
        room["added_floor"]=[list(p) for p in sorted({tuple(p) for p in room["added_floor"]}|added)]
        room["pocket_columns"]=[list(p) for p in sorted({tuple(p) for p in room["pocket_columns"]}|{(x,z) for x,y,z in added})]
        expedition["carve_column_spans"]=sorted({tuple(p) for p in expedition["carve_column_spans"]}|{(x,z,104,110) for x,y,z in added})
        region["added_floor_cells"]+=len(added)
        # The apron extends one cell beyond the nominal local pocket limit.
        for bounds in (expedition,expedition["rooms"][7]):
            a,b,c,d=bounds["bounds_xz"]
            bounds["bounds_xz"]=(min(a,cx+12),min(b,cz-7),max(c,cx+13),max(d,cz-3))
        expedition["height_override"]["bounds_xz"]=expedition["bounds_xz"]
        expedition["room_bounds_xz"]=(min(r["bounds_xz"][0] for r in expedition["rooms"]),
            min(r["bounds_xz"][1] for r in expedition["rooms"]),max(r["bounds_xz"][2] for r in expedition["rooms"]),
            max(r["bounds_xz"][3] for r in expedition["rooms"]))
    if any(world.voxel(*p)!=v for p,v in lamp_words.items()):raise ValueError("Native lamp changed")
    repair={"witness":list(witness),"before_width":before,"after_width":cross_section_width(world,witness,(0,1)),
            "added_floor_cells":len(added),"added_floor":[list(p) for p in sorted(added)],
            "policy":"Supported two-cell exterior apron preserves original native lamp, core and floor; nominal pocket limit extended one cell for three-wide access."}
    report["gloamfen_width_repair"]=repair
    report["mutation_sha256"]=hashlib.sha256((report["mutation_sha256"]+json.dumps(repair,sort_keys=True)).encode()).hexdigest()
    report["version"]=VERSION
    for e in world.dungeon_expeditions["expeditions"]:e["architecture_version"]=VERSION
    return report


def add_dungeon_architecture(world):
    """Add supported room pockets and fixtures; return a versioned deterministic receipt."""
    previous = getattr(world, "dungeon_architecture", None)
    if previous is not None:
        if previous.get("version") in (1,2):
            if previous.get("version")==1:repair_architecture_width(world)
            return repair_gloamfen_width(world)
        if previous.get("version") != VERSION:
            raise ValueError("Architecture version mismatch; rebuild from the clean source model")
        return previous
    from seamless_world import AIR_WORD, DUNGEON_FLOORS, word
    from world_secrets import source_view_clear
    from dungeon_expeditions import connected_floor
    from map_polish import REGION_LIGHTS
    from outdoor_exploration import _NONCOLLIDING, _VIEW_RAY

    spec = json.loads((CANON / "DUNGEON_ARCHITECTURE.json").read_text(encoding="utf8"))
    expeditions = getattr(world, "dungeon_expeditions", {}).get("expeditions", [])
    if len(expeditions) != 8 or [e["region"] for e in expeditions] != [r["region"] for r in spec["regions"]]:
        raise ValueError("Architecture needs the complete eight existing dungeon expeditions")
    layout = {r["region"]: r for r in json.loads((CANON / "DUNGEON_EXPEDITIONS.json").read_text(encoding="utf8"))["regions"]}
    original_walk = set(world.underground_walk)
    protected_heights = {}
    for x,y,z in original_walk:
        protected_heights.setdefault((x,z),[]).append((y-1,y+5))
    # Preserve every original underground walk column, including air and ceilings.
    reserved = {(x, z) for x, y, z in original_walk}
    for expedition in expeditions:
        for room in expedition["rooms"]:
            x0, z0, x1, z1 = room["clear_bounds_xz"]
            reserved.update((x, z) for x in range(x0, x1 + 1) for z in range(z0, z1 + 1))
            for lamp in room["native_lights"]:
                x, _, z = lamp["point"]
                protected_heights.setdefault((x,z),[]).append((104,110))
                reserved.update((x + dx, z + dz) for dx in range(-1, 2) for dz in range(-1, 2))
        for route in expedition["paths"].values():
            for x, _, z in route:
                reserved.update((x + dx, z + dz) for dx in range(-2, 3) for dz in range(-2, 3))
        points = [expedition["entry_point"], expedition["boss_point"]]
        points += [r["point"] for r in expedition["encounters"] + expedition["cache_targets"]]
        cx, y, cz = expedition["rooms"][10]["center"]
        points.append((cx + 8, y, cz + 6))  # Existing local camp, even before entity assembly.
        for x, _, z in points:
            reserved.update((x + dx, z + dz) for dx in range(-2, 3) for dz in range(-2, 3))
    for attr in ("poi", "anchors", "quest_points", "site_points", "entities"):
        for x, y, z in _points(getattr(world, attr, {})):
            reserved.update((x + dx, z + dz) for dx in range(-2, 3) for dz in range(-2, 3))
            for dx in range(-2,3):
                for dz in range(-2,3):protected_heights.setdefault((x+dx,z+dz),[]).append((y-1,y+3))
    recovery = []
    for filename, key in (("JUMP_SECTIONS.json", "courses"), ("NATURAL_HOPS.json", "hops")):
        recovery += [r["bounds_xz"] for r in json.loads((CANON / filename).read_text(encoding="utf8"))[key]]

    planned = set()
    changed = {}
    receipts = []
    # Build a mutation ledger first; guard failures do not partially modify a world.
    for expedition, design in zip(expeditions, spec["regions"]):
        region = expedition["region"]
        grid = layout[region]
        du = tuple(v // 34 for v in grid["column_vector"])
        rv = grid["row_vector"]
        scale = max(abs(rv[0]), abs(rv[1]))
        dv = tuple(v // scale for v in rv)
        tile = DUNGEON_FLOORS[region]
        grammar = design["grammar"]
        rooms = []
        region_floor = set(tuple(p) for p in expedition["walkable_floor"])
        for room in expedition["rooms"]:
            cx, _, cz = room["center"]
            x0, z0, x1, z1 = room["bounds_xz"]
            own = {(x, z) for x, y, z in region_floor
                   if y == 105 and x0 <= x <= x1 and z0 <= z <= z1}
            candidate = {}
            for u, v in sorted(_pocket_mask(grammar, room["id"])):
                x, z = cx + u * du[0] + v * dv[0], cz + u * du[1] + v * dv[1]
                p = x, z
                if p in reserved or p in planned or not (2 <= x < world.size - 2 and 2 <= z < world.size - 2):
                    continue
                if any(a <= x <= c and b <= z <= d for a, b, c, d in recovery):
                    continue
                # Only implicit/flagged deep stone can become a new pocket.
                # This excludes other interiors, furniture and authored special geometry.
                if any(world.voxel(x, y, z) & 255 != 9 for y in range(104, 110)):
                    continue
                candidate[p] = (u, v)
            connected = _connected(own | set(candidate), own)
            candidate = {p: candidate[p] for p in sorted(candidate) if p in connected}
            all_floor = own | set(candidate)
            fixture_columns = []
            # Prefer far boundary cells backed by retained solid soil. Some
            # preserved room profiles leave only a one-cell outward strip;
            # those can carry a wall fixture if the remaining floor connects.
            eligible = [p for p in candidate if
                any((p[0] + dx, p[1] + dz) not in all_floor for dx, dz in DIRECTIONS)]
            eligible.sort(key=lambda p: (p[1] > cz,
                any((p[0] + dx, p[1] + dz) in own for dx, dz in DIRECTIONS),
                p[1], -abs(p[0] - cx), p[0]))
            target = 5 if room["id"] == 11 else (3 if room["id"] in (2, 3, 6, 8) else 2)
            for p in eligible:
                if len(fixture_columns) >= target:
                    break
                if any(abs(p[0] - q[0]) + abs(p[1] - q[1]) < 3 for q in fixture_columns):
                    continue
                remaining = all_floor - set(fixture_columns) - {p}
                if len(_connected(remaining, own)) != len(remaining):
                    continue
                fixture_columns.append(p)

            fixtures = []
            base = (49, 24, 129, 122, 126, 28, 49, 122)[grammar]
            heights = ((1, 3, 4), (2, 4, 2), (2, 3, 4, 3, 2), (2, 3, 4, 3, 2),
                       (1, 2, 3, 4), (2, 4, 3), (1, 3, 2), (1, 2, 3))[grammar]
            light_added = False
            for number, (x, z) in enumerate(fixture_columns):
                height = heights[number % len(heights)] if z <= cz else 1
                material = base
                kind = ("root knuckle", "stone wind fin", "observatory cheek", "choir buttress",
                        "stepped shrine shoulder", "machine plinth", "willow root stub", "dry quay rib")[grammar]
                if room["id"] == 2:
                    material, height, kind = 156, 1, "supported native work table"
                elif room["id"] in (3, 8):
                    material = 151 if room["id"] == 3 else 129
                    kind = "recessed register shelf" if room["id"] == 3 else "memorial niche sill"
                elif grammar in (3, 5) and number % 2:
                    material, kind = 193, "grounded rear pipe profile"
                for y in range(105, 105 + height):
                    changed[x, y, z] = word(material, indoor=True)
                    fixtures.append(dict(point=[x, y, z], tile_id=material, kind=kind,
                                         role=room["role"], supported=True))
                # One new wall-recess lamp; this is separate from the original192 lights.
                if not light_added and z <= cz and height >= 2:
                    y = 104 + height
                    changed[x, y, z] = word(REGION_LIGHTS[region], indoor=True)
                    fixtures[-1].update(tile_id=REGION_LIGHTS[region], kind="supported recessed native light")
                    light_added = True

            fixture_set = set(fixture_columns)
            added_floor = sorted((x, 105, z) for x, z in candidate if (x, z) not in fixture_set)
            for x, z in candidate:
                changed[x, 104, z] = word(tile, indoor=True)
                for y in range(105, 110):
                    changed.setdefault((x, y, z), AIR_WORD)
                changed[x, 110, z] = word(tile, indoor=True)
            planned.update(candidate)
            # Actual coordinate masks, independent of material, document real regional silhouettes.
            mask = sorted(candidate.values())
            rooms.append(dict(room_id=room["id"], role=room["role"], center=list(room["center"]),
                fixture_identity=design["role_fixtures"][room["id"]],
                added_floor=[list(p) for p in added_floor], fixtures=fixtures,
                pocket_columns=[[x, z] for x, z in sorted(candidate)],
                local_silhouette=mask,
                landmark=bool(room["id"] == 11 and fixtures),
                native_light_count=int(light_added)))
        normalized = [r["local_silhouette"] for r in rooms]
        receipts.append(dict(region=region, grammar=grammar, identity=design["signature"],
            silhouette_signature=hashlib.sha256(json.dumps(normalized).encode()).hexdigest(),
            rooms=rooms, added_floor_cells=sum(len(r["added_floor"]) for r in rooms),
            fixture_cells=sum(len(r["fixtures"]) for r in rooms)))

    # Outward pockets extend beyond the original camera-flag envelope. Mark
    # only the exact native rays through retained surrounding soil, preserving
    # every protected column and every physical material/height. A real own
    # roof is still required by source_view_clear; flags never replace it.
    flag_only = 0
    for receipt in receipts:
        for room in receipt["rooms"]:
            for x, y, z in room["added_floor"]:
                for side in (0, 1):
                    for dy, dz in _VIEW_RAY:
                        q = x + side, y + dy, z + dz
                        if any(lo<=q[1]<=hi for lo,hi in protected_heights.get((q[0],q[2]),())):
                            continue
                        old = changed.get(q, world.voxel(*q))
                        if old & 255 not in _NONCOLLIDING and old & 0x300 != 0x300:
                            changed[q] = old | 0x300
                            flag_only += 1

    for (x, y, z), value in changed.items():
        only_flags = (value & ~0x300) == (world.voxel(x, y, z) & ~0x300)
        if (x,z) in reserved and (not only_flags or any(lo<=y<=hi for lo,hi in protected_heights.get((x,z),()))):
            raise ValueError("Architecture mutation crossed protected geometry")
        if value & 255 and value & 255 not in LEGAL and not only_flags:
            raise ValueError("Illegal architecture material")
        if y < 104 or y > 110 and not only_flags:
            raise ValueError("Architecture escaped its vertical envelope")
    # Apply only after the complete ledger is known to be safe.
    old_words = {p: world.blocks.get(p) for p in changed}
    try:
        world.blocks.update(changed)
        for expedition, receipt in zip(expeditions, receipts):
            new_floor = {tuple(p) for r in receipt["rooms"] for p in r["added_floor"]}
            floor = set(tuple(p) for p in expedition["walkable_floor"]) | new_floor
            seen = connected_floor(world, expedition["entry_point"], floor)
            if len(seen) != len(floor):
                raise ValueError("Architecture stranded pocket floor: " + expedition["region"])
            for p in new_floor | set(tuple(p) for p in expedition["visibility_probes"]):
                if not source_view_clear(world, p):
                    raise ValueError("Architecture obstructed the normal view: " + str(p))
    except Exception:
        for p, value in old_words.items():
            if value is None:
                world.blocks.pop(p, None)
            else:
                world.blocks[p] = value
        raise

    for expedition, receipt in zip(expeditions, receipts):
        added = {tuple(p) for r in receipt["rooms"] for p in r["added_floor"]}
        world.underground_walk.update(added)
        floor = sorted(set(tuple(p) for p in expedition["walkable_floor"]) | added)
        expedition["walkable_floor"] = floor
        xs, zs = [p[0] for p in floor], [p[2] for p in floor]
        bounds = (min(xs), min(zs), max(xs), max(zs))
        expedition["bounds_xz"] = bounds
        expedition["height_override"]["bounds_xz"] = bounds
        spans = {tuple(p) for p in expedition["carve_column_spans"]}
        spans.update((x, z, 104, 110) for r in receipt["rooms"] for x, z in r["pocket_columns"])
        expedition["carve_column_spans"] = sorted(spans)
        for room, detail in zip(expedition["rooms"], receipt["rooms"]):
            points = detail["pocket_columns"]
            if points:
                a, b, c, d = room["bounds_xz"]
                room["bounds_xz"] = (min(a, min(p[0] for p in points)), min(b, min(p[1] for p in points)),
                                      max(c, max(p[0] for p in points)), max(d, max(p[1] for p in points)))
            room["architecture_identity"] = detail["fixture_identity"]
        all_bounds = [r["bounds_xz"] for r in expedition["rooms"]]
        expedition["room_bounds_xz"] = (min(b[0] for b in all_bounds), min(b[1] for b in all_bounds),
                                       max(b[2] for b in all_bounds), max(b[3] for b in all_bounds))
        expedition["architecture_version"] = VERSION

    report = dict(author="By RetchERezzed", version=VERSION, regions=receipts,
        new_bosses=0, new_rewards=0, new_quests=0, new_main_jumps=0, added_walking_elevation=0,
        original_native_lights_preserved=192,
        additional_native_lights=sum(r["native_light_count"] for e in receipts for r in e["rooms"]),
        protected_columns=len(reserved), changed_voxels=len(changed), cutaway_flag_only_voxels=flag_only,
        mutation_sha256=hashlib.sha256(repr(sorted(changed.items())).encode()).hexdigest(),
        source_geometry_verified=True, native_live_verified=False,
        policy="Original combat cores, underground walk columns, route lanes, anchors and native lights unchanged.")
    world.dungeon_architecture = report
    repair_architecture_width(world)
    return repair_gloamfen_width(world)
