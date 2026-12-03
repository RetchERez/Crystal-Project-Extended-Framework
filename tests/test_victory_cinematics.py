import copy,json,sys,unittest
from pathlib import Path
R=Path(__file__).resolve().parents[1];sys.path.insert(0,str(R/'prototype_v010/tools'))
from victory_cinematics import add_victory_cinematics
def walk(v):
 if isinstance(v,dict):
  yield v
  for x in v.values():yield from walk(x)
 elif isinstance(v,list):
  for x in v:yield from walk(x)
class VictoryTests(unittest.TestCase):
 @classmethod
 def setUpClass(cls):
  cls.before=json.loads((R/'work/regional_polish_20261122/Mod.json').read_text(encoding='utf8'));cls.after=copy.deepcopy(cls.before);cls.report=add_victory_cinematics(cls.after,209)
 def test_eight_complete_distinct_memories(self):
  scenes=self.report['scenes'];self.assertEqual(len(scenes),8);self.assertEqual(len({s['memory']for s in scenes}),8);self.assertEqual([s['id']for s in scenes],list(range(300,308)))
  for s in scenes:self.assertEqual(s['frames'],720);self.assertTrue(s['boss_texture'].startswith('Monster/'));self.assertGreater(len(s['memory']),60)
 def test_rewards_and_durable_unlocks_finish_before_the_scene(self):
  for s in self.report['scenes']:
   e=next(e for e in self.after['Entities']if e['ID']==s['entity_id']);win=next(n['Data']['ConditionActionsTrue']for n in walk(e['NpcData']['Pages'])if n.get('ActionType')==3 and any(a.get('ActionType')==23 for a in n['Data']['ConditionActionsTrue']))
   movie=next(i for i,a in enumerate(win)if a['ActionType']==23)
   self.assertTrue(any(a.get('ActionType')==8 for a in walk(win[:movie])));self.assertTrue(any(a.get('ActionType')==7 for a in walk(win[:movie])))
   self.assertFalse(any(a.get('ActionType')in(8,16,27)for a in walk(win[movie+1:])))
   self.assertFalse(any(a.get('ActionType')==6 and a['Data']['Flag'] and a['Data']['VariableKey']!='HS_CutscenePlaying'for a in walk(win[movie+1:])))
 def test_cleared_boss_is_a_nonblocking_seal(self):
  for s in self.report['scenes']:
   npc=next(e['NpcData']for e in self.after['Entities']if e['ID']==s['entity_id']);self.assertEqual(len(npc['Outfits']),2);dead=next(o for o in npc['Outfits']if not o['Condition']['IsNegation']);self.assertIsNone(dead['TextureKey']);self.assertEqual(dead['PlayerCollision'],0);self.assertEqual(dead['VoxelID'],6)
 def test_old_combat_identity_and_all_other_entities_are_preserved(self):
  for k,v in self.before.items():
   if k not in('System','Entities'):self.assertEqual(v,self.after[k],k)
  for k,v in self.before['System'].items():
   if k!='NarrationItems':self.assertEqual(v,self.after['System'][k],k)
  bosses={s['entity_id']for s in self.report['scenes']};current={e['ID']:e for e in self.after['Entities']};self.assertEqual(len(current),len(self.before['Entities']))
  for e in self.before['Entities']:
   if e['ID']not in bosses:self.assertEqual(e,current[e['ID']])
 def test_already_won_branch_never_replays_or_rewards(self):
  for s in self.report['scenes']:
   npc=next(e['NpcData']for e in self.after['Entities']if e['ID']==s['entity_id']);cleared=npc['Pages'][0]['Actions'][1]['Data']['ConditionActionsTrue'];self.assertFalse(any(a.get('ActionType')in(8,23,27)for a in walk(cleared)));self.assertIn(s['memory'],[a['Data']['Message']for a in walk(cleared)if a.get('ActionType')==1])
 def test_duplicate_ids_fail_closed(self):
  with self.assertRaises(ValueError):add_victory_cinematics(self.after,209)
if __name__=='__main__':unittest.main()
