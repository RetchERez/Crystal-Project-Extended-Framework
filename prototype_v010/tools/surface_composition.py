"""Replace periodic discovery-apron paint with coherent margins. By RetchERezzed.

Offline material-byte edits only. No terrain height, voxel occupancy, parameters,
lighting, stairs, routes, architecture, props, biome or event changes.
"""
from pathlib import Path
from collections import Counter,defaultdict
import hashlib,io,json,math,pickle,struct,zipfile
from voxel_world import WorldVoxelData
from seamless_world import STYLES
from terrain_art import catalog

ROOT=Path(__file__).resolve().parents[2]
MODEL=ROOT/'work/visual_map_polish_20261120/world.pkl'
WORK=ROOT/'work/surface_composition_20261123'
ALIASES={218:17,**{r['id']:r['base']for r in catalog()if r['family']in('trail','woodland')}}
def sha(path):return hashlib.sha256(Path(path).read_bytes()).hexdigest()
def base(tile):return ALIASES.get(tile,tile)

def apron_paint(dx,dz,identifier):
    phase=identifier*.73
    x=dx+1.8*math.sin(dz/5.3+phase)
    z=dz+2+1.4*math.sin(dx/6.1+phase*.7)
    radius=(x/17)**2+(z/14)**2
    margin=.70+.11*math.sin(dx/4.9+phase)+.09*math.cos(dz/6.7-phase)
    return radius<margin

def plan(w):
    route_lanes={(x+dx,z+dz)for x,z in w.routes for dx in range(-2,3)for dz in range(-2,3)}
    blocked=set(w.building_footprint)
    blocked.update((x+dx,z+dz)for x,y,z in w.ramps for dx in (-1,0,1)for dz in (-1,0,1))
    changes={};sites=[]
    for site in sorted(w.outdoor_exploration['discoveries'],key=lambda s:s['id']):
        region=site['region'];cx,foot,cz=site['point'];primary=base(STYLES[region][0]);secondary=base(STYLES[region][1])
        paint=28 if region=='Astravale' else 2 if region=='Sunchasm' else 36 if region=='Emberfall' else 21
        allowed={primary,secondary,paint};count=0;before=Counter();after=Counter()
        for dx in range(-18,19):
            for dz in range(-18,14):
                if (dx/19)**2+(dz/17)**2>=1:continue
                x,z=cx+dx,cz+dz
                if (x,z)not in w.surface:continue
                height,tile=w.surface[x,z];old=base(tile)
                if height!=foot-1 or old not in allowed:continue
                before[old]+=1
                # Bushy primitive3 is intentionally retained: swapping it for
                # solid ash would alter rendered geometry despite equal collision.
                if region=='Emberfall' or (x,z)in blocked or (x,height,z)in w.blocks or any((x,height+dy,z)in w.blocks for dy in (1,2,3)):
                    after[old]+=1;continue
                target=21 if (x,z)in route_lanes else paint if apron_paint(dx,dz,site['id'])else primary
                # Retain broad secondary vegetation/sediment at the apron edge.
                if (x,z)not in route_lanes and target==primary and old==secondary:
                    neighbors=sum(base(w.surface.get((x+u,z+v),(0,-1))[1])==secondary for u,v in ((-2,0),(2,0),(0,-2),(0,2)))
                    if neighbors>=3:target=secondary
                after[target]+=1
                if target!=old:
                    p=x,height,z;value=w.voxel(*p);assert value&255==tile
                    changes[p]=(value,(value&~255)|target);count+=1
        sites.append(dict(id=site['id'],region=region,name=site['name'],point=site['point'],changed=count,before=dict(before),after=dict(after),geometry_exception='Bushy36 apron retained'if region=='Emberfall'else None))
    # Resolve overlapping aprons once; last deterministic site owns the paint.
    materials=json.loads((ROOT/'work/world_rebuild_20261118/research-assets/stock-materials.json').read_text())
    fields=('PrimitiveBuilder','Collides','CollidesSubUnit','BoundingBoxes','TriggersIndoor','NpcFloor','Friction','OccludesGeometry','OccludesLight','IsLiquid','IsWater','IsBurning','IsSpikes','IsBouncy','IsSlide','IsPrickly','WalkParticle')
    for p,(old,new)in changes.items():
        assert old&~255==new&~255 and old&255 and new&255
        a,b=materials[str(base(old&255))],materials[str(new&255)]
        assert all(a.get(f)==b.get(f)for f in fields),(p,old&255,new&255)
    return changes,sites,fields

def patch_maps(native,changes):
    entries={name:native.zip.read(name)for name in native.zip.namelist()if name!=native.name};count=0
    for name,meta in list(entries.items()):
        if not name.startswith('map/')or not name.endswith('/meta.dat'):continue
        version,biome,x0,z0,width,depth,_,_,nx,nz=struct.unpack('<B9i',meta)
        assert version==2
        prefix=name[:-9]
        edited={}
        for (x,y,z),(old,new)in changes.items():
            if not(x0<=x<x0+width and z0<=z<z0+depth):continue
            rx,rz=(x-x0)//32,(z-z0)//32;lx,lz=(x-x0)%32,(z-z0)%32;d=min(32,depth-rz*32)
            key=f'{prefix}/region_{rx}_{rz}.dat'
            if key not in entries:continue
            raw=entries[key];index=1+3*(lx*d+lz)
            if raw[index+1]==y+1 and raw[index]==(old&255):
                if key not in edited:edited[key]=bytearray(raw)
                edited[key][index]=new&255;count+=1
        entries.update({key:bytes(data)for key,data in edited.items()})
    return entries,count

def build(source_world,output_world=None,model_path=MODEL):
    source=Path(source_world).resolve();target=Path(output_world or WORK/'Candidate/hollowstar.dat').resolve();model_path=Path(model_path)
    if source==target:raise ValueError('Source overwrite prohibited')
    target.parent.mkdir(parents=True,exist_ok=True);report_path=target.parent/'surface-paint.json'
    inputs=dict(world=sha(source),model=sha(model_path),source=sha(__file__))
    if target.exists()and report_path.exists():
        receipt=json.loads(report_path.read_text())
        if receipt.get('inputs')==inputs and receipt.get('output_sha256')==sha(target):return target
    w=pickle.loads(model_path.read_bytes());changes,sites,fields=plan(w);native=WorldVoxelData(source)
    grouped=defaultdict(lambda:defaultdict(dict))
    for p,values in changes.items():
        x,y,z=p;grouped[x//16,z//16][y//16][((x%16)*16+y%16)*16+z%16]=values
    chunks={};verified=0
    for key in native.index:
        if key not in grouped:chunks[key]=native.chunk_bytes(*key);continue
        stream=io.BytesIO()
        with native.chunk_zip(*key)as before,zipfile.ZipFile(stream,'w',compression=zipfile.ZIP_DEFLATED,compresslevel=6)as after:
            for info in before.infolist():
                data=before.read(info.filename);layer=int(info.filename[1:-4])if info.filename.startswith('y')and info.filename.endswith('.dat')else-1
                if layer in grouped[key]:
                    raw=bytearray(data);assert len(raw)==16397 and raw[0]==7
                    for index,(old,new)in grouped[key][layer].items():
                        value=struct.unpack_from('<I',raw,13+index*4)[0];assert value==old,(key,layer,index,value,old)
                        struct.pack_into('<I',raw,13+index*4,new);verified+=1
                    data=bytes(raw)
                after.writestr(info,data)
        chunks[key]=stream.getvalue()
    maps,map_changes=patch_maps(native,changes)
    payload=[];index=[];offset=0
    for (x,z),data in chunks.items():index.append(struct.pack('<4i',x,z,offset,len(data)));payload.append(data);offset+=len(data)
    prefix=native.raw[:native.index_start]+b''.join(index);body=prefix+struct.pack('<2I',len(prefix),offset)+b''.join(payload)
    stream=io.BytesIO()
    with zipfile.ZipFile(stream,'w',compression=zipfile.ZIP_DEFLATED,compresslevel=6)as archive:
        for info in native.zip.infolist():archive.writestr(info,body if info.filename==native.name else maps[info.filename])
    target.write_bytes(native.full[:2]+stream.getvalue());check=WorldVoxelData(target)
    assert check.config==native.config and check.index_text==native.index_text and check.index.keys()==native.index.keys()
    actual=0
    for key in native.index:
        if key not in grouped:assert check.chunk_bytes(*key)==native.chunk_bytes(*key);continue
        with native.chunk_zip(*key)as a,check.chunk_zip(*key)as b:
            assert a.namelist()==b.namelist()
            for name in a.namelist():
                aa,bb=a.read(name),b.read(name)
                if aa==bb:continue
                assert aa[:13]==bb[:13] and len(aa)==len(bb)
                av=struct.unpack_from('<4096I',aa,13);bv=struct.unpack_from('<4096I',bb,13)
                for i,(old,new)in enumerate(zip(av,bv)):
                    if old!=new:assert (old,new)==grouped[key][int(name[1:-4])][i];actual+=1
    assert actual==verified==len(changes)
    route_lanes={(x+dx,z+dz)for x,z in w.routes for dx in range(-2,3)for dz in range(-2,3)}
    receipt=dict(passed=True,inputs=inputs,output_sha256=sha(target),changed_material_words=actual,changed_chunks=len(grouped),changed_map_colors=map_changes,geometry_or_occupancy_changes=0,params_or_lighting_changes=0,route_material_changes=sum((p[0],p[2])in route_lanes for p in changes),route_geometry_or_collision_changes=0,explicit_block_changes=0,regions=dict(Counter(s['region']for s in sites)),sites=sites,collision_and_shape_fields_verified=fields,engine_or_atlas_changes=0,window_created=False,audio_initialized=False)
    report_path.write_text(json.dumps(receipt,indent=2));(target.parent/'changed-paint.json').write_text(json.dumps([[list(p),old,new]for p,(old,new)in sorted(changes.items())]))
    return target

if __name__=='__main__':
    import sys
    print(build(sys.argv[1],sys.argv[2]if len(sys.argv)>2 else None))
