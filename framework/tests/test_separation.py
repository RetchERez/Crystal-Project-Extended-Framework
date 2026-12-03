"""Build and package independence from any particular campaign."""
import importlib.util,sys,tempfile,unittest,types
from pathlib import Path
from unittest.mock import patch
from framework.test_support import cleanup_scratch
ROOT=Path(__file__).resolve().parents[2]
class SeparationTests(unittest.TestCase):
 def test_framework_only_build_never_imports_or_prepares_a_campaign(self):
  spec=importlib.util.spec_from_file_location('framework_separation_build',ROOT/'framework/build.py');builder=importlib.util.module_from_spec(spec);spec.loader.exec_module(builder)
  with tempfile.TemporaryDirectory(prefix='framework-only-proof-')as directory:
   builder.WORK=Path(directory);builder.RELEASE=Path(directory)/'Release'
   trap=types.ModuleType('prepare_hollow_star')
   def forbidden():raise AssertionError('Framework-only build attempted campaign preparation')
   trap.prepare=forbidden
   with patch.dict(sys.modules,{'prepare_hollow_star':trap}):output=builder.build(False)
   self.assertTrue(output.is_file());self.assertFalse((builder.RELEASE/'Vanilla Notice').exists());self.assertEqual([p.name for p in (builder.RELEASE/'Packages').iterdir()],['Crystal Project - Extended Framework.efmod'])
 def test_generic_distribution_text_and_manifest_do_not_name_a_campaign(self):
  for name in ('HOW_TO_USE.txt','Setup.manifest'):
   data=(ROOT/'framework'/name).read_text(encoding='utf8');self.assertNotIn('hollow',data.lower(),name)
