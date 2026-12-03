"""Keep freely accessible regional caches within the initial basic stock tier.

Native TreasureData has one unconditional loot value. Advanced stock is earned
through local victory shops and battle rewards; caches retain their gear kind.
"""
from seamless_world import STYLES, TOWN_BIOMES, DUNGEON_BIOMES, INNER_BIOMES

REGIONAL_BIOMES = (frozenset(style[5] for style in STYLES.values()) |
                   frozenset(TOWN_BIOMES.values()) | frozenset(DUNGEON_BIOMES.values()) |
                   frozenset(INNER_BIOMES.values()))
BASIC_SUPPLIES = {1803: 1800, 1804: 1801}


def apply_basic_regional_cache_loot(mod):
    """Remap only regional chest payloads; return the exact changed-ID receipt.

    Preserve chest placement/style/count, unique relics, finale caches and all
    scripted rewards. Reapplying the policy is harmless.
    """
    changes = []
    for row in mod.get('Entities', []):
        loot = row.get('TreasureData')
        if not loot or row.get('BiomeID') not in REGIONAL_BIOMES:
            continue
        old = loot['LootValue']
        new = old
        if loot['LootType'] == 2 and 1840 <= old <= 1898 and (old - 1820) % 20 < 19:
            new = 1820 + (old - 1820) % 20
        elif loot['LootType'] == 1:
            new = BASIC_SUPPLIES.get(old, old)
        if new != old:
            loot['LootValue'] = new
            changes.append({'entity_id': row['ID'], 'biome_id': row['BiomeID'],
                            'loot_type': loot['LootType'], 'before': old, 'after': new})
    return changes
