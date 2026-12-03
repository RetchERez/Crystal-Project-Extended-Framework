"""Harmless visible marker, including the actual unmodified native loader."""
import hashlib
import importlib.util
import json
from pathlib import Path
import subprocess
import tempfile
import unittest

ROOT = Path(__file__).resolve().parents[2]
GAME = Path('C:/Program Files (x86)/Steam/steamapps/common/Crystal Project')
STEAM_HASH = '718e43e25668c373247c56e32f2028b8a5cef3d80deb0517d628881d9f09158e'


def module():
    spec = importlib.util.spec_from_file_location('hollow_star_marker', ROOT / 'framework/marker.py')
    result = importlib.util.module_from_spec(spec)
    spec.loader.exec_module(result)
    return result


class MarkerTests(unittest.TestCase):
    def test_minimal_native_metadata_has_distinct_fixed_identity_and_no_payload(self):
        marker = module()
        with tempfile.TemporaryDirectory() as temp:
            path = Path(temp) / 'The Hollow Star.json'
            metadata = marker.produce(path)
            raw = path.read_bytes()
            record = json.loads(raw)
            self.assertEqual(record['ID'], '779423f9-8781-480d-9d0a-5faf6812d047')
            self.assertNotEqual(record['ID'], 'c9ae41e4-b58e-4979-a186-5e6bf667e4ac')
            self.assertEqual(record['Title'], 'The Hollow Star (requires Extended Framework)')
            self.assertEqual(record['Author'], 'RetchERezzed')
            self.assertIn('normal Steam Play stays vanilla', record['Description'])
            self.assertIn('save', record['Description'].lower())
            self.assertEqual(set(record), {'ID', 'Title', 'Description', 'Author', 'Version',
                                           'EditorVersion', 'Timestamp', 'System',
                                           'Abilities', 'Animations', 'Biomes', 'Difficulties',
                                           'Equipment', 'Genders', 'Items', 'Jobs', 'Monsters',
                                           'Passives', 'Recipes', 'Sparks', 'Statuses', 'Troops', 'Entities'})
            for name in marker.EMPTY_TABLES:
                self.assertEqual(record[name], [])
            self.assertIsNone(record['System'])
            self.assertEqual(list(Path(temp).iterdir()), [path])
            self.assertEqual(metadata['id'], record['ID'])
            self.assertEqual(metadata['sha256'], hashlib.sha256(raw).hexdigest())
            marker.produce(path)
            self.assertEqual(path.read_bytes(), raw)

    @unittest.skipUnless((GAME / 'Crystal Project.exe').is_file(), 'owned Steam installation unavailable')
    def test_unmodified_native_loader_and_apply_leave_stock_gameplay_unchanged(self):
        marker = module()
        # Windows may briefly hold a completed CLR fixture executable for scanning.
        with tempfile.TemporaryDirectory(prefix='harmless marker ', ignore_cleanup_errors=True) as temp:
            area = Path(temp)
            path = area / 'Mods/The Hollow Star.json'
            marker.produce(path)
            exe = GAME / 'Crystal Project.exe'
            self.assertEqual(hashlib.sha256(exe.read_bytes()).hexdigest(), STEAM_HASH)
            protected = [exe, *sorted((GAME / 'Content/Database').rglob('*')),
                         *sorted((GAME / 'Content/Worlds').rglob('*'))]
            before = {str(p): hashlib.sha256(p.read_bytes()).hexdigest()
                      for p in protected if p.is_file()}
            fixture = area / 'NativeHarmlessMarker.exe'
            compiler = Path('C:/Program Files/dotnet/sdk/9.0.319/Roslyn/bincore/csc.dll')
            references = Path('C:/Program Files (x86)/Reference Assemblies/Microsoft/Framework/.NETFramework/v4.8')
            command = ['dotnet', str(compiler), '/nologo', '/target:exe', '/platform:x64',
                       '/out:' + str(fixture), '/r:' + str(references / 'mscorlib.dll'),
                       '/r:' + str(references / 'System.dll'), '/r:' + str(references / 'System.Core.dll'),
                       str(ROOT / 'framework/tests/NativeHarmlessMarker.cs')]
            compiled = subprocess.run(command, capture_output=True, text=True, timeout=30)
            self.assertEqual(compiled.returncode, 0, compiled.stdout + compiled.stderr)
            result = subprocess.run([str(fixture), str(exe), str(path)], capture_output=True,
                                    text=True, timeout=60,
                                    creationflags=getattr(subprocess, 'CREATE_NO_WINDOW', 0))
            self.assertEqual(result.returncode, 0, result.stdout + result.stderr)
            self.assertIn('PASS native header visible', result.stdout)
            self.assertIn('PASS selected marker leaves stock gameplay unchanged', result.stdout)
            self.assertIn('PASS marker metadata cannot satisfy Hollow Star campaign identity', result.stdout)
            self.assertEqual(before, {name: hashlib.sha256(Path(name).read_bytes()).hexdigest()
                                      for name in before})
            self.assertEqual(list(path.parent.iterdir()), [path])


if __name__ == '__main__':
    unittest.main()
