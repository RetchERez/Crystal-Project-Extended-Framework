"""Bounded route-survey removal without changing entity placement or conditions."""
import copy
import sys
import unittest
from pathlib import Path

sys.path.insert(0, str(Path(__file__).resolve().parents[1] / 'prototype_v010/tools'))
from story_finish_v1 import apply_story_finish


def fixture():
    entities = []
    for identifier, suffix in ((107010, 'giver'), (107011, 'site'), (107012, 'site2')):
        entities.append({'ID': identifier, 'Coord': {'X': identifier, 'Y': 7, 'Z': 8},
                         'DoorData': None, 'Comments': 'keep', 'NpcData': {
            'Key': 'THS_SideQuest_Glasswind_' + suffix,
            'Outfits': [{'Name': 'keep', 'Condition': {'keep': True}, 'PlayerCollision': 3}],
            'Pages': [{'Condition': {'ConditionType': 0, 'Data': None, 'IsNegation': False},
                       'TriggerType': 0, 'Actions': [
                           {'ActionType': 6, 'Data': {'VariableKey': 'THS_SideQuest_Glasswind_Done'}},
                           {'ActionType': 8, 'Data': {'LootType': 3, 'LootValue': 90}}]}]}})
    entities.append({'ID': 42, 'NpcData': {'Key': 'Nan', 'Pages': [{'Actions': []}]}})
    return {'Entities': entities, 'System': {'keep': True}}


class StoryFinishTests(unittest.TestCase):
    def test_removes_objectives_rewards_and_preserves_every_other_field(self):
        mod = fixture()
        original = copy.deepcopy(mod)
        report = apply_story_finish(mod)
        self.assertEqual(report['entityIds'], [107010, 107011, 107012])
        self.assertTrue(report['conditionsPreserved'])
        for before, after in zip(original['Entities'][:3], mod['Entities'][:3]):
            actions = after['NpcData']['Pages'][0]['Actions']
            self.assertEqual(actions[0], {'ActionType': 0, 'Data': None})
            self.assertEqual(actions[-1], {'ActionType': 2, 'Data': None})
            self.assertTrue(all(a['ActionType'] == 1 for a in actions[1:-1]))
            self.assertIn(len(actions[1:-1]), (1, 2))
            for action in actions[1:-1]:
                self.assertNotIn('survey', action['Data']['Message'].lower())
                self.assertEqual(action['Data']['Choices'], [])
            after['NpcData']['Pages'][0]['Actions'] = before['NpcData']['Pages'][0]['Actions']
            self.assertEqual(after, before)
        self.assertEqual(mod, original)

    def test_refuses_external_flag_reference_before_any_mutation(self):
        mod = fixture()
        mod['System']['journal'] = 'THS_SideQuest_Glasswind_Done'
        original = copy.deepcopy(mod)
        with self.assertRaises(ValueError):
            apply_story_finish(mod)
        self.assertEqual(mod, original)

    def test_refuses_missing_target_before_any_mutation(self):
        mod = fixture()
        mod['Entities'].pop(1)
        original = copy.deepcopy(mod)
        with self.assertRaises(ValueError):
            apply_story_finish(mod)
        self.assertEqual(mod, original)

    def test_all_pages_cleaned_and_idempotent(self):
        mod = fixture()
        mod['Entities'][0]['NpcData']['Pages'].append(copy.deepcopy(mod['Entities'][0]['NpcData']['Pages'][0]))
        apply_story_finish(mod)
        once = copy.deepcopy(mod)
        report = apply_story_finish(mod)
        self.assertEqual(mod, once)
        self.assertEqual(report['pageCount'], 4)


if __name__ == '__main__':
    unittest.main()
