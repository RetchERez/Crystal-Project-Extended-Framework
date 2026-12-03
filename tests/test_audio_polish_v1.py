"""Regressions for music coverage without touching ambience/combat/story."""
import copy
import importlib.util
import json
from pathlib import Path
import sys
import unittest
import zipfile

ROOT=Path(__file__).resolve().parents[1]
sys.path.insert(0,str(ROOT/'prototype_v010/tools'))
from audio_polish_v1 import apply_music

class AudioPolishV1Tests(unittest.TestCase):
    @classmethod
    def setUpClass(cls):
        with zipfile.ZipFile(ROOT/'work/extended_framework_20261120/NativeHollowStar/Hollow Star.hspack') as z:
            m=json.loads(z.read('manifest.json'))
            cls.original=json.loads(z.read(next(o for o in m['outputs']if o['path']=='Content/Mods/The Hollow Star v1.0.json')['payload']))
            cls.config=z.read(next(o for o in m['outputs']if o['path']=='Content/Audio/bgm.config')['payload']).decode('utf8').replace('\r\n','\n')
    def test_all_active_places_have_exploration_music_and_only_music_changes(self):
        mod=copy.deepcopy(self.original);receipt=apply_music(mod)
        for b in mod['Biomes']:
            self.assertIsNotNone(b['MusicCue'],b['Name'])
        expected={b['ID']for b in self.original['Biomes']if b['MusicCue']is None}
        self.assertEqual(len(expected),21)
        expected.add(186)
        self.assertEqual({r['biome_id']for r in receipt['changes']},expected)
        byid={b['ID']:b for b in mod['Biomes']}
        for b in self.original['Biomes']:
            byid[b['ID']]['MusicCue']=b['MusicCue']
        self.assertEqual(mod,self.original)
        cave=next(r for r in receipt['changes']if r['biome_id']==186)
        self.assertEqual((cave['before'],cave['after']),(32,54))
    def test_reapplication_is_idempotent(self):
        mod=copy.deepcopy(self.original);apply_music(mod);before=copy.deepcopy(mod)
        self.assertEqual(apply_music(mod)['changes'],[])
        self.assertEqual(mod,before)
    def test_missing_or_unexpected_biome_fails_before_any_mutation(self):
        for changed in ('missing','conflict'):
            mod=copy.deepcopy(self.original)
            if changed=='missing':mod['Biomes']=[b for b in mod['Biomes']if b['ID']!=184]
            else:next(b for b in mod['Biomes']if b['ID']==184)['MusicCue']=32
            before=copy.deepcopy(mod)
            with self.assertRaises(ValueError):apply_music(mod)
            self.assertEqual(mod,before)
    def test_selected_music_is_owned_native_and_varied(self):
        mod=copy.deepcopy(self.original);receipt=apply_music(mod)
        self.assertGreaterEqual(len({r['after']for r in receipt['changes']}),10)
        for r in receipt['changes']:
            self.assertIn('MusicCue='+r['enum']+'\n',self.config)
            self.assertIn('Title='+r['title']+'\n',self.config)
            self.assertLess(r['after'],96)

if __name__=='__main__':unittest.main()
