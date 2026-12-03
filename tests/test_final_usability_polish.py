"""Player-facing directions and recovery/audio behavior, no terrain construction."""
import unittest,sys,json,copy
from pathlib import Path
from types import SimpleNamespace
R=Path(__file__).resolve().parents[1];sys.path.insert(0,str(R/'prototype_v010/tools'))
from seamless_campaign import walk_records
from campaign_region_guides import journal_steps,SITES,SECONDARY_NAMES
from campaign_data import lore
class FinalUsabilityPolishTests(unittest.TestCase):
 def test_every_regional_journal_names_region_town_destination_purpose_and_journal_access(self):
  towns={r['name']:r['destinations'][0]for r in json.loads((R/'canon/WORLD_PREVIEW.json').read_text())['realms']}
  for region in lore()['realms']:
   text=' '.join(n.get('Data',{}).get('Message','')for n in walk_records(journal_steps(region)))
   for word in (region,towns[region],SITES[region],SECONDARY_NAMES[region],'Star-Seal','lower stair','Nan','Concord Matters','Route Journal'):
    self.assertIn(word,text,(region,word))
 def test_rest_prompt_explains_free_hp_mp_and_cancel_still_never_heals(self):
  from campaign_expeditions import add_expedition_rest_points
  rooms=[dict(center=(100+i*30,105,100))for i in range(12)]
  world=SimpleNamespace(dungeon_expeditions={'expeditions':[dict(region='Thornwake',rooms=rooms)]},is_walkable=lambda p:True,biome_at=lambda *p:160)
  mod={'Entities':[]};add_expedition_rest_points(mod,world);camp=mod['Entities'][0];outfit=camp['NpcData']['Outfits'][0]
  self.assertEqual(outfit['Name'],'Free Rest Lantern');self.assertEqual(outfit['VoxelID'],6);self.assertEqual(outfit['PlayerCollision'],0)
  nodes=list(walk_records(camp));prompt=next(n['Data']['Message']for n in nodes if n.get('ActionType')==14)
  for word in ('free','HP','MP'):self.assertIn(word,prompt)
  branch=next(n['Data']for n in nodes if n.get('ActionType')==3)
  self.assertEqual(branch['Condition']['Data']['Number'],1);self.assertEqual(branch['ConditionActionsFalse'],[])
  self.assertEqual(sum(n.get('ActionType')==15 for n in nodes),1)
 def test_measured_music_gains_change_only_selected_volume_lines_and_are_idempotent(self):
  from campaign_audio import rebalance_field_music
  original='MusicCue=Z1_SpawningMeadows\nTitle=Woodland Murmur\nArtist=Native\nPlayStart=1.2\nLoopStart=3.4\nLoopEnd=90\nVolume=0.7\n\nMusicCue=Other\nVolume=0.7\n\nMusicCue=Z2_Delende\nVolume=0.7\n\nMusicCue=Z32_CobblestoneCrag\nVolume=0.7\n'
  expected=original.replace('Volume=0.7','Volume=0.540',1).replace('MusicCue=Z2_Delende\nVolume=0.7','MusicCue=Z2_Delende\nVolume=0.630').replace('MusicCue=Z32_CobblestoneCrag\nVolume=0.7','MusicCue=Z32_CobblestoneCrag\nVolume=0.460')
  actual=rebalance_field_music(original);self.assertEqual(actual,expected);self.assertEqual(rebalance_field_music(actual),actual)
if __name__=='__main__':unittest.main()
