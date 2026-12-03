import copy,json,pickle,sys,unittest
from pathlib import Path
R=Path(__file__).resolve().parents[1];sys.path.insert(0,str(R/'prototype_v010/tools'))
from regional_polish import apply_polish,REGIONS,recovery_flag

def execute(steps,flags,transcript=None):
 rewards=[]
 for s in steps:
  d=s.get('Data')or{};kind=s['ActionType']
  if kind==3:
   c=d['Condition'];v=c.get('Data')or{};yes=True if c['ConditionType']in(0,12)else bool(flags.get(v.get('VariableKey')))
   rewards+=execute(d['ConditionActionsTrue'if yes!=c['IsNegation']else'ConditionActionsFalse'],flags,transcript)
  elif kind==1 and transcript is not None:transcript.append(d['Message'])
  elif kind==6:flags[d['VariableKey']]=d['Flag']
  elif kind==8:rewards.append((d['LootType'],d['LootValue'],d['Count']))
 return rewards

class RegionalPolishTests(unittest.TestCase):
 @classmethod
 def setUpClass(cls):
  cls.before=json.loads((R/'work/regional_polish_20261122/baseline-mod.json').read_text())
  cls.world=pickle.loads((R/'work/visual_map_polish_20261120/world.pkl').read_bytes());cls.after=copy.deepcopy(cls.before);cls.report=apply_polish(cls.after,cls.world)
 def test_all_256_victory_states_restore_only_their_regions(self):
  actors=[e for e in self.after['Entities']if e['ID']in self.report['recovery_actor_ids']]
  for mask in range(256):
   flags={recovery_flag(r):bool(mask&(1<<i))for i,r in enumerate(REGIONS)}
   for e in actors:
    c=e['NpcData']['Outfits'][0]['Condition'];key=c['Data']['VariableKey'];self.assertEqual(c['ConditionType'],3);self.assertFalse(c['IsNegation']);self.assertIn(key,flags)
    self.assertEqual(flags[key],bool(mask&(1<<list(REGIONS).index(self.report['actor_regions'][str(e['ID'])]))))
 def test_no_survey_quest_tracking_or_reward_requirement(self):
  def walk(v):
   if isinstance(v,dict):
    yield v
    for x in v.values():yield from walk(x)
   elif isinstance(v,list):
    for x in v:yield from walk(x)
  for e in self.after['Entities']:
   for node in walk((e.get('NpcData')or{}).get('Pages',[])):
    key=node.get('VariableKey')or''
    self.assertFalse(key.startswith('THS_LocalRoutes_')and key.endswith(('_Accepted','_Surveyed')),key)
    self.assertFalse(key.startswith('THS_RegionalThanks_'),key)
 def test_old_combat_geometry_and_save_identities_are_preserved(self):
  for key in self.before:
   if key!='Entities':self.assertEqual(self.before[key],self.after[key],key)
  a={e['ID']:e for e in self.after['Entities']};allowed=set(self.report['changed_existing_ids'])
  for old in self.before['Entities']:
   self.assertIn(old['ID'],a)
   if old['ID']not in allowed:self.assertEqual(old,a[old['ID']])
   if old.get('SparkData'):self.assertEqual(old['SparkData'],a[old['ID']]['SparkData'])
  self.assertEqual(len({e['ID']for e in self.after['Entities']}),len(self.after['Entities']))
 def test_added_objects_are_grounded_nonblocking_and_off_roads(self):
  for p in self.report['placements']:
   x,y,z=p['point'];self.assertEqual(self.world.surface[x,z][0],y-1);self.assertNotIn((x,z),self.world.routes)
   self.assertTrue(all(self.world.voxel(x,y+d,z)&255==0 for d in range(3)))
  for e in self.after['Entities']:
   if e['ID']in self.report['recovery_actor_ids']:
    self.assertTrue(all(o['PlayerCollision']==0 and not o['KeepSpawned']for o in e['NpcData']['Outfits']))
 def test_navigation_names_real_destinations_and_ordinary_sparks_stay_clear(self):
  for region,r in self.report['regions'].items():
   self.assertIn(r['stronghold'],r['navigation']);self.assertIn(r['town'],r['navigation']);self.assertIn('Rest',r['navigation'])
  self.assertEqual(self.report['unresolved_pacing'],[])
  self.assertGreaterEqual(len(self.report['regions']),8)
 def test_idempotent_reapplication_cannot_duplicate_rewards_or_entities(self):
  with self.assertRaises(ValueError):apply_polish(self.after,self.world)
 def test_cave_patrols_are_never_relocated_even_with_field_biome_ids(self):
  current={e['ID']:e for e in self.after['Entities']}
  for e in self.before['Entities']:
   p=tuple(e['Coord'][a]for a in 'XYZ')
   if e.get('SparkData')and p in self.world.underground_walk:self.assertEqual(e['Coord'],current[e['ID']]['Coord'])
 def test_cached_memory_greeting_stays_before_new_rewards(self):
  before={e['ID']:e for e in self.before['Entities']};after={e['ID']:e for e in self.after['Entities']}
  for r in self.report['regions'].values():
   original=before[r['guide_id']]['NpcData']['Pages'][0]['Actions'];current=after[r['guide_id']]['NpcData']['Pages'][0]['Actions']
   self.assertEqual(original[:2],current[:2])
 def test_relocated_encounters_remain_camera_visible(self):
  from world_secrets import source_view_clear
  for r in self.report['relocated_sparks']:self.assertTrue(source_view_clear(self.world,tuple(r['after'])),r)
 def test_gratitude_is_character_dialogue_after_only_local_victory(self):
  rows={e['ID']:e for e in self.after['Entities']}
  for region,r in self.report['regions'].items():
   npc=rows[r['new_entities'][0]]['NpcData'];speech=[]
   self.assertEqual(npc['Outfits'][0]['Condition']['Data']['VariableKey'],recovery_flag(region))
   self.assertEqual(execute(npc['Pages'][0]['Actions'],{recovery_flag(region):True},speech),[])
   self.assertTrue(any('thank'in line.lower()for line in speech));self.assertTrue(all(s['ActionType']in(0,1,2)for s in npc['Pages'][0]['Actions']))
 def test_new_people_do_not_reuse_an_existing_character_name(self):
  import re
  names={token.lower()for e in self.before['Entities']for o in(e.get('NpcData')or{}).get('Outfits',[])for token in re.findall(r'[A-Za-z]+',o.get('Name')or'')}
  for spec in REGIONS.values():
   for name in spec['names']:self.assertNotIn(name.lower(),names)

if __name__=='__main__':unittest.main()
