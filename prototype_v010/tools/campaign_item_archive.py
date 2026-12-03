"""Authored catalog for the post-finale Crystal Project item exchange."""

from campaign_data import FINALE_WON
from entity_authoring import action, ask, branch, cond_default, cond_flag, cond_number, entity, say
from world_preview import STARTING_TOWN_BIOME, coord


# These items have combat or reagent behavior that works in either campaign.
# Keep their stock IDs because several stock job abilities consume those IDs.
ORIGINAL_ITEMS = frozenset({
    0, 1, 2, 8, 9, 10, 11, 14, 18, 20, 34, 35, 38, 47, 54, 102, 132, 142, 145, 152, 171, 263,
})
UTILITY_REPLICAS = frozenset({46, 129, 153, 193})
REPLICA_START = 2900
ARCHIVE_POSITION = (17, 18)
ARCHIVE_ANSWER = "THS_ItemArchiveShelf"
SHELVES = (
    "Provisions and reagents",
    "Charts A-L",
    "Charts M-Z",
    "Waystones and mounts",
    "Keys and passes",
    "Packs and pouches",
    "Garden and fishing",
    "Trade goods and curios",
)
# The game's resale price is half of the stock base price. Keep these rates
# at or above that floor so the exchange cannot generate gold.
ORIGINAL_RATES = {0: 90, 1: 50, 10: 90, 20: 75, 102: 50, 142: 50, 145: 50, 263: 50}


def get_shelf(stock_id, item):
    if stock_id in ORIGINAL_ITEMS:
        detail = "Stock job reagent." if stock_id == 263 else "Stock field and battle consumable."
        return SHELVES[0], detail
    if item["MapForBiomeID"] is not None:
        shelf = SHELVES[1] if item["Name"][0].upper() < "M" else SHELVES[2]
        return shelf, "Stock route chart. Collectible facsimile for the original world."
    if item["IncreaseMaxCapacityForItemID"] is not None:
        return SHELVES[5], "Stock capacity upgrade. Preserves the campaign's supply limits."
    if stock_id in UTILITY_REPLICAS:
        return SHELVES[7], "Legacy service or camera utility. Collectible replica."
    if item["AbilityID"] is not None or stock_id == 167:
        return SHELVES[3], "Stock transport or mount utility. Collectible replica."
    name = item["Name"].lower()
    if any(part in name for part in (" key", " pass", " token")):
        return SHELVES[4], "Stock route or quest requirement. Collectible replica."
    if any(part in name for part in (" seed", " lure", " rod", "watering can", "incubator")):
        return SHELVES[6], "Stock garden, fishing, or breeding item. Collectible replica."
    if item["SpecialBonus"]:
        return SHELVES[7], "Stock passive world utility. Collectible replica."
    return SHELVES[7], "Stock trade or quest item. Collectible replica."


def item_archive_coverage(item_database):
    """Map each named stock ID to its obtainable ID and shelf."""
    coverage = {}
    for stock_id, item in sorted(item_database.items()):
        if not item["Name"]:
            continue
        shelf, reason = get_shelf(stock_id, item)
        original = stock_id in ORIGINAL_ITEMS
        coverage[stock_id] = {
            "name": item["Name"],
            "campaign_id": stock_id if original else REPLICA_START + stock_id,
            "mode": "original" if original else "replica",
            "shelf": shelf,
            "reason": reason,
        }
    return coverage


def item_archive_records(item_database):
    """Generate collectible records for items tied to stock world mechanics."""
    records = []
    for stock_id, entry in item_archive_coverage(item_database).items():
        if entry["mode"] == "original":
            continue
        item = item_database[stock_id]
        replica_id = entry["campaign_id"]
        description = "Archive replica."
        if item["Description"]:
            description += f" Original catalog entry follows.\n{item['Description']}"
        records.append(dict(
            item, ID=replica_id, SortOrder=replica_id, ScaledOrder=0,
            LocationBiomeID=STARTING_TOWN_BIOME,
            Comments=f"Hollow Star archive replica of stock item {stock_id}.",
            Description=description, Cost=1, MaxCapacity=1,
            IsConsumable=False, IsCombat=False, IsSellable=False, AutoLostAndFound=False,
            AbilityID=None, MapForBiomeID=None, IncreaseMaxCapacityForItemID=None,
            IncreaseMaxCapacityBy=None, SpecialBonus=0,
        ))
    return records


def item_archive_entity(item_database):
    """Offer every stock item through a native shop after the finale."""
    stock = {shelf: [] for shelf in SHELVES}
    for stock_id, entry in item_archive_coverage(item_database).items():
        stock[entry["shelf"]].append({
            "LootType": 1,
            "LootValue": entry["campaign_id"],
            "CostRate": ORIGINAL_RATES.get(stock_id, 100),
            "Condition": cond_default(),
        })
    shelf_choices = [(shelf, index) for index, shelf in enumerate(SHELVES, 1) if stock[shelf]]
    open_archive = [
        say("We keep provisions for the road and copies of the old world's keepsakes. Every replica costs one gold."),
        ask("Which shelf would you like to see?", [*shelf_choices, ("Leave", 0)], ARCHIVE_ANSWER),
        *[branch(cond_number(ARCHIVE_ANSWER, index), [action(5, {"Stock": stock[shelf]})])
          for shelf, index in shelf_choices],
    ]
    steps = [
        action(0),
        branch(cond_flag(FINALE_WON), open_archive,
               [say("We're still sorting the old collections. I'll open the archive when the eight roads are safe.")]),
        action(2),
    ]
    record = entity(99411, tuple(coord(ARCHIVE_POSITION).values()), "THS_ItemArchive",
                    "Archive Keeper", steps, "Actor/Npc_OldManA", STARTING_TOWN_BIOME)
    record["Comments"] = "Post-finale Crystal Project item archive."
    return record
