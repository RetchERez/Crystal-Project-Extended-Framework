import sys, unittest
from pathlib import Path
ROOT=Path(__file__).resolve().parents[1]
sys.path.insert(0,str(ROOT/'prototype_v010/tools'))
from canonical_ending import PANELS

class EndingNarrationReleaseTests(unittest.TestCase):
    def test_restoration_subtitle_matches_spoken_passage(self):
        self.assertEqual(PANELS[1]['text'], 'The names came back. So did the stories. We could remember those we’d lost, and begin to live again.')

    def test_nan_subtitle_matches_complete_homecoming_passage(self):
        self.assertEqual(PANELS[3]['text'], "Nan: 'You heard a little girl’s prayer. Now, after everything you’ve carried… come inside, my dear. You’re home.'")

    def test_unvoiced_companion_panel_preserves_meaning_of_loss(self):
        self.assertIn('The dead do not return',PANELS[2]['text'])

    def test_existing_movie_timing_and_end_title_are_preserved(self):
        self.assertEqual([p['frames']for p in PANELS],[480,780,780,900,720,240])
        self.assertEqual(PANELS[5]['text'],'THE END')

if __name__=='__main__':unittest.main()
