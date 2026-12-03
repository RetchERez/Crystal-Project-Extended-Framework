"""Subscription discovery must ignore stale folders; first launch selects one campaign."""
from pathlib import Path
import importlib.util
import json
import shutil
import subprocess
import tempfile
import unittest

ROOT = Path(__file__).resolve().parents[2]
STOCK = '4b3887af-245f-4bee-8356-33c0ec6e3e3a'
FIRST = '11111111-1111-4111-8111-111111111111'
SECOND = '22222222-2222-4222-8222-222222222222'


class SubscriptionDiscoveryTests(unittest.TestCase):
    @classmethod
    def setUpClass(cls):
        cls.temp = tempfile.TemporaryDirectory(prefix='subscription-probe-', ignore_cleanup_errors=True)
        cls.addClassCleanup(cls.temp.cleanup)
        area = Path(cls.temp.name)
        source = area / 'Probe.cs'
        source.write_text('''using System;using System.Collections.Generic;using System.Linq;
using ExtendedFramework.Launcher;
class Probe {static void Main(string[] a){foreach(var p in Discovery.Packages(new List<string>{a[0]}))Console.WriteLine(p);}}''')
        spec = importlib.util.spec_from_file_location('subscription_build', ROOT/'framework/build_runtime.py')
        build = importlib.util.module_from_spec(spec);spec.loader.exec_module(build)
        launcher=ROOT/'work/extended_framework_20261120/Release/Extended Framework.exe'
        if not launcher.exists():launcher=ROOT/'work/extended_framework_20261120/Framework Only/Extended Framework.exe'
        cls.exe = build.compile_cs(area/'Probe.exe', [source], [launcher])
        shutil.copy2(launcher, area/'Extended Framework.exe')

    def setUp(self):
        self.temp = tempfile.TemporaryDirectory(prefix='subscription-tree-', ignore_cleanup_errors=True)
        self.addCleanup(self.temp.cleanup)
        self.library = Path(self.temp.name)
        self.workshop = self.library/'steamapps/workshop'
        self.item = self.workshop/'content/1637730/123'
        self.item.mkdir(parents=True)
        self.package = self.item/'campaign.efmod';self.package.write_bytes(b'fixture package')

    def manifest(self, content):
        (self.workshop/'appworkshop_1637730.acf').write_text(content, encoding='utf8')

    def discover(self):
        result = subprocess.run([str(self.exe),str(self.library)],capture_output=True,text=True,timeout=20)
        self.assertEqual(result.returncode,0,result.stdout+result.stderr)
        return result.stdout.splitlines()

    def test_unsubscribed_leftover_folder_is_ignored(self):
        self.manifest('"AppWorkshop" { "appid" "1637730" "WorkshopItemsInstalled" { } }')
        self.assertEqual(self.discover(),[])

    def test_missing_installed_manifest_is_not_a_subscription(self):
        self.assertEqual(self.discover(),[])

    def test_only_installed_item_and_its_nested_packages_are_discovered(self):
        stale=self.workshop/'content/1637730/456';stale.mkdir();(stale/'stale.hspack').write_bytes(b'old')
        nested=self.item/'Campaign';nested.mkdir();(nested/'nested.hspack').write_bytes(b'new')
        self.manifest('"AppWorkshop" { "appid" "1637730" "WorkshopItemsInstalled" { "123" { "manifest" "999" } } "WorkshopItemDetails" { "456" { "manifest" "888" } } }')
        self.assertEqual(set(map(Path,self.discover())),{self.package,nested/'nested.hspack'})

    def test_wrong_app_malformed_and_ambiguous_manifest_are_ignored(self):
        for text in [
            '"AppWorkshop" { "appid" "99" "WorkshopItemsInstalled" { "123" { } } }',
            '"AppWorkshop" { "appid" "1637730" "WorkshopItemsInstalled" { "123" { } }',
            '"AppWorkshop" { "appid" "1637730" "WorkshopItemsInstalled" { "123" { } "123" { } } }',
            '"AppWorkshop" { "appid" "1637730" "WorkshopItemsInstalled" { "../123" { } } }',
        ]:
            with self.subTest(text=text):
                self.manifest(text);self.assertEqual(self.discover(),[])


if __name__ == '__main__':unittest.main()
