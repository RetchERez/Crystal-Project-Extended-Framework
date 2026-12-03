"""Native dialogue, travel, encounters, and quest events for the overworld."""
from campaign_data import (
    ADVANCED_SUPPLY_IDS, CANON, FINALE_OPEN, FINALE_RELICS, FINALE_WON, QUEST, RELIC_PAIRS, SCROLL_ID,
    OUTER_REINFORCEMENT_THRESHOLD, SEAL_COUNT, SHOP_RACKS, STARTING_GOLD, SUPPLY_IDS,
    chart_id, gear_id, outer_flag, outer_veteran_id, relic_id, seal_flag,
)
from entity_authoring import (
    action, ask, branch, cond_default, cond_flag, cond_global_number, cond_number,
    entity, flag, global_number, number, say, teleport_from,
)
from travel_overworld import SKY_UNLOCKED
from world_preview import FINALE_MAP_KEY, FINALE_NAME, HEADQUARTERS_NAME, HALL, coord
import json

ANSWER = "THS_Response"
NAN_SAYING = "THS_NansSaying"
NAN_MENU = "THS_NanConcordChoice"
CONCORD_STOCK = "THS_CONCORD_STOCK_UNLOCKED"
CROWN_PASSAGE = "THS_CROWN_PASSAGE_CLEARED"
OUTER_WINS = "THS_OUTER_GUARDIANS_DEFEATED"
REINFORCED_OUTER = "THS_OUTER_GUARDIANS_REINFORCED"
PREVIOUS_VICTORY = {"ConditionType": 22, "Data": None, "IsNegation": False}
INNER_ADVICE = {
    "Thornwake": "The inner guardian poisons the party. Bring healing that can keep up with steady damage.",
    "Glasswind": "Wind from the inner guardian slows you down. Leave a turn free to heal before tackling a long cast.",
    "Duskwater": "The inner guardian chills the party. Rest at the quay and bring a spare Aether Flask.",
    "Emberfall": "The Crownforge burns anyone caught by its spells. Pack a Deepbrew before you head inside.",
    "Astravale": "The inner guardian can silence spellcasters. Give someone a weapon and carry enough tonics to cover your healer.",
    "Gloamfen": "The inner guardian slows the party. Use the return keeper and rest at Stillhour if you run low on supplies.",
    "Sunchasm": "The mirage can leave a fighter dazed. Bring a second strong attacker or a caster.",
    "Bellsunder": "The final chord weakens attacks. Keep a second damage dealer ready and watch the cast on the timeline.",
}
def choose(prompt, choices):
    return ask(prompt, choices, ANSWER)


def chosen(value, steps):
    return branch(cond_number(ANSWER, value), steps)


def message_steps(lines):
    return [say(line) for line in lines]


def npc(id_value, point, key, name, steps, outfit):
    return entity(id_value, tuple(coord(point).values()), key, name,
                  [action(0), *steps, action(2)], f"Actor/{outfit}")


def supply(loot_type, id_value, count=1):
    return action(8, {"LootType": loot_type, "LootValue": id_value, "Count": count, "Redirect": True})


def issue_chart(world, key):
    item = chart_id(world.local_map_ids[key])
    tracked = f"THS_CHART_{item}"
    return branch(cond_flag(tracked, False), [supply(1, item), flag(tracked)])


def inn():
    return action(15, {"Message": "The Concord rests and recovers.", "NpcKey": None,
                       "Choices": [], "AnswerVariableKey": None, "ShowPartyStatus": False})


def shop(equipment_types, unlocked_by=None, *, scrolls=False):
    from campaign_shops import shop as common_shop
    return common_shop()


def refresh_concord_stock(story):
    return [branch(cond_flag(outer_flag(realm)), [flag(CONCORD_STOCK)])
            for realm in story["realms"].values()]


def court_outfitter_steps(story):
    return [
        *refresh_concord_stock(story),
        say("The caravans share their stock. Better gear arrives at company levels 5, 11, and 15. Stronger tonics come at level 5, aether flasks at 8. We put the best stock first."),
        choose("Need anything for the road?", [("Browse Stock", 1), ("Leave", 0)]),
        chosen(1, [shop(range(19), CONCORD_STOCK, scrolls=True)]),
    ]


RESIDENT_OUTFITS = {
    "artisan": "Npc_MerchantArtisan", "farmer": "Npc_FarmerMaleA", "guard": "Npc_WandererMaleC",
    "healer": "Npc_ShrineMan", "mage": "Npc_Mage", "old": "Npc_OldWomanA",
    "sailor": "Npc_SailorCaptain", "scholar": "Npc_OldManA", "warden": "Npc_WizardG",
    "worker": "Npc_Blacksmith", "young": "Npc_YouthMaleA", "woman": "Npc_WandererFemaleA",
    "boy": "Npc_ChildBoyA", "girl": "Npc_ChildGirlA",
    "elder_man": "Npc_OldManB", "elder_woman": "Npc_OldWomanA",
}

SETTLEMENT_ANIMALS = {
    "Thornwake": ("Acorn", "Animal_SquirrelB", "Acorn hops twice, then goes on digging."),
    "Glasswind": ("Button", "Animal_GoatA", "Button leans into the wind and chews a loose prayer ribbon."),
    "Astravale": ("Vesperbell", "Animal_OwlA", "The owl watches an empty patch of sky."),
    "Bellsunder": ("Bellwether", "Animal_SheepA", "Bellwether shakes the little bell tied to her collar."),
    "Sunchasm": ("Dates", "Animal_QuintarB", "The pack quintar noses the empty water pail."),
    "Emberfall": ("Cinder", "Animal_DogA", "Cinder sniffs your boots, looking for a trace of the forge."),
    "Gloamfen": ("Skip", "Animal_FrogA", "The frog calls once from under the lantern."),
    "Duskwater": ("Skiff", "Animal_DogA", "Skiff brings you a piece of rope and waits."),
}


def settlement_events(story, world, occupied):
    authored = json.loads((CANON / "SETTLEMENTS.json").read_text(encoding="utf-8"))
    residents = []
    if authored.keys() != world.settlement_rooms.keys():
        raise ValueError("Every settlement needs a local cast")
    for index, (realm_name, houses) in enumerate(authored.items()):
        realm = story["realms"][realm_name]
        first_victory = outer_flag(realm)
        inner_victory = seal_flag(realm_name)
        footprints = world.settlement_rooms[realm_name]
        is_town = realm_name in SHOP_RACKS
        chart = f"{'town' if is_town else 'waystation'}_{realm_name.lower()}"
        for room_index, ((place, service, *cast), footprint) in enumerate(zip(houses, footprints, strict=True)):
            if len(cast) != 2:
                raise ValueError(f"{place} needs two residents")
            positions = [point for point in footprint if point not in occupied and point not in world.props]
            if len(positions) < 2:
                raise ValueError(f"{place} has no clear room for its residents")
            # Leave the center and approaches clear. The two residents stand on opposite sides.
            for resident_index, (name, role, before, after, *middle) in enumerate(cast):
                point = positions[len(positions) * (1 + 2 * resident_index) // 4]
                occupied.add(point)
                early = [branch(cond_flag(first_victory), [say(middle[0])], [say(before)])] if middle else [say(before)]
                steps = [branch(cond_flag(inner_victory), [say(after)], early)]
                if resident_index == 0:
                    if room_index == 0:
                        steps.append(issue_chart(world, chart))
                    if service == "trade":
                        steps += [choose(f"{place}. Need supplies?", [("Browse stock", 1), ("Leave", 0)]),
                                  chosen(1, [shop(SHOP_RACKS[realm_name], first_victory)])]
                    if service == "rest":
                        steps += [choose(f"{place}. Would you like a room?", [("Rest", 1), ("Leave", 0)]),
                                  chosen(1, [inn()])]
                key = f"THS_Resident_{realm_name}_{room_index}_{resident_index}"
                if service == "trade" and resident_index == 0:
                    key = f"HS_TownHost_{realm_name}"
                record = npc(101000 + index * 100 + room_index * 10 + resident_index,
                             point, key, name, steps, RESIDENT_OUTFITS[role])
                record["Comments"] = f"{place} / {realm_name}"
                residents.append(record)
        x, z = world.realm_centers[realm_name]
        square = [(x + dx, z + dz) for dx, dz in ((4, 2), (-3, -4), (4, -2), (-4, 2), (2, 4), (2, -4))]
        pet_point = next(point for point in square if point not in occupied and point not in world.props)
        pet_name, outfit, line = SETTLEMENT_ANIMALS[realm_name]
        occupied.add(pet_point)
        residents.append(npc(102000 + index, pet_point, f"THS_Pet_{realm_name}", pet_name, [say(line)], outfit))
    return residents


def count_flags(total, flags):
    steps = [global_number(total, 0)]
    for key in flags:
        add_one = global_number(total, 1)
        add_one["ActionType"] = 16
        steps.append(branch(cond_flag(key), [add_one]))
    return steps


def count_seals(story):
    return count_flags(SEAL_COUNT, (seal_flag(name) for name in story["realms"]))


def assess_outer_guardians(story):
    return [
        *count_flags(OUTER_WINS, (outer_flag(realm) for realm in story["realms"].values())),
        *[branch(cond_global_number(OUTER_WINS, count), [flag(REINFORCED_OUTER)])
          for count in range(OUTER_REINFORCEMENT_THRESHOLD, len(story["realms"]) + 1)],
    ]


def concord_charge_steps():
    """The same once-only Concord provisions for spoken or automatic arrival."""
    return [branch(cond_flag(QUEST,False),[
        flag(QUEST),supply(3,STARTING_GOLD),supply(1,SUPPLY_IDS[0],4),
        supply(1,SUPPLY_IDS[1],2),supply(1,SUPPLY_IDS[2]),supply(1,SCROLL_ID,4),
    ])]


NAN_FIRST_SAYING = 'THS_NanFirstSayingHeard'
NAN_REMAINING = 'THS_NanSayingsRemaining'
NAN_LAST_SAYING = 'THS_NanLastSaying'


def nan_heard(index):
    return f'THS_NanSayingHeard_{index:02d}'


def nan_talk_steps(story):
    """An any-order, expanding shuffle bag using bounded native actions only."""
    sayings = story['nan_quotes']
    if len(sayings) != 20 or len(set(sayings)) != 20:
        raise ValueError('Nan needs twenty distinct sayings')

    def unlocked(index, steps):
        if index <= 4:
            return steps
        needed = (index - 5) // 2 + 1
        return [branch(cond_global_number(SEAL_COUNT, count), steps)
                for count in range(needed, 9)]

    def candidate(index, steps):
        return unlocked(index, [branch(cond_flag(nan_heard(index), False), [
            branch(cond_global_number(NAN_LAST_SAYING, index, negate=True), steps)])])

    increment = global_number(NAN_REMAINING, 1)
    increment['ActionType'] = 16
    count = [global_number(NAN_REMAINING, 0), *[
        step for index in range(1, 21) for step in candidate(index, [increment])]]
    rolls = []
    for remaining in range(1, 21):
        roll = number(NAN_SAYING, remaining)
        # Native ResolveVariableNumber uses Random.Next(Number) + 1.
        roll['Data']['VariableType'] = 3
        rolls.append(branch(cond_global_number(NAN_REMAINING, remaining), [roll]))
    take = number(NAN_SAYING, -1)
    take['ActionType'] = 16
    select = [step for index, text in enumerate(sayings, 1) for step in candidate(index, [
        take, branch(cond_number(NAN_SAYING, 0), [say(text), flag(nan_heard(index)),
                                                    global_number(NAN_LAST_SAYING, index)])])]
    return [branch(cond_flag(NAN_FIRST_SAYING), [
        *count_seals(story), *count,
        branch(cond_global_number(NAN_REMAINING, 0), [
            *[flag(nan_heard(index), False) for index in range(1, 21)], *count]),
        *rolls, *select,
    ], [say(sayings[0]), flag(NAN_FIRST_SAYING), flag(nan_heard(1)), global_number(NAN_LAST_SAYING, 1)])]


def steward_steps(story, point, world):
    from campaign_player import companion_leads
    from campaign_region_quests import journal_activity
    from campaign_unites import unite_journal
    from campaign_region_guides import journal_steps as local_route_journal

    travel = teleport_from(coord(point), coord(HALL))
    from campaign_mounts import NAN_ARRIVAL_LINES
    start = [
        *message_steps(line.removeprefix('Nan: ') for line in NAN_ARRIVAL_LINES),
        choose("Will you carry the Concord's lantern?", [("Begin the Quest", 1), ("Return to Lantern Court", 2), ("Later", 0)]),
        chosen(1, [*concord_charge_steps(), issue_chart(world, "headquarters")]),
        chosen(2, [travel]),
    ]
    report = [
        *count_seals(story),
        branch(cond_flag(FINALE_WON),
               [branch(cond_flag("THS_ENDING_RECORD"),
                       [say("The first page is for the keeper. I wrote what we asked of it, so no one here will have to ask again.")],
                       [say("I put a blank book by the door. Somebody left a flower between the first two pages.")]),
                say("The host at Lantern Court is setting a table. If every companion has joined, ask to call everyone together."),
                say("The expedition records are here at Gaia's Spear. The item collection and armory are open at Lantern Court.")],
               [branch(cond_global_number(SEAL_COUNT, 8),
                       [branch(cond_flag(FINALE_OPEN), [say(f"The Crown Gate is open. Take the north road to {FINALE_NAME}, then follow its lamps to the throne hall.")],
                               [flag(FINALE_OPEN), *message_steps(story["final_intro"])])],
                       [say(story["progress"]), *[
                           branch(cond_global_number(SEAL_COUNT, count),
                                  [say(f"The registry holds {count} of the eight Star-Seals.")])
                           for count in range(8)
                       ]])]),
    ]
    route_journal = []
    options = [(name, index) for index, name in enumerate(story["realms"], 1)]
    for name, index in options:
        realm = story["realms"][name]
        hub = next(site["name"] for site in world.sites if site["point"] == world.realm_centers[name])
        stronghold = next(site["name"] for site in world.sites if site["realm"] == name and site["kind"] == "Dungeon")
        route_journal.append(chosen(index, [
            *local_route_journal(name),
            journal_activity(name),
            *companion_leads(world, name),
        ]))
    def nan_chosen(value, steps):
        return branch(cond_number(NAN_MENU, value), steps)

    ongoing = [
        ask("Gaia's Spear", [("Review the Star-Seals", 1), ("Where to resupply", 2), ("Headquarters upgrades", 3),
                               ("Return to Lantern Court", 4), ("Route journal", 5), ("Unite journal", 6), ("Talk", 7), ("Leave", 0)], NAN_MENU),
        nan_chosen(1, report),
        nan_chosen(2, [
            say("Olin at Lantern Court stocks weapons, armor, and supplies. The towns along the road can help too."),
            say("Talk to Tess, Hale, or Linden to set up shop here. Until then, I can send you back to Lantern Court."),
        ]),
        nan_chosen(3, [
            say("Anwen's inn is already open, and your room is free. Tess and Hale can open weapon and armor shops. Linden has plans for an item shop."),
            say("Defeat an Archdemon in any region and the supply carts can reach our workshops. You can fund the three shops in any order. There is always a free room for you here."),
        ]),
        nan_chosen(4, [travel]),
        nan_chosen(5, [choose("Which realm?", [*options, ("Back", 0)]), *route_journal]),
        nan_chosen(6, [
            say("Put the companions named in a Unite entry together in your active party. Their Unite appears in any partner's main job abilities during battle."),
            choose("Unite journal. Which realm?", [*options, ("Back", 0)]),
            *[chosen(index, unite_journal(realm)) for realm, index in options],
        ]),
    ]
    ongoing.append(nan_chosen(7, nan_talk_steps(story)))
    return [
        flag('THS_GAIA_INN'),
        branch(cond_flag(QUEST), [issue_chart(world, "headquarters"), *ongoing], start),
    ]


def challenge(name, intro, result, cleared_text, gate, victory, troop_id, *,
              requirement=None, before=(), reinforced_troop=None, battle_music=None):
    def fight(troop):
        return [
            *([action(38, {"TrackCue": battle_music, "NoFade": False, "Loop": True,
                           "ApplyToBattle": True, "ExceptForVictory": True})] if battle_music is not None else []),
            action(27, {"TroopID": troop, "IsTraining": False, "IncludeMembersVarKey": None,
                        "BiomeID": None, "ForceIsIndoor": None, "NoLoot": False}),
            *([action(40)] if battle_music is not None else []),
            branch(PREVIOUS_VICTORY, [flag(victory), *result]),
        ]

    fight_steps = fight(troop_id)
    if reinforced_troop is not None:
        fight_steps = [branch(cond_flag(REINFORCED_OUTER),
                              [say("The guardian draws new strength from the remaining seals."), *fight(reinforced_troop)],
                              fight_steps)]
    available = [*before, say(intro), choose(f"Challenge {name}?", [("Fight", 1), ("Later", 0)]),
                 chosen(1, fight_steps)]
    if requirement:
        key, hint = requirement
        available = [branch(cond_flag(key), available, [say(hint)])]
    return [branch(
        cond_flag(victory), [say(cleared_text)],
        [branch(
            cond_flag(gate), available,
            [say(f"Nan at {HEADQUARTERS_NAME} can help you prepare for the journey. Speak with her before you set out.")],
        )],
    )]


def encounter(id_value, point, troop_id, label, spark_id=1800):
    spec = entity(id_value, tuple(coord(point).values()), None, label, [])
    spec.update(EntityType=2, NpcData=None, Comments=label, SparkData={
        "SparkID": spark_id, "IsUnique": False, "IsGiant": False, "SetGlobalFlagOnVictory": None,
        "GlobalFlagOnVictoryIsTrue": False, "GlobalFlagOnVictoryIsTemp": False,
        "UnSetGlobalFlagOnSpawn": False, "TriggerNpcOnVictory": None,
        "TroopPages": [{"TroopID": troop_id, "Rate": 100, "IsNegation": False, "MinDifficultyID": None,
                        "Condition": cond_default()}],
    })
    return spec


def treasure(id_value, point, loot_type, loot_value, label):
    record = entity(id_value, tuple(coord(point).values()), None, label, [])
    record.update(EntityType=5, NpcData=None, Comments=label,
                  TreasureData={"Facing": 5, "LootType": loot_type, "LootValue": loot_value, "Style": None})
    return record


def exploration_caches(story, world, occupied):
    # Biomes occupy native octants and can extend beyond the settlement rectangle.
    # Keep wildlife beyond wandering radius plus alert distance from actual safe ground.
    safe_ground = {point for point, (height, material) in world.surface.items()
                   if material != 246 and point not in world.props and world.biome_at(*point) in world.safe_biomes}
    def near_safe_ground(point):
        return any((point[0] + dx, point[1] + dz) in safe_ground
                   for dx in range(-4, 5) for dz in range(-4, 5) if dx * dx + dz * dz < 25)
    caches = []
    landings = [site["point"] for site in world.sites if site["kind"] == "Origin"]
    for realm_index, (realm_name, realm) in enumerate(story["realms"].items()):
        sites = [site for site in world.sites if site["realm"] == realm_name
                 and site["kind"] in ("Expedition", "Landmark")
                 and site["point"] != world.realm_centers[realm_name]]
        for site_index, site in enumerate(sites):
            x, z = site["point"]
            spots = ((x + dx, z + dz) for dx, dz in ((2, 2), (2, -2), (-2, 2), (-2, -2), (1, 2), (-1, 2)))
            point = next(point for point in spots if point not in occupied and point not in world.props
                         and world.surface[point][1] != 246
                         and all(world.voxel(point[0], coord(point)["Y"] + dy, point[1]) & 255 == 0
                                 for dy in range(3)))
            if site_index < 2:
                loot_type, value = 2, gear_id((realm_index * 2 + site_index + 8) % 19, tier=1)
            else:
                loot_type, value = 1, (SUPPLY_IDS + ADVANCED_SUPPLY_IDS)[realm_index % 5]
            occupied.add(point)
            caches.append(treasure(102100 + realm_index * 10 + site_index, point, loot_type,
                                   value, f"{site['name']} cache"))
            if site_index < 2:
                banks = ((x + dx, z + dz) for dx, dz in
                         ((5, 3), (-5, 3), (5, -3), (-5, -3), (3, 5), (-3, 5), (3, -5), (-3, -5),
                          (6, 4), (-6, 4), (6, -4), (-6, -4), (4, 6), (-4, 6), (4, -6), (-4, -6)))
                # Prefer the authored positions. Expand only when they land on
                # a town boundary, raised terrain, or a character's arrival.
                nearby = sorted(((x + dx, z + dz) for dx in range(-17, 18) for dz in range(-17, 18)
                                 if max(abs(dx), abs(dz)) >= 5),
                                key=lambda spot: ((spot[0] - x) ** 2 + (spot[1] - z) ** 2, spot))
                px, pz = next(spot for spot in (*banks, *nearby) if spot not in occupied and spot not in world.props
                              and spot in world.surface and world.surface[spot][1] != 246
                              and not world.safe_settlement(spot, margin=3)
                              and not near_safe_ground(spot)
                              and all(world.voxel(spot[0], coord(spot)["Y"] + dy, spot[1]) & 255 == 0 for dy in range(3))
                              and all((spot[0] - ox) ** 2 + (spot[1] - oz) ** 2 > 64 for ox, oz in landings)
                              and all((spot[0] + dx, spot[1] + dz) not in world.routes
                                      for dx in range(-2, 3) for dz in range(-2, 3)))
                occupied.add((px, pz))
                caches.append(encounter(102200 + realm_index * 10 + site_index, (px, pz), 1900 + realm_index * 10,
                                        realm["enemies"][0]["name"], spark_id=1801))
    return caches


def main_boss_steps(story, realm_name):
    """One regional Archdemon, one victory, both compatibility story flags.

    A region never requires another boss, a local activity or a previous win.
    Both old flag APIs remain authoritative for memories/shops and the finale.
    """
    realm = story['realms'][realm_name]
    index = tuple(story['realms']).index(realm_name)
    return challenge(realm['boss'], realm['dungeon_intro'], [
        flag(seal_flag(realm_name)), supply(2, relic_id(index)),
        supply(1, ADVANCED_SUPPLY_IDS[0]),
        say(f"{realm_name}'s memories return. Its Star-Seal rests in your hand."),
        say(realm['seal_memory']), *count_seals(story),
        branch(cond_global_number(SEAL_COUNT, 1),
               [say('A current catches your Quintar\'s feathers. Gliding is now available: hold your jump control while descending.')]),
        branch(cond_global_number(SEAL_COUNT, 4),
               [flag(SKY_UNLOCKED), say('The owl keepers can lend you a flying mount now.')]),
    ], f"{realm_name}'s Archdemon is defeated and its Star-Seal is safe.",
        QUEST, outer_flag(realm), 1902 + index * 10)


def dungeon_events(story, world):

    dungeons = {site["realm"]: site for site in world.sites if site["kind"] == "Dungeon"}
    entities = []
    for index, (realm_name, realm) in enumerate(story["realms"].items()):
        sites = world.dungeon_encounters[realm_name]
        start_id = 100100 + index * 20
        troop_id = 1900 + index * 10
        outer_done = outer_flag(realm)
        inner_done = seal_flag(realm_name)
        cache_kind, reward_kind = RELIC_PAIRS[realm_name]
        entities.append(npc(
            start_id, sites["boss"], f"THS_First_{index}", f'{realm["boss"]}, {realm["title"]}',
            main_boss_steps(story, realm_name),
            f"HS_Boss_{troop_id + 2}",
        ))
        enter = teleport_from(coord(sites["inner_gate"]), coord(sites["inner_arrival"]))
        entities.append(npc(
            start_id + 1, sites["inner_gate"], f"THS_Threshold_{index}", "Gallery Passage",
            [say('The exploration gallery is open. It also has its own walking entrance from the field.'),
             issue_chart(world, f"inner_{realm_name.lower()}")],
            "Npc_ShrineMan",
        ))
        leave = teleport_from(coord(sites["inner_exit"]), coord(dungeons[realm_name]["point"]))
        entities.append(npc(
            start_id + 2, sites["inner_exit"], f"THS_Return_{index}", "Return Keeper",
            [choose("Return to the stronghold entrance?", [("Return", 1), ("Stay", 0)]), chosen(1, [leave])],
            "Npc_OldWomanA",
        ))
        for offset, point in enumerate(sites["enemies"]):
            entities.append(encounter(start_id + 4 + offset, point, troop_id, f"{realm_name} sentry"))
        for offset, point in enumerate(sites["inner_enemies"]):
            entities.append(encounter(start_id + 10 + offset, point, troop_id + 1, f"{realm_name} inner patrol"))
        entities.append(treasure(start_id + 16, sites["inner_treasure"], 2, gear_id(cache_kind, tier=3),
                                 f"{realm_name} sanctum reliquary"))
        entities.append(treasure(start_id + 17, sites["treasure"], 2, gear_id(index, tier=1),
                                 f"{realm_name} stronghold cache"))
    return entities


def final_boss_steps(story):
    from campaign_reunion import finale_witness_steps
    final = story["final_boss"]
    epilogue = [
        supply(2, 2116),
        *message_steps(story["ending"]),
        choose("What should the Concord carry forward?", [("Keep a record of the eight realms", 1),
                                                         ("Make room for new stories", 2)]),
        chosen(1, [flag("THS_ENDING_RECORD"), say("Then we'll keep a place in the hall for every voice we heard.")]),
        chosen(2, [flag("THS_ENDING_NEW"), say("Then we'll leave the first page blank and welcome whoever arrives.")]),
    ]
    return challenge(final['name'], final['greeting'], epilogue,
        'The heart is quiet. The eight roads are yours to walk.', FINALE_OPEN, FINALE_WON, 1990,
        before=[*finale_witness_steps(), say(final['player_trial'])], battle_music=21)


def finale_events(story, world):
    from campaign_reunion import castle_evidence_entity
    final = story['final_boss']
    patrols = [encounter(100303 + i, point, 1991 + i, label)
               for i, (point, label) in enumerate(zip(world.finale_patrols,
                                                     ("Rootworn Keeper", "Name-Eater", "Hollow Memory"), strict=True))]
    patrols[0] = npc(100303, world.finale_patrols[0], 'THS_CrownPassageKeeper', 'Courtyard Keeper', [
        branch(cond_flag(FINALE_OPEN), [flag(CROWN_PASSAGE), say('The eight seals are here. The throne road is open; follow the gallery lamps.')],
               [say('The Crown Gate opens when the eight regional Star-Seals are returned to Nan.')])], 'Npc_OldManA')
    return [
        npc(100300, world.finale_boss, "THS_HeartBelow", f'{final["name"]}, {final["title"]}',
            final_boss_steps(story),
            "HS_Boss_1990"),
        npc(100301, world.finale_point, "THS_HeartDoor", "Crown Gate Warden",
            [branch(cond_flag(FINALE_OPEN),
                    [choose(f"Enter {FINALE_NAME}?", [("Enter", 1), ("Stay", 0)]),
                     chosen(1, [issue_chart(world, FINALE_MAP_KEY),
                                teleport_from(coord(world.finale_point), coord(world.finale_arrival)),
                                flag(CROWN_PASSAGE), say('The Courtyard Keeper has opened the throne road. Follow the lamps through the gallery.'),
                                say("The Name-Eater and Hollow Memory guard the side halls. You can reach the throne without fighting them."),
                                say("When the crown speaks, watch the turn order. Ready a heal or guard before the spell lands.")])],
                    [say("The Crown Gate opens when all eight Star-Seals have been returned to Nan at Gaia's Spear.")])],
            "Npc_ShrineMan"),
        npc(100302, world.finale_exit, "THS_HeartReturn", "Gatehouse Keeper",
            [choose("Leave the castle for the causeway?", [("Leave", 1), ("Stay", 0)]),
             chosen(1, [teleport_from(coord(world.finale_exit), coord(world.finale_return))])],
            "Npc_OldWomanA"),
        castle_evidence_entity(),
        *[treasure(100330 + index, point, 2, gear_id(kind, tier=3), f"Hollow Crown {label}")
          for index, (point, kind, label) in enumerate((
              ((116, 94), 2, 'barracks cache'), ((139, 94), 10, 'archive cache'), ((128, 88), 18, 'throne antechamber cache'),
          ))],
        *patrols,
    ]
