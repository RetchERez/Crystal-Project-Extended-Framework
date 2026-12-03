"""Place regional activities using Crystal Project's native field actions."""
from __future__ import annotations

import json

from campaign_data import ADVANCED_SUPPLY_IDS, CANON, SUPPLY_IDS, seal_flag
from entity_authoring import action, ask, branch, cond_flag, cond_global_number, cond_number, entity, flag, global_number, say
from travel_overworld import SEA
from world_preview import FLOOR, coord, neighbors


ACTIVITIES = json.loads((CANON / "REGION_ACTIVITIES.json").read_text(encoding="utf-8"))
# Recruitment flags use the companions' immutable job IDs.
HERO_JOB_IDS = {hero["name"]: hero["job_id"] for hero in json.loads(
    (CANON / "HERO_ROSTER_CANONICAL.json").read_text(encoding="utf-8"))}
ANSWER = "THS_Activity_Response"


def state(realm, name):
    return f"THS_Activity_{realm}_{name}"


def required_activity(realm_name):
    """Regional errands are optional; no Archdemon requires an activity."""
    return None


def journal_activity(realm_name):
    entry = ACTIVITIES[realm_name]
    return branch(cond_flag(state(realm_name, "Done")), [say(entry["completed"])], [say(entry["journal"])])


def loot(item, count=1):
    return action(8, {"LootType": 1, "LootValue": item, "Count": count, "Redirect": True})


def menu(prompt, options):
    """One choice page and a mutually exclusive set of native branches."""
    choices = [(name, index) for index, (name, _) in enumerate(options, 1)]
    selection = []
    for index, (_, steps) in reversed(list(enumerate(options, 1))):
        selection = [branch(cond_number(ANSWER, index), steps, selection)]
    return [ask(prompt, [*choices, ("Leave", 0)], ANSWER), *selection]


def finish(realm, line, item, count=1):
    return [flag(state(realm, "Done")), say(line), loot(item, count)]


def field_steps(realm, done_line, steps):
    return [branch(cond_flag(state(realm, "Done")), [say(done_line)], steps)]


def note(realm, clue, line):
    return [say(line), flag(state(realm, clue))]


def home_steps(realm, active, report=None):
    entry = ACTIVITIES[realm]
    hero, greeting = entry["familiar"]
    recognized = state(realm, "Recognized")
    reported = state(realm, "Debrief")
    restored = state(realm, "Restored")
    first_report = [say(entry["revisit"])] if report is None else report
    return [
        branch(cond_flag(f"HS_Recruited_{HERO_JOB_IDS[hero]:02d}"),
               [branch(cond_flag(recognized, False), [say(greeting), flag(recognized)])]),
        branch(cond_flag(state(realm, "Done")), [
            branch(cond_flag(seal_flag(realm)), [
                say(entry["restored"]),
                branch(cond_flag(restored, False), [flag(restored), loot(ADVANCED_SUPPLY_IDS[1])]),
            ]),
            branch(cond_flag(reported, False), [*first_report, flag(reported), loot(SUPPLY_IDS[0])],
                   [say(entry["completed"])]),
        ], active),
    ]


def duskwater():
    realm = "Duskwater"
    bearing = menu("What does the lost boat's trail tell us?", [
        ("Take the dry stone route at low tide",
         finish(realm, "That matches the pilot's mark. I'll keep the light on the dry route to the Drowned Observatory.",
                SUPPLY_IDS[1], 2)),
        ("Follow the foam past the wreck",
         [say("The mark at Saltglass is only visible at low water. Foam hides the rocks. Read the two marks together.")]),
    ])
    report = [branch(cond_flag(state(realm, "WreckRead")), [
        branch(cond_flag(state(realm, "MarksRead")), bearing,
               [say("You found Finn's chalk cut. Check where it points, at the Saltglass Catacombs.")]),
    ], [say("The last flour boat vanished in the fog. Finn left a chalk cut on its stern. Start at the Weeping Wreck.")])]
    return {
        "Home": home_steps(realm, report),
        "Wreck": note(realm, "WreckRead", "The stern has Finn's chalk arrow. It points past the breakers to the Saltglass Catacombs."),
        "Marks": note(realm, "MarksRead", "A brass strip reads LOW WATER. The arrow above it follows the dry stones toward the observatory."),
    }


def bellsunder():
    realm = "Bellsunder"
    notes = ("Low", "High", "Middle")
    wrong = [say("The sound catches in the rope. Let it fall silent, then start again: low, high, middle.")]
    sequence = finish(realm, "The middle note holds. From the Cathedral, you hear the stone strike back once and fall quiet.",
                      SUPPLY_IDS[2])
    for correct, beat in reversed(list(enumerate(("First", "Second", "Third")))):
        sequence = menu(f"{beat} note?", [(name, sequence if index == correct else wrong)
                                           for index, name in enumerate(notes)])
    return {
        "Home": home_steps(realm, [
            say("Threnody's silence reaches the clinic. Cato made a repair pin at Underbell Passage. The bell hangs at the Last Chorus."),
            say("Put in the pin and call low, high, middle. A wrong note means try again. The pin will hold."),
        ]),
        "Pin": note(realm, "PinFound", "Take Cato's spare pin. He scratched the tuning order in the handle: LOW, HIGH, MIDDLE."),
        "Bell": field_steps(realm, "The common bell takes the wind. The Cathedral road is open.", [
            branch(cond_flag(state(realm, "PinFound")), [say("The pin fits. Sound a low note, then high, then middle."), *sequence],
                   [say("The clapper pin is missing. Take Cato's spare from the repair bench at Underbell Passage.")]),
        ]),
    }


def thornwake():
    realm = "Thornwake"
    plan = state(realm, "NurseryPlan")
    nursery = menu("There is water for one nursery first. Where should it go?", [
        ("Kitchen beans at the Deer King's Hollow", [global_number(plan, 1), say("Open the sluice at the hollow. Tiller Mae can raise beans from these beds.")]),
        ("Mira's moth trees at the Glass-Pollen Grotto", [global_number(plan, 2), say("Take the old graft table at the grotto. The moths will have leaves as soon as they hatch.")]),
    ])
    return {
        "Home": home_steps(realm, [say("Orren says the pump has just enough head for one nursery. I'll take your word for which needs it most."), *nursery]),
        "Grove": field_steps(realm, "The first nursery is watered. Iona is waiting at Brackenmeet.", [
            branch(cond_global_number(plan, 1),
                   finish(realm, "The beans take water. A child in Brackenmeet will be able to pick supper again.", SUPPLY_IDS[0], 3),
                   [say("Iona at Brackenmeet needs to send the water to this sluice first. Ask her about the kitchen beans.")]),
        ]),
        "Grotto": field_steps(realm, "The first nursery is watered. Iona is waiting at Brackenmeet.", [
            branch(cond_global_number(plan, 2),
                   finish(realm, "You tie the graft with soft cloth. A white moth settles beside it on the table.", SUPPLY_IDS[1], 2),
                   [say("Ask Iona at Brackenmeet to open the water for Mira's moth trees first.")]),
        ]),
    }


def glasswind():
    realm = "Glasswind"
    return {
        "Home": home_steps(realm, [say("Porters are trapped at Bellstep with the wind up. Read the ribbon at the Bluefeather Roost before checking the level track at the Aerial Reaches.")]),
        "Ribbon": note(realm, "Crosswind", "The ribbon lies flat toward the low side. The iron eye there is still sound. The high handline has split."),
        "Bridge": field_steps(realm, "The low handline holds the load. The track is open to Bellstep.", [
            branch(cond_flag(state(realm, "Crosswind")), menu("Where should the spare handline go?", [
                ("Tie off at the low iron eye",
                 finish(realm, "The line runs low and taut. The porters shoulder the first load toward Bellstep.", SUPPLY_IDS[0], 2)),
                ("Tie it to the old high line", [say("The worn fibers open under tension. Take your rope back and try the low iron eye.")]),
            ]), [say("Look at the wind ribbon at the Bluefeather Roost. It will tell you which anchorage can hold a load.")]),
        ]),
    }


def astravale():
    realm = "Astravale"
    report = menu("How should we publish the two observations?", [
        ("Put Ilyra's signed report on the noticeboard",
         finish(realm, "Ilyra's report shows the false star repeating in water and glass. Now the night watch has a way to check it.", SUPPLY_IDS[1], 2)),
        ("Teach the night class how to repeat the test",
         finish(realm, "The students look away from the bright star to compare their two readings. They ask for a blank page each.", SUPPLY_IDS[2])),
    ])
    return {
        "Home": home_steps(realm, [branch(cond_flag(state(realm, "PlateRead")), [
            branch(cond_flag(state(realm, "WaterRead")), report,
                   [say("The plate shows a doubled star. Ask the observer at Dreamglass Basin what she sees in water.")]),
        ], [say("Ilyra needs a reading from the brass plate at the Falling Archive and another from the Dreamglass Basin. Compare them here.")])]),
        "Archive": note(realm, "PlateRead", "Ilyra's plate marks the wandering star twice: once in the sky, once in the glass, but the companion star only once."),
        "Basin": note(realm, "WaterRead", "The brightest star is doubled in the water even when the ripples quiet. Only one companion star shows beside it."),
    }


def sunchasm():
    realm = "Sunchasm"
    claims = menu("Which claim will you sign for the lost cargo?", [
        ("Exchange the lamp oil for dispensary flasks",
         finish(realm, "The drivers sign over their oil. Petra's dispensary can bottle a week's worth of spring water.", SUPPLY_IDS[1], 2)),
        ("Exchange the glass for caravan rations",
         finish(realm, "The drivers pool their cargo so the stranded party can eat while it waits for a new wagon.", SUPPLY_IDS[0], 3)),
    ])
    return {
        "Home": home_steps(realm, [branch(cond_flag(state(realm, "CargoRead")), claims,
                                          [say("Read the tally board at the Lost Caravan of Glass so I can honor one of the claims. Follow the worn track and the stone stakes.")])]),
        "Cargo": note(realm, "CargoRead", "Two lawful claims are nailed to the board. The lamp oil goes to the dispensary, or the glass pays for food. The driver asks you to sign for one."),
    }


def emberfall():
    realm = "Emberfall"
    clinic_repair = state(realm, "ClinicRepair")
    order = menu("Which repair should go out first?", [
        ("Forge a hinge for the pass gate",
         finish(realm, "Elsi draws a new pin for the gate. The crew can swing it away from the road instead of making people climb.", ADVANCED_SUPPLY_IDS[0])),
        ("Rebuild the clinic's water winch",
         [flag(clinic_repair), *finish(realm, "Elsi cools the new winch gear. The clinic can haul up its own water instead of waiting for the next shift.", SUPPLY_IDS[2], 2)]),
    ])
    report = [branch(cond_flag(clinic_repair),
                     [say("The nurse hoisted the first bucket herself. The patient in the next bed counted every turn.")],
                     [say(ACTIVITIES[realm]["revisit"])])]
    return {
        "Home": home_steps(realm, [say("The night crew never brought back its work order. Check the Ashen Marches, then bring that order to the Crucible Underpass.")], report),
        "Crew": note(realm, "OrderFound", "Iben has kept two work orders dry inside a boot. The crew needs a pass hinge and the clinic needs a winch. Take the orders to Elsi."),
        "Forge": field_steps(realm, "The first repair is on its way. Sima has the account at Cinderhold.", [
            branch(cond_flag(state(realm, "OrderFound")), order,
                   [say("I can fire the forge when I know what the stranded crew needs. Ask the shift caller in the Ashen Marches.")]),
        ]),
    }


def gloamfen():
    realm = "Gloamfen"
    rest = say("Hettie brings out two blankets. The Concord rests beside the lamp.")
    rest["ActionType"] = 15
    service = menu("Hettie makes room beside her. The family waits in silence.", [
        ("Stay through the last story",
         [*finish(realm, "You keep the lamp lit while Hettie tells a story about a split coat. By the end she's laughing as much as crying.", SUPPLY_IDS[1], 2), rest]),
        ("Leave the lamp with the family",
         finish(realm, "You set the lamp between two chairs. Hettie asks for a minute alone with her brother and thanks you for coming.", SUPPLY_IDS[0], 2)),
    ])
    return {
        "Home": home_steps(realm, [say("The last family is still waiting at the Unfinished Funeral. The lamplighter at the Lantern Crypt has a light for them.")]),
        "Lamp": note(realm, "LanternHeld", "The lamplighter hands you a low wick under a blue shade. Take it to Hettie at the Unfinished Funeral."),
        "Wake": field_steps(realm, "Hettie keeps the light between the chairs. Neve can take word home.", [
            branch(cond_flag(state(realm, "LanternHeld")), service,
                   [say("Would you bring the lamp from the Lantern Crypt? It's hard to tell when someone new has arrived in this dark.")]),
        ]),
    }


SCRIPTS = {
    "Thornwake": thornwake, "Glasswind": glasswind, "Astravale": astravale, "Bellsunder": bellsunder,
    "Sunchasm": sunchasm, "Emberfall": emberfall, "Gloamfen": gloamfen, "Duskwater": duskwater,
}

# A headless or manual playthrough can use any realm order. Each row contains
# the NPC key and the menu answers required for that visit.
REPLAY = {
    realm: tuple((state(realm, role), responses) for role, responses in visits)
    for realm, visits in {
        "Thornwake": (("Home", (2,)), ("Grotto", ()), ("Home", ())),
        "Glasswind": (("Home", ()), ("Ribbon", ()), ("Bridge", (1,)), ("Home", ())),
        "Astravale": (("Home", ()), ("Archive", ()), ("Basin", ()), ("Home", (2,)), ("Home", ())),
        "Bellsunder": (("Home", ()), ("Pin", ()), ("Bell", (1, 2, 3)), ("Home", ())),
        "Sunchasm": (("Home", ()), ("Cargo", ()), ("Home", (1,)), ("Home", ())),
        "Emberfall": (("Home", ()), ("Crew", ()), ("Forge", (1,)), ("Home", ())),
        "Gloamfen": (("Home", ()), ("Lamp", ()), ("Wake", (1,)), ("Home", ())),
        "Duskwater": (("Home", ()), ("Wreck", ()), ("Marks", ()), ("Home", (1,)), ("Home", ())),
    }.items()
}


def activity_events(world, occupied):
    """Return regional interaction NPCs and mark their reserved cells."""
    records = []
    sites = {site["name"]: site["point"] for site in world.sites if site["kind"] != "Origin"}
    occupied.update(site["point"] for site in world.sites)

    def clear(point):
        x, z = point
        return (
            point in world.surface and world.surface[point][0] == FLOOR and world.surface[point][1] != SEA
            and point not in world.props
            and all(world.voxel(x, FLOOR + rise, z) & 255 == 0 for rise in range(1, 4))
        )

    for index, (realm, script) in enumerate(SCRIPTS.items()):
        steps = script()
        actors = ACTIVITIES[realm]["npcs"]
        if actors.keys() != steps.keys():
            raise ValueError(f"{realm} activity actors do not match their scripted roles")
        for number, (role, (site, name, outfit)) in enumerate(actors.items()):
            x, z = sites[site]
            candidates = [(x + dx, z + dz) for dx in range(-6, 7) for dz in range(-6, 7) if 3 <= abs(dx) + abs(dz) <= 8]
            candidates.sort(key=lambda point: (point in world.routes, (point[0] - x)**2 + (point[1] - z)**2, point))
            point = next((point for point in candidates if point not in occupied and clear(point)
                          and any(neighbor not in occupied and clear(neighbor) for neighbor in neighbors(point))), None)
            if point is None:
                raise ValueError(f"{name} has no reachable clearing near {site}")
            occupied.add(point)
            record = entity(103500 + index * 10 + number, tuple(coord(point).values()), state(realm, role), name,
                            [action(0), *steps[role], action(2)], f"Actor/{outfit}", world.biome_at(*point))
            record["Comments"] = f"{realm} activity at {site}"
            records.append(record)
    return records
