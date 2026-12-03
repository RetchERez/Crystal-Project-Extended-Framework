import copy
import json
from pathlib import Path
import sys
import unittest

ROOT = Path(__file__).resolve().parents[1]
sys.path.insert(0, str(ROOT / 'prototype_v010/tools'))
from canonical_ending import add_canonical_ending, ENDING_ID, ENDING_PLAYING, PANELS
from campaign_data import FINALE_WON, FINALE_OPEN
from victory_cinematics import walk


def execute(steps, flags, *, won=True, answers=None, trace=None):
    """Small event interpreter: follow actual branches and record durable state at movie entry."""
    trace = [] if trace is None else trace
    answers = answers or {}
    for step in steps:
        kind, data = step['ActionType'], step.get('Data') or {}
        if kind == 3:
            condition = data['Condition']; value = condition.get('Data') or {}
            if condition['ConditionType'] == 22:
                result = won
            elif condition['ConditionType'] == 3:
                result = bool(flags.get(value['VariableKey']))
            elif condition['ConditionType'] == 4:
                result = flags.get(value['VariableKey'], 0) == value['Number']
            else:
                result = True
            execute(data['ConditionActionsTrue' if result != condition['IsNegation'] else 'ConditionActionsFalse'],
                    flags, won=won, answers=answers, trace=trace)
        elif kind == 6:
            flags[data['VariableKey']] = data['Flag']
        elif kind == 7:
            flags[data['VariableKey']] = data['Number']
        elif kind == 16:
            flags[data['VariableKey']] = flags.get(data['VariableKey'], 0) + data['Number']
        elif kind == 14:
            flags[data['AnswerVariableKey']] = answers.get(data['AnswerVariableKey'], 0)
        elif kind == 23:
            trace.append((kind, copy.deepcopy(flags)))
        elif kind == 8:
            trace.append((kind, (data['LootType'], data['LootValue'], data['Count'])))
        elif kind in (1, 61):
            trace.append((kind, data['Message']))
        else:
            trace.append((kind, data))
    return trace


class CanonicalEndingTests(unittest.TestCase):
    @classmethod
    def setUpClass(cls):
        cls.before = json.loads((ROOT / 'work/victory_cinematics_20261122/Mod.json').read_text(encoding='utf8'))
        cls.after = copy.deepcopy(cls.before)
        cls.report = add_canonical_ending(cls.after)
        cls.rows = {e['ID']: e for e in cls.after['Entities']}

    def test_one_65_second_ending_with_little_girl_and_no_variant(self):
        self.assertEqual(ENDING_ID, 308)
        self.assertEqual(sum(p['frames'] for p in PANELS), 65 * 60)
        self.assertEqual(PANELS[0]['frames'], 8 * 60)
        self.assertEqual(len(PANELS), 6)
        self.assertEqual(PANELS[-1]['text'], 'THE END')
        text = ' '.join(p['text'] for p in PANELS)
        self.assertIn('little girl', text)
        self.assertIn('Nan:', text)
        self.assertIn('friend', text)
        self.assertIn('dead', text)
        self.assertEqual(self.report['ending_variants'], 1)
        self.assertFalse(self.report['requires_all_companions'])

    def test_victory_always_plays_once_after_flag_and_unchanged_reward(self):
        actions = self.rows[100300]['NpcData']['Pages'][0]['Actions']
        for mask in (0, 1, 7, (1 << 24) - 1):
            for ledger in (False, True):
                flags = {FINALE_OPEN: True, 'THS_KEEPERS_LEDGER_READ': ledger,
                         **{f'HS_Recruited_{i:02d}': bool(mask & (1 << i)) for i in range(24)}}
                recruits = {k: v for k, v in flags.items() if k.startswith('HS_Recruited_')}
                trace = execute(actions, flags, answers={'THS_Response': 1})
                movies = [x for x in trace if x[0] == 23]
                self.assertEqual(len(movies), 1)
                self.assertTrue(movies[0][1][FINALE_WON])
                self.assertTrue(movies[0][1][ENDING_PLAYING])
                self.assertEqual([x for x in trace if x[0] == 8], [(8, (2, 2116, 1))])
                self.assertLess(next(i for i,x in enumerate(trace) if x[0] == 8),
                                next(i for i,x in enumerate(trace) if x[0] == 23))
                self.assertEqual(recruits, {k: flags[k] for k in recruits})
                self.assertFalse(flags[ENDING_PLAYING])
                self.assertFalse(flags['HS_CutscenePlaying'])
                repeat = execute(actions, flags, answers={'THS_Response': 1})
                self.assertFalse(any(x[0] in (8, 23, 27) for x in repeat))

    def test_loss_and_later_do_not_commit_or_play(self):
        actions = self.rows[100300]['NpcData']['Pages'][0]['Actions']
        for won, answer in ((False, 1), (True, 0)):
            flags = {FINALE_OPEN: True}
            trace = execute(actions, flags, won=won, answers={'THS_Response': answer})
            self.assertFalse(flags.get(FINALE_WON))
            self.assertFalse(any(x[0] in (8, 23) for x in trace))

    def test_safe_native_zero_redirect_and_nonblocking_restored_boss(self):
        npc = self.rows[100300]['NpcData']
        movies = [x for x in walk(npc['Pages']) if x.get('ActionType') == 23]
        self.assertEqual(movies, [{'ActionType': 23, 'Data': {'NarrationID': 0}}])
        alive, restored = npc['Outfits']
        self.assertTrue(alive['Condition']['IsNegation'])
        self.assertEqual(alive['Condition']['Data']['VariableKey'], FINALE_WON)
        self.assertFalse(alive['KeepSpawned'])
        self.assertEqual(restored['PlayerCollision'], 0)
        self.assertIsNone(restored['TextureKey'])
        self.assertEqual(restored['VoxelID'], 6)
        self.assertEqual(restored['Condition']['Data']['VariableKey'], FINALE_WON)

    def test_no_ending_choice_flags_or_recruit_count_gates_anywhere(self):
        for node in walk(self.after['Entities']):
            self.assertNotIn(node.get('VariableKey'), ('THS_ENDING_RECORD', 'THS_ENDING_NEW', 'THS_ReunionRecruitCount'))
        self.assertNotIn('What should the Concord carry forward?', json.dumps(self.after))
        self.assertNotIn('Once all twenty-four', json.dumps(self.after))
        self.assertNotIn('If every companion has joined', json.dumps(self.after))

    def test_optional_table_available_after_victory_and_speeches_only_for_recruits(self):
        actions = self.rows[99410]['NpcData']['Pages'][0]['Actions']
        for recruited in (False, True):
            flags = {FINALE_WON: True, 'HS_Recruited_07': recruited}
            trace = execute(actions, flags, answers={'THS_ReunionAnswer': 1})
            self.assertTrue(flags['THS_REUNION_SEEN'])
            kael = [x for kind,x in trace if kind in (1,61) and x.startswith('Kael:')]
            self.assertEqual(bool(kael), recruited)
            self.assertFalse(any(kind in (8,23,27) for kind,_ in trace))

    def test_npcs_react_to_finale_without_repeating_throne_orders(self):
        for ident in (100301, 100302, 100303):
            trace = execute(self.rows[ident]['NpcData']['Pages'][0]['Actions'], {FINALE_WON: True})
            text = ' '.join(value for kind,value in trace if kind in (1,61))
            self.assertTrue(text)
            self.assertNotIn('opens after', text)
            self.assertNotIn('Follow the gallery lamps', text)
            self.assertIn('remember', text.lower())

    def test_only_narration_and_named_npcs_change_every_combat_and_identity_is_preserved(self):
        for key, value in self.before.items():
            if key not in ('Entities','System'):
                self.assertEqual(value, self.after[key], key)
        for key,value in self.before['System'].items():
            if key != 'NarrationItems': self.assertEqual(value,self.after['System'][key],key)
        self.assertEqual(len(self.before['Entities']),len(self.after['Entities']))
        changed = set(self.report['changed_existing_ids'])
        for old in self.before['Entities']:
            current = self.rows[old['ID']]
            for key in ('ID','Coord','BiomeID','EntityType','SparkData','TreasureData','DoorData'):
                self.assertEqual(old[key],current[key],(old['ID'],key))
            if old['ID'] not in changed: self.assertEqual(old,current)
        self.assertEqual(changed,{99400,99410,100300,100301,100302,100303})
        self.assertEqual(self.before['System']['NarrationItems'],self.after['System']['NarrationItems'][:-1])

    def test_reunion_keeps_its_existing_regional_memory_condition(self):
        def intros(npc):
            return [node for node in walk(npc['Pages']) if node.get('ActionType')==3
                    and str((node['Data']['Condition'].get('Data')or{}).get('VariableKey','')).startswith('THS_BOSS_')
                    and node['Data']['ConditionActionsTrue']==[]]
        original=next(e for e in self.before['Entities']if e['ID']==99410)
        self.assertEqual(intros(original['NpcData']),intros(self.rows[99410]['NpcData']))

    def test_duplicate_scene_fails_before_mutation(self):
        duplicate = copy.deepcopy(self.after)
        with self.assertRaises(ValueError): add_canonical_ending(duplicate)
        self.assertEqual(duplicate,self.after)


if __name__ == '__main__': unittest.main()
