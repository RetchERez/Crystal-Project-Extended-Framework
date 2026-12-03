"""Twenty-four finite personal stories using native actions. By RetchERezzed.

Integrate AFTER all speech/memory normalization and other entity placement.
Geometry, recruitment, jobs, encounter databases and original Talk are untouched.
Written records can be collected before recruitment and in either order. Each
resolution is gated at action time by both evidence flags and its own Star-Seal.
"""
from __future__ import annotations
import copy
import json
import re
from campaign_data import CANON,seal_flag,lore
from entity_authoring import action,ask,branch,cond_flag,cond_number,entity,flag,say
from quest_rewards import scale_optional_actions
from world_secrets import source_view_clear

STORIES=json.loads((CANON/'COMPANION_STORIES.json').read_text(encoding='utf-8'))['stories']
_ROSTER=json.loads((CANON/'HERO_ROSTER_CANONICAL.json').read_text(encoding='utf-8'))
_PREVIOUS_VICTORY={'ConditionType':22,'Data':None,'IsNegation':False}


def state(job,suffix):return f'THS_Personal_{job:02d}_{suffix}'


def messages(text):
    """Keep every authored word while making ordinary native dialogue pages short."""
    words=text.split();pages=[];line=[]
    for word in words:
        if len(' '.join([*line,word]))>290 and line:
            pages.append(say(' '.join(line)));line=[]
        line.append(word)
    if line:pages.append(say(' '.join(line)))
    return pages


def _menu(prompt,options,key):
    chain=[]
    for index,(_,steps)in reversed(list(enumerate(options,1))):
        chain=[branch(cond_number(key,index),steps,chain)]
    return [ask(prompt,[(label,n)for n,(label,_)in enumerate(options,1)]+[('Leave',0)],key),*chain]


def _ready(job,yes,no):
    return [branch(cond_flag(state(job,'Field')),[branch(cond_flag(state(job,'Echo')),yes,no)],no)]


def _personal_steps(s,field_name,room_name):
    j=s['job_id']
    reward=scale_optional_actions([
        action(8,{'LootType':3,'LootValue':s['base_gold'],'Count':1,'Redirect':True}),
        action(8,{'LootType':1,'LootValue':1800,'Count':1,'Redirect':True}),
    ])
    complete=[*messages(s['post_memory'][1]),*messages(s['resolution']),flag(state(j,'Done')),*reward]
    restored=_ready(j,complete,messages(s['post_memory'][0]))
    amnesia=_ready(j,messages(s['pre_memory'][1]),messages(s['pre_memory'][0]))
    return [branch(cond_flag(state(j,'Done')),messages(s['revisit']),[
        branch(cond_flag(state(j,'Started'),False),[flag(state(j,'Started')),*messages(s['opening'])]),
        say(f"{s['title']}. The field record is beside {field_name} in {s['realm']}. The written Echo is in {room_name}, a side room of the same region's main expedition. Either record can come first; you may copy them before recruiting me."),
        branch(cond_flag(seal_flag(s['realm'])),restored,amnesia),
    ])]


def _artifact(s,point,biome,stage,troop):
    j=s['job_id'];echo=stage==1;kind='Echo'if echo else'Field';key=state(j,kind)
    steps=messages(s['echo_record']if echo else s['field_record'])
    if echo:
        fight=[action(27,{'TroopID':troop,'IsTraining':False,'IncludeMembersVarKey':None,'BiomeID':None,'ForceIsIndoor':None,'NoLoot':False}),
            branch(copy.deepcopy(_PREVIOUS_VICTORY),[flag(state(j,'Echo')),say('You secure a legible copy. It will remain in your notes even if you leave the region.')],
                   [say('The writing remains here. You can return when you are ready; no part of the personal story is lost.')])]
        steps.append(branch(cond_flag(state(j,'Echo')), [say('The copy is already safe in your notes. There is no second encounter.')],
            [say('A small regional patrol bars the loose pages. The writing above is readable; securing its complete copy is optional.'),
             *_menu('Secure the written Echo?',[('Face the patrol',fight)],f'HS_StoryEcho_{j:02d}')]))
    else:steps.extend([flag(state(j,'Field')),say('You copy the account, including its corrections and signatures. You can bring both records to its writer at Gaia.')])
    row=entity(121000+j*10+stage,point,key,s['hero']+(' Written Echo'if echo else' Field Record'),[action(0),*steps,action(2)],texture=None,biome=biome)
    row['NpcData']['Outfits'][0].update(TextureKey=None,VoxelID=156,ShadowType=0,PlayerCollision=0,NpcCollision=0)
    row['Comments']=f"Companion physical record / {s['hero']} / {s['realm']} / {kind}; written evidence, no speaking/memory-intact NPC"
    return row


def _lanes(routes,width):
    cells=set();r=width//2
    for route in routes:
        for x,y,z in route:
            cells.update((x+dx,y,z+dz)for dx in range(-r,r+1)for dz in range(-r,r+1))
    return cells


def _clear_point(world,origin,occupied,lanes,bounds=None):
    x,y,z=origin;ramps=world.ramps
    candidates=sorted(((x+dx,y,z+dz)for dx in range(-10,11)for dz in range(-9,10)if 4<=max(abs(dx),abs(dz))<=9),
                      key=lambda p:((p[0]-x)**2+(p[2]-z)**2,-p[2],p[0]))
    def floor(p):
        px,py,pz=p
        if p in ramps or p in lanes or not world.is_walkable(p):return False
        if any(abs(px-a)<=2 and abs(py-b)<=2 and abs(pz-c)<=2 for a,b,c in occupied):return False
        if bounds and not(bounds[0]+1<=px<=bounds[2]-1 and bounds[1]+1<=pz<=bounds[3]-1):return False
        if py>=120 and ((px,pz)in world.routes or(px,pz)in getattr(world,'props',set())):return False
        if world.voxel(px,py-1,pz)&255 in(0,246,247,248,249):return False
        if any(world.voxel(px,py+h,pz)&255 for h in range(3)):return False
        return source_view_clear(world,p)
    for p in candidates:
        if not floor(p):continue
        # A clear south-facing interaction pad and two additional walkable
        # approaches keep records visible and prevent a prop-shaped pinch.
        approaches=[(p[0]+dx,p[1],p[2]+dz)for dx,dz in((0,1),(0,2),(-1,1),(1,1))]
        if all(world.is_walkable(q)and q not in ramps and source_view_clear(world,q)for q in approaches):
            occupied.add(p);return p
    raise ValueError('Personal record needs clear dry off-lane floor near '+str(origin))


def add_companion_stories(mod,world):
    """Return24 placement receipts, [] without expeditions or on complete repeat.

    rooms[3/7/9] are zero-based authored side-room indices. Candidate positions
    are within their actual clear_bounds_xz, same foot Y, off five-wide paths.
    Validate/stage all48 placements and24 wrappers before mutating mod; never
    change world geometry or existing entity/page/outfit/recruit conditions.
    """
    expeditions=getattr(world,'dungeon_expeditions',{}).get('expeditions',[])
    if not expeditions:return []
    by_region={e['region']:e for e in expeditions}
    discoveries=getattr(world,'outdoor_exploration',{}).get('discoveries',[])
    ids={121000+h['job_id']*10+n for h in _ROSTER for n in(0,1)}
    existing={r['ID']:r for r in mod['Entities']}
    npcs={(r.get('NpcData')or{}).get('Key'):r for r in mod['Entities']if r.get('NpcData')}
    marked=[r for r in mod['Entities']if 'Personal story menu: 'in r.get('Comments','')]
    if ids&existing.keys()or marked:
        if ids<=existing.keys()and len(marked)==24 and all(existing[i].get('Comments','').startswith('Companion physical record / ')for i in ids):return []
        raise ValueError('Partial or colliding personal-story installation; rebuild cleanly')
    canonical={h['name']:(h['job_id'],h['realm'])for h in _ROSTER}
    if len(STORIES)!=24 or {s['hero']:(s['job_id'],s['realm'])for s in STORIES}!=canonical:raise ValueError('Personal stories changed canonical hero identities')
    occupied={tuple(r['Coord'][a]for a in'XYZ')for r in mod['Entities']}
    for e in expeditions:
        occupied.update(tuple(r['point'])for r in e.get('cache_targets',[])+e.get('encounters',[]))
        occupied.add(tuple(e.get('boss_point',e['rooms'][-1]['center'])))
    for d in discoveries:
        occupied.add(tuple(d['reward_point']))
    outdoor=getattr(world,'outdoor_exploration',{}).get('regions',{})
    lanes=_lanes([r[k]for r in outdoor.values()for k in('loop','shortcut')if k in r],3)
    lanes.update(_lanes([p for e in expeditions for p in e.get('paths',{}).values()],5))
    troops={t['ID']for t in mod['Troops']};order=list(lore()['realms']);new=[];wrappers=[];report=[]
    for s in STORIES:
        j=s['job_id'];region=s['realm'];npc=npcs.get(f'HS_GaiaCompanion_{j:02d}')
        if npc is None or not npc['NpcData']['Pages']:raise ValueError('Missing original Gaia companion '+s['hero'])
        e=by_region.get(region);ds=[d for d in discoveries if d['region']==region]
        if e is None or len(ds)!=3 or len(e['rooms'])<=s['echo_room_index']:raise ValueError('Personal story lacks regional discoveries/side room: '+region)
        troop=1900+order.index(region)*10+int(s['discovery_index']==2)
        if troop not in troops:raise ValueError('Personal story lacks native ordinary troop '+str(troop))
        d=ds[s['discovery_index']];room=e['rooms'][s['echo_room_index']]
        fp=_clear_point(world,tuple(d['point']),occupied,lanes)
        ep=_clear_point(world,tuple(room['center']),occupied,lanes,room.get('clear_bounds_xz'))
        new.extend([_artifact(s,fp,world.biome_at(*fp),0,troop),_artifact(s,ep,world.biome_at(*ep),1,troop)])
        page=npc['NpcData']['Pages'][0];original=copy.deepcopy(page['Actions'])
        choice=_menu('Speak with '+s['hero']+'?',[('Talk',copy.deepcopy(original)),('Personal Story',_personal_steps(s,d['name'],room.get('name','side room '+str(s['echo_room_index']+1))))],f'HS_StoryMenu_{j:02d}')
        wrappers.append((npc,page,[action(0),branch(cond_flag(f'HS_Recruited_{j:02d}'),choice,original),action(2)]))
        report.append(dict(hero=s['hero'],job_id=j,region=region,title=s['title'],field_entity_id=121000+j*10,echo_entity_id=121001+j*10,
            field_point=fp,echo_point=ep,discovery=d['name'],echo_room_index=s['echo_room_index'],echo_room=room.get('name'),troop_id=troop,
            required_seal=seal_flag(region),base_gold=s['base_gold'],source_view_clear=True,nonblocking=True,new_bosses=0,
            companion_npc_key=f'HS_GaiaCompanion_{j:02d}',field_npc_key=state(j,'Field'),echo_npc_key=state(j,'Echo'),
            menu_answer_key=f'HS_StoryMenu_{j:02d}',echo_answer_key=f'HS_StoryEcho_{j:02d}',
            field_read_flag=state(j,'Field'),echo_victory_flag=state(j,'Echo'),completion_flag=state(j,'Done')))
    for npc,page,actions in wrappers:
        page['Actions']=actions;npc['Comments']=npc.get('Comments','')+' Personal story menu: '+npc['NpcData']['Key']
    mod['Entities'].extend(new)
    return report
