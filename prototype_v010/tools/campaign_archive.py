"""Locally derived, post-campaign Crystal Project archive trials."""
from __future__ import annotations

from collections import Counter, defaultdict
from copy import deepcopy
from dataclasses import dataclass
from itertools import islice

from campaign_data import FINALE_WON, read_database, troop
from entity_authoring import action, ask, branch, cond_flag, cond_number, entity, say
from terrain_art import SEA
from world_preview import FLOOR, HEADQUARTERS, coord, neighbors


MONSTER_BASE = 4000
ABILITY_BASE = 3800
TROOP_BASE = 2600
NPC_BASE = 104000
EXHIBITS = {
    0: "Blank development actor with no render asset.",
    16: "Development bat with no stock formation.",
    **{i: "Internal stat-calibration specimen." for i in (*range(80, 86), *range(202, 207), *range(280, 283))},
}
TRANSFORM_MOD = 133
# These condition types store a native AbilityID in Data1. Status, difficulty,
# and numeric values share the same field under other condition types.
ABILITY_CONDITIONS = frozenset((46, 62, 63, 66, 99))
BANDS = (("Introductory", 14), ("Standard", 17), ("Expert", 20))
SECTIONS = ("Wild encounters", "Named bosses", "Rival parties")

# Relate stock habitat IDs to original Hollow Star destinations. Lookup is
# intentional and stable even when two stock zones have equivalent names.
HABITATS = {
    "Thornwake": (1, 2, 13, 15, 18, 22, 39, 52, 53, 54, 55, 178),
    "Glasswind": (6, 8, 19, 25, 36, 63, 71, 77, 79, 132),
    "Astravale": (5, 24, 56, 59, 154),
    "Bellsunder": (7, 14, 20, 32, 37, 38, 57, 58, 102),
    "Sunchasm": (26, 33, 121),
    "Emberfall": (10, 17, 44, 43),
    "Gloamfen": (4, 12, 16, 42, 49, 143),
    "Duskwater": (3, 28, 30, 34, 35),
}
HABITAT_REALM = {biome: realm for realm, biomes in HABITATS.items() for biome in biomes}
EXCEPTIONS = {
    91: "Glasswind", 92: "Sunchasm", 93: "Bellsunder", 94: "Duskwater", 95: "Duskwater",
    96: "Bellsunder", 97: "Glasswind", 98: "Gloamfen", 99: "Thornwake", 102: "Emberfall",
    150: "Astravale", 183: "Thornwake", 196: "Bellsunder", 266: "Duskwater",
}
KEEPER_OUTFITS = {
    "Thornwake": "Npc_FarmerMaleA", "Glasswind": "Npc_ShrineMan", "Astravale": "Npc_Mage",
    "Bellsunder": "Npc_OldWomanA", "Sunchasm": "Npc_MerchantArtisan", "Emberfall": "Npc_Blacksmith",
    "Gloamfen": "Npc_OldManA", "Duskwater": "Npc_SailorCaptain",
}
KEEPERS_ORDER = tuple(KEEPER_OUTFITS)


@dataclass(frozen=True)
class ArchiveTrial:
    troop_id: int
    stock_formation: int | None
    source_ids: tuple[int, ...]
    name: str
    realm: str
    section: str
    level: int


@dataclass
class Archive:
    monsters: list[dict]
    troops: list[dict]
    abilities: list[dict]
    trials: list[ArchiveTrial]
    exhibits: dict[int, tuple[str, str]]

    @property
    def covered_ids(self):
        return {source_id for trial in self.trials for source_id in trial.source_ids}

    def coverage(self):
        """One provenance row for each named source record, including exhibits."""
        entries = defaultdict(list)
        for trial in self.trials:
            for source_id in set(trial.source_ids):
                entries[source_id].append(trial)
        rows = [{"Source ID": row["ID"] - MONSTER_BASE, "Name": row["Name"], "Archive ID": row["ID"],
                 "Boss": row["IsBoss"], "Rival": row["IsPvp"], "Role": "Trial", "Reason": "",
                 "Trial IDs": [trial.troop_id for trial in entries[row["ID"] - MONSTER_BASE]],
                 "Stock formation IDs": sorted({trial.stock_formation for trial in entries[row["ID"] - MONSTER_BASE]
                                                 if trial.stock_formation is not None})}
                for row in self.monsters]
        rows.extend({"Source ID": source_id, "Name": name, "Archive ID": None,
                     "Boss": False, "Rival": False, "Role": "Exhibit", "Reason": reason,
                     "Trial IDs": [], "Stock formation IDs": []}
                    for source_id, (name, reason) in self.exhibits.items())
        return sorted(rows, key=lambda row: row["Source ID"])


def habitat(row):
    return EXCEPTIONS.get(row["ID"], HABITAT_REALM.get(row["LocationBiomeID"], "Astravale"))


def scaled_level(source):
    return min(20, 12 + source["Level"] // 8)


def bounded(value, lo, hi):
    return min(hi, max(lo, round(value)))


def archive_abilities(abilities, monsters):
    """Remap transformations and compress outlier fixed damage on archive copies."""
    used = {step["AbilityID"] for row in monsters.values() for step in row["Actions"]}
    used.update(mod["Value2"] for row in monsters.values() for mod in row["StatMods"] if mod["Tag"] == 403)
    variants = {}
    for source_id in sorted(used):
        source = abilities[source_id]
        transforms = [mod for mod in source["AbilityMods"] if mod["Tag"] == TRANSFORM_MOD]
        power = source["BasePower"]
        strong = (source["IsPAbil"] or source["IsMAbil"]) and abs(power) > 115
        if not transforms and not strong:
            continue
        converted = deepcopy(source)
        converted.update(ID=ABILITY_BASE + source_id, SortOrder=ABILITY_BASE + source_id,
                         Comments=f"Hollow Star archive: locally derived ability {source_id}.",
                         IsSightLearned=False, Flavor=None, Description="")
        if strong:
            # Diminishing returns above the campaign's high-end spell power.
            magnitude = min(160, round(115 + (abs(power) - 115) ** 0.65))
            converted["BasePower"] = magnitude if power > 0 else -magnitude
        for mod in converted["AbilityMods"]:
            if mod["Tag"] == TRANSFORM_MOD:
                if mod["Value1"] not in monsters:
                    raise ValueError(f"Archive ability {source_id} transforms into a noncombat record")
                mod["Value1"] += MONSTER_BASE
        variants[source_id] = converted
    return variants


def remap_ability_conditions(conditions, skill_ids):
    for condition in conditions or ():
        if condition["CondVar"] in ABILITY_CONDITIONS and condition["Data1"] in skill_ids:
            condition["Data1"] = skill_ids[condition["Data1"]]
        if condition["SubConds"]:
            remap_ability_conditions(condition["SubConds"], skill_ids)


def archive_monster(source, combat, skill_ids):
    level = scaled_level(source)
    origin_level = source["Level"]
    result = deepcopy(source)
    boss = source["IsBoss"]
    rival = source["IsPvp"]
    # Compress campaign-external level 1–70 totals while retaining the unusual
    # high/low stat ratios and the 1-HP evasion encounter.
    hp_max = 780 if rival else 3000 if boss else 665
    hp_base = 340 if rival else 1300 if boss else 230
    hp = bounded(hp_base * (source["HP"] / ((origin_level + 10) ** 1.68)) ** 0.42,
                 170 if rival else 340 if boss else 95, hp_max)
    result.update(ID=MONSTER_BASE + source["ID"], SortOrder=MONSTER_BASE + source["ID"],
                  Level=level, HP=1 if source["HP"] == 1 else hp,
                  MP=bounded(30 + source["MP"] ** 0.7, 30, 190), NoAuto=True,
                  Exp=0, JP=0, Money=0, ItemDrops=[], ItemSteals=[], LocationBiomeID=None,
                  Comments=f'Hollow Star archive: locally derived monster {source["ID"]}.',
                  Flavor=None, Description="")
    standard = max(24, origin_level * 3.5)
    for key in ("Str", "Vit", "Dex", "Agi", "Mnd", "Spi", "Spd", "Lck"):
        if source[key]:
            budget = level + (12 if key == "Spd" else 25)
            result[key] = bounded(budget * (source[key] / standard) ** 0.63, 3, 72 if key != "Spd" else 47)
    result["PAtk"] = bounded((level + 39) * (source["PAtk"] / standard) ** 0.55, 14, 102)
    for key in ("PDef", "MDef"):
        result[key] = bounded((level + 23) * (source[key] / standard) ** 0.48, 0, 73)
    for key in ("PPen", "MPen", "PCritChance", "PCritDmg", "PAccRating", "PEvaRating", "PVariance"):
        result[key] = bounded(source[key] * 0.5, -20, 40)
    for decision in result["Actions"]:
        ability = decision["AbilityID"]
        if ability in skill_ids:
            decision["AbilityID"] = skill_ids[ability]
        ally = decision["AllyMonsterIDFilter"]
        if ally in combat:
            decision["AllyMonsterIDFilter"] = MONSTER_BASE + ally
        remap_ability_conditions(decision["Conds"], skill_ids)
    for mod in result["StatMods"]:
        if mod["Tag"] == 403 and mod["Value2"] in skill_ids:
            mod["Value2"] = skill_ids[mod["Value2"]]
    return result


def split_formations(troops, combat):
    """Cover the roster with minimal stock formations, retaining exact allies."""
    formations = [row for row in troops.values() if row["Members"] and
                  all(member["MonsterID"] in combat for member in row["Members"]) and
                  any(not member["BeginBattleDead"] for member in row["Members"])]
    rows = [(row, {member["MonsterID"] for member in row["Members"]}) for row in formations]
    unseen = set(combat)
    covered_in_stock = set().union(*(members for _, members in rows))
    in_stock = unseen & covered_in_stock
    while in_stock:
        def score(item):
            row, members = item
            novel = members & in_stock
            boss = len([member for member in novel if combat[member]["IsBoss"]])
            repeated = len(row["Members"]) - len(members)
            return boss, len(novel), -len(members - novel), -repeated, -row["SortOrder"], -row["ID"]

        source, members = max(rows, key=score)
        yield source
        in_stock -= members
        unseen -= members
    # Standalone starts also expose the two active forms normally reached only
    # through a stock transformation. Their base forms retain the native move.
    for source_id in sorted(unseen):
        yield troop(-1, combat[source_id]["Name"], (source_id,))


def trial_label(source, members):
    stock = source["Name"]
    if len(members) == 1:
        return members[0]["Name"]
    distinct = list(dict.fromkeys(row["Name"] for row in members))
    if len(distinct) == 1:
        return f"{distinct[0]} x{len(members)}"
    summary = " / ".join(distinct[:2])
    if len(distinct) > 2:
        summary = f"{summary} +{len(distinct) - 2}"
    if stock.endswith(" True"):
        summary = f"{summary} (True)"
    return summary


def build_archive(game):
    sources = read_database(game, "monster")
    inputs = read_database(game, "troop")
    abilities = read_database(game, "ability")
    if not EXHIBITS.keys() <= sources.keys():
        raise ValueError("The stock archive records do not match the supported game database")
    for base, source in ((MONSTER_BASE, sources), (TROOP_BASE, inputs), (ABILITY_BASE, abilities)):
        if max(source) >= base:
            raise ValueError(f"Archive ID range would conflict with stock entries at {base}")
    exhibits = {i: (sources[i]["Name"], reason) for i, reason in EXHIBITS.items()}
    combat = {i: source for i, source in sources.items() if i not in exhibits}
    abilities = archive_abilities(abilities, combat)
    skill_ids = {i: row["ID"] for i, row in abilities.items()}
    monsters = [archive_monster(combat[i], combat, skill_ids) for i in sorted(combat)]
    troops = []
    trials = []
    for index, source in enumerate(split_formations(inputs, combat)):
        troop_id = TROOP_BASE + index
        stock_ids = tuple(member["MonsterID"] for member in source["Members"])
        members = [combat[i] for i in stock_ids]
        bosses = [row for row in members if row["IsBoss"]]
        rival = any(row["IsPvp"] for row in members)
        section = SECTIONS[2] if rival else SECTIONS[1] if bosses else SECTIONS[0]
        strongest = max(bosses or members, key=lambda row: row["Level"])
        realm = habitat(strongest)
        level = max(scaled_level(member) for member in members)
        label = trial_label(source, members)
        rows = deepcopy(source["Members"])
        for member in rows:
            member["MonsterID"] += MONSTER_BASE
        troops.append({"ID": troop_id, "Name": f"Archive: {label}", "SortOrder": troop_id,
                       "ScaledOrder": 0, "Members": rows})
        trials.append(ArchiveTrial(troop_id, source["ID"] if source["ID"] >= 0 else None,
                                   stock_ids, label, realm, section, level))
    result = Archive(monsters, troops, list(abilities.values()), trials, exhibits)
    if result.covered_ids != combat.keys():
        raise ValueError(f"Archive troop coverage misses stock monsters: {sorted(combat.keys() - result.covered_ids)}")
    return result


def menu(prompt, options, answer):
    choices = [(name, index) for index, (name, _) in enumerate(options, 1)]
    selection = []
    # A successful option can open a second menu without triggering sibling
    # branches after a nested answer replaces the local value.
    for index, (_, steps) in reversed(list(enumerate(options, 1))):
        selection = [branch(cond_number(answer, index), steps, selection)]
    return [ask(prompt, [*choices, ("Leave", 0)], answer), *selection]


def groups(iterable, limit=8):
    items = iter(iterable)
    while group := tuple(islice(items, limit)):
        yield group


def launch(trial):
    fight = action(27, {"TroopID": trial.troop_id, "IsTraining": True, "IncludeMembersVarKey": None,
                        "BiomeID": None, "ForceIsIndoor": None, "NoLoot": True})
    return menu(f"Begin {trial.name}? Suggested level {trial.level}.",
                [("Start practice", [fight])], "THS_ArchiveConfirm")


def list_trials(trials, section):
    labels = Counter((trial.name, trial.level) for trial in trials)
    bands = []
    remainder = trials
    for label, limit in BANDS:
        band = [trial for trial in remainder if trial.level <= limit]
        remainder = [trial for trial in remainder if trial.level > limit]
        options = []
        for trial in band:
            name = f"Lv {trial.level} | {trial.name}"
            if labels[trial.name, trial.level] > 1:
                name = f"{name} #{trial.troop_id - TROOP_BASE + 1}"
            options.append((name, launch(trial)))
        pages = [menu(f"{section}: {label.lower()} trials", block, "THS_ArchiveTrial") for block in groups(options)]
        if len(pages) > 1:
            pages = [menu(f"{label} trials", [(f"Page {i}", steps) for i, steps in enumerate(pages, 1)], "THS_ArchivePage")]
        if pages:
            bands.append((f"{label} ({len(options)})", pages[0]))
    return menu("Choose a suggested level range.", bands, "THS_ArchiveBand")


def keeper_steps(archive, realm):
    trials = sorted((trial for trial in archive.trials if trial.realm == realm),
                    key=lambda trial: (trial.level, trial.name, trial.troop_id))
    return [say("The Archive preserves stock encounters as practice. These trials award no gold, experience, job points, or items."),
            *menu(f"{realm} Battle Archive", [
                (section, list_trials([t for t in trials if t.section == section], section))
                for section in SECTIONS if any(t.section == section for t in trials)
            ], "THS_ArchiveSection")]


def archive_events(archive, world, occupied):
    """Place one opt-in keeper in each settlement and an index in Gaia's Spear."""
    records = []
    occupied.update(site["point"] for site in world.sites)
    hubs = {realm: next(site["name"] for site in world.sites if site["point"] == world.realm_centers[realm])
            for realm in KEEPERS_ORDER}
    index_steps = menu("Which shelf?", [
        ("Where to practice", [say(f"{realm}: ask the Archive Keeper at {hubs[realm]}.") for realm in KEEPERS_ORDER]),
        ("About the trials", [say("The easiest trials are marked level 12. Start with wild encounters, then try the bosses and rival parties."),
                              say("Bring a healer and stock supplies with Nan before you leave. If you need to recover, use a settlement inn."),
                              say("The later trials preserve the stock opponents' special moves and can still be difficult. All practice is optional.")]),
        ("Development exhibits", [say(f"{name} (#{i}). {reason}") for i, (name, reason) in archive.exhibits.items()]),
    ], "THS_ArchiveIndex")
    specs = [("Index", HEADQUARTERS, "Archive Registrar", "Npc_OldManA", index_steps)]
    specs.extend((realm, world.realm_centers[realm], f"{realm} Archive Keeper", KEEPER_OUTFITS[realm],
                  keeper_steps(archive, realm)) for realm in KEEPERS_ORDER)

    def available(point):
        x, z = point
        return (point in world.surface and world.surface[point][1] != SEA and point not in world.props
                and all(world.voxel(x, y, z) & 255 == 0 for y in range(FLOOR + 1, FLOOR + 4)))

    for index, (key, (x, z), name, outfit, steps) in enumerate(specs):
        choices = [(x + dx, z + dz) for dx in range(-5, 6) for dz in range(-5, 6) if 3 <= abs(dx) + abs(dz) <= 7]
        choices.sort(key=lambda point: (point in world.routes, (point[0] - x) ** 2 + (point[1] - z) ** 2, point))
        point = next((point for point in choices if point not in occupied and available(point)
                      and any(p not in occupied and available(p) for p in neighbors(point))), None)
        if point is None:
            raise ValueError(f"No reachable position for {name}")
        occupied.add(point)
        script = [action(0), branch(cond_flag(FINALE_WON), steps,
                                   [say("The Battle Archive opens after the Hollow Crown falls. Ask Nan at Gaia's Spear about your next road.")]), action(2)]
        row = entity(NPC_BASE + index, tuple(coord(point).values()), f"THS_Archive_{key}", name, script,
                     f"Actor/{outfit}", world.biome_at(*point))
        row["Comments"] = "Optional post-campaign Archive trial."
        records.append(row)
    return records
