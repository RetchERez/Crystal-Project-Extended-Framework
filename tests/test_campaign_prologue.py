import importlib.util
import copy
from collections import Counter
import json
from pathlib import Path
import sys
import unittest

ROOT=Path(__file__).resolve().parents[1]
sys.path.insert(0,str(ROOT/'prototype_v010/tools'))

class PrologueTest(unittest.TestCase):
    def test_prologue_is_available_as_native_campaign_data(self):
        self.assertIsNotNone(importlib.util.find_spec('campaign_prologue'),
                             'The automatic native prologue authoring module is missing')

    def test_restored_full_story_flows_into_native_fall_and_narrated_cavern(self):
        plan=json.loads((ROOT/'canon/PROLOGUE.json').read_text())
        self.assertEqual([s['key']for s in plan['scenes']],['castle','keeper','prayer','ward','fall','cavern'])
        self.assertEqual(sum(s['seconds'] for s in plan['scenes']),plan['total_seconds'])
        self.assertTrue(plan['duration_policy']['user_requested_full_restore'])
        self.assertLessEqual(plan['total_seconds']+plan['welcome']['seconds'],210)
        self.assertTrue(plan['scenes'][0]['text'].startswith('We blamed old age.'))
        self.assertIn('But the girl remembered.',plan['scenes'][2]['text'])
        self.assertIn('All her life',plan['scenes'][3]['text'])
        text=' '.join(s['text'] for s in plan['scenes'])
        for phrase in ['Vardrek, the Forgotten','Eight Archdemons','ward','wings','The hillside broke']:
            self.assertIn(phrase,text)


class TutorialDataTests(unittest.TestCase):
    @classmethod
    def setUpClass(cls):
        cls.module = None
        if importlib.util.find_spec('campaign_prologue'):
            import campaign_prologue
            from seamless_world import SeamlessWorld
            cls.module = campaign_prologue
            cls.world = SeamlessWorld()
            cls.mod = json.loads((ROOT / 'work/discoveries_20261118/mod.json').read_text(encoding='utf-8'))
            campaign_prologue.add_prologue(cls.mod, cls.world)

    def authored(self):
        self.assertIsNotNone(self.module, 'The physical tutorial needs native campaign data')
        return self.module

    def test_narration_and_native_title_spawn(self):
        p = self.authored()
        rows = {r['ID']: r for r in self.mod['System']['NarrationItems']}
        plan=json.loads((ROOT/'canon/PROLOGUE.json').read_text())
        count=len(plan['scenes'])+1
        self.assertEqual(count,7)
        self.assertEqual([rows[100+i]['MusicCue'] for i in range(count)], list(range(200,200+count)))
        old = json.loads((ROOT / 'work/discoveries_20261118/mod.json').read_text(encoding='utf-8'))
        self.assertEqual(rows[0],next(r for r in old['System']['NarrationItems'] if r['ID'] == 0))
        start = self.mod['System']['TeleportPoints'][0]
        self.assertEqual(start['Name'], 'Lantern Court')
        x, y, z = self.world.opening_spawn
        self.assertEqual(start['Coord'], dict(X=x, Y=y, Z=z + 1))
        trigger = next(r for r in self.mod['Entities'] if (r.get('NpcData') or {}).get('Key') == p.INTRO_KEY)
        page = trigger['NpcData']['Pages'][0]
        self.assertEqual((page['TriggerType'], page['Context']), (2, 2))
        self.assertEqual(page['Condition']['Data']['VariableKey'], 'HS_TitleArrival')

    def test_opening_and_nan_enter_separate_skippable_narration_scenes(self):
        p = self.authored()
        from seamless_campaign import walk_records
        actions = [r for r in walk_records(self.mod['Entities']) if r.get('ActionType') == 23]
        self.assertEqual(len(actions), 2)
        for key, welcome in ((p.INTRO_KEY, False), (p.NAN_KEY, True)):
            model = TutorialReplay(self.mod, p)
            model.flags.update({p.EXIT_READY: True})
            model.run(key, trigger=2 if key == p.INTRO_KEY else 1)
            self.assertEqual(model.narration_states, [(0, True, welcome)])
            self.assertFalse(model.flags.get(p.CUTSCENE_PLAYING,False))
            self.assertFalse(model.flags.get('HS_NanWelcomePlaying',False))

    def test_two_permanent_pursuing_encounters_and_safe_nan(self):
        p = self.authored()
        encounters = [r for r in self.mod['Entities'] if r.get('SparkData') and r['BiomeID'] == 186]
        self.assertEqual(len(encounters), 2)
        self.assertEqual({tuple(r['Coord'][a] for a in 'XYZ') for r in encounters}, set(self.world.fall_cave['encounters']))
        for row, won in zip(sorted(encounters, key=lambda r: r['ID']), p.BATTLE_FLAGS):
            data = row['SparkData']
            self.assertTrue(data['IsUnique'])
            self.assertEqual(data['SetGlobalFlagOnVictory'], won)
            self.assertTrue(data['GlobalFlagOnVictoryIsTrue'])
            self.assertFalse(data['GlobalFlagOnVictoryIsTemp'])
            self.assertFalse(data['UnSetGlobalFlagOnSpawn'])
            self.assertEqual(len(data['TroopPages']), 1)
            spark = next(s for s in self.mod['Sparks'] if s['ID'] == data['SparkID'])
            self.assertGreater(spark['WanderRadius'], 0)
            self.assertGreater(spark['AggroSpeed'], 0)
            self.assertTrue(spark['RequiresLos'])
            self.assertEqual(data['TriggerNpcOnVictory'], p.GATE_CONTROL_KEY)
        for monster in self.mod['Monsters']:
            if monster['ID'] in p.MONSTER_IDS:
                self.assertEqual((monster['Level'], monster['PDef'], monster['MDef']), (1, 0, 0))
        biome = next(b for b in self.mod['Biomes'] if b['ID'] == 186)
        self.assertEqual(biome['Name'], 'Fallen Star Cavern')
        self.assertEqual(biome['MusicCue'],32)
        self.assertEqual(biome['BaseID'], 0)
        self.assertEqual(len([i for i in self.mod['Items'] if i.get('MapForBiomeID') == 186]), 1)
        nan = next(r for r in self.mod['Entities'] if (r.get('NpcData') or {}).get('Key') == p.NAN_KEY)
        self.assertEqual(nan['BiomeID'], 183)
        self.assertIsNone(nan['NpcData']['Outfits'][0]['TextureKey'])
        self.assertEqual(nan['NpcData']['Pages'][0]['Context'], 2)

    def test_victory_callback_remains_valid_before_both_wins(self):
        p=self.authored()
        controller=next(r for r in self.mod['Entities'] if (r.get('NpcData') or {}).get('Key')==p.GATE_CONTROL_KEY)
        callbacks=[page for page in controller['NpcData']['Pages'] if page['TriggerType']==4]
        self.assertEqual(len(callbacks),1,'Victory must reach an always-valid native TriggerNpc page, even when its auto page was cached inactive')
        for order in [(0,1),(1,0)]:
            model=TutorialReplay(self.mod,p)
            self.assertTrue(model.condition(callbacks[0]['Condition']))
            for index,battle in enumerate(order):
                model.flags[p.BATTLE_FLAGS[battle]]=True
                model.run(p.GATE_CONTROL_KEY,trigger=4)
                self.assertEqual(model.gate_open(),index==1)
        from seamless_campaign import walk_records
        refreshes=[a for a in walk_records(callbacks[0]['Actions']) if a.get('ActionType')==48]
        self.assertTrue(any(a['Data']['NpcKey']==p.NAN_KEY and a['Data'].get('RefreshCurrentPage') for a in refreshes),
                        'Nan\'s cached arrival page must refresh after the exit flag changes')

    def test_no_supply_box_pickup_or_empty_crate_remains(self):
        from seamless_campaign import walk_records
        rows = [r for r in self.mod['Entities'] if 114000 <= r['ID'] <= 114010]
        self.assertNotIn(114001, {r['ID'] for r in rows})
        self.assertNotIn('THS_TutorialSupplies', {(r.get('NpcData') or {}).get('Key') for r in rows})
        self.assertFalse(any(n.get('VoxelID') in (159, 161) for n in walk_records(rows)))
        self.assertFalse(any(n.get('ActionType') == 8 for n in walk_records([r for r in rows if r['ID'] != 114007])),
                         'Starting supplies must already be in inventory before field events')
        sign = next(r for r in rows if r['ID'] == 114008)
        self.assertIn('Use your starting supplies', sign['SignData']['Message'])
        self.assertNotIn('Take the supplies', sign['SignData']['Message'])

    def test_three_gate_parts_share_both_victories_and_reserved_ids(self):
        p=self.authored()
        parts=[r for r in self.mod['Entities'] if r['ID'] in (114006,114009,114010)]
        self.assertEqual(len(parts),3)
        self.assertEqual({r['DoorData']['RequiredGlobalFlag'] for r in parts},{p.EXIT_READY})
        self.assertTrue(all(r['DoorData']['IsLocked'] for r in parts))
        x,y,z=self.world.fall_cave['exit_gate']
        self.assertEqual({tuple(r['Coord'][a] for a in 'XYZ') for r in parts},{(x,y,z+i) for i in (-1,0,1)})

    def test_watch_skip_and_reload_preserve_same_rewards_and_flags(self):
        p = self.authored()
        def play(skip):
            model = TutorialReplay(self.mod, p, skip=skip)
            model.run(p.NAN_KEY, trigger=1)
            self.assertEqual(model.narrations, [])
            model.run(p.INTRO_KEY, trigger=2)
            self.assertFalse(model.flags.get('HS_CutscenePlaying'))
            self.assertEqual(model.items[1800], 2)
            self.assertEqual(model.items[1801], 2)
            self.assertFalse(model.gate_open())
            model.win(0)
            self.assertFalse(model.gate_open())
            model.run(p.RECOVERY_KEY)
            model.run(p.RECOVERY_KEY)
            self.assertEqual(model.heals, 1)
            model.win(1)
            self.assertTrue(model.gate_open())
            model.run(p.NAN_KEY, trigger=1)
            self.assertTrue(model.flags[p.TUTORIAL_COMPLETE])
            self.assertTrue(model.flags[p.NAN_WELCOMED])
            from campaign_data import QUEST
            self.assertTrue(model.flags.get(QUEST))
            self.assertTrue(model.flags.get('THS_Quintar_Basic'))
            self.assertEqual(model.mount,1)
            model.run(p.INTRO_KEY, trigger=2)
            model.run(p.NAN_KEY, trigger=1)
            # Save/reload retains the native unique encounter IDs and flags.
            restored = copy.copy(model)
            restored.flags = json.loads(json.dumps(model.flags))
            restored.defeated = set(model.defeated)
            restored.items = model.items.copy()
            restored.narrations = list(model.narrations)
            restored.win(0)
            restored.win(1)
            self.assertEqual(restored.battles, 2)
            self.assertEqual(restored.narrations, [0, 0])
            return restored.flags, restored.items, restored.heals
        self.assertEqual(play(False), play(True))

    def test_nans_locations_are_mutually_exclusive_for_new_game(self):
        p = self.authored()
        model = TutorialReplay(self.mod, p)
        hq = next(r for r in self.mod['Entities'] if (r.get('NpcData') or {}).get('Key') == 'HS_HeadquartersSteward')
        outside = next(r for r in self.mod['Entities'] if (r.get('NpcData') or {}).get('Key') == p.NAN_KEY)
        def visible(row):
            return any(o['TextureKey'] is not None and model.condition(o['Condition']) for o in row['NpcData']['Outfits'])
        self.assertFalse(visible(hq))
        self.assertFalse(visible(outside))
        model.run(p.INTRO_KEY, trigger=2)
        self.assertFalse(visible(hq))
        model.win(0)
        model.win(1)
        model.run(p.NAN_KEY, trigger=1)
        self.assertTrue(visible(hq))
        self.assertFalse(visible(outside))


class TutorialReplay:
    """Interpret authored native flags/actions; UI timing is verified separately."""
    def __init__(self, mod, module, skip=False):
        self.mod, self.p, self.skip = mod, module, skip
        # The native HSFinishTitleNewGame hook is verified separately for all
        # 48 drafts. Field narration starts after this once-only inventory grant.
        self.flags = {'HS_TitleArrival': True, module.SUPPLIES_TAKEN: True}
        self.items = Counter({1800: 2, 1801: 2})
        self.defeated = set()
        self.battles = self.heals = 0
        self.gold = self.mount = 0
        self.narrations = []
        self.narration_states = []

    def condition(self, c):
        kind, data = c['ConditionType'], c['Data']
        if kind == 0: value = True
        elif kind == 2:
            self_cond = self.condition(data['LHS']), self.condition(data['RHS'])
            value = all(self_cond) if data['Op'] == 0 else any(self_cond)
        elif kind == 3: value = self.flags.get(data['VariableKey'], False)
        else: raise AssertionError(('Unhandled condition', c))
        return bool(value) != c['IsNegation']

    def run(self, key, trigger=0):
        row = next(r for r in self.mod['Entities'] if (r.get('NpcData') or {}).get('Key') == key)
        if not any(self.condition(o['Condition']) for o in row['NpcData']['Outfits']): return
        pages = [page for page in row['NpcData']['Pages'] if page['TriggerType'] == trigger and self.condition(page['Condition'])]
        if not pages: return
        self.actions(pages[-1]['Actions'])

    def actions(self, actions):
        for action in actions:
            kind, data = action['ActionType'], action['Data']
            if kind == 3:
                self.actions(data['ConditionActionsTrue' if self.condition(data['Condition']) else 'ConditionActionsFalse'])
            elif kind == 6: self.flags[data['VariableKey']] = data['Flag']
            elif kind == 8:
                if data['LootType'] == 3: self.gold += data['LootValue'] * data['Count']
                else:
                    assert data['LootType'] == 1
                    self.items[data['LootValue']] += data['Count']
            elif kind == 15: self.heals += 1
            elif kind == 23:
                self.narrations.append(data['NarrationID'])
                self.narration_states.append((data['NarrationID'],
                    self.flags.get('HS_CutscenePlaying', False), self.flags.get('HS_NanWelcomePlaying', False)))
            elif kind == 26: self.mount = data['MountType']
            elif kind not in (0, 1, 2, 4, 34, 48, 51, 60, 65): raise AssertionError(('Unhandled action', action))

    def win(self, index):
        rows = sorted([r for r in self.mod['Entities'] if r.get('SparkData') and r['BiomeID'] == 186], key=lambda r: r['ID'])
        row = rows[index]
        if row['ID'] in self.defeated: return
        self.defeated.add(row['ID'])
        self.battles += 1
        self.flags[row['SparkData']['SetGlobalFlagOnVictory']] = True
        self.run(self.p.GATE_CONTROL_KEY, trigger=2)

    def gate_open(self):
        return bool(self.flags.get(self.p.EXIT_READY))

if __name__=='__main__':unittest.main()
