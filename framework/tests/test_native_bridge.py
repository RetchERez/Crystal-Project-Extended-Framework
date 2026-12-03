"""Exercise owned native menu methods by reflection, never a game entrypoint."""
import hashlib
import importlib.util
import json
from pathlib import Path
import shutil
import subprocess
import tempfile
import unittest

ROOT = Path(__file__).resolve().parents[2]
STOCK = '4b3887af-245f-4bee-8356-33c0ec6e3e3a'
HS = 'c9ae41e4-b58e-4979-a186-5e6bf667e4ac'
ADDON = 'f6b014b7-086e-4ea3-9436-83f622330202'
NOTICE = '779423f9-8781-480d-9d0a-5faf6812d047'
GAME = Path('C:/Program Files (x86)/Steam/steamapps/common/Crystal Project')
PRIVATE = Path(__import__('os').environ.get('HOLLOW_STAR_RUNTIME', str(Path.home() / 'HollowStar-Developer-Runtime')))


class NativeBridgeTests(unittest.TestCase):
    @classmethod
    def setUpClass(cls):
        spec = importlib.util.spec_from_file_location('native_bridge_build', ROOT / 'framework/build_runtime.py')
        cls.builder = importlib.util.module_from_spec(spec); spec.loader.exec_module(cls.builder)
        cls.binaries = cls.builder.build()
        cls.temp = tempfile.TemporaryDirectory(prefix='native bridge compiled ')
        cls.addClassCleanup(cls.temp.cleanup)
        cls.compiled = Path(cls.temp.name)
        cls.harness = cls.builder.compile_cs(cls.compiled / 'NativeBridgeHarness.exe',
            [ROOT / 'framework/tests/native_bridge_fixtures/NativeBridgeHarness.cs'])
        cls.patched = {}
        for name, directory in [('stock', GAME), ('hollowstar', PRIVATE)]:
            source = directory / 'Crystal Project.exe'
            before = hashlib.sha256(source.read_bytes()).hexdigest()
            output = cls.compiled / (name + '.exe')
            result = subprocess.run([str(cls.binaries['bootstrap']), str(source), str(output),
                                     str(cls.binaries['runtime'])], capture_output=True, text=True, timeout=30)
            assert result.returncode == 0, result.stdout + result.stderr
            assert hashlib.sha256(source.read_bytes()).hexdigest() == before
            cls.patched[name] = output

    def setUp(self):
        self.temp = tempfile.TemporaryDirectory(prefix='native bridge state ')
        self.addCleanup(self.temp.cleanup)
        self.area = Path(self.temp.name)
        for key in ('api', 'runtime'):
            shutil.copy2(self.binaries[key], self.area)
        self.catalog = dict(schema=1, currentCampaign=HS, currentMods=[ADDON], packages=[
            dict(id=STOCK, title='Crystal Project', version='1.7', kind='campaign'),
            dict(id=HS, title='Hollow Star', version='1.0', kind='campaign'),
            dict(id=ADDON, title='Example Add-on', version='1.0', kind='plugin')])
        notices = self.area / 'Framework/Native Catalog'
        notices.mkdir(parents=True)
        for package in self.catalog['packages']:
            (notices / (package['id'] + '.json')).write_text(json.dumps(dict(ID=package['id'],
                Title=package['title'], Version=package['version'], Author='Fixture', Description='Native notice',
                EditorVersion=35)), encoding='utf-8')

    def run_fixture(self, mode, engine='stock', campaign=None, mods=None):
        if campaign is not None: self.catalog['currentCampaign'] = campaign
        if mods is not None: self.catalog['currentMods'] = mods
        (self.area / 'framework-catalog.json').write_text(json.dumps(self.catalog), encoding='utf-8')
        (self.area / 'framework-session.json').write_text(json.dumps(dict(
            nonce='fixture-session-nonce', sourceCampaign=self.catalog['currentCampaign'])), encoding='utf-8')
        result = subprocess.run([str(self.harness), str(self.patched[engine]), str(self.area),
                                 str(PRIVATE), mode], capture_output=True, text=True, timeout=30,
                                creationflags=getattr(subprocess, 'CREATE_NO_WINDOW', 0))
        self.assertEqual(result.returncode, 0, result.stdout + result.stderr)
        return result.stdout

    def test_native_header_list_and_checkboxes_reflect_framework_loadout(self):
        self.assertIn('PASS headers and checkboxes', self.run_fixture('headers'))

    def test_native_apply_writes_switch_request_before_native_data_application(self):
        self.assertIn('PASS switch and main-thread exit', self.run_fixture('switch', campaign=STOCK, mods=[]))
        request = json.loads((self.area / 'framework-switch-request.json').read_text())
        self.assertEqual(request, dict(nonce='fixture-session-nonce', sourceCampaign=STOCK,
                                       campaign=HS, mods=[ADDON]))

    def test_unchanged_loadout_keeps_real_hollowstar_and_strips_synthetic_headers(self):
        self.assertIn('PASS same loadout', self.run_fixture('same'))
        self.assertFalse((self.area / 'framework-switch-request.json').exists())

    def test_saved_mod_editor_cannot_change_framework_profile(self):
        self.assertIn('PASS saved editor rejected', self.run_fixture('saved'))
        self.assertFalse((self.area / 'framework-switch-request.json').exists())

    def test_hollowstar_automatic_startup_keeps_current_api_addons(self):
        self.assertIn('PASS automatic campaign', self.run_fixture('automatic', engine='hollowstar'))
        self.assertFalse((self.area / 'framework-switch-request.json').exists())

    def test_selecting_stock_from_hollowstar_requests_stock_profile(self):
        self.assertIn('PASS stock switch', self.run_fixture('stock'))
        request = json.loads((self.area / 'framework-switch-request.json').read_text())
        self.assertEqual(request['campaign'], STOCK)

    def test_unknown_selected_mod_cannot_enter_a_switch_request(self):
        self.assertIn('PASS unknown rejected', self.run_fixture('unknown', campaign=STOCK, mods=[]))
        self.assertFalse((self.area / 'framework-switch-request.json').exists())

    def test_native_continue_rejects_foreign_campaign_before_any_data_or_save_load(self):
        self.assertIn('PASS foreign save rejected', self.run_fixture('foreign-save'))

    def test_matching_hollowstar_save_header_is_accepted_without_changes(self):
        self.assertIn('PASS matching save accepted', self.run_fixture('matching-save'))

    def test_stock_continue_rejects_custom_campaign_save_header(self):
        self.assertIn('PASS foreign save rejected', self.run_fixture('stock-save', campaign=STOCK, mods=[]))

    def test_stock_save_without_campaign_metadata_is_accepted(self):
        self.assertIn('PASS matching save accepted', self.run_fixture('stock-matching', campaign=STOCK, mods=[]))

    def test_unchanged_saved_editor_keeps_native_header_selection(self):
        self.assertIn('PASS unchanged saved editor', self.run_fixture('saved-same'))
        self.assertFalse((self.area / 'framework-switch-request.json').exists())

    def test_installed_catalog_audit_reads_actual_native_campaign_header(self):
        mods = self.area / 'Content/Mods'
        mods.mkdir(parents=True)
        source = self.area / 'Framework/Native Catalog' / (HS + '.json')
        shutil.copy2(source, mods / 'real-hollowstar.json')
        self.assertIn('PASS installed runtime catalog', self.run_fixture('installed'))
        self.assertFalse((self.area / 'framework-switch-request.json').exists())

    def test_workshop_notice_removed_while_real_campaign_header_and_path_are_preserved(self):
        self.catalog['packages'][1]['noticeId'] = NOTICE
        self.assertIn('PASS notice cleanup', self.run_fixture('notices'))

    def test_workshop_notice_removed_when_campaign_is_available_synthetic_menu_choice(self):
        self.catalog['packages'][1]['noticeId'] = NOTICE
        self.assertIn('PASS notice cleanup', self.run_fixture('notices-stock', campaign=STOCK, mods=[]))


if __name__ == '__main__': unittest.main()
