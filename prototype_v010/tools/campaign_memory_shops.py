"""Require the merchant's regional first demon before advanced shop sales.

Only stock conditions change. NPC pages can cache at spawn, whereas native
shops reevaluate each stock condition whenever their inventory is opened.
Existing level gates, stock order, prices and specialty categories survive.
"""
from __future__ import annotations

from campaign_data import gear_id
from entity_authoring import cond_default, cond_flag

# The custom recovery provisions and Ninja scroll stay available before a
# local victory. Original equivalents are retained for legacy reagent racks.
BASIC_ITEM_IDS = frozenset((1800, 1801, 1802, 1810, 18, 47, 2, 263))
BASIC_EQUIPMENT_IDS = frozenset(gear_id(kind, 0) for kind in range(19))


def _shops(value):
    if isinstance(value, dict):
        if value.get('ActionType') == 5:
            yield value['Data']
        else:
            for child in value.values():
                yield from _shops(child)
    elif isinstance(value, list):
        for child in value:
            yield from _shops(child)


def _has_required_flag(condition, key):
    """Only a positive AND requirement counts; an OR arm cannot enforce it."""
    if condition.get('IsNegation'):
        return False
    data = condition.get('Data') or {}
    if condition.get('ConditionType') == 3:
        return data.get('VariableKey') == key and data.get('Scope') == 2
    if condition.get('ConditionType') == 2 and data.get('Op') == 0:
        return any(_has_required_flag(data[side], key) for side in ('LHS', 'RHS'))
    return False


def apply_regional_shop_gates(records, world):
    """Mutate authored entities and return the number of newly gated rows.

    Lantern Court and Gaia use their Thornwake home region through the common
    resolver. No other region's victory, inner seal, company level or cached
    NPC page can substitute for that merchant's first-demon victory.
    """
    from campaign_memory import first_demon_flag, region_for_entity

    changed = 0
    for row in records:
        shops = list(_shops(row.get('NpcData')))
        if not shops:
            continue
        key = first_demon_flag(region_for_entity(row, world))
        for shop in shops:
            for stock in shop['Stock']:
                kind, identifier = stock['LootType'], stock['LootValue']
                if kind not in (1, 2):
                    continue
                if identifier in (BASIC_ITEM_IDS if kind == 1 else BASIC_EQUIPMENT_IDS):
                    continue
                previous = stock.get('Condition') or cond_default()
                if _has_required_flag(previous, key):
                    continue
                stock['Condition'] = {
                    'ConditionType': 2, 'Data': {'LHS': previous, 'Op': 0, 'RHS': cond_flag(key)},
                    'IsNegation': False,
                }
                changed += 1
    return changed
