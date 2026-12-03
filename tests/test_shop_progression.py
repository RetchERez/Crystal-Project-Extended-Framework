import sys
import unittest
from pathlib import Path
sys.path.insert(0, str(Path(__file__).resolve().parents[1] / 'prototype_v010/tools'))


class ShopProgressionTest(unittest.TestCase):
    def test_level_boundaries_and_full_class_coverage(self):
        from campaign_shops import EQUIPMENT_LEVELS, ITEM_LEVELS, shop
        from campaign_data import gear_id
        stock = shop()['Data']['Stock']
        self.assertEqual(len(stock), 82)
        self.assertEqual(len({(row['LootType'], row['LootValue']) for row in stock}), len(stock))
        for level in (1, 4, 5, 7, 8, 10, 11, 14, 15, 99):
            live = {(row['LootType'], row['LootValue']) for row in stock if row['Condition']['Data']['Count'] <= level}
            for kind in range(19):
                for tier, gate in enumerate(EQUIPMENT_LEVELS):
                    self.assertEqual((2, gear_id(kind, tier)) in live, level >= gate)
            for identifier, gate in ITEM_LEVELS.items():
                self.assertEqual((1, identifier) in live, level >= gate)
        self.assertTrue(all(row['CostRate'] == 100 and row['Condition']['ConditionType'] == 12 for row in stock))

    def test_town_stock_is_shared_and_specialties_are_subsets(self):
        from campaign_events import shop
        from campaign_headquarters import equipment_stock, item_stock
        common = shop([0], 'ignored_region_flag')['Data']['Stock']
        self.assertEqual(common, shop([8, 10], None)['Data']['Stock'])
        for action in (equipment_stock(range(11)), equipment_stock(range(11, 19)), item_stock()):
            self.assertTrue(all(row in common for row in action['Data']['Stock']))


if __name__ == '__main__':
    unittest.main()
