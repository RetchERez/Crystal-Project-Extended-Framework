"""Build native Crystal Project records for the two-tier Hollow Star campaign."""
from __future__ import annotations

import copy
import json
import zipfile
from pathlib import Path

CANON = Path(__file__).resolve().parents[2] / "canon"
QUEST = "THS_CONCORD_BEGUN"
FINALE_OPEN = "THS_TREE_HEART_OPEN"
FINALE_WON = "THS_UNREMEMBERED_DEFEATED"
SEAL_COUNT = "THS_SEALS_RESTORED"
SUPPLY_IDS = (1800, 1801, 1802)
ADVANCED_SUPPLY_IDS = (1803, 1804)
SCROLL_ID = 1810
SUPPLY_TEMPLATES = (18, 47, 2, 0, 1)
REAGENT_ITEMS = dict(zip(SUPPLY_TEMPLATES + (263,), SUPPLY_IDS + ADVANCED_SUPPLY_IDS + (SCROLL_ID,)))
# Keep IDs stable for existing saves. Each entry is a stock Chemist or Ninja ability.
REAGENT_ABILITIES = {
    469: 2320, 236: 2321, 472: 2322, 473: 2323, 238: 2324, 235: 2325,
    239: 2326, 240: 2327, 243: 2328, 141: 2329, 244: 2330, 373: 2331,
    165: 2332, 470: 2333, 412: 2334, 166: 2335, 167: 2336,
    169: 2337, 170: 2338, 168: 2339, 171: 2340, 475: 2341,
}
STARTING_GOLD = 175
OUTER_REINFORCEMENT_THRESHOLD = 4
OUTER_VETERAN_START = 2200
GEAR_TEMPLATES = (0, 2, 3, 73, 97, 98, 99, 105, 5, 8, 51, 44, 25, 24, 31, 18, 17, 19, 38)
GEAR_NAMES = (
    "Sword", "Axe", "Dagger", "Rapier", "Katana", "Spear", "Scythe", "Bow", "Staff", "Wand",
    "Grimoire", "Buckler", "Helm", "Cap", "Hood", "Plate", "Coat", "Robe", "Ring",
)
MAGIC = (
    (1900, "Lanternfire", 5, 3, 4, 0, 35, 115),
    (1901, "Gale Thread", 264, 8, 5, 30, 30, 110),
    (1902, "Concord's Grace", 7, 4, 5, 0, -40, -115),
    (1903, "Starbolt", 6, 13, 7, 60, 49, 145),
    (1904, "Ember Chorus", 46, 3, 11, 100, 42, 118),
    (1905, "Renewing Light", 7, 4, 9, 110, -72, -145),
)
REALM_SIGNATURES = {
    "Thornwake": (282, "Rootlash", 68, "The Canopy Closes", "The roots draw together."),
    "Glasswind": (264, "Gale Edge", 136, "Still-Sky Vortex", "All the air rushes to the center."),
    "Duskwater": (14, "Tide Needle", 92, "Drowned Bell", "The tide answers from below."),
    "Emberfall": (5, "Forge Spark", 46, "Final Temper", "The forge burns white."),
    "Astravale": (6, "Starwake", 272, "Fallen Constellation", "The false stars leave their orbits."),
    "Gloamfen": (319, "Fen Chill", 395, "Hour of Frost", "The lamps fade together."),
    "Sunchasm": (282, "Mirage Needle", 133, "Shattered Oasis", "The sand shakes off its reflection."),
    "Bellsunder": (264, "Bellstroke", 176, "The Last Chord", "Every echo falls into the same note."),
}
# Native ambiance cues chosen from the corresponding cold ridge, forest,
# coastal, settlement, desert, cavern and volcanic environments.
REGION_AMBIENCE = {
    "Thornwake": (2, 4, 28), "Glasswind": (8, 6, 36), "Astravale": (20, 30, 22),
    "Bellsunder": (13, 14, 37), "Sunchasm": (26, 27, 32), "Emberfall": (19, 44, 45),
    "Gloamfen": (12, 16, 43), "Duskwater": (33, 30, 34),
}
SIGNATURE_STATUS = {
    "Thornwake": (47, 0), "Glasswind": (7, 47), "Duskwater": (10, 29),
    "Emberfall": (6, 6), "Astravale": (16, 8), "Gloamfen": (29, 47),
    "Sunchasm": (7, 87), "Bellsunder": (8, 16),
}
# Durable, aggressive and spell-focused guardians share a tier budget. The
# three adjustments trade HP, physical attack and defense within that budget.
BOSS_PROFILES = {
    "Thornwake": ((30, -3, 1), (62, -4, 2)),
    "Glasswind": ((-15, 3, -1), (-60, 6, -2)),
    "Duskwater": ((15, 0, -1), (45, 0, -2)),
    "Emberfall": ((20, 3, 1), (24, 3, 2)),
    "Astravale": ((-20, -2, -1), (-75, -2, -3)),
    "Gloamfen": ((15, -2, 1), (65, -3, 3)),
    "Sunchasm": ((-15, 1, 1), (-30, 3, 1)),
    "Bellsunder": ((-5, 0, -1), (0, 1, -1)),
}
# Inner stock appears after the corresponding first Archdemon is defeated.
SHOP_RACKS = {
    "Thornwake": (2, 6, 7, 13, 16),
    "Astravale": (8, 9, 10, 14, 17, 18),
    "Bellsunder": (3, 5, 11, 12),
    "Sunchasm": (2, 4, 7, 13, 16),
    "Emberfall": (0, 1, 4, 11, 12, 15),
    "Duskwater": (0, 3, 5, 8, 14, 17),
}
# Two different equipment types per region. The cache is available on the
# inner route, while the matching relic is a one-time Archdemon reward.
RELIC_PAIRS = {
    "Thornwake": (16, 7), "Glasswind": (13, 3), "Duskwater": (8, 5),
    "Emberfall": (11, 1), "Astravale": (17, 9), "Gloamfen": (12, 6),
    "Sunchasm": (14, 4), "Bellsunder": (15, 0),
}
FINALE_RELICS = (2, 10, 18)
# Each pair follows the outer and inner guardians in the canonical region.
ARCHDEMON_RELICS = {
    "Thornwake": (("Seed of the First Grove", 0, 18), ("Heartroot Knot", 42, 9)),
    "Glasswind": (("Stillwind Feather", 12, 2), ("Shard of the Quiet Sky", 40, 10)),
    "Duskwater": (("Pearl of Soundings", 48, 6), ("Bell of the Returning Tide", 1, 16)),
    "Emberfall": (("Cold Forge Coal", 40, 6), ("Crownforge Link", 0, 34)),
    "Astravale": (("Lens of the Wanderer", 10, 4), ("Secret Constellation", 10, 8)),
    "Gloamfen": (("Wick of the Last Lantern", 1, 10), ("Stillhour Pendulum", 12, 4)),
    "Sunchasm": (("Springkeeper's Seal", 0, 22), ("Sun in Amber", 40, 8)),
    "Bellsunder": (("Clapper of the Common Bell", 42, 5), ("The Unbroken Note", 48, 10)),
}
RELIC_MARKER = "Hollow Star Archdemon relic"


def outer_veteran_id(region_index):
    return OUTER_VETERAN_START + region_index


def relic_id(region_index, inner=False):
    return 2100 + 2 * region_index + int(inner)


def relic_records(template, story):
    records = []
    sources = [
        (relic_id(index, inner), guardian, *ARCHDEMON_RELICS[name][inner], 8 if inner else 3)
        for index, (name, realm) in enumerate(story["realms"].items())
        for inner, guardian in enumerate((realm["boss"], realm["inner_boss"]))
    ]
    sources.append((2116, story["final_boss"]["name"], "Names Remembered", 0, 48, 15))
    for id_value, guardian, name, tag, value, level in sources:
        records.append(variant(template, id_value, name, Level=level, ScaledOrder=0,
                               IsOneOnly=True, PreventAutoEquip=True, NoAutoCost=True, NoAutoStats=True,
                               Cost=0, StatMods=[{"Tag": tag, "Value1": value, "Value2": 0, "Value3": 0}],
                               Description=f"Relic left by {guardian}. Equip it in a hero's Relic slot.",
                               Comments=RELIC_MARKER))
    return records


def lore():
    return json.loads((CANON / "CAMPAIGN_V29.json").read_text(encoding="utf-8"))


def outer_flag(realm):
    return "THS_BOSS_" + realm["boss"].upper()


def seal_flag(realm_name):
    return "THS_SEAL_" + realm_name.upper()


def read_database(game, name):
    relative = f"Content/Database/{name}.dat"
    if game.is_file():
        with zipfile.ZipFile(game) as archive:
            entry = next((value for value in archive.namelist() if value.replace("\\", "/").endswith(relative)), None)
            if entry is None:
                raise ValueError(f"Game archive does not contain {relative}")
            raw = archive.read(entry)
    else:
        raw = (game / relative).read_bytes()
    if raw[:2] != b"\x0b\x00":
        raise ValueError(f"Unsupported {name}.dat encoding")
    return {record["ID"]: record for record in json.loads(bytes(byte ^ 255 for byte in raw[2:])) if record}


def variant(template, id_value, name, **overrides):
    record = copy.deepcopy(template)
    record.update(ID=id_value, Name=name, SortOrder=id_value, **overrides)
    return record


def gear_id(equipment_type, tier=0):
    return 1820 + tier * 20 + equipment_type


def equipment_records(database):
    result = []
    for kind, template_id in enumerate(GEAR_TEMPLATES):
        source = database[template_id]
        if source["EquipmentType"] != kind:
            raise ValueError(f"Wrong equipment template type for {kind}")
        for tier, prefix in enumerate(("Concord", "Wayfarer", "Starforged", "Heartwood")):
            def stat(tag, value):
                return {"Tag": tag, "Value1": value, "Value2": 0, "Value3": 0}

            if kind <= 10:
                power = (36, 51, 66, 78)[tier] + (6 if kind in (1, 5, 6, 7) else 0)
                mods = [stat(40, power if kind < 8 else power - 7)]
                if kind in (8, 9, 10):
                    mods.append(stat(10, (5, 8, 11, 14)[tier]))
            elif kind == 18:
                mods = [stat(1, (8, 12, 16, 22)[tier])]
            else:
                defense, magic_defense = {
                    11: (12, 4), 12: (18, 9), 13: (13, 13), 14: (9, 18),
                    15: (24, 9), 16: (17, 16), 17: (9, 24),
                }[kind]
                increment = (0, 7, 13, 17)[tier]
                defense, magic_defense = defense + increment, magic_defense + increment
                mods = [stat(42, defense), stat(48, magic_defense)]
            low_price = 20 if kind <= 10 else 16 if kind >= 15 else 12
            mid_price = 52 if kind <= 10 else 44 if kind >= 15 else 35
            high_price = 96 if kind <= 10 else 76 if kind >= 15 else 62
            result.append(variant(source, gear_id(kind, tier), f"{prefix} {GEAR_NAMES[kind]}",
                                  Level=(1, 4, 7, 11)[tier], ScaledOrder=0, NoAutoCost=True, NoAutoStats=True,
                                  Cost=(low_price, mid_price, high_price, 150)[tier],
                                  PreventAutoEquip=False, StatMods=mods, Comments="Hollow Star campaign equipment."))
    return result


def ability_records(database):
    spells = [
        variant(database[template], id_value, name, JP=jp, MPCost=mp,
                BasePower=power, ScalingPower=scaling, Comments="Hollow Star campaign magic.")
        for id_value, name, template, _, mp, jp, power, scaling in MAGIC
    ]
    for source_id, id_value in REAGENT_ABILITIES.items():
        technique = copy.deepcopy(database[source_id])
        technique.update(ID=id_value, Comments="Hollow Star campaign reagent technique.")
        for mod in technique["AbilityMods"]:
            if mod["Tag"] == 123:  # Native ConsumeItem
                mod["Value1"] = REAGENT_ITEMS[mod["Value1"]]
        spells.append(technique)
    return spells


def add_spells(jobs):
    by_id = {job["ID"]: job for job in jobs}
    for id_value, _, _, job_id, _, _, _, _ in MAGIC:
        job = by_id[job_id]
        job["AbilityIDs"].append(id_value)
        node = next(node for column in job["LearnTree"] for node in column
                    if node["NodeType"] == 0 and not any(node[key] for key in ("PrereqLeft", "PrereqMiddle", "PrereqRight")))
        node.update(NodeType=2, DataID=id_value)
    for job in jobs:
        job["AbilityIDs"] = [REAGENT_ABILITIES.get(id_value, id_value) for id_value in job["AbilityIDs"]]
        for column in job["LearnTree"]:
            for node in column:
                if node["NodeType"] == 2 and node["DataID"] in REAGENT_ABILITIES:
                    node["DataID"] = REAGENT_ABILITIES[node["DataID"]]


def ai_action(ability, weight=100, dialogue=None):
    return {"AbilityID": ability, "Priority": 0, "Weight": weight, "Conds": [],
            "HasDialogue": dialogue is not None, "Dialogue": dialogue, "TargetTypeOverride": None,
            "AllyMonsterIDFilter": None, "ApplyMonsterIDFilterToConds": False,
            "ApplyMonsterIDFilterToTargets": False}


def condition(variable, operation, threshold):
    return {"CondGroup": 0, "SubConds": None, "CondVar": variable, "CondEval": operation,
            "Not": False, "Value": threshold, "Data1": 0}


def signature_spell(database, template, id_value, name, inner, status):
    source = database[template]
    lingering_damage = status in (0, 6)
    effect = {"StatusID": status, "Chance": (42 if lingering_damage else 55) if inner else 25,
              "Count": 2 if inner and not lingering_damage else 1}
    # Stock player skills can require AP, a cooldown or a weapon. These
    # guardian attacks instead spend MP and advertise a cast on the timeline.
    cast_time = min(30, max(15, source["CTCost"])) if inner else min(20, max(8, source["CTCost"]))
    return variant(database[template], id_value, name, JP=0, MPCost=9 if inner else 5,
                   APCost=0, HPCost=0, CDCost=0, CTCost=cast_time,
                   EnabledWeaponTypes=[], EnabledUnarmed=False,
                   BasePower=42 if inner else 24, ScalingPower=116 if inner else 85,
                   TargetStatuses=[effect], UserStatuses=[], AbilityMods=[],
                   Comments="Original Archdemon signature.")


def monster_record(template, id_value, name, rank, ability, title=None, warning=None,
                   profile=(0, 0, 0), routine=None):
    level, hp, atk, defense, exp, jp, money = (
        (2, 52, 25, 14, 60, 9, 9),
        (5, 396, 42, 24, 345, 32, 110),
        (7, 133, 42, 28, 132, 19, 18),
        (10, 772, 61, 43, 705, 65, 175),
        (15, 2670, 95, 61, 1300, 105, 320),
    )[rank]
    hp += profile[0]
    atk += profile[1]
    defense += profile[2]
    base_actions = [ai_action(0)]
    if routine is not None:
        base_actions.append(ai_action(routine, 30))
    if ability is not None:
        special = ai_action(ability, 35 if rank in (0, 1, 2) else 70)
        base_actions.append(special)
        if rank in (3, 4):
            special.update(Priority=1, HasDialogue=True, Dialogue=warning,
                           Conds=[condition(10, 1, 55), condition(60, 2, 0)])
    return variant(template, id_value, name, Comments="Hollow Star original encounter.", Flavor=title,
                   Description=title or "", LocationBiomeID=1, IsPvp=False,
                   Level=level, IsBoss=rank in (1, 3, 4), NoAuto=True,
                   HP=hp, MP=25 + rank * 18, Exp=exp, JP=jp, Money=money, AvgPop=1, Category=0,
                   Str=14 + 4 * rank, Vit=13 + 3 * rank, Dex=14 + 3 * rank, Agi=13 + rank * 3,
                   Mnd=14 + rank * 3, Spi=13 + 3 * rank, Spd=13 + 2 * rank, Lck=10 + 2 * rank,
                   PAtk=atk, PPen=0, PDef=defense, MDef=defense, MPen=0, PCritChance=0, PCritDmg=0,
                   PAccRating=16, PEvaRating=0, PVariance=6, ItemDrops=[], ItemSteals=[], StatMods=[],
                   Actions=base_actions)


def troop(id_value, name, member_ids):
    offsets = ((0.5, -1.0), (-1.5, 1.5), (2.5, 2.0))
    return {"ID": id_value, "Name": name, "SortOrder": id_value, "ScaledOrder": 0,
            "Members": [{"MonsterID": id_value, "PosX": x, "PosY": 0.0, "PosZ": z, "BeginBattleDead": False}
                        for id_value, (x, z) in zip(member_ids, offsets)]}


def chart_id(biome_id):
    return 2000 + biome_id


def local_map_records(world, biome_table, item_table):
    overworld = copy.deepcopy(biome_table[1])
    overworld["Name"] = "Hollow Star"
    biomes = [overworld]
    maps = []
    template = next(item for item in item_table.values() if item["MapForBiomeID"] not in (None, 0))

    def ambiance(native_id):
        result = copy.deepcopy(overworld)
        source = biome_table[native_id]
        for field in ("MusicCue", "BattleMusicCue", "BossMusicCue", "WorldR", "WorldG", "WorldB",
                      "FogR", "FogG", "FogB", "WeatherType"):
            if source[field] is not None:
                result[field] = source[field]
        return result

    from travel_overworld import TRAVEL_BIOME
    travel = ambiance(37)
    travel.update(ID=TRAVEL_BIOME, Name="Overworld", BaseID=1, MapLayer=0)
    biomes.append(travel)
    for realm_name, id_value in world.realm_biome_ids.items():
        if id_value not in biome_table:
            raise ValueError(f"Exterior biome slot {id_value} is not occupied in the original database")
        region = ambiance(REGION_AMBIENCE[realm_name][0])
        region.update(ID=id_value, Name=realm_name, BaseID=1, MapLayer=1)
        biomes.append(region)
    for key, id_value in world.local_map_ids.items():
        if id_value not in biome_table:
            raise ValueError(f"Local map biome slot {id_value} is not occupied in the original database")
        name, *_ = world.local_maps[key]
        layer = 5 if key == "heart_below" or key.startswith("inner_") else 4 if key.startswith("dungeon_") else 1
        if key == "headquarters":
            local = ambiance(22)
        elif key == "starting_town":
            local = ambiance(13)
        elif key == "heart_below":
            local = ambiance(57)
            local.update(WorldR=7, WorldG=6, WorldB=9, FogR=6, FogG=5, FogB=8)
        else:
            realm = next(realm for realm in world.realm_biome_ids if key.endswith(f"_{realm.lower()}"))
            local = ambiance(REGION_AMBIENCE[realm][2 if layer == 5 else 1 if layer == 4 else 0])
        local.update(ID=id_value, Name=name, BaseID=0, MapLayer=layer, IsMapOnly=False, IsMapAlt=False,
                     MapCenterXOverride=None, MapCenterYOverride=None)
        biomes.append(local)
        maps.append(variant(template, chart_id(id_value), f"{name} Chart", MapForBiomeID=id_value,
                            LocationBiomeID=id_value, Cost=0, IsSellable=False, Comments="Hollow Star local chart."))
    from campaign_audio import apply_routes
    apply_routes(world, biomes)
    return biomes, maps


def create_campaign(game, world):
    story = lore()
    monsters = read_database(game, "monster")
    equipment = read_database(game, "equipment")
    abilities = read_database(game, "ability")
    items = read_database(game, "item")
    spark = read_database(game, "spark")[7]
    biomes, charts = local_map_records(world, read_database(game, "biome"), items)
    data = {
        "Monsters": [], "Troops": [],
        "Equipment": equipment_records(equipment) + relic_records(equipment[GEAR_TEMPLATES[-1]], story),
        "Abilities": ability_records(abilities),
        "Items": [
            variant(items[base], id_value, name, Cost=cost, MaxCapacity=capacity,
                    Comments="Hollow Star campaign supplies.")
            for base, id_value, name, cost, capacity in zip(
                SUPPLY_TEMPLATES, SUPPLY_IDS + ADVANCED_SUPPLY_IDS,
                ("Field Tonic", "Aether Drop", "Revival Salts", "Deepbrew Tonic", "Aether Flask"),
                (7, 14, 18, 42, 46), (12, 10, 8, 7, 6))
        ] + [variant(items[263], SCROLL_ID, "Concord Scroll", Cost=10, MaxCapacity=12,
                     Description="Used by Ninja techniques in battle.",
                     Comments="Hollow Star campaign supplies.")] + charts,
        "Sparks": [
            variant(spark, 1800, "Dungeon patrol", WanderRadius=0.75, AlertDist=3.0, AggroDist=2.5,
                    HazardImmune=True),
            variant(spark, 1801, "Roadside wildlife", WanderRadius=1.0, AlertDist=3.0, AggroDist=2.0,
                    JumpHeight=0, HazardImmune=True),
        ],
        "Biomes": biomes,
    }
    for index, (realm_name, realm) in enumerate(story["realms"].items()):
        first = 1900 + 10 * index
        outer_template, outer_spell, inner_template, inner_spell, warning = REALM_SIGNATURES[realm_name]
        outer_ability, inner_ability = 1950 + index * 2, 1951 + index * 2
        outer_status, inner_status = SIGNATURE_STATUS[realm_name]
        data["Abilities"].extend((
            signature_spell(abilities, outer_template, outer_ability, outer_spell, inner=False, status=outer_status),
            signature_spell(abilities, inner_template, inner_ability, inner_spell, inner=True, status=inner_status),
        ))
        enemies = realm["enemies"]
        for offset, rank in enumerate((0, 2)):
            source = monsters[enemies[offset]["texture_source_id"]]
            data["Monsters"].append(monster_record(source, first + offset, enemies[offset]["name"],
                                                   rank, (None, (5, 6, 264)[index % 3])[offset]))
        for offset, rank, name_key, title_key, source_key, spell in (
            (2, 1, "boss", "title", "boss_texture_source_id", outer_ability),
            (3, 3, "inner_boss", "inner_title", "inner_texture_source_id", inner_ability),
        ):
            data["Monsters"].append(monster_record(
                monsters[realm[source_key]], first + offset, realm[name_key], rank, spell,
                realm[title_key], warning, profile=BOSS_PROFILES[realm_name][offset - 2],
                routine=outer_ability if rank == 3 else None,
            ))
        # After four outer victories the same guardian fields a stronger
        # defense. The appearance, moves, reward and victory flag stay shared.
        veteran = copy.deepcopy(data["Monsters"][-2])
        veteran_id = outer_veteran_id(index)
        veteran.update(ID=veteran_id, SortOrder=veteran_id, Level=8,
                       HP=950 + 2 * BOSS_PROFILES[realm_name][0][0], Spd=20)
        data["Monsters"].append(veteran)
        data["Troops"].extend((
            troop(veteran_id, realm["boss"], (veteran_id,)),
            troop(first, f"{realm_name} sentry", (first,)),
            troop(first + 1, f"{realm_name} inner patrol", (first + 1, first)),
            troop(first + 2, realm["boss"], (first + 2,)),
            troop(first + 3, realm["inner_boss"], (first + 3,)),
        ))
    final = story["final_boss"]
    buried_names = signature_spell(abilities, 272, 1988, "The Buried Names", inner=True, status=8)
    buried_names.update(BasePower=66, ScalingPower=138, MPCost=20, CTCost=28)
    buried_names["TargetStatuses"][0].update(Chance=40, Count=1)
    last_silence = signature_spell(abilities, 272, 1989, "The Last Silence", inner=True, status=47)
    last_silence.update(BasePower=52, ScalingPower=120, MPCost=22, CTCost=36)
    last_silence["TargetStatuses"][0].update(Chance=35, Count=2)
    iron_roots = signature_spell(abilities, 282, 1986, "Iron Roots", inner=False, status=16)
    iron_roots.update(BasePower=49, ScalingPower=110, MPCost=8, CTCost=24)
    iron_roots["TargetStatuses"][0].update(Chance=45, Count=1)
    shackling_echo = signature_spell(abilities, 264, 1987, "Shackling Echo", inner=False, status=47)
    shackling_echo.update(BasePower=35, ScalingPower=110, MPCost=7, CTCost=20)
    shackling_echo["TargetStatuses"][0].update(Chance=45, Count=1)
    data["Abilities"].extend((iron_roots, shackling_echo, buried_names, last_silence))

    def phase(ability, hp, priority, warning, after=None):
        action = ai_action(ability, dialogue=warning)
        action.update(Priority=priority, Conds=[condition(10, 1, hp), condition(60, 2, 0)])
        if after is not None:
            prerequisite = condition(66, 3, 1)
            prerequisite["Data1"] = after
            action["Conds"].append(prerequisite)
        return action

    sovereign = monster_record(monsters[241], 1990, final["name"], 4, None, final["title"])
    sovereign.update(Level=17, HP=3420, MP=110, PAtk=91, Spd=22,
                     Actions=[ai_action(0), ai_action(1903, 28),
                              phase(1988, 67, 1, "Vardrek draws the buried names into its crown."),
                              phase(1989, 32, 2, "The crown breaks. Even your heartbeat begins to fade.", after=1988)])
    keeper = monster_record(monsters[188], 1991, "Rootworn Keeper", 2, None)
    keeper.update(Level=15, HP=1320, PAtk=63, PDef=38, MDef=36, Spd=19,
                  Exp=180, JP=24, Money=40,
                  Actions=[ai_action(0), phase(1986, 65, 1, "Iron roots coil beneath the Keeper's target.")])
    eater = monster_record(monsters[241], 1992, "Name-Eater", 2, None)
    eater.update(Level=13, HP=675, PAtk=46, Mnd=24, PDef=38, MDef=33, Spd=22,
                 Exp=180, JP=24, Money=30,
                 Actions=[ai_action(0), ai_action(1903, 65)])
    memory = monster_record(monsters[174], 1993, "Hollow Memory", 2, None)
    memory.update(Level=13, HP=760, PAtk=56, PDef=36, MDef=42, Spd=19,
                  Exp=180, JP=24, Money=30,
                  Actions=[ai_action(0), ai_action(1987, 75)])
    data["Monsters"].extend((sovereign, keeper, eater, memory))
    data["Troops"].extend((
        troop(1990, final["name"], (1990,)),
        troop(1991, "Rootworn Keeper", (1991,)),
        troop(1992, "Name-Eater", (1992,)),
        troop(1993, "Hollow Memory", (1993,)),
    ))
    from travel_encounters import create_travel_troops
    create_travel_troops(data, monsters, story)
    return story, data
