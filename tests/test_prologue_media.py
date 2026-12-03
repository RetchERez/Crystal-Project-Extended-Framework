"""Offline installation must supply every configured cinematic track and image."""
import hashlib
import json
from pathlib import Path
import sys
import tempfile
import unittest

ROOT = Path(__file__).resolve().parents[1]
sys.path.insert(0, str(ROOT / 'prototype_v010/tools'))


class PrologueMediaTests(unittest.TestCase):
    def test_offline_install_is_complete_and_repeatable(self):
        from campaign_audio import install
        audio = json.loads((ROOT / 'assets/prologue/mixed/mix.json').read_text())['scenes']
        with tempfile.TemporaryDirectory() as temporary:
            game, target = Path(temporary) / 'stock', Path(temporary) / 'private'
            (game / 'Content/Audio').mkdir(parents=True)
            original = 'MusicCue=BattleFinal\nTitle=Native\nArtist=Native\nPlayStart=0.0\nVolume=1.0\n'
            (game / 'Content/Audio/bgm.config').write_text(original)
            install(game, target)
            first = (target / 'Content/Audio/bgm.config').read_bytes()
            install(game, target)
            self.assertEqual(first, (target / 'Content/Audio/bgm.config').read_bytes())
            self.assertEqual((game / 'Content/Audio/bgm.config').read_text(), original)
            config = first.decode('utf-8')
            self.assertEqual(config.count('MusicCue=HSPrologue'),7)
            self.assertTrue((target / 'Content/Textures/HSPrologue/scene_4.png').exists())
            self.assertEqual(len(list((target/'Content/Textures/HSPrologue').glob('scene_*.png'))),7)
            self.assertFalse((target/'Content/Textures/HSPrologue/scene_7.png').exists())
            timing = json.loads((ROOT / 'canon/PROLOGUE_TIMING.json').read_text())['scenes']
            self.assertEqual([scene['image_index'] for scene in timing],list(range(7)))
            self.assertFalse((target/'Content/Textures/HSPrologue/scene_9.png').exists())
            for scene in audio:
                index = scene['index']
                clip = target / 'Content/Audio/BGM' / scene['path']
                image_index = timing[index]['image_index']
                picture = target / f'Content/Textures/HSPrologue/scene_{image_index}.png'
                self.assertEqual(hashlib.sha256(clip.read_bytes()).hexdigest(), scene['sha256'])
                self.assertTrue(picture.exists())
                self.assertIn(f"Path={scene['path']}", config.splitlines())

    def test_original_steam_target_is_rejected(self):
        from prologue_media import install
        with self.assertRaisesRegex(ValueError, 'private copy'):
            install(Path('C:/Program Files (x86)/Steam/steamapps/common/Crystal Project'))


if __name__ == '__main__':
    unittest.main()
