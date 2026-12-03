"""Cave-to-tree opening regression using the frozen, verified square terrain."""
import copy
import json
from pathlib import Path
import pickle
import sys
import unittest

ROOT = Path(__file__).resolve().parents[1]
sys.path.insert(0, str(ROOT / 'prototype_v010/tools'))
import campaign_prologue as opening
from seamless_campaign import walk_records


class NanHomecomingTests(unittest.TestCase):
    @classmethod
    def setUpClass(cls):
        cls.world = pickle.loads((ROOT/'work/zoned_world_20261119/fresh_world.pkl').read_bytes())
        mod = json.loads((ROOT/'work/nan_homecoming_20261119/Before/Installed/Content/Mods/The Hollow Star v1.0.json').read_text(encoding='utf-8'))
        mod['Entities'] = [r for r in mod['Entities'] if not 114000 <= r['ID'] <= 114010]
        mod['Monsters'] = [r for r in mod['Monsters'] if r['ID'] not in opening.MONSTER_IDS]
        mod['Troops'] = [r for r in mod['Troops'] if r['ID'] not in opening.MONSTER_IDS]
        mod['Sparks'] = [r for r in mod['Sparks'] if r['ID'] != opening.SPARK_ID]
        opening.add_prologue(mod, cls.world)
        cls.row = next(r for r in mod['Entities'] if (r.get('NpcData') or {}).get('Key') == opening.NAN_KEY)
        cls.page = cls.row['NpcData']['Pages'][0]
        cls.actions = cls.page['Actions']

    def test_welcome_happens_inside_the_actual_tree_before_typed_identity(self):
        kinds = [a['ActionType'] for a in self.actions]
        self.assertIn(51, kinds, 'Cave exit currently leaves the player at Lantern Court')
        self.assertLess(kinds.index(51), kinds.index(23))
        teleport = self.actions[kinds.index(51)]['Data']['Offset']
        target = tuple(self.row['Coord'][a] + teleport[a] for a in 'XYZ')
        self.assertEqual(target, tuple(self.world.gaia_design['arrival']))
        self.assertTrue(self.world.is_walkable(target))
        self.assertEqual(self.world.biome_at(*target), 158)
        after = self.actions[kinds.index(23)+1:]
        text = [a['Data']['Message'] for a in after if a['ActionType'] == 65]
        self.assertTrue(any('little girl' in line for line in text))
        self.assertFalse(any("I'm Nan" in line for line in text), 'Do not repeat the spoken introduction')
        self.assertIsNone(self.row['NpcData']['Outfits'][0]['TextureKey'], 'Only the actual HQ Nan should appear')

    def test_control_stays_in_one_queue_until_outside_quintar_handoff(self):
        self.assertEqual(self.page['Context'], 2)
        nodes = list(walk_records(self.actions))
        rides = [a for a in nodes if a.get('ActionType') == 26 and a['Data']['MountType'] == 1]
        self.assertEqual(len(rides), 1, 'The arrival must include the mandatory free mount')
        moves = [a for a in nodes if a.get('ActionType') == 34]
        self.assertTrue(moves)
        target = tuple(self.row['Coord'][a]+moves[-1]['Data']['Offset'][a] for a in 'XYZ')
        self.assertEqual(target, tuple(self.world.gaia_design['first_arrival_walk']['outside_end']))
        for move in moves:
            self.assertEqual(move['Data']['WaitType'], 1)
            self.assertFalse(move['Data']['CollisionFree'])
        for speaker in ('HS_HeadquartersSteward', 'THS_QuintarStable_0'):
            self.assertTrue(any(a.get('ActionType') == 65 and a['Data']['NpcKey'] == speaker for a in nodes))

    def test_voice_ends_at_im_nan_with_identity_reserved_for_dialogue(self):
        plan = json.loads((ROOT/'canon/PROLOGUE.json').read_text())
        self.assertEqual(plan['welcome']['text'], "Easy, dear. You're safe. I'm Nan!")
        self.assertNotIn('little girl', plan['welcome']['text'])


if __name__ == '__main__':
    unittest.main()
