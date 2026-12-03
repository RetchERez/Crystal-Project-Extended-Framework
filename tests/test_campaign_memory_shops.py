"""Regional shop locks are live per-stock native conditions, never NPC pages."""
import copy
import sys
import unittest
from pathlib import Path
from unittest.mock import patch

sys.path.insert(0, str(Path(__file__).resolve().parents[1] / 'prototype_v010/tools'))
from campaign_data import gear_id, lore, outer_flag, seal_flag
from campaign_shops import shop, EQUIPMENT_LEVELS, ITEM_LEVELS
from entity_authoring import entity, branch, cond_flag, cond_default, action


def evaluate(condition, flags, levels):
    tag, data = condition['ConditionType'], condition['Data']
    if tag == 0:
        result = True
    elif tag == 2:
        assert data['Op'] == 0
        result = evaluate(data['LHS'], flags, levels) and evaluate(data['RHS'], flags, levels)
    elif tag == 3:
        result = data['VariableKey'] in flags
    elif tag == 12:
        result = max(levels, default=1) >= data['Count']
    else:
        raise AssertionError(tag)
    return result != condition['IsNegation']


class RegionalShopTest(unittest.TestCase):
    def setUp(self):
        from campaign_memory_shops import apply_regional_shop_gates
        self.apply = apply_regional_shop_gates

    def gated(self, realm, service=None):
        row = entity(1, (1, 1, 1), 'test_' + realm, 'Merchant', [service or shop()])
        with patch('campaign_memory.region_for_entity', return_value=realm):
            self.apply([row], object())
        return row['NpcData']['Pages'][0]['Actions'][0]['Data']['Stock']

    def test_eight_realms_require_their_own_first_victory_and_old_level(self):
        realms = lore()['realms']
        basics = {(2, gear_id(kind)) for kind in range(19)} | {(1, i) for i in (1800, 1801, 1802, 1810)}
        for realm, story in realms.items():
            stocks = self.gated(realm)
            local = outer_flag(story)
            wrong = {outer_flag(r) for name, r in realms.items() if name != realm} | {seal_flag(realm)}
            for level in (1, 5, 8, 11, 15, 99):
                with self.subTest(realm=realm, level=level):
                    def available(flags):
                        return {(s['LootType'], s['LootValue']) for s in stocks if evaluate(s['Condition'], flags, [level])}
                    self.assertEqual(available(set()), basics)
                    self.assertEqual(available(wrong), basics)
                    unlocked = available({local})
                    for tier, gate in enumerate(EQUIPMENT_LEVELS):
                        for kind in range(19):
                            self.assertEqual((2, gear_id(kind, tier)) in unlocked, level >= gate)
                    for identifier, gate in ITEM_LEVELS.items():
                        self.assertEqual((1, identifier) in unlocked, level >= gate)

    def test_same_spawned_stock_rechecks_flags_and_benched_company_levels(self):
        stock = self.gated('Thornwake')
        advanced = next(s for s in stock if s['LootValue'] == gear_id(0, 3))
        flags = set()
        self.assertFalse(evaluate(advanced['Condition'], flags, [1, 99]))
        flags.add(outer_flag(lore()['realms']['Thornwake']))
        self.assertTrue(evaluate(advanced['Condition'], flags, [1, 99]))
        self.assertFalse(evaluate(advanced['Condition'], flags, [1]))
        flags.clear()
        self.assertFalse(evaluate(advanced['Condition'], flags, [99]))

    def test_nested_racks_and_specialties_preserve_pages_order_prices_and_existing_gates(self):
        for kinds, supplies in ((range(11), False), (range(11, 19), False), ((), True), (range(19), True)):
            service = shop(kinds, supplies=supplies)
            row = entity(1, (1, 1, 1), 'test', 'Merchant', [branch(cond_flag('BUILT'), [service])])
            before = copy.deepcopy(row)
            with patch('campaign_memory.region_for_entity', return_value='Glasswind'):
                self.apply([row], object())
                once = copy.deepcopy(row)
                self.apply([row], object())
            self.assertEqual(row, once, 'Applying twice must not stack gates')
            old_page, new_page = before['NpcData']['Pages'][0], row['NpcData']['Pages'][0]
            self.assertEqual(old_page['Condition'], new_page['Condition'])
            self.assertEqual(new_page['Actions'][0]['Data']['Condition'], old_page['Actions'][0]['Data']['Condition'])
            actual = new_page['Actions'][0]['Data']['ConditionActionsTrue'][0]['Data']['Stock']
            expected = service['Data']['Stock']
            self.assertEqual([(s['LootType'], s['LootValue'], s['CostRate']) for s in actual],
                             [(s['LootType'], s['LootValue'], s['CostRate']) for s in expected])

    def test_nonbasic_racks_gate_without_touching_other_purchase_types(self):
        stock = [dict(LootType=kind, LootValue=value, CostRate=75, Condition=cond_default())
                 for kind, value in ((2, 6123), (1, 2999), (1, 263), (0, 1))]
        result = self.gated('Duskwater', action(5, {'Stock': stock}))
        self.assertEqual([s['Condition']['ConditionType'] for s in result], [2, 2, 0, 0])
        self.assertTrue(all(s['CostRate'] == 75 for s in result))

    def test_interior_biomes_and_opening_towns_use_authored_region_before_surface_territory(self):
        from campaign_memory import first_demon_flag
        from seamless_world import INNER_BIOMES, TOWN_BIOMES
        class World:
            size = 1024
            def region_at(self, x, z):
                return 'Emberfall'
        assignments = list(INNER_BIOMES.items()) + list(TOWN_BIOMES.items())
        assignments += [('Thornwake', 158), ('Thornwake', 183)]
        for realm, biome in assignments:
            row = entity(1, (1, 1, 1), 'unlabeled_rack', 'Merchant', [shop()], biome=biome)
            self.apply([row], World())
            stock = row['NpcData']['Pages'][0]['Actions'][0]['Data']['Stock']
            advanced = next(s for s in stock if s['LootValue'] == gear_id(0, 3))
            self.assertTrue(evaluate(advanced['Condition'], {first_demon_flag(realm)}, [99]))
            if realm != 'Emberfall':
                self.assertFalse(evaluate(advanced['Condition'], {first_demon_flag('Emberfall')}, [99]))


if __name__ == '__main__':
    unittest.main()
