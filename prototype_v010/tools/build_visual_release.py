"""Patch only authored polish words into the verified current native world."""
from pathlib import Path
from collections import defaultdict
import hashlib,io,json,pickle,struct,time,zipfile
from voxel_world import WorldVoxelData
from world_hall_patch import AIR_WORD,fixed_entry,write_world
from visual_map_polish import apply_visual_polish

ROOT=Path(__file__).resolve().parents[2];WORK=ROOT/'work/visual_map_polish_20261120'
MODEL=ROOT/'work/dungeon_architecture_20261119/world.pkl'
MODEL_SHA='3942536363ad558a87820b7625b199d511a25fdc9234b038d6d9b0d55b4c4e23'
WORLD_SHA='a424a3711a365c90e1e635ad0eeb7a8421e39877c4cd2ef2b8d78b98b62d1663'
MOD=ROOT/'work/monster_variety_20261120/Candidate/HollowStar.json'
MOD_SHA='0a442d0017a367ca99ed07680b8f04df42f7c38966b90d6664cc0ba7523a2c97'


def sha(p):return hashlib.sha256(p.read_bytes()).hexdigest()


def build():
    start=time.monotonic();candidate=WORK/'Candidate';candidate.mkdir(exist_ok=True)
    inputs={'model':sha(MODEL),'mod':sha(MOD),'polish_source':sha(ROOT/'prototype_v010/tools/visual_map_polish.py'),
            'builder_source':sha(Path(__file__)),
            'readability_source':sha(ROOT/'prototype_v010/tools/render_readability.py'),
            'interior_source':sha(ROOT/'prototype_v010/tools/interior_layouts.py'),
            'flora_source':sha(ROOT/'prototype_v010/tools/ambient_flora.py'),
            'slope_source':sha(ROOT/'prototype_v010/tools/natural_slopes.py'),
            'dungeon_flow_source':sha(ROOT/'prototype_v010/tools/dungeon_flow.py'),
            'pots_source':sha(ROOT/'prototype_v010/tools/liftable_pots.py'),
            'props_source':sha(ROOT/'prototype_v010/tools/settlement_props.py'),
            'micro_source':sha(ROOT/'prototype_v010/tools/micro_discoveries.py'),
            'atlas_source':sha(ROOT/'prototype_v010/tools/seamless_world.py'),
            'atmosphere_scenes_source':sha(ROOT/'prototype_v010/tools/atmosphere_scenes.py'),
            'wildlife_reserve':sha(ROOT/'work/ambient_wildlife_20261122/report.json'),
            'route_contract':sha(ROOT/'work/dungeon_architecture_20261119/Geometry/seamless_geometry.json')}
    assert inputs['model']==MODEL_SHA and inputs['mod']==MOD_SHA
    assert inputs['route_contract']=='5f00bec0340092367a6a356b03dbecc5d7b1bc87001ced42790a460909953d0c'
    receipt=WORK/'build.json'
    if receipt.exists():
        old=json.loads(receipt.read_text())
        if old['inputs']==inputs and (candidate/'hollowstar.dat').exists() and sha(candidate/'hollowstar.dat')==old['world_sha256']:
            return candidate/'hollowstar.dat'
    installed=json.loads((ROOT/'work/monster_variety_20261120/QA.json').read_text())
    source=Path(installed['installed_runtime'])/'Content/Worlds/hollowstar.dat';assert sha(source)==WORLD_SHA
    native=WorldVoxelData(source)
    authored_path=ROOT/'work/dungeon_architecture_20261119/Built/hollowstar.dat'
    assert sha(authored_path)=='7bd37a1883334837e4f32fb4db029e9f3697ad763845d57513d57bdf716563d7'
    authored=WorldVoxelData(authored_path);assert authored.config==native.config
    # Framework reconstruction has different ZIP encoding. Compare every raw
    # native slice before binding the model, not just a coincidental file name.
    slices=0
    assert authored.index.keys()==native.index.keys()
    for key in native.index:
        with authored.chunk_zip(*key)as a,native.chunk_zip(*key)as b:
            assert set(a.namelist())==set(b.namelist()),key
            for name in a.namelist():assert a.read(name)==b.read(name),(key,name);slices+=1
    w=pickle.loads(MODEL.read_bytes());mod=json.loads(MOD.read_text(encoding='utf8'));report=apply_visual_polish(w,mod)
    edits=defaultdict(lambda:defaultdict(dict))
    for p,value in report['changed_words']:
        x,y,z=p;edits[x//16,z//16][y//16][((x%16)*16+y%16)*16+z%16]=value
    chunks={};words=0
    for key in native.index:
        if key not in edits:chunks[key]=native.chunk_bytes(*key);continue
        with native.chunk_zip(*key)as previous:raw={n:previous.read(n)for n in previous.namelist()}
        for yy,changes in edits[key].items():
            name=f'y{yy}.dat'
            if name in raw:data=bytearray(raw[name])
            else:
                data=bytearray(struct.pack('<Bi8B',7,-1,*w.biome_octants(*key,yy))+struct.pack('<4096I',*([AIR_WORD]*4096)))
            for i,v in changes.items():struct.pack_into('<I',data,13+i*4,v);words+=1
            raw[name]=bytes(data)
        stream=io.BytesIO()
        with zipfile.ZipFile(stream,'w',compression=zipfile.ZIP_DEFLATED,compresslevel=6)as archive:
            for name in sorted(raw,key=lambda n:int(n[1:-4])):archive.writestr(fixed_entry(name),raw[name],compresslevel=6)
        chunks[key]=stream.getvalue()
    world_path=candidate/'hollowstar.dat';write_world(world_path,native.config.encode(),chunks,w.atlas())
    (WORK/'scene-entities.json').write_text(json.dumps([e for e in mod['Entities']if 124000<=e['ID']<=126015],indent=2))
    (WORK/'world.pkl').write_bytes(pickle.dumps(w,pickle.HIGHEST_PROTOCOL))
    geometry=json.loads((ROOT/'work/dungeon_architecture_20261119/Geometry/seamless_geometry.json').read_text())
    geometry['buildings']=w.buildings
    geometry['dungeon_expeditions']=w.dungeon_expeditions
    (WORK/'Geometry').mkdir(exist_ok=True)
    (WORK/'Geometry/seamless_geometry.json').write_text(json.dumps(geometry,indent=2))
    (WORK/'polish.json').write_text(json.dumps(report,indent=2)+'\n')
    receipt.write_text(json.dumps(dict(inputs=inputs,source_world_sha256=WORLD_SHA,world_sha256=sha(world_path),
        changed_words=words,changed_chunks=len(edits),total_chunks=len(chunks),baseline_slices_matched=slices,seconds=time.monotonic()-start,
        dimensions=[w.size,w.size],entity_changes=40,game_launched=False),indent=2)+'\n')
    print('Built visual world:',words,'word edits,',report['new_trees'],'trees,',report['plant_clusters'],'plant clusters.',flush=True)
    return world_path


if __name__=='__main__':print(build())
