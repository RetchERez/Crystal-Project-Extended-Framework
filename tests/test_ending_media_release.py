from pathlib import Path
import hashlib, importlib.util, tempfile, unittest, json
R=Path(__file__).resolve().parents[1]
spec=importlib.util.spec_from_file_location('ending_media',R/'prototype_v010/victory_cinematics/build_ending_media.py')
module=importlib.util.module_from_spec(spec);spec.loader.exec_module(module)
class EndingMediaReleaseTests(unittest.TestCase):
 def test_package_uses_verified_voice_mix_without_remixing(self):
  qa=json.loads((R/'work/release_hardening_20261202/audio/QA.json').read_text())
  self.assertTrue(qa['passed']);self.assertEqual(qa['decoded_seconds'],65)
  with tempfile.TemporaryDirectory()as folder:
   outputs=module.build_media(folder);self.assertEqual(len(outputs),5)
   audio=Path(folder)/'Content/Audio/BGM/HollowStar/ending.mp3'
   self.assertEqual(hashlib.sha256(audio.read_bytes()).hexdigest(),qa['sha256'])
   for picture in module.NAMES:self.assertEqual((Path(folder)/'Content/HollowStar/Ending'/picture).read_bytes(),(R/'assets/ending/final'/picture).read_bytes())
if __name__=='__main__':unittest.main()
