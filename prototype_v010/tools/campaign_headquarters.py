"""Optional one-time purchases that add independent services at Gaia's Spear."""
from campaign_data import ADVANCED_SUPPLY_IDS, QUEST, SCROLL_ID, SUPPLY_IDS, gear_id
from campaign_events import CONCORD_STOCK, inn, refresh_concord_stock
from entity_authoring import action, ask, branch, cond_default, cond_flag, cond_number, entity, flag, say
from world_preview import FLOOR, HEADQUARTERS, coord

UPGRADES = (
    ("Weapons", "Weapon Shop", 240, (-3, -5), "Tess", "Npc_Blacksmith",
     "I can turn the old storehouse into a forge. We could sell weapons here between expeditions."),
    ("Armor", "Armor Shop", 220, (3, -5), "Hale", "Npc_MerchantArtisan",
     "I've got a good loom and a crate of rivets. With a shop here, I can outfit the whole company."),
    ("Items", "Item Shop", 140, (-3, 5), "Linden", "Npc_Mage",
     "The herb shelves need a roof. Give me a dry workroom and we'll have tonics and flasks on hand."),
    ("Inn", "Inn", 0, (3, 5), "Anwen", "Npc_OldWomanA",
     "The beds are made and the kettle is on. There is always a free room for you here."),
)


def equipment_stock(kinds):
    from campaign_shops import shop
    return shop(kinds, supplies=False)


def item_stock():
    from campaign_shops import item_stock as common_items
    return action(5, {"Stock": common_items()})


def free_inn_steps():
    answer='THS_GaiaUpgradeAnswer'
    return [action(0),flag('THS_GAIA_INN'),
            say('The beds are made and the kettle is on. There is always a free room for you here.'),
            ask('Inn. What do you need?',[('Rest',2),('Leave',0)],answer),
            branch(cond_number(answer,2),[inn()]),action(2)]


def headquarters_upgrades(story, world, existing):
    already_used = {(row["Coord"]["X"], row["Coord"]["Z"]) for row in existing if row["Coord"]["Y"] == FLOOR + 1}
    catalogs = (equipment_stock(range(11)), equipment_stock(range(11, 19)), item_stock(), inn())
    response = "THS_GaiaUpgradeAnswer"
    for index, ((key, title, cost, (dx, dz), name, outfit, pitch), service) in enumerate(zip(UPGRADES, catalogs, strict=True)):
        x, z = HEADQUARTERS[0] + dx, HEADQUARTERS[1] + dz
        if ((x, z) in already_used or (x, z) in world.props or (x, z) in world.routes
                or world.surface[(x, z)][0] != FLOOR or world.biome_at(x, z) != world.local_map_ids["headquarters"]):
            raise ValueError(f"{title} needs a clear open location at Gaia's Spear")
        unlocked = "THS_GAIA_" + key.upper()
        choice = ask(f"Fund the {title} for {cost} gold?", [(f"Build the {title}", 1), ("Later", 0)], response)
        buy, later = choice["Data"]["Choices"]
        buy["Cost"] = cost
        buy["IsDefaultSelected"] = False
        later["IsDefaultSelected"] = True
        visit = ask(f"{title}. What do you need?", [("Rest" if key == "Inn" else "Browse Stock", 2), ("Leave", 0)], response)
        open_steps = [visit, branch(cond_number(response, 2), [service])]
        build_steps = [say(pitch), choice, branch(cond_number(response, 1),
            [flag(unlocked), say(f"The {title} is ready. Come see me whenever you need it.")])]
        steps = (free_inn_steps() if key=='Inn' else
                 [action(0), branch(cond_flag(QUEST), [
                            *refresh_concord_stock(story),
                            branch(cond_flag(unlocked), open_steps, [
                                branch(cond_flag(CONCORD_STOCK), build_steps,
                                       [say("Clear one outer guardian so the supply carts can reach us.")]),
                            ]),
                        ], [say("Speak with Nan before we put the builders to work.")]), action(2)])
        record = entity(101830 + index, tuple(coord((x, z)).values()), f"THS_GaiaUpgrade_{key}", name,
                        steps,
                        f"Actor/{outfit}", world.biome_at(x, z))
        record["Comments"] = f"{title} at Gaia's Spear."
        yield record
