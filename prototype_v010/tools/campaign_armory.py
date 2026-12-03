"""Offer postgame fittings of the owner's stock Crystal Project equipment."""
from campaign_data import FINALE_WON, GEAR_NAMES, variant
from entity_authoring import action, ask, branch, cond_default, cond_flag, cond_number, entity, say
from world_preview import STARTING_TOWN_BIOME, coord


ARMORY_OFFSET = 6000
ARMORY_KEY = "THS_Armory"
DISPLAY_WEAPONS = ("Swords", "Axes", "Daggers", "Rapiers", "Katanas", "Spears", "Scythes", "Bows")
DISPLAY_WARDROBE = ("Shields", "Helms", "Caps", "Hoods", "Plate", "Coats", "Robes", "Accessories")


def tuned_modifier(entry):
    mod = entry.copy()
    value = mod["Value1"]
    if mod["Tag"] in (40, 42, 48):
        is_weapon = mod["Tag"] == 40
        offset, rate, limit = (22, 26, 100) if is_weapon else (10, 34, 50)
        mod["Value1"] = min(limit, offset + value * rate // 100) if value > 0 else value
    elif 0 <= mod["Tag"] <= 12 and value > 0:
        limit = {0: 65, 1: 32}.get(mod["Tag"], 20)
        mod["Value1"] = min(limit, value)
    return mod


def armory_records(database):
    return [
        variant(source, ARMORY_OFFSET + key, source["Name"],
                Level=min(24, 8 + source["Level"] // 4), Cost=min(300, 48 + 4 * source["Level"]),
                ScaledOrder=0, NoAutoCost=True, NoAutoStats=True,
                StatMods=[tuned_modifier(mod) for mod in source["StatMods"]],
                Comments=f"Postgame armory fitting of stock equipment {key}.")
        for key, source in sorted(database.items()) if not source["Name"].startswith("Test ")
    ]


def armory_entity(records):
    kinds = {kind: [] for kind in range(len(GEAR_NAMES))}
    for row in records:
        kinds[row["EquipmentType"]].append(
            {"LootType": 2, "LootValue": row["ID"], "CostRate": 100, "Condition": cond_default()})

    def catalog(choices, key):
        labels = [(name, index) for index, (name, _) in enumerate(choices, 1)]
        return [
            ask("Which fittings would you like to see?", [*labels, ("Leave", 0)], key),
            *[branch(cond_number(key, index), steps) for index, (_, steps) in enumerate(choices, 1)],
        ]

    def fittings(names, start):
        return catalog([(name, [action(5, {"Stock": kinds[start + index]})])
                        for index, name in enumerate(names)], "THS_Armory_Type")

    selections = catalog([
        ("Melee and ranged weapons", fittings(DISPLAY_WEAPONS, 0)),
        ("Casting tools", fittings(("Staves", "Wands", "Grimoires"), 8)),
        ("Armor and accessories", fittings(DISPLAY_WARDROBE, 11)),
    ], "THS_Armory_Section")
    steps = [
        action(0),
        branch(cond_flag(FINALE_WON),
               [say("These fittings follow old Crystal Project designs. The forge sized them for our roads."),
                *selections],
               [say("The fittings are still in the castle stores. Come back once the roads are safe.")]),
        action(2),
    ]
    return entity(99412, tuple(coord((18, 18)).values()), ARMORY_KEY, "Armorer Dain", steps,
                  "Actor/Npc_BlacksmithB", STARTING_TOWN_BIOME)
