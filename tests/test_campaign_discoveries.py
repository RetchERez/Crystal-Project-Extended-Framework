"""Optional stories must be readable, finite and independent of battle progression."""
import copy
import json
from pathlib import Path
import subprocess
import sys
from tempfile import TemporaryDirectory
import unittest

sys.path.insert(0, str(Path(__file__).resolve().parents[1] / 'prototype_v010/tools'))
from campaign_data import QUEST, read_database
from campaign_discoveries import add_discoveries, keepsake_records, state
from test_campaign_region_quests import LiveLayoutReplay
from test_overworld import GAME
from world_preview import Overworld, coord


class DiscoveriesTest(unittest.TestCase):
    @classmethod
    def setUpClass(cls):
        cls.world = Overworld()
        cls.stock = read_database(GAME, 'item')
        cls.items = keepsake_records(cls.stock)
        cls.staging=TemporaryDirectory()
        cls.addClassCleanup(cls.staging.cleanup)
        output=Path(cls.staging.name)/'mod.json'
        subprocess.run([sys.executable,str(Path(__file__).resolve().parents[1]/'prototype_v010/tools/build_v010.py'),
                        '--game-root',str(GAME),'--world-preview','--output',str(output),
                        '--roster-output',str(output.with_name('roster.json'))],check=True,capture_output=True)
        cls.mod=json.loads(output.read_text(encoding='utf-8'))

    def replay(self):
        replay = LiveLayoutReplay(self.world, copy.deepcopy(self.mod['Entities']))
        replay.items.update(copy.deepcopy(self.stock))
        replay.items.update({row['ID']:row for row in self.items})
        # State-machine tests avoid travel; placement is verified separately.
        replay.walk = lambda *args, **kwargs: None
        return replay

    def test_supper_requires_rest_charge_and_a_real_recruit_and_happens_once(self):
        p=self.replay()
        p.talk('HS_CourtResident_0', 1)
        self.assertFalse(p.flags.get(state('Supper')))
        p.flags[QUEST]=True
        p.variables[2,'HS_PlayerClass']=23
        p.talk('HS_CourtResident_0', 1)
        self.assertFalse(p.flags.get(state('Supper')))
        p.flags['HS_Recruited_00']=True
        p.talk('HS_CourtResident_0', 0)
        self.assertFalse(p.flags.get(state('Supper')))
        p.talk('HS_CourtResident_0', 1)
        self.assertTrue(p.flags.get(state('Supper')))
        self.assertEqual(p.loot[1,2800],1)
        before=p.gold,p.loot.copy()
        p.talk('HS_CourtResident_0',1)
        self.assertEqual((p.gold,p.loot),before)

    def test_letter_can_be_found_without_clue_and_delivered_once(self):
        p=self.replay()
        p.talk('HS_CourtResident_2')
        p.talk('THS_Resident_Duskwater_5_1')
        self.assertFalse(p.flags.get(state('LetterCarried')))
        p.flags[QUEST]=True
        p.talk('THS_Resident_Duskwater_5_1')
        p.talk('HS_CourtResident_2')
        self.assertEqual(p.gold,50)
        self.assertEqual(p.loot[1,2802],1)
        before=p.gold,p.loot.copy()
        for key in ('THS_Resident_Duskwater_5_1','HS_CourtResident_2'):
            p.talk(key)
        self.assertEqual((p.gold,p.loot),before)

    def test_owl_both_homes_are_exclusive_and_repeat_rewards_impossible(self):
        for choice in (1,2):
            with self.subTest(choice=choice):
                p=self.replay()
                p.talk('THS_Discovery_Owl')
                self.assertFalse(p.flags.get(state('OwlCarried')))
                p.flags[QUEST]=True
                p.talk('THS_Discovery_Owl')
                self.assertFalse(p.npc_visible('THS_Discovery_Owl'))
                self.assertFalse(p.npc_visible('HS_GaiaCompanion_23'))
                self.assertFalse(p.flags.get(state('OwlDone')))
                p.flags['HS_Recruited_23']=True
                p.talk('HS_GaiaCompanion_23',0)
                self.assertFalse(p.flags.get(state('OwlDone')))
                p.talk('HS_GaiaCompanion_23',choice)
                self.assertTrue(p.flags.get(state('OwlDone')))
                self.assertEqual(p.npc_visible('THS_Discovery_Owl'),choice==1)
                self.assertEqual(p.npc_visible('THS_Discovery_GaiaOwl'),choice==2)
                self.assertEqual(p.loot[1,2801],1)
                before=p.gold,p.loot.copy()
                p.talk('HS_GaiaCompanion_23')
                self.assertEqual((p.gold,p.loot),before)

    def test_perrin_directions_follow_the_owl_not_the_hero_accomplishments(self):
        p=self.replay()
        p.flags[QUEST]=True
        p.talk('THS_Discovery_Owl')
        p.log.clear()
        p.talk('THS_Resident_Thornwake_1_1')
        spoken=[row['text'] for row in p.log if row['event']=='dialogue']
        self.assertTrue(any('Keep the cloak loose' in text for text in spoken))
        self.assertFalse(any('in the open clearing' in text for text in spoken))

    def test_duet_requires_both_named_recruits_and_bell_repair_and_allows_decline(self):
        p=self.replay()
        p.flags.update({QUEST:True,'HS_Recruited_09':True,
                        'THS_Activity_Bellsunder_Done':True})
        p.talk('HS_GaiaCompanion_09')
        self.assertFalse(p.flags.get(state('Duet')))
        p.flags['HS_Recruited_04']=True
        p.talk('HS_GaiaCompanion_09',0)
        self.assertFalse(p.flags.get(state('Duet')))
        p.talk('HS_GaiaCompanion_09',1)
        self.assertTrue(p.flags.get(state('Duet')))
        before=p.gold,p.loot.copy()
        p.talk('HS_GaiaCompanion_09')
        self.assertEqual((p.gold,p.loot),before)
        self.assertFalse(any('Unite' in key for key in p.flags))

    def test_keepsakes_have_no_usable_or_sellable_power(self):
        self.assertEqual({r['ID'] for r in self.items},set(range(2800,2804)))
        for row in self.items:
            self.assertEqual(row['Cost'],0)
            self.assertEqual(row['MaxCapacity'],1)
            self.assertIsNone(row['AbilityID'])
            self.assertIsNone(row['MapForBiomeID'])
            self.assertEqual(row['SpecialBonus'],0)
            self.assertFalse(row['IsSellable'] or row['IsConsumable'] or row['IsCombat'])

    def test_owl_points_have_open_sky_and_level_interaction_approaches(self):
        p=self.replay()
        for key in ('THS_Discovery_Owl','THS_Discovery_GaiaOwl'):
            row=p.npcs[key]; x,y,z=(row['Coord'][axis] for axis in 'XYZ')
            self.assertNotEqual(self.world.voxel(x,y-1,z)&255,0)
            self.assertTrue(all(self.world.voxel(x,yy,z)&255==0 for yy in range(y,150)))
            self.assertTrue(any(all(self.world.voxel(x+dx,yy,z+dz)&255==0 for yy in range(y,y+3))
                                and self.world.voxel(x+dx,y-1,z+dz)&255 not in (0,246)
                                for dx,dz in ((0,1),(1,0),(0,-1),(-1,0))))


if __name__=='__main__': unittest.main()
