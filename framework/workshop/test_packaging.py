from framework.test_support import cleanup_scratch
"""Stage distinct raw UGC payloads without publishing or loading the game."""
import hashlib
import base64
import importlib.util
import json
from pathlib import Path
import tempfile
import subprocess
import unittest
import xml.etree.ElementTree as ET
import zipfile
import zlib

SOURCE = Path(__file__).parent
GAME = Path('C:/Program Files (x86)/Steam/steamapps/common/Crystal Project')


class PackagingTests(unittest.TestCase):
    def setUp(self):
        self.assertTrue((SOURCE/'packagingbuild.py').is_file(), 'Workshop staging tool is required')
        spec = importlib.util.spec_from_file_location('workshop_packaging', SOURCE/'packagingbuild.py')
        self.packaging = importlib.util.module_from_spec(spec); spec.loader.exec_module(self.packaging)
        self.temp = tempfile.TemporaryDirectory(prefix='framework workshop ')
        self.addCleanup(cleanup_scratch,self.temp)
        self.area = Path(self.temp.name)
        self.key = self.area/'test-private.xml'; self.public = self.area/'test-public.xml'
        signer = SOURCE.parents[1]/'work/extension_launcher_20261120/BuildSigner.exe'
        result = subprocess.run([str(signer),'key',str(self.key),str(self.public)],
                                 capture_output=True,text=True,timeout=30)
        self.assertEqual(result.returncode,0,result.stdout+result.stderr)
        self.packaging.DEFAULT_SIGNING_KEY = self.key
        self.release = self.area/'Release'; self.release.mkdir()
        (self.release/'Extended Framework.exe').write_bytes(b'author framework fixture')
        (self.release/'MONO CECIL LICENSE.txt').write_text('fixture third-party notice')
        sdk = self.release/'Author SDK/sample'; sdk.mkdir(parents=True)
        (sdk/'project.json').write_text('{"original":"sample project, not a native header"}')
        (self.release/'Author SDK/pack.py').write_text('print("original author tool")')
        (self.release/'Packages').mkdir()
        for filename, identifier, title in [
            ('Crystal Project - Extended Framework.efmod', '4b3887af-245f-4bee-8356-33c0ec6e3e3a', 'Crystal Project'),
            ('Hollow Star.hspack', 'c9ae41e4-b58e-4979-a186-5e6bf667e4ac', 'The Hollow Star')]:
            with zipfile.ZipFile(self.release/'Packages'/filename, 'w') as archive:
                archive.writestr('manifest.json', json.dumps(dict(schema=2, campaignId=identifier,
                    packageType='campaign', title=title, outputs=[], baseFiles={'Crystal Project.exe':'0'*64})))
                archive.writestr('manifest.sig', b'signed fixture: '+title.encode())
        marker = self.release/'Vanilla Notice'; marker.mkdir()
        (marker/'The Hollow Star - Framework Required.json').write_text(json.dumps({
            'ID':'779423f9-8781-480d-9d0a-5faf6812d047', 'Title':'The Hollow Star (requires Extended Framework)',
            'Jobs':[], 'Entities':[], 'System':None}))
        self.refresh_release_checksums()
        self.output = self.area/'Review'

    def refresh_release_checksums(self):
        manifest = {}
        for file in self.release.rglob('*'):
            if file.is_file() and file.name != 'CHECKSUMS.json':
                data = file.read_bytes()
                manifest[file.relative_to(self.release).as_posix()] = dict(sha256=hashlib.sha256(data).hexdigest(),
                        crc32=f'{zlib.crc32(data):08x}', bytes=len(data))
        (self.release/'CHECKSUMS.json').write_text(json.dumps(manifest))

    def test_two_distinct_uploads_zip_sdk_and_private_author_templates(self):
        result = self.packaging.stage(self.release, self.output)
        framework = self.output/'Upload Folders/Extended Framework'
        campaign = self.output/'Upload Folders/The Hollow Star'
        self.assertEqual({p.name for p in framework.iterdir()}, {'Extended Framework.exe',
            'Crystal Project - Extended Framework.efmod', 'Author SDK.zip', 'LICENSE.txt',
            'MONO CECIL LICENSE.txt', 'READ ME.txt', 'ONE-TIME ENABLE.txt', 'Enable Extended Framework.cmd',
            'Extended Framework.efmanifest', 'Extended Framework.efsignature'})
        self.assertEqual({p.name for p in campaign.iterdir()}, {'Hollow Star.hspack',
            'The Hollow Star - Framework Required.json', 'READ ME.txt'})
        self.assertEqual((campaign/'Hollow Star.hspack').read_bytes(), (self.release/'Packages/Hollow Star.hspack').read_bytes())
        self.assertFalse(list(framework.rglob('*.json')), 'Native loader must not see SDK JSON')
        self.assertFalse(list(framework.rglob('*.hspack')), 'Campaign must not be embedded in framework item')
        with zipfile.ZipFile(framework/'Author SDK.zip') as archive:
            self.assertIn('sample/project.json', archive.namelist())
        for vdf in (self.output/'Publisher Files').glob('*.vdf'):
            text = vdf.read_text()
            self.assertIn('"appid" "1637730"', text)
            self.assertIn('"visibility" "2"', text)
            self.assertIn('"publishedfileid" "0"', text)
        with zipfile.ZipFile(result['bundle']) as archive:
            self.assertIn('CHECKSUMS.json', archive.namelist())
            self.assertIn('Upload Folders/Extended Framework/Extended Framework.exe', archive.namelist())
            self.assertIn('Upload Folders/The Hollow Star/Hollow Star.hspack', archive.namelist())
            self.assertIn('Publisher Files/Extended Framework.vdf', archive.namelist())
        self.packaging.verify(self.output)

    def test_host_update_metadata_binds_current_launcher_with_real_signature(self):
        self.packaging.stage(self.release,self.output)
        framework = self.output/'Upload Folders/Extended Framework'
        raw = (framework/'Extended Framework.efmanifest').read_bytes()
        metadata = json.loads(raw)
        self.assertEqual(metadata, dict(schema=1,frameworkId='4578eec0-f114-49c3-943b-7d217e685609',
                         sequence=2026120303,protocolVersion=2,apiVersion=1,launcher='Extended Framework.exe',
                         sha256=hashlib.sha256(b'author framework fixture').hexdigest()))
        public = ET.fromstring(self.public.read_bytes())
        n = int.from_bytes(base64.b64decode(public.findtext('Modulus')),'big')
        e = int.from_bytes(base64.b64decode(public.findtext('Exponent')),'big')
        signature = (framework/'Extended Framework.efsignature').read_bytes()
        encoded = pow(int.from_bytes(signature,'big'),e,n).to_bytes(len(signature),'big')
        digest_info = bytes.fromhex('3031300d060960864801650304020105000420')+hashlib.sha256(raw).digest()
        self.assertEqual(encoded,b'\x00\x01'+b'\xff'*(len(signature)-len(digest_info)-3)+b'\x00'+digest_info)

    def test_known_ids_bind_only_actual_ids_and_required_item_instructions(self):
        self.packaging.stage(self.release, self.output, framework_id='1234567890', hollow_star_id='2345678901')
        publisher = self.output/'Publisher Files'
        self.assertIn('"publishedfileid" "1234567890"', (publisher/'Extended Framework.vdf').read_text())
        self.assertIn('"publishedfileid" "2345678901"', (publisher/'The Hollow Star.vdf').read_text())
        page = (publisher/'The Hollow Star.bbcode.txt').read_text()
        self.assertIn('https://steamcommunity.com/sharedfiles/filedetails/?id=1234567890', page)
        bindings = json.loads((publisher/'workshop-bindings.json').read_text())
        self.assertEqual(bindings['hollowStarRequiredItems'], ['1234567890'])
        self.assertTrue(bindings['requiredItemsMustBeSetByPublisher'])

    def test_forbidden_sdk_secret_and_saved_data_never_enter_staging(self):
        for name, payload in [('renamed.xml', b'<RSAKeyValue><Modulus>AA==</Modulus><D>secret</D></RSAKeyValue>'),
                              ('one.sav', b'private save'), ('Crystal Project.exe', b'owned binary'),
                              ('Content/Database/jobs.dat', b'owned database')]:
            with self.subTest(name=name):
                source = self.release/'Author SDK'/name; source.parent.mkdir(parents=True, exist_ok=True)
                source.write_bytes(payload); self.refresh_release_checksums()
                with self.assertRaises(ValueError):
                    self.packaging.stage(self.release, self.output)
                self.assertFalse(self.output.exists())
                source.unlink()

    def test_checksums_detect_changed_payload_and_unknown_files(self):
        self.packaging.stage(self.release, self.output)
        payload = self.output/'Upload Folders/Extended Framework/Extended Framework.exe'
        original = payload.read_bytes(); payload.write_bytes(original+b'tamper')
        with self.assertRaises(ValueError): self.packaging.verify(self.output)
        payload.write_bytes(original)
        (payload.parent/'surprise.bin').write_bytes(b'undeclared')
        with self.assertRaises(ValueError): self.packaging.verify(self.output)

    def test_release_checksum_mismatch_blocks_stale_or_changed_input(self):
        (self.release/'Extended Framework.exe').write_bytes(b'changed after release checksums')
        with self.assertRaises(ValueError): self.packaging.stage(self.release, self.output)
        self.assertFalse(self.output.exists())

    def test_campaign_cannot_be_disguised_as_stock_or_embedded_in_framework(self):
        source = self.release/'Packages/Crystal Project - Extended Framework.efmod'
        stock = source.read_bytes()
        hollow = (self.release/'Packages/Hollow Star.hspack').read_bytes()
        source.write_bytes(hollow); self.refresh_release_checksums()
        with self.assertRaises(ValueError): self.packaging.stage(self.release,self.output)
        self.assertFalse(self.output.exists())
        source.write_bytes(stock)
        exe = self.release/'Extended Framework.exe'
        exe.write_bytes(exe.read_bytes()+hollow); self.refresh_release_checksums()
        with self.assertRaises(ValueError): self.packaging.stage(self.release,self.output)
        self.assertFalse(self.output.exists())

    @unittest.skipUnless((GAME/'Crystal Project.exe').is_file(),'owned native Steam build unavailable')
    def test_actual_unmodified_native_workshop_loader_sees_only_notice_and_positive_control(self):
        self.packaging.stage(self.release,self.output)
        spec = importlib.util.spec_from_file_location('native_workshop_build', SOURCE.parents[1]/'extension/build.py')
        build = importlib.util.module_from_spec(spec); spec.loader.exec_module(build)
        probe = self.area/'NativeWorkshopFolders.exe'
        build.compile_cs(probe,[SOURCE/'NativeWorkshopFolders.cs'])
        original = hashlib.sha256((GAME/'Crystal Project.exe').read_bytes()).hexdigest()
        result = subprocess.run([str(probe),str(GAME/'Crystal Project.exe'),
            str(self.output/'Upload Folders'),str(self.area/'Native scratch')],
            capture_output=True,text=True,timeout=30,creationflags=getattr(subprocess,'CREATE_NO_WINDOW',0))
        self.assertEqual(result.returncode,0,result.stdout+result.stderr)
        self.assertIn('PASS native Workshop loader',result.stdout)
        self.assertEqual(hashlib.sha256((GAME/'Crystal Project.exe').read_bytes()).hexdigest(),original)


if __name__ == '__main__': unittest.main()
