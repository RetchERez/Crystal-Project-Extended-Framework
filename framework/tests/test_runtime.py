from framework.test_support import cleanup_scratch
"""Run compiled, instrumented console fixtures; never run the game entrypoint."""
import hashlib
import importlib.util
import json
from pathlib import Path
import shutil
import subprocess
import tempfile
import unittest

ROOT = Path(__file__).resolve().parents[2]


class RuntimeTests(unittest.TestCase):
    @classmethod
    def setUpClass(cls):
        source = ROOT / 'framework/build_runtime.py'
        assert source.is_file(), 'Runtime build entrypoint has not been implemented'
        spec = importlib.util.spec_from_file_location('extended_runtime_build', source)
        cls.builder = importlib.util.module_from_spec(spec)
        spec.loader.exec_module(cls.builder)
        cls.binaries = cls.builder.build()

    def setUp(self):
        self.temp = tempfile.TemporaryDirectory(prefix='extended runtime fixture ')
        self.addCleanup(cleanup_scratch,self.temp)
        self.area = Path(self.temp.name)
        self.runtime = self.area / 'Runtime'
        self.runtime.mkdir()
        self.profile = self.area / 'Profile'
        self.profile.mkdir()
        for key in ('api', 'runtime'):
            shutil.copy2(self.binaries[key], self.runtime)
        self.input = self.area / 'Fixture.exe'
        self.output = self.runtime / 'Fixture.exe'
        self.builder.compile_cs(self.input, [ROOT / 'framework/tests/runtime_fixtures/Game.cs'])
        self.manifest = dict(apiVersion=1, profile=str(self.profile), mods=[])

    def plugin(self, identifier, title=None):
        path = self.runtime / 'Plugins' / identifier / 'Example.dll'
        path.parent.mkdir(parents=True)
        self.builder.compile_cs(path, [ROOT / 'framework/tests/runtime_fixtures/Plugin.cs'],
                                references=[self.binaries['api']], library=True,
                                assembly_name=identifier)
        record = dict(id=identifier, title=title or identifier, version='1.0',
                      assembly=path.relative_to(self.runtime).as_posix(),
                      entryType='Example.Plugin', sha256=hashlib.sha256(path.read_bytes()).hexdigest())
        self.manifest['mods'].append(record)
        return path

    def patch(self, generic=False, badge=False):
        original = self.input.read_bytes()
        result = subprocess.run([str(self.binaries['bootstrap']), str(self.input), str(self.output),
                                 str(self.binaries['runtime'])], capture_output=True, text=True, timeout=30)
        self.assertEqual(result.returncode, 0, result.stdout + result.stderr)
        self.assertEqual(self.input.read_bytes(), original)
        report = json.loads(result.stdout)
        self.assertEqual(report['inputSha256'], hashlib.sha256(original).hexdigest())
        self.assertEqual(len(report['changedMethods']), (1 if generic else 3) + int(badge))
        return report

    def helper_plugin(self, identifier):
        directory = self.runtime / 'Plugins' / identifier
        directory.mkdir(parents=True)
        helper = self.builder.compile_cs(directory / 'Helper.dll',
            [ROOT / 'framework/tests/runtime_fixtures/Helper.cs'], library=True)
        entry = self.builder.compile_cs(directory / 'WithHelper.dll',
            [ROOT / 'framework/tests/runtime_fixtures/PluginWithHelper.cs'],
            references=[self.binaries['api'], helper], library=True)
        self.manifest['mods'].append(dict(id=identifier, title=identifier, version='1.0',
            assembly=entry.relative_to(self.runtime).as_posix(), entryType='Example.WithHelper',
            sha256=hashlib.sha256(entry.read_bytes()).hexdigest(),
            libraries=[dict(assembly=helper.relative_to(self.runtime).as_posix(),
                            sha256=hashlib.sha256(helper.read_bytes()).hexdigest())]))
        return helper

    def execute(self, ok=True):
        (self.runtime / 'framework-runtime.json').write_text(json.dumps(self.manifest), encoding='utf-8')
        result = subprocess.run([str(self.output)], capture_output=True, text=True, timeout=15,
                                creationflags=getattr(subprocess, 'CREATE_NO_WINDOW', 0))
        if ok:
            self.assertEqual(result.returncode, 0, result.stdout + result.stderr)
        else:
            self.assertNotEqual(result.returncode, 0)
            self.assertNotIn('ENTRY:', result.stdout)
        return result

    def log(self):
        return (self.profile / 'Logs/extended-framework.log').read_text(encoding='utf-8')

    def test_plugins_run_before_entrypoint_and_modify_game_via_reflection(self):
        self.plugin('first'); self.plugin('second')
        self.patch()
        result = self.execute()
        self.assertIn('ENTRY:vanilla|first|second', result.stdout)
        lines = self.log()
        self.assertLess(lines.index('INIT:first:first,second'), lines.index('INIT:second:first,second'))
        self.assertEqual(lines.count('READY:first'), 1)
        self.assertEqual(lines.count('FRAME:first'), 2)

    def test_console_without_sang_hooks_still_initializes_plugin(self):
        self.builder.compile_cs(self.input, [ROOT / 'framework/tests/runtime_fixtures/Console.cs'])
        self.plugin('first'); self.patch(generic=True)
        self.assertIn('ENTRY:vanilla|first', self.execute().stdout)

    def test_all_hashes_checked_before_any_plugin_executes(self):
        self.plugin('first'); second = self.plugin('second')
        second.write_bytes(second.read_bytes() + b'tampered after package verification')
        self.patch(); self.execute(ok=False)
        self.assertNotIn('INIT:first:', self.log())
        self.assertIn('hash', self.log().lower())

    def test_declared_private_helper_executes_through_real_compiled_plugin_reference(self):
        self.helper_plugin('with-helper'); self.patch()
        self.assertIn('ENTRY:vanilla|helper-executed', self.execute().stdout)
        self.assertIn('HELPER:helper-executed', self.log())

    def test_tampered_helper_prevents_every_plugin_initialization(self):
        self.plugin('first'); helper = self.helper_plugin('with-helper')
        helper.write_bytes(helper.read_bytes() + b'tampered private dependency')
        self.patch(); self.execute(ok=False)
        self.assertNotIn('INIT:first:', self.log())
        self.assertIn('hash', self.log().lower())

    def test_private_helper_cannot_load_from_another_mod_directory(self):
        self.plugin('first'); helper = self.helper_plugin('with-helper')
        other = self.runtime / 'Plugins/first/Helper.dll'
        shutil.copy2(helper, other)
        self.manifest['mods'][1]['libraries'][0]['assembly'] = other.relative_to(self.runtime).as_posix()
        self.patch(); self.execute(ok=False)
        self.assertNotIn('INIT:first:', self.log())
        self.assertIn("owner", self.log().lower())

    def test_duplicate_helper_identity_rejected_before_any_initialization(self):
        self.plugin('first'); helper = self.helper_plugin('with-helper')
        duplicate = helper.with_name('Duplicate.dll')
        shutil.copy2(helper, duplicate)
        self.manifest['mods'][1]['libraries'].append(dict(
            assembly=duplicate.relative_to(self.runtime).as_posix(),
            sha256=hashlib.sha256(duplicate.read_bytes()).hexdigest()))
        self.patch(); self.execute(ok=False)
        self.assertNotIn('INIT:first:', self.log())
        self.assertIn('identity', self.log().lower())

    def test_reserved_helper_identity_rejected_before_any_initialization(self):
        self.plugin('first')
        reserved = self.runtime / 'Plugins/first/Shadow.dll'
        shutil.copy2(self.binaries['api'], reserved)
        self.manifest['mods'][0]['libraries'] = [dict(
            assembly=reserved.relative_to(self.runtime).as_posix(),
            sha256=hashlib.sha256(reserved.read_bytes()).hexdigest())]
        self.patch(); self.execute(ok=False)
        self.assertNotIn('INIT:first:', self.log())
        self.assertIn('reserved', self.log().lower())

    def test_metadata_only_campaign_is_active_and_mod_data_directories_are_isolated(self):
        self.manifest['mods'].append(dict(id='campaign', title='Campaign', version='1.0'))
        self.plugin('first'); self.plugin('second'); self.patch()
        self.assertIn('ENTRY:vanilla|first|second', self.execute().stdout)
        self.assertIn('INIT:first:campaign,first,second', self.log())
        self.assertEqual((self.profile / 'Mods/first/proof.txt').read_text(), 'first')
        self.assertEqual((self.profile / 'Mods/second/proof.txt').read_text(), 'second')
        self.assertFalse((self.profile / 'Mods/campaign').exists())

    def test_incomplete_code_entry_rejected_before_any_plugin_executes(self):
        self.plugin('first')
        self.manifest['mods'][0]['entryType'] = ''
        self.patch(); self.execute(ok=False)
        self.assertNotIn('INIT:', self.log())

    def test_unsupported_api_rejected_before_entrypoint(self):
        self.manifest['apiVersion'] = 2
        self.patch()
        result = self.execute(ok=False)
        self.assertIn('Unsupported', result.stderr)

    def test_relative_profile_rejected(self):
        self.manifest['profile'] = 'relative-profile'
        self.patch()
        self.assertIn('absolute', self.execute(ok=False).stderr)

    def test_bootstrap_output_is_deterministic(self):
        self.patch()
        before = self.output.read_bytes()
        self.patch()
        self.assertEqual(self.output.read_bytes(), before)

    def test_native_title_status_draw_is_added_at_top_right(self):
        self.builder.compile_cs(self.input, [ROOT / 'framework/tests/runtime_fixtures/Game.cs',
                                            ROOT / 'framework/tests/runtime_fixtures/Badge.cs'])
        self.plugin('first'); self.patch(badge=True)
        output = self.execute().stdout
        self.assertIn('DRAW:version:BotLeft:42:gray:0.75:0', output)
        self.assertIn('DRAW:Extended Framework active!\nfirst enabled!:TopRight:0:yellow:0.75:2', output)
        self.assertNotIn('| 1 mod', output)

    def test_existing_native_activation_badge_uses_shared_runtime_status(self):
        source = (ROOT / 'framework/tests/runtime_fixtures/Badge.cs').read_text()
        source = source.replace('Program.VersionString', '"Extension activated!"')
        source = source.replace('CAnchor.BotLeft', 'CAnchor.TopRight').replace('COLOR_GUI_GRAY,', 'COLOR_GUI_YELLOW,')
        existing = self.area / 'ExistingBadge.cs'
        existing.write_text(source)
        self.builder.compile_cs(self.input, [ROOT / 'framework/tests/runtime_fixtures/Game.cs', existing])
        self.plugin('first'); self.patch(badge=True)
        output = self.execute().stdout
        self.assertIn('DRAW:Extended Framework active!\nfirst enabled!:', output)
        self.assertNotIn('Extension activated!', output)

    def test_badge_lists_each_enabled_mod_by_name(self):
        self.builder.compile_cs(self.input, [ROOT / 'framework/tests/runtime_fixtures/Game.cs',
                                            ROOT / 'framework/tests/runtime_fixtures/Badge.cs'])
        self.plugin('first', 'The Hollow Star'); self.plugin('second', 'Palette Pack')
        self.patch(badge=True)
        output = self.execute().stdout
        self.assertIn('DRAW:Extended Framework active!\nThe Hollow Star enabled!\nPalette Pack enabled!:TopRight:0:yellow:0.75:2', output)

    def test_stock_campaign_does_not_add_a_mod_name_line(self):
        self.builder.compile_cs(self.input, [ROOT / 'framework/tests/runtime_fixtures/Game.cs',
                                            ROOT / 'framework/tests/runtime_fixtures/Badge.cs'])
        self.manifest['mods'].append(dict(id='4b3887af-245f-4bee-8356-33c0ec6e3e3a',
                                         title='Crystal Project (Extended Framework)', version='1.0'))
        self.patch(badge=True)
        output = self.execute().stdout
        self.assertIn('DRAW:Extended Framework active!:TopRight:0:yellow:0.75:2', output)
        self.assertNotIn('Crystal Project (Extended Framework) enabled!', output)

    def test_duplicate_id_rejected_before_any_plugin_executes(self):
        self.plugin('first'); self.plugin('second')
        self.manifest['mods'][1]['id'] = 'FIRST'
        self.patch(); self.execute(ok=False)
        self.assertNotIn('INIT:', self.log())

    def test_windows_directory_alias_id_is_rejected_before_plugin_execution(self):
        self.plugin('first')
        self.manifest['mods'][0]['id'] = 'first.'
        self.patch(); self.execute(ok=False)
        self.assertNotIn('INIT:', self.log())

    def test_entry_assembly_outside_plugins_rejected(self):
        path = self.plugin('first')
        shutil.copy2(path, self.runtime / 'Outside.dll')
        self.manifest['mods'][0]['assembly'] = 'Plugins/../Outside.dll'
        self.patch(); self.execute(ok=False)
        self.assertNotIn('INIT:', self.log())

    def test_initialize_exception_prevents_entrypoint(self):
        self.plugin('fail-init'); self.patch(); self.execute(ok=False)
        self.assertIn('intentional init failure', self.log())

    def test_callback_failure_disables_offender_and_keeps_game_and_other_mod_running(self):
        self.plugin('fail-frame'); self.plugin('healthy'); self.patch()
        self.assertIn('DONE:vanilla|fail-frame|healthy', self.execute().stdout)
        lines = self.log()
        self.assertEqual(lines.count('FRAME:fail-frame'), 1)
        self.assertEqual(lines.count('FRAME:healthy'), 2)
        self.assertIn('intentional callback failure', lines)

    def test_bootstrap_rejects_same_input_output(self):
        before = self.input.read_bytes()
        result = subprocess.run([str(self.binaries['bootstrap']), str(self.input), str(self.input),
                                 str(self.binaries['runtime'])], capture_output=True, timeout=30)
        self.assertNotEqual(result.returncode, 0)
        self.assertEqual(self.input.read_bytes(), before)

    def test_bootstrap_is_not_applied_twice(self):
        self.patch()
        result = subprocess.run([str(self.binaries['bootstrap']), str(self.output),
                                 str(self.runtime / 'Twice.exe'), str(self.binaries['runtime'])],
                                capture_output=True, timeout=30)
        self.assertNotEqual(result.returncode, 0)
        self.assertFalse((self.runtime / 'Twice.exe').exists())


if __name__ == '__main__':
    unittest.main()
