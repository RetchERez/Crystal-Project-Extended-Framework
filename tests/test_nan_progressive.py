"""Nan keeps practical help brief; optional sayings follow any-order victories."""
import sys,unittest
from pathlib import Path
from types import SimpleNamespace
sys.path.insert(0,str(Path(__file__).resolve().parents[1]/'prototype_v010/tools'))
from campaign_data import lore,QUEST,seal_flag,FINALE_OPEN,chart_id,SEAL_COUNT
from campaign_events import steward_steps,NAN_SAYING
from campaign_mounts import NAN_ARRIVAL_LINES
from entity_authoring import entity
from world_preview import Overworld,HEADQUARTERS
from simulate_rc5_playthrough import Replay

class BoundaryRandom:
    def __init__(self,value):self.value=value;self.calls=[]
    def randint(self,low,high):
        self.calls.append((low,high))
        if not low<=self.value<=high:raise AssertionError((self.value,low,high))
        return self.value

class NanProgressiveTests(unittest.TestCase):
    @classmethod
    def setUpClass(cls):
        cls.story=lore();cls.world=Overworld()
        cls.steps=steward_steps(cls.story,HEADQUARTERS,cls.world)
        cls.row=entity(1,(1,133,1),'HS_HeadquartersSteward','Nan',cls.steps,'Actor/Npc_Nan')
    def player(self,flags=()):
        mod=dict(Version='1.0',Entities=[self.row],Items=[],Equipment=[],Monsters=[],Troops=[],Abilities=[],System=dict(TeleportPoints=[dict(Coord=dict(X=1,Y=133,Z=1))],StartingLoot=[]))
        p=Replay(mod,SimpleNamespace(index={(0,0):0}),[]);p.walk=lambda *a,**k:None;p.flags=dict.fromkeys([*flags,f'THS_CHART_{chart_id(self.world.local_map_ids["headquarters"])}'],True)
        return p
    def test_twenty_distinct_sayings_and_compact_two_panel_arrival(self):
        self.assertEqual(len(self.story['nan_quotes']),20)
        self.assertEqual(len(set(self.story['nan_quotes'])),20)
        self.assertEqual(len(NAN_ARRIVAL_LINES),2)
        self.assertLessEqual(sum(len(t.split()) for t in NAN_ARRIVAL_LINES),40)
        self.assertIn('three companions',' '.join(NAN_ARRIVAL_LINES))
        self.assertIn('any road',' '.join(NAN_ARRIVAL_LINES))
        self.assertIn('keeper',' '.join(NAN_ARRIVAL_LINES))
    def test_normal_interaction_never_rolls_or_forces_sayings(self):
        p=self.player([QUEST]);p.random=BoundaryRandom(1);p.talk('HS_HeadquartersSteward',0)
        self.assertEqual(p.random.calls,[])
        self.assertFalse([e for e in p.log if e['event']=='dialogue'])
    def test_all_256_any_order_subsets_unlock_four_plus_two_per_actual_seal(self):
        flags=[seal_flag(name) for name in self.story['realms']]
        for subset in range(256):
            won=[f for i,f in enumerate(flags) if subset&(1<<i)];pool=4+2*len(won)
            observed=[]
            for value in range(1,pool+1):
                p=self.player([QUEST,'THS_NanFirstSayingHeard',*won]);p.random=BoundaryRandom(value);p.variables[2,SEAL_COUNT]=99
                p.talk('HS_HeadquartersSteward',7)
                self.assertEqual(p.random.calls,[(1,pool)],subset)
                lines=[e['text'] for e in p.log if e['event']=='dialogue']
                self.assertEqual(lines,[self.story['nan_quotes'][value-1]],subset)
                self.assertEqual(p.gold,0);self.assertFalse(p.loot)
                observed.extend(lines)
            self.assertEqual(observed,self.story['nan_quotes'][:pool])
    def test_first_exact_quote_recurs_in_bag_and_new_unlocks_preserve_heard_progress(self):
        p=self.player([QUEST]);p.random=BoundaryRandom(1)
        def talk():
            start=len(p.log);p.talk('HS_HeadquartersSteward',7)
            return [e['text'] for e in p.log[start:] if e['event']=='dialogue'][0]
        first=talk();self.assertEqual(first,self.story['nan_quotes'][0]);self.assertEqual(p.random.calls,[])
        first_cycle=[first]+[talk() for _ in range(3)]
        self.assertEqual(len(set(first_cycle)),4)
        next_quote=talk();self.assertNotEqual(next_quote,first_cycle[-1])
        next_cycle=[next_quote]+[talk() for _ in range(3)]
        self.assertEqual(set(next_cycle),set(first_cycle))
        self.assertIn(first,next_cycle)
        p.flags[seal_flag(next(iter(self.story['realms'])))]=True
        self.assertEqual([talk(),talk()],self.story['nan_quotes'][4:6])

    def test_journal_subchoice_seven_never_falls_through_to_talk(self):
        for menu in (5,6):
            p=self.player([QUEST]);p.random=BoundaryRandom(1)
            p.talk('HS_HeadquartersSteward',menu,7)
            self.assertFalse(p.flags.get('THS_NanFirstSayingHeard'))
            self.assertFalse(any(k.startswith('THS_NanSayingHeard_') and v for k,v in p.flags.items()))
            self.assertEqual(p.random.calls,[])
            self.assertFalse(any(e.get('text') in self.story['nan_quotes'] for e in p.log))

    def test_report_still_opens_finale_only_at_eight_actual_seals(self):
        flags=[seal_flag(name) for name in self.story['realms']]
        for n in (0,7,8):
            p=self.player([QUEST,*flags[:n]]);p.talk('HS_HeadquartersSteward',1)
            self.assertEqual(bool(p.flags.get(FINALE_OPEN)),n==8)

if __name__=='__main__':unittest.main()
