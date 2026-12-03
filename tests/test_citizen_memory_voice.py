"""Individual loss voices, with usable records and unchanged restored speech."""
import copy
import json
from pathlib import Path
import sys
import unittest

ROOT = Path(__file__).resolve().parents[1]
sys.path.insert(0, str(ROOT / 'prototype_v010/tools'))
import campaign_memory as memory
from entity_authoring import action, entity, say, page


class CitizenVoiceTests(unittest.TestCase):
    def test_every_authored_ordinary_person_has_an_individual_loss_line(self):
        fixture = ROOT / 'work/quintar_equalization_20261119/mod.json'
        mod = json.loads(fixture.read_text(encoding='utf-8'))
        people = [r for r in mod['Entities'] if not memory._exception(r)
                  and memory._name(r) not in memory.COMPANION_FRAGMENTS]
        lines = {}
        for row in people:
            key = row['NpcData']['Key']
            self.assertTrue(getattr(memory, 'has_authored_loss_voice', lambda r: False)(row), key)
            line = memory._fragment(row)
            self.assertLessEqual(len(line), 240, key)
            self.assertFalse(any(old in line for old in memory.HESITATIONS), key)
            lines[key] = line.split(': ', 1)[-1]
        self.assertEqual(len(set(lines.values())), len(lines), 'Distinct actors need distinct loss beats')

    def test_family_uncertainty_example_is_used_once(self):
        lines = list(getattr(memory, 'CITIZEN_LOSS_VOICES', {}).values())
        self.assertEqual(sum('daughter. Or a son?' in line for line in lines), 1)
        self.assertIn('handprints', memory.CITIZEN_LOSS_VOICES['Miller Voss'])

    def test_operational_clues_survive_without_claiming_personal_recollection(self):
        personal = 'I remember my sister. Read the blue ledger, then bring the pin to the Last Chorus.'
        clue = 'Ilyra needs a reading from the brass plate at the Falling Archive and another from the Dreamglass Basin. Compare them here.'
        row = entity(40, (1, 133, 1), 'THS_Activity_Astravale_Home', 'Reader Halden',
                     [action(0), say(personal), say(clue), action(2)])
        original = copy.deepcopy(row)
        world = type('World', (), {'size': 1024, 'region_at': lambda self, x, z: 'Astravale'})()
        memory.apply_memory_restoration({'Entities': [row]}, world)
        branches = row['NpcData']['Pages'][0]['Actions'][2:4]
        lost = [b['Data']['ConditionActionsFalse'][0]['Data']['Message'] for b in branches]
        self.assertNotEqual(lost[0], personal)
        self.assertIn('Read the blue ledger', lost[0])
        self.assertIn('Last Chorus', lost[0])
        self.assertIn('record', lost[0].lower())
        self.assertEqual(lost[1], clue)
        restored = [b['Data']['ConditionActionsTrue'][0] for b in branches]
        self.assertEqual(restored, original['NpcData']['Pages'][0]['Actions'][1:3])

    def test_neighbor_banter_waits_for_local_restoration(self):
        row = entity(41, (1, 133, 1), 'THS_ExpandedResident_Bellsunder_1_0', 'Miller Voss',
                     [action(0), say('My children call the flour dust a security system.'), action(2)], biome=168)
        world = type('World', (), {'size': 1024, 'region_at': lambda self, x, z: 'Bellsunder'})()
        memory.apply_memory_restoration({'Entities': [row]}, world)
        branch = row['NpcData']['Pages'][0]['Actions'][2]
        self.assertEqual(branch['Data']['ConditionActionsFalse'], [])
        self.assertEqual(branch['Data']['Condition']['Data']['VariableKey'], memory.first_demon_flag('Bellsunder'))

    def test_third_person_family_and_old_lessons_are_not_clear_recollections(self):
        for text in ('Mira used to bring me cocoons. Follow the north road.',
                     'Ilyra taught me to write a witness name beside every account.',
                     'Granddad says the gate squeaks in B flat.',
                     "I've grown up beside that old well."):
            with self.subTest(text=text):
                self.assertTrue(memory._personal_claim(text))
                self.assertNotEqual(memory._preclear_speech(text), text)
                self.assertIn(text, memory._preclear_speech(text))

    def test_automatic_quintar_gift_page_is_preserved_verbatim(self):
        row = entity(43, (1, 133, 1), 'THS_QuintarStable_0', 'Nera, Quintar Keeper',
                     [action(0), say('The tack needs oil.'), action(2)])
        gift = page([say('Whoever owned this Quintar took care of her.'),
                     say('That is my name on her tack. Oh... it was me?'),
                     say('Please take good care of her. She is yours to ride.')])
        gift.update(TriggerType=1, Context=2)
        row['NpcData']['Pages'].append(copy.deepcopy(gift))
        world = type('World', (), {'size': 1024, 'region_at': lambda self, x, z: 'Thornwake'})()
        memory.apply_memory_restoration({'Entities': [row]}, world)
        self.assertEqual(row['NpcData']['Pages'][1], gift)


if __name__ == '__main__':
    unittest.main()
