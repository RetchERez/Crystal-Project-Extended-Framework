"""Eight independent regional Archdemons and two local quest routes per town."""
import copy
import json
import re
from pathlib import Path
import sys
import unittest
from collections import deque

ROOT = Path(__file__).resolve().parents[1]
sys.path.insert(0, str(ROOT / 'prototype_v010/tools'))
from campaign_data import QUEST, lore, outer_flag, seal_flag
from campaign_events import main_boss_steps, final_boss_steps, REINFORCED_OUTER
from campaign_region_guides import add_region_guides, guide_flag, survey_flag, SECONDARY_NAMES
from seamless_campaign import adapt_campaign, walk_records, key_of
from seamless_world import SeamlessWorld


def run(steps, flags, *, won=True, answer=1):
    seen=[]; numbers={}
    def condition(c):
        d=c.get('Data') or {}; t=c['ConditionType']
        if t==0: result=True
        elif t==3: result=bool(flags.get(d['VariableKey']))
        elif t==4: result=numbers.get(d['VariableKey'],answer if d['Scope']==0 else 0)==d['Number']
        elif t==22: result=won
        else: raise AssertionError(t)
        return result != c['IsNegation']
    def execute(actions):
        for a in actions:
            t=a['ActionType'];d=a.get('Data') or {}
            if t==3: execute(d['ConditionActionsTrue' if condition(d['Condition']) else 'ConditionActionsFalse'])
            elif t==6: flags[d['VariableKey']]=d['Flag']
            elif t==7: numbers[d['VariableKey']]=d['Number']
            elif t==16: numbers[d['VariableKey']]=numbers.get(d['VariableKey'],0)+d['Number']
            else: seen.append(a)
    execute(steps)
    return seen


class EightArchdemonTests(unittest.TestCase):
    def test_each_main_fight_is_available_without_activity_or_other_boss(self):
        story=lore()
        for i,(realm,data) in enumerate(story['realms'].items()):
            flags={QUEST:True}
            steps=main_boss_steps(story,realm)
            actions=run(steps,flags)
            self.assertEqual([a['Data']['TroopID'] for a in actions if a['ActionType']==27],[1902+10*i])
            self.assertTrue(flags.get(outer_flag(data)),realm)
            self.assertTrue(flags.get(seal_flag(realm)),realm)
            again=run(steps,flags)
            self.assertFalse(any(a['ActionType']==27 for a in again))
            self.assertFalse(any(a['ActionType']==8 for a in again))

    def test_lost_main_fight_does_not_restore_region_or_award_seal(self):
        story=lore()
        for realm,data in story['realms'].items():
            flags={QUEST:True}
            run(main_boss_steps(story,realm),flags,won=False)
            self.assertFalse(flags.get(outer_flag(data)))
            self.assertFalse(flags.get(seal_flag(realm)))

    def test_existing_wins_and_obsolete_reinforcement_flag_do_not_change_fight(self):
        story=lore()
        for i,(realm,data) in enumerate(story['realms'].items()):
            flags={QUEST:True,REINFORCED_OUTER:True}
            flags.update({outer_flag(r):True for name,r in story['realms'].items() if name!=realm})
            actions=run(main_boss_steps(story,realm),flags)
            self.assertEqual([a['Data']['TroopID'] for a in actions if a['ActionType']==27],[1902+10*i])

    def test_final_confrontation_requires_no_keeper_battle(self):
        from campaign_data import FINALE_OPEN
        actions=run(final_boss_steps(lore()),{FINALE_OPEN:True})
        self.assertEqual([a['Data']['TroopID'] for a in actions if a['ActionType']==27],[1990])


class IndependentRegionIntegrationTests(unittest.TestCase):
    @classmethod
    def setUpClass(cls):
        cls.world=SeamlessWorld()
        cls.mod=adapt_campaign(json.loads((ROOT/'work/discoveries_20261118/mod.json').read_text(encoding='utf-8')),cls.world)
        cls.rows={key_of(r):r for r in cls.mod['Entities'] if key_of(r)}

    def test_only_eight_regional_and_one_final_scripted_boss_remain(self):
        battles=[n['Data']['TroopID'] for n in walk_records(self.mod['Entities']) if n.get('ActionType')==27]
        self.assertCountEqual(battles,[1902+10*i for i in range(8)]+[1990])
        self.assertFalse(any(k.startswith('THS_Inner_') for k in self.rows))
        self.assertTrue(all(o['Name']=='Gallery Passage' for k,r in self.rows.items() if k.startswith('THS_Threshold_')
                            for o in r['NpcData']['Outfits']))
        # Each of the two remaining story gates spans three physical lanes.
        # Regional dungeon entrances remain free of progression-locked doors.
        locked=[r for r in self.mod['Entities'] if (r.get('DoorData') or {}).get('RequiredGlobalFlag')]
        self.assertEqual(len(locked),6)
        from collections import Counter
        from campaign_data import FINALE_OPEN
        from campaign_prologue import EXIT_READY
        self.assertEqual(Counter(r['DoorData']['RequiredGlobalFlag'] for r in locked),
                         Counter({FINALE_OPEN:3,EXIT_READY:3}))
        keeper=self.rows['THS_CrownPassageKeeper']
        self.assertFalse(any(n.get('ActionType')==27 for n in walk_records(keeper)))

    def test_each_existing_local_contact_offers_two_trackable_objectives(self):
        for realm,data in lore()['realms'].items():
            row=self.rows['THS_Activity_'+realm+'_Home']
            nodes=list(walk_records(row))
            messages=' '.join(n.get('Data',{}).get('Message','') for n in nodes if n.get('Data'))
            self.assertIn(data['boss'],messages)
            self.assertIn(SECONDARY_NAMES[realm],messages)
            self.assertTrue(any(n.get('ActionType')==6 and n['Data']['VariableKey']==guide_flag(realm) for n in nodes))
            survey=self.rows['THS_RegionSurvey_'+realm]
            self.assertTrue(any(n.get('ActionType')==6 and n['Data']['VariableKey']==survey_flag(realm) for n in walk_records(survey)))

    def test_all_eight_stronghold_guides_describe_current_seal_and_field_routes(self):
        from campaign_memory import region_for_entity
        guides=[r for key,r in self.rows.items() if key.startswith('THS_StrongholdGuide_')]
        self.assertEqual(len(guides),8)
        retired=re.compile(r'deeper guardian|open (?:the )?inner sanctum|past (?:the )?first guardian|Myrgath|Vaelith|Nerith|Caldrath|Orastra|Vhalis|Istriel|Talchor',re.I)
        for row in guides:
            region=region_for_entity(row,self.world)
            text=' '.join(n.get('Message','') for n in walk_records(row))
            self.assertNotRegex(text,retired,key_of(row))
            self.assertIn(lore()['realms'][region]['boss'],text)
            self.assertIn("holds "+region+"'s Star-Seal",text)
            self.assertIn(SECONDARY_NAMES[region],text)
            self.assertIn('field stair',text)

    def test_removed_encounters_orphan_no_progress_flags_or_optional_activity_clues(self):
        old=json.loads((ROOT/'work/discoveries_20261118/mod.json').read_text(encoding='utf-8'))
        writers={n['Data']['VariableKey'] for n in walk_records(self.mod['Entities']) if n.get('ActionType')==6}
        for row in old['Entities']:
            key=key_of(row)
            if key.startswith('THS_Inner_'):
                old_writers={n['Data']['VariableKey'] for n in walk_records(row) if n.get('ActionType')==6}
                self.assertTrue(old_writers<=writers,(key,old_writers-writers))
            if key.startswith('THS_Archive_'):
                self.assertFalse(any(n.get('ActionType') in (6,8) for n in walk_records(row)),key)
        # All eight optional activity Home scripts keep every original flag
        # setter and exact contextual clue after adding local quest tracking.
        for row in old['Entities']:
            key=key_of(row)
            if key.startswith('THS_Activity_'):
                new=self.rows[key]
                for node in walk_records(row):
                    if node.get('ActionType')==6:
                        self.assertIn(node,list(walk_records(new)),key)
                    if node.get('ActionType')==1:
                        self.assertTrue(any(n.get('ActionType')==1 and n['Data']['Message']==node['Data']['Message']
                                            for n in walk_records(new)),(key,node))

    def test_town_walks_to_both_destinations_without_any_boss_victory(self):
        world=self.world;available=world.walk_positions()
        # Every main boss is a solid collider. Reach interaction neighbors;
        # neither route can require stepping through any boss's position.
        blocked={tuple(r['Coord'][a] for a in 'XYZ') for k,r in self.rows.items() if k.startswith('THS_First_')}
        available-=blocked
        for realm in world.poi:
            p=world.poi[realm]
            self.assertIn('secondary_entrance',p)
            self.assertTrue(world.is_walkable(p['secondary_entrance']))
            targets=[p['outer_boss'],p['inner_boss']]
            goals=[{(x+dx,y,z+dz) for dx,dz in ((1,0),(-1,0),(0,1),(0,-1))}&available for x,y,z in targets]
            pending=set(range(2));start=p['town'];seen={start};q=deque([start])
            while q and pending:
                x,y,z=q.popleft()
                pending={i for i in pending if (x,y,z) not in goals[i]}
                for dx,dz in ((1,0),(-1,0),(0,1),(0,-1)):
                    for dy in (0,-1,1):
                        n=x+dx,y+dy,z+dz
                        if n not in available or n in seen:continue
                        if dy:
                            lower=n if dy<0 else (x,y,z)
                            if lower not in world.ramps:continue
                            face=(world.voxel(*lower)>>12)&3
                            if ((0,-1),(1,0),(0,1),(-1,0))[face] != ((-dx,-dz) if dy<0 else (dx,dz)):continue
                        seen.add(n);q.append(n)
            self.assertFalse(pending,(realm,pending))


if __name__=='__main__':unittest.main()
