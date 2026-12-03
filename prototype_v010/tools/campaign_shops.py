"""One level-based stock pool for all practical campaign merchants."""
import json
from pathlib import Path
from entity_authoring import action

SPEC = json.loads((Path(__file__).resolve().parents[2] / 'canon/SHOP_PROGRESSION.json').read_text(encoding='utf-8'))
EQUIPMENT_LEVELS = tuple(SPEC['equipment_levels'])
ITEM_LEVELS = {int(key): value for key, value in SPEC['item_levels'].items()}


def level_condition(level):
    # Native CheckHighestMemberLevel uses ConditionDataInventory.Count.
    return {'ConditionType': 12, 'Data': {'LootType': 0, 'LootValue': 0, 'Count': level, 'Redirect': False},
            'IsNegation': False}


def equipment_stock(kinds=range(19)):
    from campaign_data import gear_id
    return [dict(LootType=2, LootValue=gear_id(kind, tier), CostRate=100,
                 Condition=level_condition(level))
            for tier, level in reversed(list(enumerate(EQUIPMENT_LEVELS))) for kind in kinds]


def item_stock():
    return [dict(LootType=1, LootValue=identifier, CostRate=100, Condition=level_condition(level))
            for identifier, level in sorted(ITEM_LEVELS.items(), key=lambda pair: (-pair[1], -pair[0]))]


def shop(kinds=range(19), *, supplies=True):
    return action(5, {'Stock': equipment_stock(kinds) + (item_stock() if supplies else [])})
