"""Nan's remembered childhood survives watched or skipped welcome scenes."""
import copy
import json
from pathlib import Path
import sys
import unittest

ROOT=Path(__file__).resolve().parents[1]
sys.path.insert(0,str(ROOT/'prototype_v010/tools'))
from campaign_data import lore
from campaign_memory import apply_memory_restoration
from entity_authoring import action, entity, say


class NanMemoryTests(unittest.TestCase):
    def test_only_nan_keeps_her_authored_memory_before_regional_clear(self):
        nan=entity(40,(1,133,1),'HS_HeadquartersSteward','Nan',[action(0),say('I remember my mother.'),action(2)])
        neighbor=entity(41,(2,133,1),'THS_CourtNeighbor_0','Ressa',[action(0),say('I mend cloaks.'),action(2)],biome=183)
        old=copy.deepcopy(nan)
        world=type('World',(),{'size':1024,'region_at':lambda self,x,z:'Thornwake'})()
        report=apply_memory_restoration({'Entities':[nan,neighbor]},world)
        self.assertEqual(nan,old)
        self.assertNotIn('HS_HeadquartersSteward',report['npc_regions'])
        self.assertIn('Nan',report['excluded_npcs']['HS_HeadquartersSteward'])
        self.assertIn('THS_CourtNeighbor_0',report['npc_regions'])

    def test_canonical_gameplay_repeats_the_identity_and_lifelong_prayer(self):
        story=lore()
        text=' '.join(story['nan_first_meeting'])
        for phrase in ('little girl','mother','only one','never forgot','praying all these years','Tonight, you answered'):
            self.assertIn(phrase.lower(),text.lower())
        for obsolete in ('bent time','decades passed','outside our years','old while you were falling'):
            self.assertNotIn(obsolete,(' '.join(story['opening'])+' '+text).lower())
        self.assertTrue(story['nan_first_meeting'][-1].endswith('You, our Fallen Star, have come in our time of need.'))
        self.assertIn('little girl',' '.join(story['opening']).lower())


class NanMeetingTests(unittest.TestCase):
    @classmethod
    def setUpClass(cls):
        import campaign_prologue
        from seamless_world import SeamlessWorld
        cls.p=campaign_prologue
        cls.mod=json.loads((ROOT/'work/discoveries_20261118/mod.json').read_text(encoding='utf-8'))
        campaign_prologue.add_prologue(cls.mod,SeamlessWorld())

    def test_regular_identity_dialogue_follows_both_watched_and_skipped_welcome(self):
        from test_campaign_prologue import TutorialReplay
        class Replay(TutorialReplay):
            def __init__(self,*args,**kwargs):
                super().__init__(*args,**kwargs);self.lines=[]
            def actions(self,actions):
                for step in actions:
                    if step['ActionType']==1:
                        self.lines.append((step['Data']['Message'],self.flags.get(self.p.CUTSCENE_PLAYING,False)))
                    else:super().actions([step])
        states=[]
        for skipped in (False,True):
            model=Replay(self.mod,self.p,skip=skipped)
            model.flags[self.p.EXIT_READY]=True
            model.run(self.p.NAN_KEY,trigger=1)
            expected=lore()['nan_first_meeting']
            self.assertEqual([line for line,playing in model.lines],expected)
            self.assertFalse(any(playing for line,playing in model.lines))
            self.assertTrue(model.flags[self.p.NAN_IDENTITY_TOLD])
            self.assertTrue(model.flags[self.p.NAN_WELCOMED])
            model.run(self.p.NAN_KEY,trigger=1)
            self.assertEqual(len(model.lines),len(expected))
            states.append(model.flags)
        self.assertEqual(states[0],states[1])


if __name__=='__main__':unittest.main()
