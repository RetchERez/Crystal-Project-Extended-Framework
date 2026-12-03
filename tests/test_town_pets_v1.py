import copy,json,sys,unittest
from pathlib import Path
ROOT=Path(__file__).resolve().parents[1];sys.path.insert(0,str(ROOT/'prototype_v010/tools'))
from town_pets_v1 import apply_pets
class TownPetTests(unittest.TestCase):
 def test_each_settlement_has_cat_dog_and_native_interaction(self):
  m={'Entities':[],'Other':{'untouched':1}};r=apply_pets(m)
  self.assertEqual(r['total_pets'],20);self.assertEqual(len(r['areas']),10)
  self.assertEqual(len({e['ID']for e in m['Entities']}),20)
  for a in r['areas'].values():self.assertEqual(set(a),{'Cat','Dog'})
  for e in m['Entities']:
   p=e['NpcData']['Pages'];self.assertEqual(len(p),1);self.assertEqual(p[0]['TriggerType'],0);self.assertEqual(p[0]['Context'],0)
   self.assertEqual([a['ActionType']for a in p[0]['Actions']],[0,1,2]);self.assertIn(p[0]['Actions'][1]['Data']['Message'],('Meow!','Bark!'))
   self.assertEqual(e['NpcData']['Outfits'][0]['PlayerCollision'],0);self.assertEqual(e['NpcData']['Outfits'][0]['WanderType'],0)
  self.assertEqual(m['Other'],{'untouched':1})
 def test_other_entities_preserved_idempotence_and_collision_atomicity(self):
  m={'Entities':[{'ID':7,'Coord':{'X':1,'Y':1,'Z':1},'NpcData':None}]};old=copy.deepcopy(m['Entities'][0]);apply_pets(m);once=copy.deepcopy(m);apply_pets(m);self.assertEqual(m,once);self.assertEqual(m['Entities'][0],old)
  bad={'Entities':[dict(ID=130000,NpcData=None)]};before=copy.deepcopy(bad)
  with self.assertRaises(ValueError):apply_pets(bad)
  self.assertEqual(bad,before)
if __name__=='__main__':unittest.main()
