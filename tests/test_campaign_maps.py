"""Automatic native maps do not depend on obtainable inventory charts."""
import copy
from pathlib import Path
import sys
import unittest

sys.path.insert(0, str(Path(__file__).resolve().parents[1] / 'prototype_v010/tools'))


class AutomaticMapDataTests(unittest.TestCase):
    def test_removes_chart_rewards_chests_and_shop_stock_without_touching_other_loot(self):
        from campaign_maps import apply_automatic_maps
        chart = {'ID': 2186, 'MapForBiomeID': 186, 'Cost': 50, 'IsSellable': True}
        grant = {'ActionType': 8, 'Data': {'LootType': 1, 'LootValue': 2186}}
        tonic = {'ActionType': 8, 'Data': {'LootType': 1, 'LootValue': 1800}}
        stock = [{'LootType': 1, 'LootValue': 2186}, {'LootType': 1, 'LootValue': 1800}]
        actions = [copy.deepcopy(grant), copy.deepcopy(tonic), {'ActionType': 5, 'Data': {'Stock': stock}},
                   {'ActionType': 3, 'Data': {'Condition': {'Data': {'VariableKey': 'THS_CHART_2186'}},
                                             'ConditionActionsTrue': [copy.deepcopy(grant)]}}]
        mod = {'Items': [chart], 'Entities': [
            {'ID': 1, 'EntityType': 5, 'TreasureData': {'LootType': 1, 'LootValue': 2186}},
            {'ID': 2, 'EntityType': 5, 'TreasureData': {'LootType': 1, 'LootValue': 1800}},
            {'ID': 3, 'NpcData': {'Pages': [{'Actions': actions}]}}]}
        apply_automatic_maps(mod)
        self.assertEqual([row['ID'] for row in mod['Entities']], [2, 3])
        self.assertEqual(actions, [tonic, {'ActionType': 5, 'Data': {'Stock': [{'LootType': 1, 'LootValue': 1800}]}}])
        self.assertFalse(chart['IsSellable'])
        self.assertEqual(chart['Cost'], 0)
        once = copy.deepcopy(mod)
        apply_automatic_maps(mod)
        self.assertEqual(mod, once)

    def test_updates_obsolete_chart_handout_dialogue_and_keeps_character_map_talk(self):
        from campaign_maps import apply_automatic_maps
        dialogue = {'Message': 'The inner gate is open. Take this castle chart and follow the stairs beneath these walls.'}
        character = {'Message': "Lysandra: I'll bring my charts."}
        forgotten = {'Message': 'Warden: "The inner gate is open. Take this castle chart and..." The rest is missing.'}
        mod = {'Items': [], 'Entities': [dialogue, character, forgotten]}
        apply_automatic_maps(mod)
        self.assertEqual(dialogue['Message'], 'The inner gate is open. Follow the stairs beneath these walls.')
        self.assertEqual(character['Message'], "Lysandra: I'll bring my charts.")
        self.assertNotIn('Take this castle chart',forgotten['Message'])


if __name__ == '__main__':
    unittest.main()
