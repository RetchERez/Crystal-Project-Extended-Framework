import hashlib, json, pathlib, unittest, os
ROOT=pathlib.Path(__file__).resolve().parents[2]
class EndingAudio(unittest.TestCase):
 def test_delivered_mix_keeps_complete_lines_inside_panels(self):
  self.assertTrue((ROOT/'campaign/audio/QA.json').exists(),'ending audio deliverable is missing')
  qa= json.loads((ROOT/'work/release_hardening_20261202/audio/QA.json').read_text())
  self.assertTrue(qa['passed'])
  self.assertAlmostEqual(qa['decoded_seconds'],65,places=3)
  self.assertLessEqual(qa['true_peak_dbtp'],-1)
  self.assertEqual(len(qa['lines']),2)
  self.assertEqual([x['scheduled_seconds'] for x in qa['lines']],[8.6,34.6])
  for row in qa['lines']:
   self.assertLessEqual(row['speech_end_seconds'],row['panel_end_seconds']-.2)
   self.assertGreaterEqual(row['minimum_active_voice_margin_db'],5)
   self.assertTrue(row['full_text_aligned'])
  self.assertTrue(qa['source_unchanged'])
 def test_final_bytes_and_original_score_match_receipt(self):
  qa=json.loads((ROOT/'work/release_hardening_20261202/audio/QA.json').read_text(encoding='utf-8'))
  self.assertEqual(hashlib.sha256((ROOT/qa['output']).read_bytes()).hexdigest(),qa['sha256'])
  self.assertEqual(hashlib.sha256((ROOT/qa['score_source']).read_bytes()).hexdigest(),qa['score_sha256'])
 def test_each_complete_caption_has_authentic_cached_alignment(self):
  plan=json.loads((ROOT/'canon/ENDING_VOICE.json').read_text(encoding='utf-8-sig'))
  for line in plan['lines']:
   folder=ROOT/'assets/ending/voice'
   p=folder/(line['key']+'.provenance.json')
   provenance=json.loads(p.read_text(encoding='utf-8'))
   alignment_bytes=(folder/provenance['alignmentFile']).read_bytes()
   self.assertEqual(hashlib.sha256(alignment_bytes).hexdigest(),provenance['alignmentSha256'])
   a=json.loads(alignment_bytes)['alignment']
   self.assertEqual(''.join(a['characters']),line['text'])
   self.assertLessEqual(a['characterEndTimesSeconds'][-1],line['max_seconds'])
   self.assertEqual(provenance['voiceId'],os.environ['HOLLOW_STAR_VOICE_ID'])
if __name__=='__main__':unittest.main()
