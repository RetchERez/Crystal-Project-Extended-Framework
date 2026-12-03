import sys,unittest
from pathlib import Path
ROOT=Path(__file__).resolve().parents[1];sys.path.insert(0,str(ROOT/'prototype_v010/tools'))
from campaign_credits_v1 import credits_text,add_package_credits,OUTPUT_PATH
class CampaignCreditsTests(unittest.TestCase):
 def test_original_campaign_text_native_markup(self):
  text=credits_text();self.assertTrue(text.startswith('*The Hollow Star\nAI-Directed by Retch'))
  self.assertIn('*AI-assisted production',text);self.assertIn('Claude / Anthropic, as reported by Retch',text)
  self.assertIn('*Audio',text);self.assertIn('ElevenLabs',text)
  self.assertEqual(text.splitlines()[-1],'Dedicated to my mom, Patricia');self.assertNotIn(chr(0x2014),text)
  self.assertTrue(all(len(part)<=100 for line in text.splitlines() for part in line.split('|')))
 def test_one_referenced_file_without_native_asset_payloads(self):
  manifest={'outputs':[]};entries={};add_package_credits(manifest,entries);add_package_credits(manifest,entries)
  self.assertEqual(len(manifest['outputs']),1);row=manifest['outputs'][0];self.assertEqual(row['path'],OUTPUT_PATH)
  self.assertEqual(set(entries),{row['payload']});self.assertEqual(entries[row['payload']].decode('utf8'),credits_text())
if __name__=='__main__':unittest.main()
