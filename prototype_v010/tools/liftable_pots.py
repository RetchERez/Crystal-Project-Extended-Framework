"""Dedicated native liftable pots and stock-derived world drop sprites."""
from pathlib import Path
import json,hashlib,copy,io,struct
from entity_authoring import entity,action,cond_flag,cond_global_number
from seamless_world import CENTERS,STYLES
from world_secrets import source_view_clear

PREFIX='HS_LiftPot_'
COIN_TEXTURE='Actor/HS_LiftPotCoin'
HEART_TEXTURE='Actor/HS_LiftPotHeart'


def _and(a,b):return dict(ConditionType=2,Data=dict(LHS=a,Op=0,RHS=b),IsNegation=False)


def _record(region,point,key,identifier):
    x,y,z=point
    row=entity(identifier,(x,y,z),key,'Liftable Pot — lift / throw',[action(78,dict(Value='HS_LiftPot'))],texture=None,biome=STYLES[region][5])
    outfit=row['NpcData']['Outfits'][0];outfit.update(Condition=cond_flag(key+'_Broken',False),VoxelID=158,ShadowType=0,PlayerCollision=0,NpcCollision=0,KeepSpawned=True,JumpType=0)
    for kind,texture,title in ((1,COIN_TEXTURE,'Small Gold Coin'),(2,HEART_TEXTURE,'Small Healing Heart')):
        drop=copy.deepcopy(outfit);drop.update(Condition=_and(cond_flag(key+'_Broken'),_and(cond_flag(key+'_Collected',False),cond_global_number(key+'_Drop',kind))),VoxelID=None,TextureKey=texture,Name=title,AutoStep=kind==1)
        row['NpcData']['Outfits'].append(drop)
    row['NpcData']['Pages'][0]['Condition']=cond_flag(key+'_Broken',False)
    row['Comments']='Dedicated liftable pot; native Interact lifts, Interact again throws. Random finite visible drop; walk into coin/heart. By RetchERezzed.'
    return row


def add_liftable_pots(w,mod):
    if hasattr(w,'liftable_pots'):
        cached=w.liftable_pots
        fixed=[e for e in mod['Entities']if not(e.get('NpcData')or{}).get('Key','').startswith(PREFIX)]
        ids={e['ID']for e in fixed}
        if any(p['entity_id']in ids for p in cached['placements']):raise ValueError('Cached pot ID collision')
        mod['Entities']=fixed+[_record(p['region'],p['point'],p['npc_key'],p['entity_id'])for p in cached['placements']]
        return [],cached
    old=[e for e in mod['Entities']if not(e.get('NpcData')or{}).get('Key','').startswith(PREFIX)]
    if any(126000<=e['ID']<=126015 for e in old):raise ValueError('Liftable pot ID collision')
    occupied=[tuple(e['Coord'][k]for k in 'XYZ')for e in old];rows=[];placements=[]
    for ri,region in enumerate(CENTERS):
        homes=[b for b in w.buildings if b['region']==region]
        options=[]
        for b in homes:
            a,t,c,d=b['bounds'];y=b['door'][1]
            for x,z in ((a-4,d+4),(c+4,d+4),(a-4,t-4),(c+4,t-4),(a-5,(t+d)//2),(c+5,(t+d)//2)):
                options.append((x,y,z,b['name']))
        for n in range(2):
            selected=None
            for x,y,z,home in options:
                if any(abs(x-a)<=5 and abs(z-c)<=5 for a,b,c in occupied):continue
                if any((x+dx,z+dz)in w.routes or(x+dx,y,z+dz)in w.ramps for dx in range(-2,3)for dz in range(-2,3)):continue
                if any((x+dx,z+dz)in w.building_footprint or w.surface.get((x+dx,z+dz),(0,246))[0]!=y-1 or w.surface[x+dx,z+dz][1]in(246,249)or any(w.voxel(x+dx,y+h,z+dz)&255 for h in range(4))for dx in range(-2,3)for dz in range(-2,3)):continue
                if not source_view_clear(w,(x,y,z)):continue
                selected=x,y,z,home;break
            if selected is None:raise ValueError('No safe dedicated pot location '+region)
            x,y,z,home=selected;key=PREFIX+region+'_'+str(n);identifier=126000+ri*2+n
            row=_record(region,(x,y,z),key,identifier)
            occupied.append((x,y,z));rows.append(row);placements.append(dict(region=region,point=(x,y,z),entity_id=identifier,npc_key=key,near_building=home,voxel_id=158,broken_flag=key+'_Broken',collected_flag=key+'_Collected',drop_kind_variable=key+'_Drop',drop_amount_variable=key+'_Amount'))
    mod['Entities']=old+rows
    report=dict(author='By RetchERezzed',placements=placements,count=16,world_voxel_changes=0,normal_input='Interact lifts; Interact again throws; walking collects visible drops',drop_distribution={'empty_percent':40,'gold_percent':35,'gold_range':[1,3],'heart_percent':25,'heal_living_max_hp_percent':3,'minimum_heal':1,'revives':False},native_flags_persist=True,pending_drops_return_to_original_pot_site_on_reload=True,required_helper='HollowStar.LiftablePots.dll',drop_textures=[COIN_TEXTURE,HEART_TEXTURE],native_live_verified=False)
    w.liftable_pots=report
    return [],report


def install_drop_sprites(input_actor_pack,output_actor_pack,game):
    """Append new keys; copy owned native UI icon pixels without replacing slots."""
    from terrain_art import read_pack,write_pack
    from PIL import Image
    source=Path(input_actor_pack);out=Path(output_actor_pack);game=Path(game)
    if source.resolve()==out.resolve():raise ValueError('Private texture output required')
    header,images=read_pack(source);_,gui=read_pack(game/'Content/Textures/GUI.dat');_,icons=read_pack(game/'Content/Textures/Icon.dat')
    coin=Image.open(io.BytesIO(gui['Currency'])).convert('RGBA').crop((0,0,18,18))
    heart=Image.open(io.BytesIO(icons['StatusA'])).convert('RGBA').crop((35,69,67,101))
    coin=coin.crop(coin.getbbox()).resize((9,10),Image.Resampling.NEAREST)
    heart=heart.crop(heart.getbbox()).resize((8,8),Image.Resampling.NEAREST)
    coin_frames=(coin,coin.resize((3,10),Image.Resampling.NEAREST),coin.transpose(Image.Transpose.FLIP_LEFT_RIGHT))
    generated={}
    for key,icon in(('HS_LiftPotCoin',coin),('HS_LiftPotHeart',heart)):
        sheet=Image.new('RGBA',(96,128))
        for row in range(4):
            for frame in range(3):
                pixels=coin_frames[frame]if key=='HS_LiftPotCoin'else icon
                sheet.alpha_composite(pixels,(frame*32+(32-pixels.width)//2,row*32+32-pixels.height))
        b=io.BytesIO();sheet.save(b,format='PNG');generated[key]=b.getvalue()
    new_keys=[k for k in generated if k not in images];count=len(images);images.update(generated)
    # The native loader skips the count*7 metadata table, then indexes every
    # length-prefixed texture entry. Added entries use zero reserved metadata.
    updated=header[:2]+struct.pack('<I',count+len(new_keys))+header[6:]+b'\0'*(7*len(new_keys))
    out.parent.mkdir(parents=True,exist_ok=True);write_pack(out,updated,images)
    for key,data in generated.items():(out.parent/(key+'.png')).write_bytes(data)
    return dict(source=str(source),output=str(out),source_sha256=hashlib.sha256(source.read_bytes()).hexdigest(),owned_base_sha256=hashlib.sha256((game/'Content/Textures/Actor.dat').read_bytes()).hexdigest(),output_sha256=hashlib.sha256(out.read_bytes()).hexdigest(),added_keys=list(generated),old_entries_replaced=0,visible_sprite_sizes={'coin_frames':[[9,10],[3,10],[9,10]],'heart':[8,8]},coin_auto_step=True,heart_auto_step=False,source_icon_rectangles={'coin':['GUI/Currency',[0,0,18,18]],'heart':['Icon/StatusA',[35,69,67,101]]})
