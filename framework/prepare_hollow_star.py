"""Refresh the patch-only campaign for the shared native Framework Mods menu."""
from pathlib import Path
import importlib.util,json,sys,zipfile,pickle

ROOT=Path(__file__).resolve().parents[1]
spec=importlib.util.spec_from_file_location('old_build',ROOT/'extension/build.py')
build=importlib.util.module_from_spec(spec);spec.loader.exec_module(build)
SEQUENCE=2026120203

def prepare():
    work=ROOT/'work/extended_framework_20261120/NativeHollowStar';work.mkdir(parents=True,exist_ok=True)
    original=build.GAME/'Crystal Project.exe';engine=build.INSTALLED/'Crystal Project.exe'
    assert build.digest(original)['sha256']=='718e43e25668c373247c56e32f2028b8a5cef3d80deb0517d628881d9f09158e'
    assert build.digest(engine)['sha256']=='9be6a77fb37b31837f5f28cfc923c85c699a094c6db219c13a22ac2e2f6dcb90'
    # The release encounter pass is intentionally downstream of the frozen,
    # approved world/story revision, so rebuilding cannot revive older maps.
    sys.path.insert(0,str(ROOT/'prototype_v010/tools'))
    from build_encounter_release import build as build_encounters
    from steam171_rebase import build_base
    base_engine=build_base()
    candidate=build_encounters(base_engine,build.digest(base_engine)['sha256']);engine=candidate/'Crystal Project.exe'
    sys.path.insert(0,str(ROOT/'work/terrain_slopes_20261122'))
    from build_engine import build_engine as build_slope_engine
    slope_engine=ROOT/'work/terrain_slopes_20261122/engine.exe'
    slope_scope=build_slope_engine(engine,slope_engine,ROOT/'work/terrain_slopes_20261122/scope_QA.json',verify_native=True,expected_input_sha256=build.digest(engine)['sha256'])
    pot_dir=ROOT/'work/liftable_pots_20261122'
    pot_spec=importlib.util.spec_from_file_location('liftable_pots_engine_builder',pot_dir/'build_engine.py')
    pot_build=importlib.util.module_from_spec(pot_spec);pot_spec.loader.exec_module(pot_build)
    pot_scope=pot_build.build_engine(slope_engine,pot_dir/'engine.exe',pot_dir/'QA.json',verify_native=True,expected_input_sha256=build.digest(slope_engine)['sha256'])
    assert pot_scope['native_verified']
    engine=pot_dir/'engine.exe'
    victory_dir=ROOT/'work/ending_and_terrain_20261123'
    victory_spec=importlib.util.spec_from_file_location('victory_engine_builder',ROOT/'prototype_v010/victory_cinematics/build_engine.py')
    victory_build=importlib.util.module_from_spec(victory_spec);victory_spec.loader.exec_module(victory_build)
    victory_scope=victory_build.build_engine(engine,victory_dir/'engine.exe',build.digest(engine)['sha256'])
    engine=victory_dir/'engine.exe'
    from natural_slopes import build_atlas as build_natural_atlas
    from rounded_terrain import build_atlas as build_rounded_atlas,build_engine as build_rounded_engine
    natural_voxel=ROOT/'work/terrain_slopes_20261122/Voxel.dat'
    natural_atlas=build_natural_atlas(build.GAME/'Content/Textures/Voxel.dat',natural_voxel)
    rounded_dir=ROOT/'work/rounded_terrain_20261123'
    rounded_atlas=build_rounded_atlas(natural_voxel,rounded_dir/'Voxel.dat',rounded_dir/'atlas.json')
    rounded_scope=build_rounded_engine(engine,rounded_dir/'Final/engine.exe',rounded_dir/'atlas.json',build.digest(engine)['sha256'])
    engine=rounded_dir/'Final/engine.exe'
    audio_dir=ROOT/'campaign/extensions/exploration_audio'
    audio_spec=importlib.util.spec_from_file_location('audio_polish_engine_builder',audio_dir/'build_engine.py')
    audio_build=importlib.util.module_from_spec(audio_spec);audio_spec.loader.exec_module(audio_build)
    engine=audio_build.build_engine(engine)
    from campaign_credits_v1 import build_engine as build_credits_engine
    credits_engine=ROOT/'work/vardrek_art_20261202/Candidate/engine.exe'
    credits_scope=build_credits_engine(engine,credits_engine,victory_dir/'HollowStar.Victory.dll',build.digest(engine)['sha256'])
    engine=credits_engine
    town_pet_dir=ROOT/'campaign/extensions/town_pets'
    town_pet_spec=importlib.util.spec_from_file_location('town_pet_engine_builder',town_pet_dir/'build_engine.py')
    town_pet_build=importlib.util.module_from_spec(town_pet_spec);town_pet_spec.loader.exec_module(town_pet_build)
    engine=town_pet_build.build_engine(engine)
    source=ROOT/'work/extension_launcher_20261120/Release/Hollow Star.hspack'
    with zipfile.ZipFile(source)as archive:
        entries={name:archive.read(name)for name in archive.namelist()}
    manifest=json.loads(entries['manifest.json']);manifest['sequence']=SEQUENCE
    supported=json.loads((ROOT/'framework/supported-game-files.json').read_text())['files']
    manifest['baseFiles']={name:supported[name]for name in manifest['baseFiles']}
    manifest['nativeNoticeId']='779423f9-8781-480d-9d0a-5faf6812d047'
    output=next(row for row in manifest['outputs']if row['path']=='Crystal Project.exe')
    delta,copied=build.engine_delta(original.read_bytes(),engine.read_bytes())
    output.update(sha256=build.digest(engine)['sha256'],bytes=engine.stat().st_size,payloadSha256=build.sha(delta))
    entries[output['payload']]=delta
    data_output=next(row for row in manifest['outputs']if row['path']=='Content/Mods/The Hollow Star v1.0.json')
    from render_readability import improve_lighting
    lighting_mod=json.loads((candidate/'HollowStar.json').read_text(encoding='utf8'))
    lighting_changes=improve_lighting(lighting_mod)
    from story_finish_v1 import apply_story_finish
    story_finish=apply_story_finish(lighting_mod)
    from audio_polish_v1 import apply_music
    audio_polish=apply_music(lighting_mod)
    from build_visual_release import build as build_visual_world
    world_path=build_visual_world()
    from surface_composition import build as build_surface_composition
    world_path=build_surface_composition(world_path)
    wildlife_dir=ROOT/'work/ambient_wildlife_20261122'
    records=json.loads((wildlife_dir/'entities.json').read_text())
    habitat=json.loads((wildlife_dir/'report.json').read_text())
    assert len(records)==52 and len({e['ID']for e in lighting_mod['Entities']+records})==len(lighting_mod['Entities'])+52
    model=pickle.loads((ROOT/'work/visual_map_polish_20261120/world.pkl').read_bytes())
    # Preserve the approved, tested habitats rather than reseeding them after
    # adding decorative flora. The flora pass reserves these complete areas.
    for row in habitat['placements']:
        x,y,z=row['point'];radius=row['clear_radius']
        for dx in range(-radius,radius+1):
            for dz in range(-radius,radius+1):
                if row['kind']=='fish':
                    assert model.voxel(x+dx,y,z+dz)&255==246,row
                    assert model.voxel(x+dx,y+1,z+dz)&255==0,row
                    continue
                assert model.surface[x+dx,z+dz][0]==y-1
                assert all(model.voxel(x+dx,y+dy,z+dz)&255==0 for dy in range(3)),row
    lighting_mod['Entities'].extend(records)
    scene_records=json.loads((ROOT/'work/visual_map_polish_20261120/scene-entities.json').read_text())
    assert len(scene_records)==40
    lighting_mod['Entities'].extend(scene_records)
    from regional_polish import apply_polish
    regional_polish=apply_polish(lighting_mod,model)
    (ROOT/'work/regional_polish_20261122/report.json').write_text(json.dumps(regional_polish,indent=2))
    (ROOT/'work/regional_polish_20261122/Mod.json').write_text(json.dumps(lighting_mod,ensure_ascii=False,indent=2),encoding='utf8')
    from vardrek_art import apply_art, add_package_art
    vardrek_art=apply_art(lighting_mod)
    add_package_art(manifest,entries)
    from campaign_credits_v1 import add_package_credits
    campaign_credits=add_package_credits(manifest,entries)
    from town_pets_v1 import apply_pets, add_package_pets
    town_pets=apply_pets(lighting_mod)
    town_pet_assets=add_package_pets(manifest,entries)
    from victory_cinematics import add_victory_cinematics
    victory=add_victory_cinematics(lighting_mod,victory_scope['music_cue'])
    from canonical_ending import add_canonical_ending
    ending=add_canonical_ending(lighting_mod,208)
    final_troop=next(t for t in lighting_mod['Troops']if t['ID']==1990)
    final_boss=next(m for m in lighting_mod['Monsters']if m['ID']==final_troop['Members'][0]['MonsterID'])
    victory['scenes'].append(dict(id=308,frames=ending['frames'],music_cue=208,entity_id=100300,region='Hollow Crown',boss='Vardrek',title='The Forgotten',memory=ending['panels'][0]['text'],boss_texture=final_boss['TexturePath'],victory_flag=ending['victory_flag'],color=[219,197,153],panels=ending['panels'],images=['restored-gate.png','rebuilding.png','nan.png','home.png']))
    scenes= json.dumps(victory,ensure_ascii=False,indent=2).encode('utf8')
    (victory_dir/'Mod.json').write_text(json.dumps(lighting_mod,ensure_ascii=False,indent=2),encoding='utf8')
    data=json.dumps(lighting_mod,ensure_ascii=False,indent=2).encode('utf8')
    assert data_output['kind']=='file'
    data_output.update(sha256=build.sha(data),bytes=len(data),payloadSha256=build.sha(data))
    entries[data_output['payload']]=data
    recipe,geometry=build.geometry_recipe(world_path)
    recipe_path=work/'visual-world.hsrecipe';recipe_path.write_bytes(recipe)
    # Native archives embed their output basename. Match the installation
    # target, otherwise identical geometry still fails signed verification.
    generated=work/'VisualNative'/'hollowstar.dat'
    generated.parent.mkdir(parents=True,exist_ok=True)
    if generated.exists():generated.unlink()
    build.run([ROOT/'work/extension_launcher_20261120/BuildSigner.exe','world',recipe_path,generated])
    with zipfile.ZipFile(generated)as archive:
        assert 'hollowstar.dat'in archive.namelist()
    world_output=next(row for row in manifest['outputs']if row['path']=='Content/Worlds/hollowstar.dat')
    assert world_output['kind']=='world'
    world_digest=build.digest(generated)
    world_output.update(sha256=world_digest['sha256'],bytes=world_digest['bytes'],payloadSha256=build.sha(recipe))
    entries[world_output['payload']]=recipe
    # Only a delta against the owner's exact actor pack ships; stock actor art
    # remains in the owned installation. Two unused fish slots hold our insects.
    actor_source=build.GAME/'Content/Textures/Actor.dat'
    actor_target=pot_dir/'Actor.dat'
    texture_info=json.loads((wildlife_dir/'texture_manifest.json').read_text())
    assert build.sha(actor_source.read_bytes())==texture_info['source_sha256']
    assert build.sha((wildlife_dir/'Actor.dat').read_bytes())==texture_info['output_sha256']
    pot_texture=json.loads((pot_dir/'texture_manifest.json').read_text())
    assert pot_texture['source_sha256']==texture_info['output_sha256']
    assert build.sha(actor_target.read_bytes())==pot_texture['output_sha256']
    actor_delta,actor_copied=build.engine_delta(actor_source.read_bytes(),actor_target.read_bytes())
    actor_payload='payload/ambient-actors.delta'
    manifest['baseFiles']['Content/Textures/Actor.dat']=texture_info['source_sha256']
    manifest['outputs'].append(dict(path='Content/Textures/Actor.dat',kind='delta',source='Content/Textures/Actor.dat',
        payload=actor_payload,sha256=pot_texture['output_sha256'],bytes=actor_target.stat().st_size,payloadSha256=build.sha(actor_delta)))
    entries[actor_payload]=actor_delta
    voxel_source=build.GAME/'Content/Textures/Voxel.dat'
    voxel_target=rounded_dir/'Voxel.dat'
    atlas_info=rounded_atlas
    voxel_delta,voxel_copied=build.engine_delta(voxel_source.read_bytes(),voxel_target.read_bytes())
    voxel_payload='payload/natural-terrain.delta'
    manifest['baseFiles']['Content/Textures/Voxel.dat']=natural_atlas['source_sha256']
    manifest['outputs'].append(dict(path='Content/Textures/Voxel.dat',kind='delta',source='Content/Textures/Voxel.dat',payload=voxel_payload,sha256=atlas_info['output_sha256'],bytes=voxel_target.stat().st_size,payloadSha256=build.sha(voxel_delta)))
    entries[voxel_payload]=voxel_delta
    helper=pot_dir/'HollowStar.LiftablePots.dll'
    helper_payload='payload/liftable-pots-runtime.bin';helper_data=helper.read_bytes()
    manifest['outputs'].append(dict(path=helper.name,kind='file',payload=helper_payload,source=None,sha256=build.sha(helper_data),bytes=len(helper_data),payloadSha256=build.sha(helper_data)))
    entries[helper_payload]=helper_data
    media_spec=importlib.util.spec_from_file_location('victory_media_builder',ROOT/'prototype_v010/victory_cinematics/build_media.py')
    media_build=importlib.util.module_from_spec(media_spec);media_spec.loader.exec_module(media_build)
    music=media_build.build_media(victory_dir)
    for path,payload,data in [
        ('HollowStar.Victory.dll','payload/victory-runtime.bin',(victory_dir/'HollowStar.Victory.dll').read_bytes()),
        ('Content/HollowStar/Victory/scenes.json','payload/victory-scenes.json',scenes),
        ('Content/Audio/BGM/HollowStar/memory-return.mp3','payload/victory-memory.mp3',music.read_bytes()),
        ('HollowStar.RoundedTerrain.dll','payload/rounded-terrain-runtime.bin',(rounded_dir/'Final/HollowStar.RoundedTerrain.dll').read_bytes()),
        ('HollowStar.RoundedTerrain.json','payload/rounded-terrain-config.json',(rounded_dir/'Final/HollowStar.RoundedTerrain.json').read_bytes())]:
        manifest['outputs'].append(dict(path=path,kind='file',source=None,payload=payload,sha256=build.sha(data),bytes=len(data),payloadSha256=build.sha(data)))
        entries[payload]=data
    bgm=next(o for o in manifest['outputs']if o['path']=='Content/Audio/bgm.config')
    assert b'MusicCue=HSMemoryReturn'not in entries[bgm['payload']]
    bgm_data=entries[bgm['payload']]+b'\n\nMusicCue=HSMemoryReturn\nPath=HollowStar/memory-return.mp3\nTitle=Memory Returns\nArtist=RetchERezzed\nPlayStart=0.0\nLoopStart=0.0\nLoopEnd=0.0\nVolume=0.65\n'
    ending_media_spec=importlib.util.spec_from_file_location('ending_media_builder',ROOT/'prototype_v010/victory_cinematics/build_ending_media.py')
    ending_media_build=importlib.util.module_from_spec(ending_media_spec);ending_media_spec.loader.exec_module(ending_media_build)
    for file in ending_media_build.build_media(victory_dir):
        path=file.relative_to(victory_dir).as_posix();payload='payload/ending-'+file.name;data=file.read_bytes()
        manifest['outputs'].append(dict(path=path,kind='file',source=None,payload=payload,sha256=build.sha(data),bytes=len(data),payloadSha256=build.sha(data)));entries[payload]=data
    bgm_data+=b'\nMusicCue=HSEnding\nPath=HollowStar/ending.mp3\nTitle=There Will Be New Stories\nArtist=RetchERezzed\nPlayStart=0.0\nLoopStart=0.0\nLoopEnd=0.0\nVolume=0.8\n'
    bgm.update(sha256=build.sha(bgm_data),bytes=len(bgm_data),payloadSha256=build.sha(bgm_data));entries[bgm['payload']]=bgm_data
    m=work/'manifest.json';build.jsonfile(m,manifest)
    signature=work/'manifest.sig'
    build.run([ROOT/'work/extension_launcher_20261120/BuildSigner.exe','sign',ROOT/'work/extension_launcher_20261120/publisher-private.xml',m,signature])
    entries['manifest.json']=m.read_bytes();entries['manifest.sig']=signature.read_bytes()
    target=work/'Hollow Star.hspack'
    with zipfile.ZipFile(target,'w',compression=zipfile.ZIP_DEFLATED,compresslevel=9)as archive:
        for name,data in entries.items():archive.writestr(name,data)
    with zipfile.ZipFile(source)as before,zipfile.ZipFile(target)as after:
        changed=[name for name in before.namelist()if before.read(name)!=after.read(name)]
    assert set(changed)=={'manifest.json','manifest.sig',output['payload'],data_output['payload'],world_output['payload'],bgm['payload']},changed
    build.jsonfile(work/'QA.json',dict(passed=True,sequence=SEQUENCE,changed_archive_entries=changed,
        engine_input=build.digest(original),authored_campaign_engine=build.digest(engine),owned_bytes_reused=copied,
        existing_media_unchanged=True,town_pets=town_pets,town_pet_assets=town_pet_assets,campaign_credits=campaign_credits,vardrek_art=vardrek_art,victory_cinematics=victory,victory_scope=victory_scope,canonical_ending=ending,rounded_terrain_scope=rounded_scope,natural_atlas=natural_atlas,story_events_unchanged=False,core_progression_preserved=True,encounter_variety_update=True,
        visual_world_update=True,lighting_changes=lighting_changes,ambient_wildlife=habitat,regional_polish=regional_polish,
        insect_actor_delta_bytes=len(actor_delta),liftable_pots=pot_scope,liftable_pot_art=pot_texture,natural_slope_scope=slope_scope,atlas=atlas_info,native_world=world_digest,world_geometry=geometry,
        private_engine_replaced_in_archive=False,package=build.digest(target)))
    return target

if __name__=='__main__':print(prepare())
