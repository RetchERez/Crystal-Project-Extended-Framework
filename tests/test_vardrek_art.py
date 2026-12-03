import copy
import hashlib
import json
from pathlib import Path
import sys
import unittest

ROOT = Path(__file__).resolve().parents[1]
sys.path.insert(0, str(ROOT / 'prototype_v010/tools'))
from vardrek_art import apply_art, add_package_art, validate_contract, TEXTURE_KEY, OUTPUT_PATH, ART_PATH
from PIL import Image


class VardrekArtTests(unittest.TestCase):
    def setUp(self):
        self.mod = json.loads((ROOT / 'work/ending_and_terrain_20261123/Mod.json').read_text(encoding='utf8'))

    def test_only_visual_fields_and_loader_flag_change(self):
        before = copy.deepcopy(self.mod)
        report = apply_art(self.mod)
        validate_contract(self.mod)
        boss = next(m for m in self.mod['Monsters'] if m['ID'] == 1990)
        old = next(m for m in before['Monsters'] if m['ID'] == 1990)
        for field in ('TexturePath', 'TextureFocusX', 'TextureFocusY', 'TextureBubbleX', 'TextureBubbleY'):
            old[field] = boss[field]
        before['HasCustomContent'] = True
        self.assertEqual(before, self.mod)
        self.assertEqual(report['monster_id'], 1990)
        self.assertEqual(boss['TexturePath'], TEXTURE_KEY)
        self.assertEqual(self.mod['Troops'], before['Troops'])

    def test_stock_texture_and_disabled_loader_fail_contract(self):
        with self.assertRaises(ValueError):
            validate_contract(self.mod)
        apply_art(self.mod)
        self.mod['HasCustomContent'] = False
        with self.assertRaises(ValueError):
            validate_contract(self.mod)

    def test_unique_referenced_payload_and_transparent_dimensions(self):
        manifest = {'outputs': []}
        entries = {}
        add_package_art(manifest, entries)
        add_package_art(manifest, entries)
        self.assertEqual(len(manifest['outputs']), 1)
        output = manifest['outputs'][0]
        self.assertEqual(output['path'], OUTPUT_PATH)
        self.assertEqual(set(entries), {output['payload']})
        self.assertEqual(hashlib.sha256(entries[output['payload']]).hexdigest(), output['sha256'])
        with Image.open(ART_PATH) as image:
            self.assertEqual(image.size, (463, 394))
            self.assertEqual(image.mode, 'RGBA')
            self.assertEqual(image.getchannel('A').getextrema(), (0, 255))
        self.assertEqual(entries[output['payload']], ART_PATH.read_bytes())

    def test_official_builder_registers_before_deriving_ending_texture(self):
        source = (ROOT / 'framework/prepare_hollow_star.py').read_text(encoding='utf8')
        self.assertIn('SEQUENCE=2026120202', source)
        self.assertLess(source.index('vardrek_art=apply_art(lighting_mod)'),
                        source.index("final_boss=next(m for m in lighting_mod['Monsters']"))
        self.assertIn("boss_texture=final_boss['TexturePath']", source)
        provenance = json.loads((ART_PATH.parent / 'provenance.json').read_text(encoding='utf8'))
        self.assertEqual(provenance['output_sha256'], hashlib.sha256(ART_PATH.read_bytes()).hexdigest())
        self.assertFalse(provenance['owned_game_assets_embedded'])


if __name__ == '__main__':
    unittest.main()
