import copy
import json
from pathlib import Path
import sys
import unittest

ROOT = Path(__file__).resolve().parents[1]
sys.path.insert(0, str(ROOT / 'prototype_v010/tools'))
from campaign_data import read_database


class EncounterVarietyTests(unittest.TestCase):
    @classmethod
    def setUpClass(cls):
        from encounter_variety import apply_variety, REGIONS
        cls.apply = staticmethod(apply_variety)
        cls.regions = REGIONS
        cls.original = json.loads((ROOT/'work/monster_variety_20261120/Baseline/mod.json').read_text(encoding='utf-8-sig'))
        game = Path('C:/Program Files (x86)/Steam/steamapps/common/Crystal Project')
        cls.stock = read_database(game, 'monster')
        cls.abilities = read_database(game, 'ability')
        cls.result, cls.report = cls.apply(cls.original, cls.stock, cls.abilities)

    def test_actual_map_uses_every_new_species_and_group(self):
        report = self.report
        self.assertEqual(len(report['new_monsters']), 64)
        self.assertGreaterEqual(len(report['placed_groups']), 112)
        self.assertEqual(set(report['new_monsters']), set(report['placed_new_monsters']))
        self.assertEqual(set(report['new_groups']), set(report['placed_groups']))
        for region in report['regions']:
            self.assertEqual(region['species'], 10)
            self.assertGreaterEqual(region['outdoor_groups'], 6)
            self.assertGreaterEqual(region['dungeon_groups'], 8)

    def test_preserves_coordinates_bosses_tutorial_and_events(self):
        changed = set(self.report['changed_entities'])
        for before, after in zip(self.original['Entities'], self.result['Entities']):
            self.assertEqual(before['ID'], after['ID'])
            if before['ID'] not in changed:
                self.assertEqual(before, after)
            else:
                clean = copy.deepcopy(after)
                clean['Comments'] = before['Comments']
                clean['SparkData']['TroopPages'] = before['SparkData']['TroopPages']
                self.assertEqual(before, clean)
        for key in self.original:
            if key not in ('Monsters', 'Abilities', 'Troops', 'Entities'):
                self.assertEqual(self.original[key], self.result[key])
        self.assertEqual(self.report['placed_bosses'], [1902,1912,1922,1932,1942,1952,1962,1972,1990])

    def test_native_moves_are_bounded_and_assets_exist(self):
        monsters = {x['ID']:x for x in self.result['Monsters']}
        abilities = {**self.abilities, **{x['ID']:x for x in self.result['Abilities']}}
        for id in self.report['new_monsters']:
            m = monsters[id]
            self.assertFalse(m['IsBoss'] or m['IsPvp'])
            self.assertTrue(m['TexturePath'])
            self.assertEqual(m['StatMods'], [])
            for step in m['Actions']:
                a = abilities[step['AbilityID']]
                self.assertEqual(a['Target'], 0)
                self.assertEqual(a['Scope'], 0)
                self.assertEqual(a['AbilityMods'], [])
                self.assertLessEqual(a['BasePower'], 60)
                self.assertEqual(a['TargetStatuses'], [])
        for group in self.result['Troops']:
            if group['ID'] in self.report['new_groups']:
                self.assertTrue(1 <= len(group['Members']) <= 2)

    def test_all_ten_coast_patrols_use_separate_shore_formations(self):
        coast = [p for p in self.report['placements'] if 122000 <= p['entity'] < 122250]
        self.assertEqual(len(coast), 10)
        self.assertEqual({p['habitat'] for p in coast}, {'coast'})
        self.assertTrue(all(p['group']%20 in (14,15) for p in coast))
        self.assertEqual(len({p['group'] for p in coast}), 10)

    def test_deterministic_idempotent_and_no_source_mutation(self):
        before = copy.deepcopy(self.original)
        again, _ = self.apply(self.original, self.stock, self.abilities)
        twice, _ = self.apply(self.result, self.stock, self.abilities)
        self.assertEqual(again, self.result)
        self.assertEqual(twice, self.result)
        self.assertEqual(before, self.original)


if __name__ == '__main__':
    unittest.main()
