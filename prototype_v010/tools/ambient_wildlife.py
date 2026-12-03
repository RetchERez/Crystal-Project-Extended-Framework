"""Small native, noninteractive outdoor wildlife habitats. By RetchERezzed.

No geometry edits, engine hooks, battle records or persistent variables. Native
async proximity pages face away and move two cells, then resume their habitat.
"""
from pathlib import Path
import hashlib
from entity_authoring import entity, action, branch, page
from seamless_world import CENTERS, STYLES

PREFIX = 'HS_Ambient_'
SPECIES = dict(zip(CENTERS, (
    ('Grey squirrel', 'Animal_SquirrelGrey'), ('Mountain goat', 'Animal_GoatA'),
    ('Owl', 'Animal_OwlA'), ('Sheep', 'Animal_SheepA'),
    ('Brown bird', 'Animal_SmallBirdBrown_Walk'), ('Rat', 'Animal_RatB'),
    ('Frog', 'Animal_FrogA'), ('Duck', 'Animal_DuckA'))))
INSECTS = {'Butterfly': 'Animal_SalmonG', 'Bee': 'Animal_SalmonH'}
NATURAL = {2,17,19,20,21,24,34,36,68,218}
FLOWERS = {80,81,83,86,91,93,95,96,97,99}


def _move(dx=0, dz=0, *, relative=True, speed=.035):
    return action(12, dict(Offset=dict(X=dx,Y=0,Z=dz), PostMoveFacing=None,
        IsRelative=relative,TargetMarkerKey=None,Speed=speed,WaitType=1,
        CollisionFree=False,JumpType=0,TeleportPoint=0))


def _flee():
    # 45 is deliberately unused: vanilla sends it a million cells until collision.
    # IsFacing34 reads ConditionDataInventory.LootValue (native evaluator IL1524).
    steps=[action(66), action(62)]
    for facing,dx,dz in ((0,-2,0),(2,0,-2),(3,2,0),(5,0,2)):
        condition=dict(ConditionType=34,Data=dict(LootType=0,LootValue=facing,Count=0,Redirect=False),IsNegation=False)
        steps.append(branch(condition,[_move(dx,dz)]))
    steps.extend((action(4,dict(FrameCount=150)),_move(relative=False,speed=.018),action(67)))
    p=page(steps);p.update(TriggerType=1,TriggerProximityRadius=3.5,Context=1)
    return p


def add_ambient_wildlife(mod, world):
    """Deterministically add 3 animals + butterfly + bee per outdoor region.

    All movement fits a flat, empty 11x11 cell habitat. No world data is changed.
    Reapplication replaces exactly these keys and returns the same report.
    """
    old=[e for e in mod['Entities'] if not (e.get('NpcData')or{}).get('Key','').startswith(PREFIX)]
    reserved=set()
    def reserve(x,z,r):
        reserved.update((x+dx,z+dz)for dx in range(-r,r+1)for dz in range(-r,r+1))
    for x,z in world.routes:reserve(x,z,5)
    for x,y,z in world.ramps:reserve(x,z,5)
    for x,z in world.building_footprint:reserve(x,z,4)
    for e in old:reserve(e['Coord']['X'],e['Coord']['Z'],8)
    for source,key in (('jump_sections','courses'),('natural_hops','hops'),('landscape_landmarks','features'),('world_secrets','secrets'),('mount_exploration','branches')):
        for row in getattr(world,source,{}).get(key,[]):
            if 'bounds_xz' not in row:continue
            x0,z0,x1,z1=row['bounds_xz']
            reserved.update((x,z)for x in range(x0-7,x1+8)for z in range(z0-7,z1+8))
    for row in getattr(world,'outdoor_exploration',{}).get('regions',{}).values():
        for key in ('loop','shortcut'):
            for x,y,z in row.get(key,[]):reserve(x,z,5)
    geometry=Path(__file__).resolve().parents[2]/'work/dungeon_architecture_20261119/Geometry/seamless_geometry.json'
    if geometry.exists():
        import json
        g=json.loads(geometry.read_text())
        for row in g['independent_region_paths'].values():
            for key in ('main','secondary'):
                for x,y,z in row[key]:
                    if y>=130:reserve(x,z,5)
    # First Tree and intro cavern are excluded in full.
    reserved.update((x,z)for x in range(425,560)for z in range(470,585))
    flowers=[]
    for (x,y,z),value in world.blocks.items():
        if value&255 in FLOWERS and world.surface.get((x,z),(None,))[0]==y-1:
            flowers.append((x,y,z))
    prepared=[];placements=[];used={e['ID']for e in old}
    def safe(x,z,region,radius):
        if (x,z)in reserved or not(radius<x<world.size-radius and radius<z<world.size-radius):return None
        h,t=world.surface.get((x,z),(0,0))
        if h<130 or t not in NATURAL or min(CENTERS,key=lambda k:(CENTERS[k][0]-x)**2+(CENTERS[k][1]-z)**2)!=region:return None
        for dx in range(-radius,radius+1):
            for dz in range(-radius,radius+1):
                q=x+dx,z+dz
                if q in reserved or world.surface.get(q,(None,0))[0]!=h:return None
                if world.surface[q][1]not in NATURAL:return None
                if any(world.voxel(q[0],h+dy,q[1])&255 for dy in range(1,4)):return None
        return h+1
    for ri,(region,(cx,cz))in enumerate(CENTERS.items()):
        # Prefer existing flower fringes for insects; animals use distant open pockets.
        nearby=sorted((p for p in flowers if abs(p[0]-cx)<125 and abs(p[2]-cz)<125),key=lambda p:((p[0]-cx)**2+(p[2]-cz)**2,p))
        grid=sorted(((cx+dx,cz+dz)for dx in range(-120,121,3)for dz in range(-120,121,3)),key=lambda p:((p[0]-cx)**2+(p[1]-cz)**2,p))
        for index in range(5):
            insect=index>=3;radius=2 if insect else 5;flower=None
            candidates=grid
            if insect:
                candidates=[(p[0]+dx,p[2]+dz)for p in nearby for dx,dz in ((4,0),(-4,0),(0,4),(0,-4))]
            found=None
            for x,z in candidates:
                y=safe(x,z,region,radius)
                if y is not None:found=(x,y,z);break
            if found is None:raise ValueError('No safe native wildlife habitat: '+region+' '+str(index))
            x,y,z=found;reserve(x,z,12 if not insect else 7)
            name,texture=(list(INSECTS.items())[index-3]if insect else SPECIES[region])
            number=123000+ri*10+index
            if number in used:raise ValueError('Ambient wildlife entity ID collision')
            key=PREFIX+region+'_'+str(index)
            record=entity(number,found,key,name,[], 'Actor/'+texture,STYLES[region][5])
            record['Comments']='Decorative wildlife habitat / '+region+' / '+name+' / By RetchERezzed'
            outfit=record['NpcData']['Outfits'][0]
            outfit.update(PlayerCollision=0,NpcCollision=0,JumpType=0,AutoStep=False,KeepSpawned=False,
                          WanderType=1,WanderRadius=1.4,WanderSpeed=.015,WanderFrequency=160,ShadowType=0 if insect else 2)
            record['NpcData']['Pages']=[] if insect else [_flee()]
            if insect:
                # Native route waits provide landing pauses; lifted moving-frame art
                # alternates with the low rest frame without extra per-frame logic.
                outfit.update(WanderType=2,WanderFrequency=100,WanderSpeed=.012,WanderRoute=[
                    dict(Pos=dict(X=dx,Y=0,Z=dz),Speed=.012,Wait=wait,Facing=5)
                    for dx,dz,wait in ((0,0,160),(1,0,85),(1,1,130),(0,1,95))])
                flower=min(nearby,key=lambda p:(p[0]-x)**2+(p[2]-z)**2)
            prepared.append(record)
            placements.append(dict(region=region,point=found,entity_id=number,npc_key=key,species=name,
                texture='Actor/'+texture,kind='insect' if insect else 'animal',clear_radius=radius,
                flower=flower,directions=['N','S','E','W'] if not insect else ['S']))
    mod['Entities']=old+prepared
    result=dict(author='By RetchERezzed',animals=24,insects=16,regions=list(CENTERS),placements=placements,
        geometry_changes=0,main_routes_changed=0,background_context=1,
        native_contract='Async1; proximity1 radius3.5; CancelWander66 FaceAway62 IsFacing34 Move12(2 cells) Wait4 Return12 ResumeWander67; insects native Route2 with landing waits; no interaction pages',
        insect_texture_replacements=INSECTS,live_render_verified=False)
    world.ambient_wildlife=result
    return result


def add_ambient_fish(mod,world,report):
    """Append fish without relocating already frozen animals/insects."""
    prefix=PREFIX+'Fish_'
    old=[e for e in mod['Entities']if not(e.get('NpcData')or{}).get('Key','').startswith(prefix)]
    rows,placements=_fish(world,old)
    mod['Entities']=old+rows
    report['placements']=[p for p in report['placements']if p['kind']!='fish']+placements
    report['fish']=12
    report['fish_contract']='NpcSalmonSlow19; native SwimType3 Swims; liquid gravity0; radius1.3 within verified7x7water246; spawn inside water voxel; no pages'
    world.ambient_wildlife=report
    return report


def _fish(world,other):
    """Native NpcSalmonSlow19 really swims (SwimType3, liquid gravity zero).

    Spawn inside the water voxel, never on the bank or standing above water.
    The entire swim envelope is liquid; no landscape or water edits occur.
    """
    actors=[tuple(e['Coord'][k]for k in ('X','Y','Z'))for e in other]
    anchors=[(name,p)for name,p in CENTERS.items()]+[
        ('West coast',(80,400)),('East coast',(1000,550)),
        ('North coast',(600,60)),('South coast',(500,1100))]
    rows=[];placements=[]
    for index,(label,(cx,cz))in enumerate(anchors):
        candidates=sorted(((cx+dx,cz+dz)for dx in range(-180,181,3)for dz in range(-180,181,3)),key=lambda p:((p[0]-cx)**2+(p[1]-cz)**2,p))
        found=None
        for x,z in candidates:
            h,t=world.surface.get((x,z),(0,0))
            if t!=246 or not(8<x<world.size-8 and 8<z<world.size-8):continue
            if 425<=x<560 and 470<=z<585:continue
            if any(abs(x-a)<10 and abs(z-c)<10 for a,b,c in actors):continue
            if any(world.surface.get((x+dx,z+dz))!=(h,246) or
                world.voxel(x+dx,h,z+dz)&255!=246 or
                world.voxel(x+dx,h+1,z+dz)&255
                for dx in range(-3,4)for dz in range(-3,4)):continue
            found=x,h,z;break
        if found is None:raise ValueError('No safe native swimming habitat '+label)
        x,y,z=found;actors.append(found);key=PREFIX+'Fish_'+str(index);number=123080+index
        if any(e['ID']==number for e in other):raise ValueError('Fish ID collision')
        texture=('Animal_SalmonA','Animal_SalmonB','Animal_SalmonC','Animal_SalmonE')[index%4]
        region=min(CENTERS,key=lambda n:(CENTERS[n][0]-x)**2+(CENTERS[n][1]-z)**2)
        e=entity(number,found,key,'Wild salmon',[],'Actor/'+texture,STYLES[region][5]);n=e['NpcData']
        n['Pages']=[];n['Outfits'][0].update(MountType=19,PlayerCollision=0,NpcCollision=0,
            JumpType=0,AutoStep=False,KeepSpawned=False,ShadowType=0,WanderType=1,
            WanderRadius=1.3,WanderSpeed=.018,WanderFrequency=100)
        e['Comments']='Decorative native swimming salmon / '+label+' / By RetchERezzed'
        rows.append(e);placements.append(dict(region=region,habitat=label,point=found,
            entity_id=number,npc_key=key,species='Wild salmon',texture='Actor/'+texture,
            kind='fish',clear_radius=3,flower=None,directions=['N','S','E','W'],
            water_voxel=246,water_height=y,mount_type=19,swim_type=3))
    return rows,placements


def insect_sprite(kind):
    """96x128 transparent native 3-frame/4-row sheet; same south art each row."""
    from PIL import Image, ImageDraw
    import io
    im=Image.new('RGBA',(96,128));d=ImageDraw.Draw(im)
    for row in range(4):
        for frame in range(3):
            x=frame*32+16;y=row*32+(27 if frame==0 else 20)
            if kind=='Bee':
                d.ellipse((x-4,y-5,x,y-2),fill='#e7edf5');d.ellipse((x+1,y-5,x+5,y-2),fill='#d1e3ee')
                d.ellipse((x-3,y-3,x+3,y+2),fill='#edc252');d.line((x-1,y-2,x-1,y+1),fill='#453b34',width=2)
                d.point((x+3,y-1),fill='#302f36')
            else:
                w=2 if frame==2 else 5
                d.ellipse((x-w-1,y-5,x-1,y),fill='#756da9');d.ellipse((x+1,y-5,x+w+1,y),fill='#c0b1dc')
                d.ellipse((x-w,y-1,x-1,y+3),fill='#dfba76');d.ellipse((x+1,y-1,x+w,y+3),fill='#d5a767')
                d.line((x,y-4,x,y+3),fill='#393c43',width=1)
    out=io.BytesIO();im.save(out,format='PNG');return out.getvalue()


def install_insect_sprites(source_pack, output_pack):
    """Create owner-derived Actor.dat candidate; package only its binary delta."""
    from terrain_art import read_pack, write_pack
    source_pack=Path(source_pack);output_pack=Path(output_pack)
    if source_pack.resolve()==output_pack.resolve():raise ValueError('Private output required')
    header,images=read_pack(source_pack)
    for kind,key in INSECTS.items():
        if key not in images:raise ValueError('Missing native insect replacement slot '+key)
        images[key]=insect_sprite(kind)
    output_pack.parent.mkdir(parents=True,exist_ok=True);write_pack(output_pack,header,images)
    return dict(source=str(source_pack),output=str(output_pack),replacements=INSECTS,
        source_sha256=hashlib.sha256(source_pack.read_bytes()).hexdigest(),output_sha256=hashlib.sha256(output_pack.read_bytes()).hexdigest())
