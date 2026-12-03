"""Interaction-time regional memory restoration, with quest actions kept intact."""
import copy
from collections import Counter
import json
from pathlib import Path
import sys
import unittest

ROOT = Path(__file__).resolve().parents[1]
sys.path.insert(0, str(ROOT / 'prototype_v010/tools'))
from entity_authoring import action, ask, branch, cond_flag, entity, flag, say
from campaign_memory import apply_memory_restoration, first_demon_flag, region_for_entity
from campaign_memory import _walk, _fragment
from campaign_region_quests import SCRIPTS, ACTIVITIES
from seamless_sidequests import giver_steps, QUESTS


class World:
    size = 1024
    def region_at(self, x, z):
        return 'Emberfall'


def execute(actions, flags):
    result = []
    for step in actions:
        if step['ActionType'] == 3:
            data = step['Data']; condition = data['Condition']
            kind = condition['ConditionType']; value = condition.get('Data') or {}
            if kind == 0:
                yes = True
            elif kind == 3:
                yes = bool(flags.get(value['VariableKey']))
            elif kind == 4:
                yes = flags.get(value['VariableKey'], 0) == value['Number']
            else:
                raise AssertionError('Unhandled production condition ' + str(kind))
            yes = yes != condition['IsNegation']
            result += execute(data['ConditionActionsTrue' if yes else 'ConditionActionsFalse'], flags)
        else:
            result.append(step)
    return result


class MemoryRestorationTests(unittest.TestCase):
    def npc(self, key='THS_Resident_Bellsunder_1_0', name='Aunt Nessa', biome=168):
        return entity(42, (400, 133, 580), key, name, [action(0),
            say('Soup is hot. My sister always asks for mint.'),
            ask('Bring back the bell clapper?', [('Yes', 1), ('Leave', 0)], 'Choice'),
            flag('QUEST_ACCEPTED'), action(15), action(2)], biome=biome)

    def test_region_uses_authored_home_and_biome_before_territory(self):
        self.assertEqual(region_for_entity(self.npc(), World()), 'Bellsunder')
        self.assertEqual(region_for_entity(self.npc('unknown', biome=179), World()), 'Sunchasm')
        self.assertEqual(region_for_entity(self.npc('HS_CourtResident_1', biome=183), World()), 'Thornwake')
        self.assertEqual(region_for_entity(self.npc('HS_GaiaCompanion_04', biome=158), World()), 'Bellsunder')
        self.assertEqual(region_for_entity(self.npc('unknown', biome=999), World()), 'Emberfall')

    def test_cached_page_changes_immediately_only_for_its_local_first_demon(self):
        row = self.npc(); original = copy.deepcopy(row)
        apply_memory_restoration({'Entities': [row]}, World())
        page = row['NpcData']['Pages'][0]  # Hold the same page across victory.
        before = execute(page['Actions'], {})
        other = execute(page['Actions'], {first_demon_flag('Thornwake'): True})
        after = execute(page['Actions'], {first_demon_flag('Bellsunder'): True})
        self.assertEqual(before, other)
        self.assertIn(say(_fragment(original)), before)
        self.assertNotIn(say(_fragment(original)), after)
        self.assertIn(original['NpcData']['Pages'][0]['Actions'][1], after)
        for state in (before, after):
            self.assertIn(flag('QUEST_ACCEPTED'), state)
            self.assertIn(action(15), state)
            menus = [a for a in state if a['ActionType'] == 14]
            self.assertEqual(menus[0]['Data']['Choices'], original['NpcData']['Pages'][0]['Actions'][2]['Data']['Choices'])
        self.assertEqual(page['Condition'], original['NpcData']['Pages'][0]['Condition'])

    def test_direction_and_quest_information_available_while_memory_lost(self):
        row = self.npc('HS_StartingTownGate', 'Gatekeeper Lio', 183)
        row['NpcData']['Pages'][0]['Actions'] = [say("Follow the east road northeast to Nan at Gaia's Spear. Bring three mint leaves to the clinic.")]
        apply_memory_restoration({'Entities': [row]}, World())
        text = ' '.join(a['Data']['Message'] for a in execute(row['NpcData']['Pages'][0]['Actions'], {}) if a['ActionType'] == 1)
        self.assertIn('east road', text)
        self.assertIn('three mint leaves', text)

    def test_beren_and_companion_personal_memory_do_not_disable_skills(self):
        beren = self.npc('THS_CourtNeighbor_2', 'Master Ven', 183)
        hero = self.npc('HS_Hero_04', 'Maris (Cleric)', 168)
        apply_memory_restoration({'Entities': [beren, hero]}, World())
        self.assertEqual(beren['NpcData']['Outfits'][0]['Name'], 'Beren')
        before = str(execute(beren['NpcData']['Pages'][0]['Actions'], {})).lower()
        self.assertIn('door', before)
        self.assertIn('key', before)
        companion = str(execute(hero['NpcData']['Pages'][0]['Actions'], {})).lower()
        self.assertIn('heal', companion)
        self.assertIn('remember', companion)

    def test_full_authored_campaign_has_no_untouched_town_speech(self):
        path = ROOT / 'work/memory_restoration_20261119/before/mod.json'
        if not path.exists():
            self.skipTest('Local baseline fixture absent')
        mod = json.loads(path.read_text(encoding='utf-8'))
        original = copy.deepcopy(mod)
        report = apply_memory_restoration(mod, World())
        self.assertGreater(report['affected_npcs'], 250)
        self.assertEqual(len(report['regions']), 8)
        self.assertEqual(len(report['npc_regions']), report['affected_npcs'])
        for row in mod['Entities']:
            npc = row.get('NpcData') or {}; key = npc.get('Key', '')
            if key.startswith(('THS_Resident_', 'THS_ExpandedResident_', 'THS_CourtNeighbor_', 'HS_CourtResident_', 'HS_Hero_', 'HS_GaiaCompanion_')):
                if any('/Animal_' in (o.get('TextureKey') or '') for o in npc.get('Outfits', [])):
                    continue
                self.assertIn(key, report['npc_regions'], key)
        self.assertTrue(report['excluded_npcs'])
        # Exact gameplay leaves, including all menu options/costs and flag,
        # reward, recruit, transport, rest and quest actions, remain unchanged.
        def gameplay(value):
            return Counter(json.dumps(n, sort_keys=True) for n in _walk(value)
                           if 'ActionType' in n and n['ActionType'] not in (1, 3))
        self.assertEqual(gameplay(mod['Entities']), gameplay(original['Entities']))
        for before, after in zip(original['Entities'], mod['Entities']):
            if before.get('NpcData'):
                self.assertEqual([p['Condition'] for p in before['NpcData']['Pages']],
                                 [p['Condition'] for p in after['NpcData']['Pages']])

    def test_preclear_fragments_use_preclear_canon_without_victory_spoilers(self):
        row = self.npc('HS_TownHost_Thornwake', 'Tiller Mae', 172)
        row['NpcData']['Pages'][0]['Actions'] = [branch(cond_flag('THS_BOSS_VEYRA'),
            [say("Veyra's gone. We cleared the whole storehouse.")],
            [say('We used to price our seed by the harvest.')])]
        text = _fragment(row)
        self.assertNotIn("Veyra's gone", text)
        self.assertIn('seed', text)

    def activity(self, realm):
        name = ACTIVITIES[realm]['npcs']['Home'][1]
        return entity(500, (400, 133, 580), 'THS_Activity_' + realm + '_Home', name,
                      [action(0), *SCRIPTS[realm]()['Home'], action(2)])

    def messages(self, row, flags=None):
        return [s['Data']['Message'] for s in execute(row['NpcData']['Pages'][0]['Actions'], flags or {})
                if s['ActionType'] == 1]

    def test_production_prerequisite_clues_survive_before_first_demon(self):
        cases = (
            ('Astravale', {}, "Ilyra needs a reading from the brass plate at the Falling Archive and another from the Dreamglass Basin. Compare them here."),
            ('Astravale', {'THS_Activity_Astravale_PlateRead': True},
             'The plate shows a doubled star. Ask the observer at Dreamglass Basin what she sees in water.'),
            ('Bellsunder', {}, "Threnody's silence reaches the clinic. Cato made a repair pin at Underbell Passage. The bell hangs at the Last Chorus."),
            ('Gloamfen', {}, 'The last family is still waiting at the Unfinished Funeral. The lamplighter at the Lantern Crypt has a light for them.'),
        )
        for realm, flags, clue in cases:
            with self.subTest(realm=realm, flags=flags):
                row = self.activity(realm)
                self.assertIn(clue, self.messages(row, flags), 'Production fixture must reach the clue')
                apply_memory_restoration({'Entities': [row]}, World())
                self.assertIn(clue, self.messages(row, flags))

    def test_production_quest_fragments_do_not_claim_future_completion(self):
        alis = self.activity('Bellsunder')
        teren = entity(501, (400, 133, 580), 'THS_SideQuest_Emberfall_giver', QUESTS['Emberfall']['giver'],
                       [action(0), *giver_steps('Emberfall'), action(2)])
        for row, false_fact in ((alis, 'The common bell rings'), (teren, 'Both envelopes have gone')):
            with self.subTest(key=row['NpcData']['Key']):
                apply_memory_restoration({'Entities': [row]}, World())
                self.assertNotIn(false_fact, ' '.join(self.messages(row)))

    def test_all_eight_activity_givers_keep_every_reachable_context_line(self):
        for realm in SCRIPTS:
            original = self.activity(realm)
            row = copy.deepcopy(original)
            apply_memory_restoration({'Entities': [row]}, World())
            keys = {n['Data']['VariableKey'] for n in _walk(original)
                    if n.get('ConditionType') == 3}
            states = [{}, {k: True for k in keys}] + [{key: True} for key in sorted(keys)]
            for flags in states:
                with self.subTest(realm=realm, flags=flags):
                    # Clues survive intact; personal historical context is read
                    # from a record rather than asserted as clear recollection.
                    spoken = self.messages(row, flags)[1:]
                    source = self.messages(original, flags)
                    self.assertEqual(len(spoken), len(source))
                    for original_line, actual_line in zip(source, spoken):
                        self.assertIn(original_line, actual_line)
                        if original_line != actual_line:
                            self.assertIn('record says:', actual_line)
                            self.assertIn('cannot place the day', actual_line)


if __name__ == '__main__':
    unittest.main()
