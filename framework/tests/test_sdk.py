from framework.test_support import cleanup_scratch
"""Author-facing CLI tests: real signatures, real deltas and rejected unsafe inputs."""
import base64
import hashlib
import importlib.util
import io
import json
import shutil
from pathlib import Path
import struct
import subprocess
import sys
import tempfile
import unittest
import xml.etree.ElementTree as ET
import zipfile
import zlib

ROOT = Path(__file__).resolve().parents[2]
PACK = ROOT / 'framework/sdk/pack.py'
PLUGIN_ID = 'c5414b8a-7788-4c33-8bde-04b99bde420d'


class SdkTests(unittest.TestCase):
    def setUp(self):
        self.temp = tempfile.TemporaryDirectory(prefix='extended sdk ')
        self.addCleanup(cleanup_scratch,self.temp)
        self.area = Path(self.temp.name)
        self.game = self.area / 'owned'
        self.game.mkdir()
        self.original = bytes(range(256)) * 4
        (self.game / 'Crystal Project.exe').write_bytes(self.original)
        self.key = self.area / 'private.xml'
        self.public = self.area / 'public.xml'
        self.invoke('keygen', '--private', self.key, '--public', self.public)
        self.dll = self.area / 'Example.dll'
        self.dll.write_bytes(b'original authored fixture DLL')
        self.project = dict(campaignId=PLUGIN_ID, packageType='plugin', title='Example',
                            version='1.0', sequence=1, baseFiles=[],
                            entryAssembly='Plugins/' + PLUGIN_ID + '/Example.dll',
                            entryType='Example.Entry', outputs=[dict(
                                path='Plugins/' + PLUGIN_ID + '/Example.dll',
                                file='Example.dll', kind='file')])

    def invoke(self, *args, ok=True):
        result = subprocess.run([sys.executable, str(PACK), *map(str, args)],
                                capture_output=True, text=True, timeout=60)
        self.assertEqual(result.returncode, 0 if ok else 1, result.stdout + result.stderr)
        return result

    def pack(self, ok=True):
        project_file = self.area / 'project.json'
        project_file.write_text(json.dumps(self.project), encoding='utf8')
        output = self.area / 'Example.efmod'
        self.invoke('--project', project_file, '--game', self.game,
                    '--key', self.key, '--out', output, ok=ok)
        return output

    def test_pack_is_signed_by_author_and_contains_only_declared_authored_payload(self):
        """Would catch wrong manifest bytes, wrong signer or accidental key inclusion."""
        output = self.pack()
        with zipfile.ZipFile(output) as archive:
            self.assertEqual(set(archive.namelist()), {
                'manifest.json', 'manifest.sig', 'publisher.xml', 'payload/0.asset'})
            raw = archive.read('manifest.json')
            manifest = json.loads(raw)
            self.assertEqual(manifest['schema'], 2)
            self.assertEqual(manifest['apiVersion'], 1)
            self.assertEqual(manifest['extensionMinVersion'], 2)
            self.assertEqual(manifest['campaignId'], PLUGIN_ID)
            self.assertEqual(manifest['baseFiles']['Crystal Project.exe'],
                             hashlib.sha256(self.original).hexdigest())
            public = ET.fromstring(archive.read('publisher.xml'))
            self.assertEqual({child.tag for child in public}, {'Modulus', 'Exponent'})
            # Verify RSA PKCS#1 v1.5 independently using Python integers, no SDK helpers.
            n = int.from_bytes(base64.b64decode(public.findtext('Modulus')), 'big')
            e = int.from_bytes(base64.b64decode(public.findtext('Exponent')), 'big')
            signature = archive.read('manifest.sig')
            encoded = pow(int.from_bytes(signature, 'big'), e, n).to_bytes(len(signature), 'big')
            digest_info = bytes.fromhex('3031300d060960864801650304020105000420') + hashlib.sha256(raw).digest()
            self.assertEqual(encoded, b'\x00\x01' + b'\xff' * (len(signature)-len(digest_info)-3) + b'\x00' + digest_info)
            payload = archive.read('payload/0.asset')
            self.assertEqual(payload, b'original authored fixture DLL')
            self.assertEqual(manifest['outputs'][0]['sha256'], hashlib.sha256(payload).hexdigest())
            self.assertEqual(manifest['outputs'][0]['payloadSha256'], hashlib.sha256(payload).hexdigest())

    def test_campaign_delta_reconstructs_engine_without_shipping_owned_file(self):
        target = self.original[:400] + b'AUTHORED CHANGE' + self.original[414:]
        (self.area / 'changed.exe').write_bytes(target)
        self.project.update(packageType='campaign', outputs=[dict(path='Crystal Project.exe',
                            file='changed.exe', kind='delta', source='Crystal Project.exe')])
        self.project.pop('entryAssembly'); self.project.pop('entryType')
        with zipfile.ZipFile(self.pack()) as archive:
            manifest = json.loads(archive.read('manifest.json'))
            output = manifest['outputs'][0]
            delta = archive.read(output['payload'])
            self.assertTrue(delta.startswith(b'HSDIFF1\0'))
            cursor = 12; rebuilt = bytearray()
            while delta[cursor] != 255:
                op = delta[cursor]; cursor += 1
                if op == 0:
                    offset, length = struct.unpack_from('<ii', delta, cursor); cursor += 8
                    rebuilt += self.original[offset:offset+length]
                else:
                    self.assertEqual(op, 1)
                    length = struct.unpack_from('<i', delta, cursor)[0]; cursor += 4
                    rebuilt += delta[cursor:cursor+length]; cursor += length
            self.assertEqual(bytes(rebuilt), target)
            self.assertEqual(output['sha256'], hashlib.sha256(target).hexdigest())
            self.assertLess(len(delta), len(target))
            self.assertEqual(output['bytes'], len(target))

    def test_unsafe_controls_private_keys_and_owned_data_never_become_package(self):
        output = self.project['outputs'][0]
        for unsafe in ('../escape.dll', 'profile.txt', 'Content/Save/a.sav',
                       'ExtendedFramework.Api.dll', 'NUL.dll', 'Content/a:stream'):
            with self.subTest(path=unsafe):
                output['path'] = unsafe
                self.project['entryAssembly'] = unsafe
                self.assertFalse(self.pack(ok=False).exists())
        output['path'] = 'Plugins/' + PLUGIN_ID + '/Example.dll'
        self.project['entryAssembly'] = output['path']
        output['file'] = 'private.xml'
        self.assertFalse(self.pack(ok=False).exists())
        output['file'] = 'Example.dll'
        self.dll.write_bytes(self.original)
        self.assertFalse(self.pack(ok=False).exists())

    def test_invalid_metadata_and_addon_engine_override_are_rejected(self):
        for change in ({'sequence': 0}, {'campaignId': 'not-a-guid'},
                       {'dependencies': [{'id': PLUGIN_ID, 'minSequence': 0}]},
                       {'entryType': ''}):
            with self.subTest(change=change):
                old = self.project.copy(); self.project.update(change)
                self.assertFalse(self.pack(ok=False).exists()); self.project = old
        self.project['outputs'] = [dict(path='Crystal Project.exe', file='Example.dll', kind='delta', source='Crystal Project.exe')]
        self.project['entryAssembly'] = 'Crystal Project.exe'
        self.assertFalse(self.pack(ok=False).exists())

    def test_loader_contract_rejects_unloadable_entry_and_oversized_metadata(self):
        for change in ({'title': 'a' * 121}, {'version': 'a' * 41},
                       {'entryAssembly': 'Other.dll', 'outputs': [dict(path='Other.dll', file='Example.dll', kind='file')]}):
            with self.subTest(change=change):
                old = self.project.copy(); self.project.update(change)
                self.assertFalse(self.pack(ok=False).exists()); self.project = old

    def test_authored_world_recipe_hashes_the_rebuilt_target_basename(self):
        # Independently construct a tiny valid native world, with no stock entities.
        layer = b'\x07' + struct.pack('<i', -1) + bytes(8) + struct.pack('<4096I', *([1] * 4096))
        chunk = io.BytesIO()
        with zipfile.ZipFile(chunk, 'w', compression=zipfile.ZIP_DEFLATED) as archive:
            archive.writestr('y0.dat', layer)
        payload = chunk.getvalue()
        record = struct.pack('<III', 0, 0, 1) + struct.pack('<iiii', 0, 0, 0, len(payload))
        record += struct.pack('<II', 28, len(payload)) + payload
        outer = io.BytesIO()
        with zipfile.ZipFile(outer, 'w', compression=zipfile.ZIP_DEFLATED) as archive:
            archive.writestr('author.dat', record)
        (self.area / 'author.dat').write_bytes(b'\x05\x00' + outer.getvalue())
        self.project.update(packageType='campaign', outputs=[dict(path='Content/Worlds/newworld.dat',
                            file='author.dat', kind='world')])
        self.project.pop('entryAssembly'); self.project.pop('entryType')
        with zipfile.ZipFile(self.pack()) as archive:
            output = json.loads(archive.read('manifest.json'))['outputs'][0]
            recipe = archive.read(output['payload'])
            decoded = zlib.decompress(recipe, -15)
            self.assertEqual(decoded[:8], b'HSGEOM1\0')
            self.assertEqual(struct.unpack_from('<i', decoded, 12)[0], 1)
            recipe_path = self.area / 'recipe'; recipe_path.write_bytes(recipe)
            rebuilt = self.area / 'newworld.dat'
            result = subprocess.run([str(ROOT/'work/extension_launcher_20261120/BuildSigner.exe'),
                                     'world', str(recipe_path), str(rebuilt)], capture_output=True, timeout=30)
            self.assertEqual(result.returncode, 0, result.stderr)
            self.assertEqual(output['sha256'], hashlib.sha256(rebuilt.read_bytes()).hexdigest())
            self.assertEqual(output['bytes'], rebuilt.stat().st_size)
            with zipfile.ZipFile(io.BytesIO(rebuilt.read_bytes()[2:])) as world:
                self.assertEqual(world.namelist(), ['newworld.dat'])

    def test_sample_compiles_against_real_api_and_logs_all_three_lifecycle_points(self):
        spec = importlib.util.spec_from_file_location('sdk_test_build', ROOT/'framework/build_runtime.py')
        runtime_build = importlib.util.module_from_spec(spec); spec.loader.exec_module(runtime_build)
        api = runtime_build.compile_cs(self.area/'ExtendedFramework.Api.dll',
                                       [ROOT/'framework/runtime/Api.cs'], library=True)
        sample = self.area / 'HelloMod.dll'
        result = subprocess.run([sys.executable, str(ROOT/'framework/sdk/build_sample.py'),
                                 '--api', str(api), '--out', str(sample)], capture_output=True, text=True, timeout=60)
        self.assertEqual(result.returncode, 0, result.stdout + result.stderr)
        fixture = self.area / 'Fixture.cs'
        fixture.write_text('''using System;
using System.Collections.Generic;
using System.Reflection;
using ExtendedFramework;
class Fixture : IModContext {
 public string Id { get { return "fixture"; } }
 public string Title { get { return "Example"; } }
 public string ProfileDirectory { get { return "unused"; } }
 public Assembly GameAssembly { get { return typeof(Fixture).Assembly; } }
 public IReadOnlyList<ModInfo> ActiveMods { get { return new ModInfo[0]; } }
 public event Action GameReady;
 public event Action Frame;
 public void Log(string message) { Console.WriteLine(message); }
 static void Main() {
  var context = new Fixture();
  new ExampleHello.HelloMod().Initialize(context);
  context.GameReady(); context.Frame(); context.Frame();
 }
}''', encoding='utf8')
        exe = runtime_build.compile_cs(self.area/'Fixture.exe', [fixture], references=[api, sample])
        result = subprocess.run([str(exe)], capture_output=True, text=True, timeout=30)
        self.assertEqual(result.returncode, 0, result.stdout + result.stderr)
        self.assertEqual(result.stdout.splitlines(), ['Hello initialized: Example; active packages=0',
                         'GameReady: Fixture', 'First Frame callback received.'])

    def test_failed_rebuild_preserves_existing_release_and_keys(self):
        output = self.pack()
        prior = output.read_bytes()
        key = self.key.read_bytes()
        public = self.public.read_bytes()
        self.project['sequence'] = 0
        self.pack(ok=False)
        self.assertEqual(output.read_bytes(), prior)
        self.invoke('keygen', '--private', self.key, '--public', self.public, ok=False)
        self.assertEqual(self.key.read_bytes(), key)
        self.assertEqual(self.public.read_bytes(), public)

    def test_standalone_author_helper_generates_and_signs_without_builtin_key(self):
        spec = importlib.util.spec_from_file_location('standalone_sdk_build', ROOT/'extension/build.py')
        sdk_build = importlib.util.module_from_spec(spec); spec.loader.exec_module(sdk_build)
        signer = self.area / 'AuthorSigner.exe'
        sdk_build.compile_cs(signer, [ROOT/'framework/sdk/BuildSigner.cs', ROOT/'extension/WorldRecipe.cs'])
        private = self.area / 'independent-private.xml'; public = self.area / 'independent-public.xml'
        sdk_build.run([signer, 'key', private, public])
        message = self.area / 'message'; message.write_bytes(b'author-owned package manifest')
        signature = self.area / 'signature'
        sdk_build.run([signer, 'sign', private, message, signature])
        root = ET.fromstring(public.read_bytes())
        self.assertEqual({child.tag for child in root}, {'Modulus', 'Exponent'})
        n = int.from_bytes(base64.b64decode(root.findtext('Modulus')), 'big')
        e = int.from_bytes(base64.b64decode(root.findtext('Exponent')), 'big')
        encoded = pow(int.from_bytes(signature.read_bytes(), 'big'), e, n).to_bytes(384, 'big')
        self.assertTrue(encoded.startswith(b'\x00\x01\xff'))
        self.assertTrue(encoded.endswith(bytes.fromhex('3031300d060960864801650304020105000420') +
                                        hashlib.sha256(b'author-owned package manifest').digest()))

    def test_dot_components_cannot_bypass_read_only_owned_game_boundary(self):
        (self.area/'alias').mkdir()
        project_file = self.area/'project.json'
        project_file.write_text(json.dumps(self.project), encoding='utf8')
        destination = self.area/'alias/../owned/leak.efmod'
        self.invoke('--project', project_file, '--game', self.game,
                    '--key', self.key, '--out', destination, ok=False)
        self.assertFalse((self.game/'leak.efmod').exists())

    def test_renamed_utf16_private_key_cannot_enter_authored_payload(self):
        self.dll.write_text(self.key.read_text(), encoding='utf16')
        self.assertFalse(self.pack(ok=False).exists())

    def test_copied_author_sdk_can_keygen_compile_and_pack_without_repository(self):
        sdk = self.area/'Author SDK'
        shutil.copytree(ROOT/'framework/sdk', sdk, ignore=shutil.ignore_patterns('__pycache__', 'build'))
        spec = importlib.util.spec_from_file_location('portable_api_build', ROOT/'framework/build_runtime.py')
        runtime_build = importlib.util.module_from_spec(spec); spec.loader.exec_module(runtime_build)
        api = runtime_build.compile_cs(self.area/'ExtendedFramework.Api.dll',
                                       [ROOT/'framework/runtime/Api.cs'], library=True)
        commands = [
            [sdk/'pack.py', 'keygen', '--private', self.area/'portable-private.xml', '--public', self.area/'portable-public.xml'],
            [sdk/'build_sample.py', '--api', api],
            [sdk/'pack.py', '--project', sdk/'sample/project.json', '--game', self.game,
             '--key', self.area/'portable-private.xml', '--out', self.area/'Portable.efmod'],
        ]
        for command in commands:
            result = subprocess.run([sys.executable, *map(str, command)], cwd=self.area,
                                    capture_output=True, text=True, timeout=60)
            self.assertEqual(result.returncode, 0, result.stdout + result.stderr)
        with zipfile.ZipFile(self.area/'Portable.efmod') as archive:
            manifest = json.loads(archive.read('manifest.json'))
            self.assertEqual(manifest['entryType'], 'ExampleHello.HelloMod')
            self.assertTrue(archive.read(manifest['outputs'][0]['payload']).startswith(b'MZ'))
        self.assertEqual(set(p.name for p in self.game.iterdir()), {'Crystal Project.exe'})


if __name__ == '__main__':
    unittest.main()
