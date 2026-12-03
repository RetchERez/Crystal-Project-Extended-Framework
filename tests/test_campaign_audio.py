import json
import sys
import unittest
from pathlib import Path

ROOT = Path(__file__).resolve().parents[1]
sys.path.insert(0, str(ROOT / 'prototype_v010/tools'))


class CampaignAudioTests(unittest.TestCase):
    def test_all_maps_have_distinct_intent_and_safe_cues(self):
        from campaign_audio import routes
        from world_preview import Overworld
        world = Overworld()
        data = routes(world)
        self.assertEqual(set(data), set(world.local_map_ids.values()) | set(world.realm_biome_ids.values()) | {185})
        self.assertEqual(data[158]['ambience'], 125)
        self.assertEqual(data[158]['music'], 32)
        self.assertEqual(data[183]['music'], 40)
        self.assertIsNone(data[184]['music'])
        self.assertEqual(data[185]['music'], 42)
        self.assertTrue(all(row['ambience'] == 96 or 112 <= row['ambience'] <= 126 for row in data.values()))
        self.assertTrue(all(row['battle'] < 96 and row['boss'] < 96 for row in data.values()))
        self.assertGreaterEqual(len({row['music'] for row in data.values()}), 8)

    def test_approved_prompts_and_ids(self):
        clips = json.loads((ROOT / 'canon/AMBIENCE_LOOPS.json').read_text())
        self.assertEqual(len(clips), 15)
        self.assertEqual(len({clip['key'] for clip in clips}), 15)
        self.assertEqual([clip['cue'] for clip in clips], list(range(112, 127)))
        self.assertTrue(all(len(clip['prompt']) <= 450 and 0 < clip['volume'] < .4 for clip in clips))

    def test_config_preserves_native_credits_and_sets_background_loops(self):
        from campaign_audio import build_config
        clips = json.loads((ROOT / 'canon/AMBIENCE_LOOPS.json').read_text())
        original = 'MusicCue=BattleFinal\nTitle=Native title\nArtist=Native artist\nPlayStart=0.0\nLoopStart=86.236\nLoopEnd=227.459\nVolume=1.1\n'
        built = build_config(original, clips)
        self.assertIn('Artist=Native artist', built)
        self.assertIn('PlayStart=86.236', built)
        self.assertEqual(built.count('AmbienceCue=HS_'), 15)
        self.assertEqual(built.count('LoopEnd=20.000'), 15)
        self.assertIn('Path=HollowStar/forest.mp3', built)


if __name__ == '__main__':
    unittest.main()
