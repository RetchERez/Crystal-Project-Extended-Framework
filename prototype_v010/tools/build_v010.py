#!/usr/bin/env python3
"""Build the private Hall or the eight-realm Hollow Star campaign."""
from __future__ import annotations
import copy, json, zipfile, pathlib, hashlib

ROOT=pathlib.Path(__file__).resolve().parent
RELEASE=ROOT.parent
PROJECT_ID='c9ae41e4-b58e-4979-a186-5e6bf667e4ac'
PROJECT_TITLE='The Hollow Star v0.10 - Party Test'
CAMPAIGN_VERSION='1.0'
CAMPAIGN_TITLE=f"The Hollow Star - Gaia's Spear v{CAMPAIGN_VERSION}"
CANON=RELEASE.parent/'canon'/'HERO_ROSTER_CANONICAL.json'
ORIGINS=RELEASE.parent/'canon'/'HERO_ORIGIN_STARTS.json'
EXPECTED_JOB_SHA256='3d4e29c45b20a01e8eeadadb3159e39b6591e891d3db1207b3c1cfb28dc3b495'
EXPECTED_SYSTEM_SHA256='8ade3dee6bb3f23ea8ca6424677368c998b26b2afdf0c549805665695f19f7bb'
SHARED_START={'X':15,'Y':133,'Z':50}
SHARED_GUIDE={'X':15,'Y':133,'Z':55}
SHARED_RECRUITS=((0,12,44),(1,18,44))


from entity_authoring import (
    action, ask, branch, cond_default, cond_flag, cond_global_number, cond_number,
    entity, flag, global_number, say, teleport_from,
)


def add_overworld_entities(ents, overworld, story, archive):
 from campaign_archive import archive_events
 from campaign_events import dungeon_events, exploration_caches, finale_events, issue_chart, settlement_events, steward_steps
 from campaign_region_quests import activity_events
 from campaign_region_guides import stronghold_direction_steps
 from campaign_reunion import reunion_entity
 from campaign_unites import unite_events
 from world_preview import FINALE_NAME, FLOOR, HEADQUARTERS, HEADQUARTERS_NAME, REALMS

 x,z=HEADQUARTERS
 guide=(x,z+3)
 return_actions=[action(0),*steward_steps(story,guide,overworld),action(2)]
 ents.append(entity(99400,(x,FLOOR+1,z+3),'HS_HeadquartersSteward','Nan',return_actions,'Actor/Npc_Nan'))
 ents.extend(dungeon_events(story,overworld))
 ents.extend(finale_events(story,overworld))
 ents.append(reunion_entity())
 occupied={tuple(item['Coord'][axis] for axis in ('X','Z')) for item in ents}
 landings={site['point'] for site in overworld.sites}
 waystations={realm['destinations'][0] for realm in REALMS if realm.get('hub_kind') == 'Landmark'}
 for index,site in enumerate(overworld.sites):
  kind,name=site['kind'],site['name']
  if kind not in ('Town','Dungeon') and name not in waystations:
   continue
  x,z=site['point']
  candidates=[(x+dx,z+dz) for dx,dz in ((3,3),(-3,3),(3,-3),(-3,-3),(2,1),(-2,1),(0,2),(0,-2))]
  px,pz=next(point for point in candidates if point not in occupied and point not in landings
             and overworld.surface[point][0] == FLOOR and point not in overworld.props)
  occupied.add((px,pz))
  message=f"The road from here leads back toward {HEADQUARTERS_NAME}."
  if kind == 'Town' or name in waystations:
   stronghold=next(destination['name'] for destination in overworld.sites
                   if destination['kind']=='Dungeon' and destination['realm']==site['realm'])
   message=f"{name}. Rest and resupply here. The marked road leads to {stronghold}. Follow the main road inward to {HEADQUARTERS_NAME}."
  if kind == 'Dungeon':
   realm_name=site['realm']
   realm=story['realms'][realm_name]
   entrance=[action(0),say(realm['dungeon_intro']),issue_chart(overworld,f'dungeon_{realm_name.lower()}'),
             *stronghold_direction_steps(story,realm_name),action(2)]
   ents.append(entity(99500+index,(px,FLOOR+1,pz),f'THS_StrongholdGuide_{index}',name,entrance,'Actor/Npc_WandererMaleC'))
   continue
  sign=entity(99500+index,(px,FLOOR+1,pz),None,name,[])
  sign.update(EntityType=1,NpcData=None,SignData={'Title':name,'Message':message,'Facing':5,'SignType':0},
              Comments='The Hollow Star destination sign.')
  ents.append(sign)
 for index,(point,title,message) in enumerate((
     ((124,114), "Crown Causeway", "North: Hollow Crown Castle. Follow either bank road to Glasswind."),
     ((132,117), "Gaia's Spear", "South: Gaia's Spear. The north causeway ends at the Crown Gate."),
     ((122,102), "Siege Court", "Center and wing passages lead to the garrison. The throne hall is beyond the blue lamps."),
     ((136,94), "East Archive", "West: West Barracks. North: the throne hall, called the Heart Below."),
  )):
  if point in occupied or point in overworld.props:
   raise ValueError(f"Sign overlaps another feature at {point}")
  px,pz=point
  occupied.add(point)
  sign=entity(100311+index,(px,FLOOR+1,pz),None,title,[])
  sign.update(EntityType=1,NpcData=None,
              SignData={'Title':title,'Message':message,'Facing':5,'SignType':0},
              Comments=f"{FINALE_NAME} approach and interior sign.")
  ents.append(sign)
 occupied.update(landings)
 ents.extend(settlement_events(story,overworld,occupied))
 ents.extend(exploration_caches(story,overworld,occupied))
 ents.extend(activity_events(overworld,occupied))
 ents.extend(archive_events(archive,overworld,occupied))
 ents.extend(unite_events(overworld,occupied))
 from travel_overworld import TRAVEL_BIOME, TRAVEL_FLOOR, travel_entities
 from world_preview import coord
 from campaign_events import npc
 ents.extend(travel_entities(overworld,ents,issue_chart,coord,npc))
 for record in ents:
  c=record['Coord']
  record['BiomeID']=TRAVEL_BIOME if c['Y']>TRAVEL_FLOOR else overworld.biome_at(c['X'],c['Z'])
  if record['EntityType']==2 and overworld.safe_settlement((c['X'],c['Z'])):
   raise ValueError(f"Encounter inside safe settlement: {record['Comments']}")


def starting_town_entities(world, story):
 from campaign_events import court_outfitter_steps, inn, npc
 from world_preview import STARTING_TOWN_GATE, STARTING_TOWN_HOUSES, coord
 from travel_overworld import travel_coord
 spearside = travel_coord(world.travel.landing(world.travel.entries[0].pin))

 answer='HS_TempRecruitAnswer'
 gate=coord(STARTING_TOWN_GATE)
 gate_steps=[branch(cond_flag('HS_OriginCommitted'),[
  say("On the world map, the great tree is just north. Find Nan inside Gaia's Spear for a safe place to plan your route."),
  ask('Leave Lantern Court for the overworld?', [('World map',1),('Stay in town',0)],answer),
  branch(cond_number(answer,1),[teleport_from(gate,spearside)]),
 ],[say('Talk to the Origin Guide to enter your name and choose a class before you leave.')])]
 records=[npc(99401,STARTING_TOWN_GATE,'HS_StartingTownGate','Gatekeeper Lio',gate_steps,'Npc_Knight')]
 occupants=(
  ('Lantern Inn','Maren Vale','Npc_OldWomanA',[ask('Would you like to rest?', [('Rest',1),('Stay up',0)],answer),
                                             branch(cond_number(answer,1),[inn()])]),
  ('Watch House','Olin','Npc_OldManA',[say("I used to carry the Concord's packs. These days I make sure yours has what you need."),
                                       *court_outfitter_steps(story)]),
  ('Bread House','Nell Vale','Npc_WandererFemaleA',[say('Maren sets a place at the inn for everyone who comes back through the gate.')]),
  ('Lantern Shop','Timo','Npc_ChildBoyA',[say('I get to light the two lamps at the gate. Olin says to do the left one first.')]),
 )
 for index,(location,(house,name,outfit,steps)) in enumerate(zip(STARTING_TOWN_HOUSES,occupants,strict=True)):
  record=npc(99402+index,location,f'HS_CourtResident_{index}',name,steps,outfit)
  record['Comments']=house
  records.append(record)
 return records


def legacy_hall_entities(heroes, jobs_by_id, origin_by_id):
 realms=list(dict.fromkeys(h['realm'] for h in heroes))
 ents=[]
 # The matching executable skips the native party choice when this mod is on.
 # Eight groups of three leave a central aisle through the 32x32 test room.
 realm_centers=[(6,6),(15,6),(24,6),(6,14),(24,14),(6,23),(15,25),(24,23)]
 hero_offsets=[(-1,-1),(1,-1),(0,1)]
 realm_index={realm:i for i,realm in enumerate(realms)}
 realm_count={realm:0 for realm in realms}
 for i,h in enumerate(heroes):
  ri=realm_index[h['realm']];cx,cz=realm_centers[ri]
  dx,dz=hero_offsets[realm_count[h['realm']]]
  realm_count[h['realm']]+=1
  x,z=cx+dx,cz+dz
  key=f'HS_Recruited_{h["id"]:02d}'
  hero_coord={'X':x,'Y':133,'Z':z}
  introduction=h['quote']
  follow_up=f"You are now {h['name']}. Speak to the guide in the middle to begin, or choose someone else."
  intro=[action(0),say(f'{h["name"]} | {h["job"]} | {h["realm"]}'),say(introduction),ask(f'Begin as {h["name"]}?', [('Choose',1),('Keep looking',0)],'HS_TempRecruitAnswer'),branch(cond_number('HS_TempRecruitAnswer',1),[global_number('HS_OriginChoice',h['id']+1),action(52),teleport_from(hero_coord,hero_coord),say(follow_up)],[]),action(2)]
  recruit=[action(0),say(f'{h["name"]} | {h["job"]}'),ask(f'Recruit {h["name"]}?',[('Recruit',1),('Not yet',0)],'HS_TempRecruitAnswer'),branch(cond_number('HS_TempRecruitAnswer',1),[flag(key),say(f'{h["name"]} has joined the Fellowship ledger.')],[]),action(2)]
  done_line = f'{h["name"]} ({h["job"]}) is already in the roster.'
  done=[action(0),say(done_line),action(2)]
  acts=[branch(cond_flag('HS_OriginCommitted'),[branch(cond_flag(key),done,recruit)],intro)]
  face=5
  actor_key='ActorTexturePathF' if h['gender_id']==1 else 'ActorTexturePathM'
  npc=entity(99000+i,(x,133,z),f'HS_Hero_{h["id"]:02d}',f'{h["name"]} ({h["job"]})',acts, jobs_by_id[h['id']][actor_key],1,face)
  npc['NpcData']['Outfits'][0]['Condition']=cond_global_number('HS_OriginChoice',h['id']+1,True)
  ents.append(npc)
 begin=[]
 for h in heroes:
  origin_start=origin_by_id[h['id']]
  paragraph=origin_start["paragraph"]
  directions='Brann and Seren wait with you in the shared recruitment room. The Return Guide can take you back to the Hall.'
  landing=teleport_from({'X':15,'Y':133,'Z':15},SHARED_START)
  begin_steps=[say(paragraph),say(directions),flag(f'HS_Recruited_{h["id"]:02d}'),landing]
  begin.append(branch(cond_global_number('HS_OriginChoice',h['id']+1),[*begin_steps,action(2)]))
 begin.insert(0,flag('HS_OriginCommitted'))
 help_actions=[action(0),say('Welcome to the Hall of Companions. Choose one hero, then return here to begin.'),branch(cond_global_number('HS_OriginChoice',0),[say('Speak to a hero first. You can change your choice before continuing.')],[ask('Begin this hero\'s origin?', [('Begin',1),('Wait',0)],'HS_TempRecruitAnswer'),branch(cond_number('HS_TempRecruitAnswer',1),begin,[])]),action(2)]
 guide_texture='Actor/Npc_Nan'
 ents.append(entity(99033,(15,133,15),'HS_Ledger','Origin Guide',help_actions,guide_texture))
 portal_actions=[action(0),say('The Hall of Companions is where you can recruit the other heroes.'),ask('Return to the Hall?', [('Return',1),('Stay',0)],'HS_TempRecruitAnswer'),branch(cond_number('HS_TempRecruitAnswer',1),[teleport_from(SHARED_GUIDE,{'X':15,'Y':133,'Z':20})],[]),action(2)]
 ents.append(entity(99200,(SHARED_GUIDE['X'],SHARED_GUIDE['Y'],SHARED_GUIDE['Z']),'HS_SharedReturn','Return Guide',portal_actions,'Actor/Npc_Nan'))
 for hero_id,x,z in SHARED_RECRUITS:
  h=next(hero for hero in heroes if hero['id']==hero_id)
  key=f'HS_Recruited_{hero_id:02d}'
  intro=[action(0),say(f'{h["name"]} | {h["job"]}'),ask(f'Recruit {h["name"]}?',[('Recruit',1),('Not yet',0)],'HS_TempRecruitAnswer'),branch(cond_number('HS_TempRecruitAnswer',1),[flag(key),say(f'{h["name"]} has joined the Fellowship ledger.')],[]),action(2)]
  done=[action(0),say(f'{h["name"]} is already in your Fellowship ledger.'),action(2)]
  actor_key='ActorTexturePathF' if h['gender_id']==1 else 'ActorTexturePathM'
  ents.append(entity(99300+hero_id,(x,133,z),f'HS_SharedRecruit_{hero_id:02d}',f'{h["name"]} ({h["job"]})',[branch(cond_flag(key),done,intro)],jobs_by_id[hero_id][actor_key]))
 return ents


def main():
 import argparse
 parser=argparse.ArgumentParser()
 source=parser.add_mutually_exclusive_group(required=True)
 source.add_argument('--game-zip',type=pathlib.Path,help='ZIP containing owned Content/Database/job.dat')
 source.add_argument('--game-root',type=pathlib.Path,help='Installed owned game directory, read only')
 parser.add_argument('--output',type=pathlib.Path)
 parser.add_argument('--roster-output',type=pathlib.Path,default=RELEASE/'HERO_ROSTER.json')
 parser.add_argument('--world-preview',action='store_true',help='Use the eight-realm campaign with Lantern Court and regional companions')
 parser.add_argument('--seamless',action='store_true',help='Build the connected native campaign instead of the legacy travel-plane layout')
 parser.add_argument('--zoned',action='store_true',help='Build the linked RPG sections over the native campaign terrain')
 args=parser.parse_args()
 if args.seamless and not args.world_preview:
  parser.error('--seamless requires --world-preview')
 if args.zoned and not args.seamless:
  parser.error('--zoned requires --seamless --world-preview')
 if args.output is None:
  args.output = RELEASE / ('The Hollow Star v1.0.json' if args.world_preview else 'The Hollow Star v0.10.json')
 if args.game_root:
  b=(args.game_root/'Content'/'Database'/'job.dat').read_bytes()
  system_bytes=(args.game_root/'Content'/'Database'/'system.dat').read_bytes()
 else:
  with zipfile.ZipFile(args.game_zip) as z:
   key=next((n for n in z.namelist() if n.replace('\\','/').endswith('Content/Database/job.dat')),None)
   if key is None:raise RuntimeError('Original job.dat not located')
   b=z.read(key)
   system_key=next((n for n in z.namelist() if n.replace('\\','/').endswith('Content/Database/system.dat')),None)
   if system_key is None:raise RuntimeError('Original system.dat not located')
   system_bytes=z.read(system_key)
 if b[:2]!=b'\x0b\x00':raise ValueError('Unknown job.dat encoding')
 if system_bytes[:2]!=b'\x0b\x00':raise ValueError('Unknown system.dat encoding')
 if hashlib.sha256(b).hexdigest()!=EXPECTED_JOB_SHA256 or hashlib.sha256(system_bytes).hexdigest()!=EXPECTED_SYSTEM_SHA256:
  raise ValueError('Unsupported game database build')
 jobs=json.loads(bytes(i^255 for i in b[2:]))
 system=json.loads(bytes(i^255 for i in system_bytes[2:]))
 if system['TeleportPoints'][0]['Coord']!={'X':1,'Y':110,'Z':1}:
  raise ValueError('Unexpected original new-game spawn')
 # Keep every built-in teleport destination inside the only authored field.
 # SetupNewGame uses TeleportPoints[0] and subtracts one Z for player position.
 for point in system['TeleportPoints']:
  if point is not None:
   point['Name']='Hall of Companions'
   point['Coord']={'X':15,'Y':133,'Z':21}
 jobmap={j['Name']:j['ID'] for j in jobs}
 canon=json.loads(CANON.read_text(encoding='utf-8'))
 origins=json.loads(ORIGINS.read_text(encoding='utf-8'))
 origin_by_id={row['job_id']:row for row in origins}
 if len(origin_by_id)!=24 or {row['job_id'] for row in origins}!=set(range(24)):
  raise ValueError('Expected 24 unique origin starts')
 if args.world_preview:
  from campaign_archive import build_archive
  from campaign_armory import armory_entity, armory_records
  from campaign_data import add_spells, create_campaign, read_database
  from campaign_item_archive import item_archive_entity, item_archive_records
  from campaign_unites import load_unites
  from unite_abilities import unite_ability_records
  from world_preview import HEADQUARTERS_NAME, STARTING_TOWN_NAME, Overworld
  system['Vocab']['General']['MapLayer_Caves']='Local Areas'
  system['Vocab']['General']['Dismount']='Land'
  system['Vocab']['General']['POPUP_MENU_DISMOUNT_CONFIRMATION']='Land the owl here?'
  for point in system['TeleportPoints']:
   if point is not None:
    point['Name']=STARTING_TOWN_NAME
  overworld=Overworld()
  game_source=args.game_root or args.game_zip
  story,campaign=create_campaign(game_source,overworld)
  archive=build_archive(game_source)
  campaign["Monsters"].extend(archive.monsters)
  campaign["Abilities"].extend(archive.abilities)
  campaign["Abilities"].extend(unite_ability_records(read_database(game_source,"ability"),load_unites()))
  campaign["Troops"].extend(archive.troops)
  armory=armory_records(read_database(game_source,"equipment"))
  stock_items=read_database(game_source,"item")
  campaign["Equipment"].extend(armory)
  campaign["Items"].extend(item_archive_records(stock_items))
 if len(jobs)!=24 or len(canon)!=24 or len(jobmap)!=24:raise ValueError('Expected 24 original jobs and canonical heroes')
 HEROES=[]
 for row in canon:
  if jobmap.get(row['job'])!=row['job_id']:
   raise ValueError(f"Canonical job ID mismatch for {row['job']}: {jobmap.get(row['job'])} != {row['job_id']}")
  if row['gender_id'] not in (0,1):raise ValueError(f"Invalid gender for {row['name']}")
  if not row['name'] or row['name'] != row['name'].strip() or ' ' in row['name']:
   raise ValueError(f"Canonical hero name must be one first name: {row['name']}")
  HEROES.append({'id':row['job_id'],'job':row['job'],'name':row['name'],'realm':row['realm'],'quote':row['title'],'gender_id':row['gender_id']})
 assert len({h['id'] for h in HEROES})==24
 jobs_by_id = {job["ID"]: job for job in jobs}
 if args.world_preview:
  from campaign_events import issue_chart
  from campaign_headquarters import headquarters_upgrades
  from campaign_player import headquarters_appearance, headquarters_companions, headquarters_trainer, home_companions, origin_guide
  from world_preview import STARTING_TOWN_KEY

  ents = home_companions(HEROES, jobs_by_id, story, overworld)
  ents.append(origin_guide(jobs_by_id, issue_chart(overworld, STARTING_TOWN_KEY)))
  ents.append(headquarters_trainer(jobs_by_id, overworld))
  ents.extend(starting_town_entities(overworld, story))
  ents.append(armory_entity(armory))
  ents.append(item_archive_entity(stock_items))
  add_overworld_entities(ents,overworld,story,archive)
  ents.extend(headquarters_companions(HEROES, jobs_by_id, overworld, ents))
  ents.extend(headquarters_upgrades(story, overworld, ents))
  ents.append(headquarters_appearance(overworld, ents))
  from campaign_discoveries import add_discoveries, keepsake_records
  campaign['Items'].extend(keepsake_records(stock_items))
  add_discoveries(overworld, ents)
 else:
  ents = legacy_hall_entities(HEROES, jobs_by_id, origin_by_id)
 mod={'ID':PROJECT_ID,'Title':PROJECT_TITLE,'Description':'Private native party test. Pick a starter in the Hall, recruit others, then manage four combat slots from field Menu > Party. Use new test saves.','Version':'0.10-test','EditorVersion':35,'SteamWorkshopFileID':0,'Timestamp':'2026-11-12T00:00:00Z','System':system,'Tree':[],'Abilities':[],'Animations':[],'Biomes':[],'Difficulties':[],'Equipment':[],'Folders':[],'Genders':[],'Items':[],'Jobs':[],'Monsters':[],'Passives':[],'Recipes':[],'Sparks':[],'Statuses':[],'Troops':[],'Entities':ents}
 if args.world_preview:
  mod.update(campaign)
  mod["Genders"] = copy.deepcopy(list(read_database(game_source, "gender").values()))
  for appearance in mod["Genders"]:
   appearance["Name"] = ("Hero", "Heroine")[appearance["ID"]]
   for key in appearance:
    if key.startswith("Boost"):
     appearance[key] = False
  mod.update(Title=CAMPAIGN_TITLE,Version=CAMPAIGN_VERSION,Timestamp='2026-11-16T00:00:00Z',
             Description=f"Create your angel, survive Fallen Star Cavern, then join the Concord at {HEADQUARTERS_NAME}. Recruit 24 companions and restore eight Star-Seals.")
 # Keep job changes limited to opening availability, not combat or class stats.
 for j in jobs:
  copyj=copy.deepcopy(j);copyj['IsStartingJob']=True;copyj['IsUnselectableJob']=False;mod['Jobs'].append(copyj)
 if args.world_preview:
  add_spells(mod['Jobs'])
  for row in ents:
   if row.get('Comments') == 'The Hollow Star v0.10. Test-only prototype entity.':
    row['Comments'] = 'The Hollow Star v1.0 campaign entity.'
 if args.seamless:
  from seamless_campaign import adapt_campaign
  from seamless_world import SeamlessWorld
  if args.zoned:
   from zoned_world import ZonedWorld
   world=ZonedWorld()
  else:world=SeamlessWorld()
  mod=adapt_campaign(mod,world)
 RELEASE.mkdir(parents=True,exist_ok=True)
 args.output.parent.mkdir(parents=True,exist_ok=True);args.output.write_text(json.dumps(mod,indent=2,ensure_ascii=False)+'\n',encoding='utf-8')
 # Consistency checks that don't depend on actually running the game.
 npcs=[e for e in ents if e['NpcData'] is not None]
 if not args.world_preview:
  assert len(ents)==28
 assert len({e['ID'] for e in ents})==len(ents)
 assert len({e['NpcData']['Key'] for e in npcs})==len(npcs)
 assert sum('HS_Hero_' in e['NpcData']['Key'] for e in npcs)==24
 assert len({x['id'] for x in HEROES})==24
 assert all(x['IsStartingJob'] for x in mod['Jobs'])
 # Do not accidentally include vanilla content in output beyond job data.
 assert len(mod['Passives'])==0 and (args.world_preview or not mod['Abilities'])
 print(json.dumps({'output':str(args.output),'entities':len(mod['Entities']),'heroes':24,'origin_stones':0,'jobs':24,'sha256':hashlib.sha256(args.output.read_bytes()).hexdigest()},indent=2))
 args.roster_output.parent.mkdir(parents=True,exist_ok=True)
 args.roster_output.write_text(json.dumps(sorted(HEROES,key=lambda h:h['id']),indent=2)+'\n',encoding='utf-8')

if __name__=='__main__':main()
