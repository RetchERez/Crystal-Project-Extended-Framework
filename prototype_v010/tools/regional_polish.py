"""Native, save-compatible regional recovery and final exploration polish."""
import copy
from collections import deque
from campaign_data import lore,outer_flag
from campaign_region_guides import SITES,TOWNS,SECONDARY_NAMES
from entity_authoring import entity,action,say,branch,cond_flag
from world_secrets import source_view_clear

REGIONS={
 'Thornwake':dict(names=('Sylva','Arlen'),textures=('Actor/Npc_WandererFemaleA','Actor/Npc_YouthMaleA'),prop=158,
  lines=("Sylva: Arlen always planted his rows crooked. I used to straighten them when he wasn't looking. Today I left them alone.","Arlen: Sylva put my name back on the seed tin. My own handwriting looked strange until she laughed at it."),
  notice='Seed packets carry family names again. Neighbors have returned to tend the shared garden.',scene='There are fresh crumbs at both places. Two muddy pairs of gloves dry beside the table.'),
 'Glasswind':dict(names=('Maela','Torren'),textures=('Actor/Npc_OldWomanA','Actor/Npc_WandererMaleA'),prop=6,
  lines=("Maela: Torren never fastens his scarf properly. Thirty winters, and he still needs me to fuss over him.","Torren: I remembered the tune my crew used on the spans. Maela says I still sing it terribly. She joined in anyway."),
  notice='Walking-span crews have signed their names beneath the repair marks. Warm lights welcome the next watch.',scene='The wrapped books are open to a sketch of two bridge workers. Someone has written their names below it.'),
 'Astravale':dict(names=('Liora','Hadwin'),textures=('Actor/Npc_WandererFemaleA','Actor/Npc_OldManA'),prop=151,
  lines=("Liora: Father called that crooked star my kite. The chart calls it something grander. I think I'll keep his name for it.","Hadwin: I kept setting out two cups without knowing why. Liora came home and asked whether I had forgotten the sugar again."),
  notice='Readers are restoring names to the observing books. The little reading place is being used again.',scene='The crossed-out names have been copied onto a clean page. A second chair has been pulled close to the book.'),
 'Bellsunder':dict(names=('Elspeth','Bellam'),textures=('Actor/Npc_OldWomanA','Actor/Npc_Blacksmith'),prop=6,
  lines=("Elspeth: Bellam rang the supper bell before the soup was ready. Some memories could have taken another hour to return.","Bellam: Elspeth knew my knock before I reached the door. I had practiced saying my name. Didn't need to."),
  notice='The common bell has its keepers again. Pilgrims are lighting lamps for the people who found their way home.',scene='A small card names the person who planted this pot. Beneath it: You always watered it too much. Thank you.'),
 'Sunchasm':dict(names=('Samira','Nasim'),textures=('Actor/Npc_WandererFemaleA','Actor/Npc_YouthMaleA'),prop=195,
  lines=("Samira: Nasim brought the chipped blue cup. I remembered washing it after every caravan. We have better cups. We wanted this one.","Nasim: My sister counted out water for strangers even when she couldn't remember me. That part of her was never lost."),
  notice='The caravan stores are open. Old traveling partners share water and compare the names in their route books.',scene='The barrel is open. Two cups sit in the shade, and a familiar route has been traced through the dust.'),
 'Emberfall':dict(names=('Vesta','Corben'),textures=('Actor/Npc_WandererFemaleA','Actor/Npc_Blacksmith'),prop=156,
  lines=("Vesta: Corben made this bent spoon when he was learning. He offered to replace it. Absolutely not.","Corben: I remembered who taught me to hold the hammer. Then I remembered her telling me to put it down and eat."),
  notice='The worktables are busy with household repairs again. Makers have begun signing their work.',scene='The tools have been sharpened. A bent little spoon rests beside a note: Your first good work. I kept it.'),
 'Gloamfen':dict(names=('Thessa','Gavrel'),textures=('Actor/Npc_OldWomanA','Actor/Npc_YouthMaleA'),prop=158,
  lines=("Thessa: Gavrel remembered where we buried the old teapot. There was nothing in it. We were children; burying it was enough.","Gavrel: Thessa told the story wrong on purpose to see if I would notice. I did. We argued all the way home."),
  notice='The archive has visitors telling stories in their own words. The tended corner has begun to flower.',scene='The tied stem has new leaves. A note gives the day it was planted, and the name of the child who chose it.'),
 'Duskwater':dict(names=('Linnea','Hollis'),textures=('Actor/Npc_WandererFemaleA','Actor/Npc_WandererMaleA'),prop=195,
  lines=("Linnea: Hollis used to whistle before his boat came into view. I heard him this morning and knew to put the kettle on.","Hollis: The quay looked the same. Then I saw Linnea waiting with my old coat. That was when I understood I was home."),
  notice='Boat crews have returned to the shore stores. The waiting names in the tide book have answers beside them.',scene='The coast scratches now have boat names beside them. A damp coat hangs over the empty chair.'),
}

GRATITUDE={
 'Thornwake':'Thank you for giving us another planting season together.',
 'Glasswind':'You brought that tune home to us. Thank you.',
 'Astravale':'Thank you. The sky feels like ours again.',
 'Bellsunder':'Thank you for bringing him home. Do stay for supper.',
 'Sunchasm':'Thank you for giving us our ordinary little days back.',
 'Emberfall':'Thank you. I can remember why I kept it now.',
 'Gloamfen':'Thank you for letting us argue about our childhood again.',
 'Duskwater':'Thank you for bringing that whistle back to the quay.',
}

def remove_survey_objectives(mod):
 """Keep gallery lore/IDs; remove the unwanted copy-and-report quest."""
 removed=0
 def prune(steps):
  nonlocal removed
  result=[]
  for step in steps:
   kind=step['ActionType'];data=step.get('Data')or{};key=data.get('VariableKey')or''
   if kind==3:
    key=(data['Condition'].get('Data')or{}).get('VariableKey')or''
    if key.startswith('THS_LocalRoutes_')and key.endswith(('_Accepted','_Surveyed')) or key.startswith('THS_LocalRoutesAnswer_'):
     removed+=1;continue
    for field in('ConditionActionsTrue','ConditionActionsFalse'):data[field]=prune(data[field])
    if not data['ConditionActionsTrue']and not data['ConditionActionsFalse']:continue
   elif kind in(6,7)and key.startswith('THS_LocalRoutes_')and key.endswith(('_Accepted','_Surveyed')):
    removed+=1;continue
   elif kind==14 and 'Track both local objectives?'in data.get('Message',''):
    removed+=1;continue
   elif kind==1 and any(x in data.get('Message','')for x in('Exploration objective:','Exploration objective complete:','both local objectives','Your two errands','your name beside both','Your name is down for both')):
    removed+=1;continue
   result.append(step)
  return result
 for e in mod['Entities']:
  npc=e.get('NpcData')
  if not npc:continue
  if (npc.get('Key')or'').startswith('THS_RegionSurvey_'):
   first=next(s for s in npc['Pages'][0]['Actions']if s['ActionType']==1)
   npc['Pages'][0]['Actions']=[action(0),first,action(2)]
  for p in npc['Pages']:p['Actions']=prune(p['Actions'])
 return removed

def recovery_flag(region):return outer_flag(lore()['realms'][region])
def point(e):return tuple(e['Coord'][a]for a in 'XYZ')
def distance(a,b):return (a[0]-b[0])**2+(a[2]-b[2])**2
def open_floor(w,p):
 x,y,z=p
 return (x,z)in w.surface and w.voxel(x,y-1,z)&255 not in(0,246,249) and all(w.voxel(x,y+d,z)&255==0 for d in range(3))
def component(w,start,radius):
 x,y,z=start;todo=deque([(x,z)]);seen={(x,z)};found=set()
 while todo:
  a,b=todo.popleft()
  if not open_floor(w,(a,y,b)):continue
  found.add((a,b))
  for c,d in((a-1,b),(a+1,b),(a,b-1),(a,b+1)):
   if abs(c-x)<=radius and abs(d-z)<=radius and (c,d)not in seen:seen.add((c,d));todo.append((c,d))
 return found
def compass(a,b):
 dx,dz=b[0]-a[0],b[2]-a[2];return (('north'if dz<0 else'south')if abs(dz)>abs(dx)*.4 else'')+('-'if abs(dx)>abs(dz)*.4 and abs(dz)>abs(dx)*.4 else'')+(('east'if dx>0 else'west')if abs(dx)>abs(dz)*.4 else'')or'here'

def apply_polish(mod,w):
 rows=mod['Entities'];used={e['ID']for e in rows}
 if used&set(range(128000,128048)):raise ValueError('Regional recovery already applied or IDs occupied')
 original={e['ID']:copy.deepcopy(e)for e in rows};bykey={(e.get('NpcData')or{}).get('Key'):e for e in rows if e.get('NpcData')}
 placements=[];actors=[];actor_regions={};regions={};occupied=[point(e)for e in rows];new=[]
 for ri,(region,spec)in enumerate(REGIONS.items()):
  guide=bykey['THS_Activity_'+region+'_Home'];anchor=point(guide);y=anchor[1];connected=component(w,anchor,75)
  if not connected:raise ValueError('Town guide has no walkable floor: '+region)
  def place():
   candidates=sorted(connected,key=lambda q:((q[0]-anchor[0])**2+(q[1]-anchor[2])**2,q))
   for x,z in candidates:
    p=(x,y,z)
    if (x,z)in w.routes or (x,z)in w.building_footprint or w.surface[x,z][0]!=y-1:continue
    if any(abs(q[1]-y)<5 and distance(p,q)<25 for q in occupied):continue
    if not all((x+dx,z+dz)in connected and open_floor(w,(x+dx,y,z+dz))for dx in range(-1,2)for dz in range(-1,2)):continue
    if not source_view_clear(w,p):continue
    occupied.append(p);placements.append(dict(region=region,point=p));return p
   raise ValueError('No clear connected recovery placement: '+region)
  flag_key=recovery_flag(region);base=128000+ri*6;biome=guide['BiomeID']
  for i in range(4):
   name=spec['names'][i]if i<2 else region+' '+('community work'if i==2 else'welcome light')
   line=spec['lines'][i]if i<2 else spec['notice']
   if i==0:line+=' '+GRATITUDE[region]
   e=entity(base+i,place(),'THS_Recovery_'+region+'_'+str(i),name,[action(0),say(line),action(2)],texture=spec['textures'][min(i,1)],biome=biome)
   outfit=e['NpcData']['Outfits'][0];outfit.update(Condition=cond_flag(flag_key),PlayerCollision=0,KeepSpawned=False)
   if i>=2:outfit.update(TextureKey=None,VoxelID=spec['prop']if i==2 else 6,ShadowType=0)
   e['Comments']='Regional recovery / '+region+' / visible after '+flag_key+' / By RetchERezzed';new.append(e);actors.append(e['ID']);actor_regions[str(e['ID'])]=region
  notice=entity(base+4,place(),'THS_RecoveryNotice_'+region,region+' community notice',[action(0),branch(cond_flag(flag_key),[say(spec['notice'])],[say('Names are missing from the community book. '+lore()['realms'][region]['boss']+' holds our memories in '+SITES[region]+'.')]),action(2)],biome=biome)
  notice['NpcData']['Outfits'][0].update(TextureKey=None,VoxelID=151,PlayerCollision=0,KeepSpawned=False,ShadowType=0);notice['Comments']='Regional community notice / '+region;new.append(notice)
  gate=tuple(w.poi[region]['dungeon_gate']);secondary=tuple(w.poi[region]['secondary_entrance']);navpoint=place()
  navigation=f"{TOWNS[region]}. {SITES[region]}: {compass(navpoint,gate)}, along the stronghold road. {SECONDARY_NAMES[region]}: {compass(navpoint,secondary)}, along the signed side road. Rest and supplies are here in town. Ask the local guide for directions."
  nav=entity(base+5,navpoint,None,region+' routes',[],biome=biome);nav.update(EntityType=1,NpcData=None,SignData=dict(Title=TOWNS[region]+' - Routes',Message=navigation,Facing=5,SignType=0),Comments='Regional town navigation / '+region);new.append(nav)
  scene=bykey['HS_AtmosphereScene_'+region]
  for page in scene['NpcData']['Pages']:
   page['Actions']=[branch(cond_flag(flag_key),[say(spec['scene'])],page['Actions'])]
  regions[region]=dict(flag=flag_key,guide_id=guide['ID'],gratitude=GRATITUDE[region],stronghold=SITES[region],town=TOWNS[region],navigation=navigation,new_entities=list(range(base,base+6)))
 rows.extend(new)
 removed_surveys=remove_survey_objectives(mod)
 # Keep native treasure IDs, so already-collected caches stay collected.
 supply_by_region={'Thornwake':1800,'Glasswind':1801,'Astravale':1801,'Bellsunder':1802,'Sunchasm':1801,'Emberfall':1802,'Gloamfen':1800,'Duskwater':1801}
 from seamless_world import CENTERS
 for ri,region in enumerate(CENTERS):
  e=next(e for e in rows if e['ID']==125001+ri*2);assert e['TreasureData']['LootType']==1;e['TreasureData']['LootValue']=supply_by_region[region]
 # Ordinary outdoor sparks retain all encounter data and identities.
 protect=[]
 for e in rows:
  key=(e.get('NpcData')or{}).get('Key')or''
  if e.get('DoorData')or e.get('HomePointData')or e.get('TreasureData')or e.get('SignData')or key.startswith(('THS_Activity_','THS_Recovery','HS_AtmosphereScene_')):
   protect.append((point(e),14 if e.get('HomePointData')else 8))
 sparks=[e for e in rows if e.get('SparkData')];relocated=[]
 def clear_spark(p,e):
  return (all(abs(q[1]-p[1])>=5 or distance(p,q)>=radius*radius for q,radius in protect)
   and all(other is e or abs(point(other)[1]-p[1])>=5 or distance(p,point(other))>=64 for other in sparks))
 for e in sparks:
  if e['BiomeID']not in range(175,183)or e['SparkData'].get('IsUnique')or e['SparkData'].get('SetGlobalFlagOnVictory'):continue
  old=point(e)
  if old in w.underground_walk:continue
  if clear_spark(old,e):continue
  candidates=component(w,old,52);ordered=sorted(candidates,key=lambda q:((q[0]-old[0])**2+(q[1]-old[2])**2,q));chosen=None
  for x,z in ordered:
   p=(x,old[1],z)
   if distance(p,old)>48**2 or not clear_spark(p,e)or w.biome_at(*p)!=e['BiomeID']or not source_view_clear(w,p):continue
   if not all(open_floor(w,(x+dx,p[1],z+dz))for dx in(-1,0,1)for dz in(-1,0,1)):continue
   chosen=p;break
  if chosen is None:raise ValueError('No safe outdoor encounter spacing for '+str(e['ID']))
  e['Coord']=dict(zip('XYZ',chosen));relocated.append(dict(id=e['ID'],before=old,after=chosen))
 changed=[e['ID']for e in rows if e['ID']in original and e!=original[e['ID']]]
 return dict(regions=regions,placements=placements,recovery_actor_ids=actors,actor_regions=actor_regions,added_entities=len(new),changed_existing_ids=changed,relocated_sparks=relocated,unresolved_pacing=[],survey_objective_branches_removed=removed_surveys,gratitude_quest=False,unchanged_world=True,unchanged_combat_tables=True,new_bosses=0,new_save_schema=False)
