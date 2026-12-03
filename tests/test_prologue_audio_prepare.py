"""Verify the timing and readability contract consumed by the native prologue."""
import importlib.util
import json
import math
from pathlib import Path
import unittest

ROOT = Path(__file__).resolve().parents[1]
spec = importlib.util.spec_from_file_location('prepare_prologue_audio', ROOT / 'tools/prepare_prologue_audio.py')
prepare = importlib.util.module_from_spec(spec)
spec.loader.exec_module(prepare)


class SubtitleTimingTests(unittest.TestCase):
    def test_opening_captions_wait_for_the_first_spoken_word(self):
        text = 'At first, we laughed. Then we stopped.'
        alignment = dict(characters=list(text),
            characterStartTimesSeconds=[i*.1 for i in range(len(text))],
            characterEndTimesSeconds=[(i+1)*.1 for i in range(len(text))])
        cues = prepare.subtitle_cues(text, alignment, 22, 8)
        self.assertEqual(cues[0]['start_frame'], 480)
        self.assertEqual(cues[0]['text'], 'At first, we laughed.')

    def test_sentence_pause_is_inserted_and_alignment_moves_with_it(self):
        text = 'At first, we laughed. Then we stopped.'
        alignment = dict(characters=list(text),
            characterStartTimesSeconds=[i*.1 for i in range(len(text))],
            characterEndTimesSeconds=[(i+1)*.1 for i in range(len(text))])
        adjusted, edits = prepare.sentence_pauses(text, alignment, minimum=.65, first_minimum=1.1)
        boundary=text.index('Then')
        self.assertEqual(len(edits), 1)
        self.assertGreaterEqual(adjusted['characterStartTimesSeconds'][boundary]-adjusted['characterEndTimesSeconds'][text.index('.')], 1.1-1e-9)
        self.assertAlmostEqual(adjusted['characterEndTimesSeconds'][-1]-alignment['characterEndTimesSeconds'][-1], edits[0]['insert_seconds'])
        self.assertEqual(adjusted['characters'], alignment['characters'])

    def test_existing_unhurried_sentence_pause_is_preserved(self):
        text='Wait. Listen.'
        starts=[i*.1 for i in range(len(text))]
        ends=[(i+1)*.1 for i in range(len(text))]
        for i in range(text.index('Listen'),len(text)):
            starts[i]+=1.4;ends[i]+=1.4
        alignment=dict(characters=list(text),characterStartTimesSeconds=starts,characterEndTimesSeconds=ends)
        adjusted, edits=prepare.sentence_pauses(text,alignment,minimum=.65,first_minimum=1.1)
        self.assertEqual(edits,[])
        self.assertEqual(adjusted,alignment)

    def test_all_generated_alignments_reconstruct_canon_without_loss(self):
        plan = json.loads((ROOT / 'canon/PROLOGUE.json').read_text())
        for index, scene in enumerate([*plan['scenes'], plan['welcome']]):
            with self.subTest(index=index):
                if scene.get('silent'):
                    row=json.loads((ROOT/'assets/prologue/mixed/mix.json').read_text())['scenes'][index]
                    self.assertEqual(row['cues'],[])
                    self.assertEqual(row['voice_seconds'],0)
                    continue
                alignment = json.loads((ROOT / f'assets/prologue/audio/voice_{index}.alignment.json').read_text())['alignment']
                _,alignment,_=prepare.voice_timing(scene['text'],alignment)
                alignment,_=prepare.sentence_pauses(scene['text'],alignment,
                    scene.get('minimum_sentence_pause_seconds',.65),scene.get('first_sentence_pause_seconds'))
                delay=scene.get('voice_delay_seconds',.5)
                cues=prepare.subtitle_cues(scene['text'],alignment,scene['seconds'],delay)
                self.assertEqual(' '.join(' '.join(c['text'].split()) for c in cues), scene['text'])
                self.assertGreaterEqual(cues[0]['start_frame'],math.ceil(delay*60))
                self.assertEqual(cues[-1]['end_frame'], scene['seconds'] * 60)
                for i, cue in enumerate(cues):
                    self.assertLess(cue['start_frame'], cue['end_frame'])
                    self.assertGreaterEqual(cue['end_frame'], cue['spoken_end_frame'])
                    self.assertLessEqual(len(cue['text'].splitlines()), 2)
                    self.assertTrue(all(len(line) <= 62 for line in cue['text'].splitlines()))
                    self.assertLessEqual(len(' '.join(cue['text'].split())), 105)
                    if i:
                        self.assertEqual(cues[i-1]['end_frame'], cue['start_frame'])
                        chunk = ' '.join(cue['text'].split())
                        prior = ' '.join(' '.join(c['text'].split()) for c in cues[:i])
                        char_index = len(prior) + 1
                        self.assertEqual(scene['text'][char_index:char_index + len(chunk)], chunk)
                        expected=math.ceil((alignment['characterStartTimesSeconds'][char_index]+delay)*60)
                        self.assertEqual(cue['start_frame'], expected)

    def test_mismatched_alignment_cannot_ship_wrong_subtitles(self):
        with self.assertRaisesRegex(ValueError, 'alignment'):
            prepare.subtitle_cues('New speech.', {'characters': list('Old speech.')}, 20, .5)

    def test_final_wakeup_is_voice_only(self):
        manifest = json.loads((ROOT / 'assets/prologue/mixed/mix.json').read_text())
        final=manifest['scenes'][-1]
        self.assertIs(final.get('music_present'), False)
        self.assertIsNone(final['music_source'])
        self.assertIsNone(final['music_measurements'])
        self.assertIsNone(final['score_offset_seconds'])
        self.assertEqual(final['mix_inputs'], ['voice_'+str(len(manifest['scenes'])-1)])
        self.assertNotIn('[1:a]', final['mix_filter'])
        self.assertNotIn('amix', final['mix_filter'])

    def test_every_scene_uses_existing_user_selected_nan_voice(self):
        plan = json.loads((ROOT / 'canon/PROLOGUE.json').read_text())
        metadata = json.loads((ROOT / 'assets/prologue/audio' / plan['voice_provenance_manifest']).read_text())
        self.assertEqual(plan['voice_id'], plan['welcome']['voice_id'])
        self.assertEqual(plan['voice_id'], metadata['voiceId'])
        self.assertEqual(plan['voice_name'], 'Old Lady Anime')
        self.assertEqual(metadata['origin'], 'Existing voice created and selected by the user in ElevenLabs')
        generation = json.loads((ROOT / 'assets/prologue/audio/generation.json').read_text())
        for i in range(len(plan['scenes'])+1):
            if i<len(plan['scenes']) and plan['scenes'][i].get('silent'):
                self.assertNotIn(f'voice_{i}',generation['clips'])
                continue
            self.assertEqual(generation['clips'][f'voice_{i}']['voiceId'], plan['voice_id'])

    def test_intro_is_one_continuous_track_with_fixed_panel_offsets(self):
        manifest = json.loads((ROOT / 'assets/prologue/mixed/mix.json').read_text())
        self.assertTrue(manifest['continuous_intro'])
        self.assertEqual(len(manifest['tracks']), 2)
        intro = manifest['tracks'][0]
        plan=json.loads((ROOT/'canon/PROLOGUE.json').read_text())
        self.assertEqual(intro['sample_frames'], plan['total_seconds'] * 48000)
        self.assertEqual(intro['file'], 'intro.mp3')
        self.assertEqual(intro['mix_filter'].count('afade='),2) # outer music entrance/ending only
        self.assertIn('adelay=6000|6000',intro['mix_filter'])
        timing = json.loads((ROOT / 'canon/PROLOGUE_TIMING.json').read_text())['scenes']
        self.assertEqual([r['audio_cue'] for r in timing],[200]*6+[206])
        self.assertEqual([r['audio_offset_frames'] for r in timing],[sum(s['seconds']for s in plan['scenes'][:i])*60 for i in range(6)]+[0])
        self.assertEqual([r['image_index'] for r in timing],list(range(7)))
        for scene in manifest['scenes'][:-1]:
            self.assertEqual(scene['path'], intro['path'])
            self.assertEqual(scene['sha256'], intro['sha256'])

    def test_title_music_picture_and_voice_have_distinct_entrances(self):
        plan=json.loads((ROOT/'canon/PROLOGUE.json').read_text())
        opening=plan['opening']
        self.assertEqual(opening['text'],'~ Prologue ~')
        self.assertLess(opening['title_end_frame'],opening['music_start_frame'])
        self.assertLess(opening['music_start_frame'],opening['image_start_frame'])
        self.assertLess(opening['image_start_frame']+opening['image_fade_frames'],opening['voice_start_frame'])
        self.assertEqual(sum(s['seconds'] for s in plan['scenes']),plan['total_seconds'])
        self.assertTrue(plan['duration_policy']['user_requested_full_restore'])
        self.assertIn('Vardrek',plan['scenes'][1]['text'])
        self.assertNotIn('we laughed',' '.join(s['text'] for s in plan['scenes']))
        self.assertTrue(plan['welcome']['text'].endswith("I'm Nan!"))
        self.assertNotIn('little girl',plan['welcome']['text'])

    def test_fast_speech_is_slowed_without_accelerating_other_speech(self):
        source = dict(characters=list('one two three'), characterStartTimesSeconds=[0]*13,
                      characterEndTimesSeconds=[1]*13)
        tempo, adjusted, wpm = prepare.voice_timing('one two three', source)
        self.assertAlmostEqual(wpm * tempo, 116)
        self.assertGreater(adjusted['characterEndTimesSeconds'][-1], 1)
        source['characterEndTimesSeconds'] = [3]*13
        tempo, adjusted, _ = prepare.voice_timing('one two three', source)
        self.assertEqual(tempo, 1)
        self.assertEqual(adjusted, source)

    def test_score_is_audible_and_every_delivery_is_unhurried(self):
        self.assertGreaterEqual(prepare.MUSIC_LUFS,-23)
        self.assertEqual(prepare.VOICE_LUFS,-18)
        self.assertLessEqual(prepare.MAX_TRUE_PEAK,-2.5)
        self.assertLessEqual(prepare.STORY_WPM, 118)
        self.assertEqual(prepare.MIX_LUFS,-16)

    def test_original_pre_star_recordings_and_score_are_reused(self):
        import hashlib
        archive=ROOT/'work/prologue_flow_20261119/Before/assets/prologue/audio'
        for key in('voice_0','voice_1','voice_4','voice_5','score'):
            self.assertEqual(hashlib.sha256((ROOT/'assets/prologue/audio'/(key+'.mp3')).read_bytes()).digest(),
                             hashlib.sha256((archive/(key+'.mp3')).read_bytes()).digest())


if __name__ == '__main__':
    unittest.main()
