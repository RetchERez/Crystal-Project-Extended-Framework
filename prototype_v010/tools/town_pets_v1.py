"""Friendly town cats and dogs. Native geometry, rewards and wildlife unchanged."""
from entity_authoring import entity, action, say

PREFIX='HS_TownPet_'
CAT_TEXTURE='Actor/HS_TownCat'
DOG_TEXTURE='Actor/Animal_DogA'
# Fixed3x3pads audited against the signed native world. Never scatter onto roads.
SITES = [('Thornwake', 'Cat', (294, 133, 326), 172, 130000, 'HS_TownPet_0_Cat'), ('Thornwake', 'Dog', (309, 133, 323), 172, 130001, 'HS_TownPet_0_Dog'), ('Glasswind', 'Cat', (572, 133, 194), 173, 130002, 'HS_TownPet_1_Cat'), ('Glasswind', 'Dog', (564, 133, 187), 173, 130003, 'HS_TownPet_1_Dog'), ('Astravale', 'Cat', (805, 133, 326), 167, 130004, 'HS_TownPet_2_Cat'), ('Astravale', 'Dog', (813, 133, 325), 167, 130005, 'HS_TownPet_2_Dog'), ('Bellsunder', 'Cat', (822, 133, 593), 168, 130006, 'HS_TownPet_3_Cat'), ('Bellsunder', 'Dog', (805, 133, 596), 168, 130007, 'HS_TownPet_3_Dog'), ('Sunchasm', 'Cat', (791, 133, 808), 171, 130008, 'HS_TownPet_4_Cat'), ('Sunchasm', 'Dog', (793, 133, 832), 171, 130009, 'HS_TownPet_4_Dog'), ('Emberfall', 'Cat', (505, 133, 803), 170, 130010, 'HS_TownPet_5_Cat'), ('Emberfall', 'Dog', (494, 133, 823), 170, 130011, 'HS_TownPet_5_Dog'), ('Gloamfen', 'Cat', (233, 133, 789), 174, 130012, 'HS_TownPet_6_Cat'), ('Gloamfen', 'Dog', (233, 133, 770), 174, 130013, 'HS_TownPet_6_Dog'), ('Duskwater', 'Cat', (182, 133, 534), 169, 130014, 'HS_TownPet_7_Cat'), ('Duskwater', 'Dog', (165, 133, 550), 169, 130015, 'HS_TownPet_7_Dog'), ('Lantern Court', 'Cat', (404, 133, 574), 183, 130016, 'HS_TownPet_8_Cat'), ('Lantern Court', 'Dog', (399, 133, 570), 183, 130017, 'HS_TownPet_8_Dog'), ("Gaia's Spear", 'Cat', (487, 133, 502), 158, 130018, 'HS_TownPet_9_Cat'), ("Gaia's Spear", 'Dog', (482, 133, 502), 158, 130019, 'HS_TownPet_9_Dog')]
NAMES=('Moss','Pip','Mittens','Flurry','Starling','Comet','Chime','Button','Saffron','Dune','Soot','Coal','Reed','Willow','Pearl','Rope','Candle','Wick','Clover','Sprout')

def apply_pets(mod):
    old=[e for e in mod['Entities']if not(e.get('NpcData')or{}).get('Key','').startswith(PREFIX)]
    ids={e['ID']for e in old}
    if any(site[4]in ids for site in SITES):raise ValueError('Town pet entity ID collision')
    for area,kind,(x,y,z),biome,identifier,key in SITES:
        for e in old:
            c=e.get('Coord')
            if c and abs(c['X']-x)<=4 and abs(c['Z']-z)<=4 and abs(c['Y']-y)<5:
                raise ValueError('Town pet placement conflicts with existing entity: '+area+' '+kind)
    records=[];areas={}
    for i,(area,kind,point,biome,identifier,key)in enumerate(SITES):
        record=entity(identifier,point,key,NAMES[i],[action(0),say('Meow!'if kind=='Cat'else'Bark!'),action(2)],CAT_TEXTURE if kind=='Cat'else DOG_TEXTURE,biome)
        record['Comments']='Friendly town pet / '+area+' / '+kind+' / By RetchERezzed'
        record['NpcData']['Outfits'][0].update(PlayerCollision=0,NpcCollision=0,AutoStep=False,JumpType=0,KeepSpawned=True,WanderType=0,WanderSpeed=0.0,WanderRadius=0.0)
        records.append(record);areas.setdefault(area,[]).append(kind)
    mod['Entities']=old+records
    return dict(total_pets=len(records),areas=areas,entity_ids=[e['ID']for e in records],geometry_changes=0,quest_or_reward_changes=0,persistent_flags_added=0,existing_wildlife_changed=False,cat_texture=CAT_TEXTURE,dog_texture=DOG_TEXTURE,sfx_hook='WindowDialog.SetupNpcSpeech once per interaction')

def add_package_pets(manifest, entries):
    """Add the campaign cat image, two effects and its bounded runtime helper."""
    from pathlib import Path
    import hashlib
    root=Path(__file__).resolve().parents[2]
    sources={
        'Content/Mods/The Hollow Star v1.0/Actor/HS_TownCat.png':root/'assets/pets/HS_TownCat.png',
        'Content/Audio/SE/HollowStar/Pets/cat.wav':root/'assets/pets/audio/cat.wav',
        'Content/Audio/SE/HollowStar/Pets/dog.wav':root/'assets/pets/audio/dog.wav',
        'HollowStar.TownPets.dll':root/'campaign/extensions/town_pets/Candidate/HollowStar.TownPets.dll',
    }
    prepared=[]
    for path,source in sources.items():
        data=source.read_bytes();payload='payload/town-pets-'+source.name
        digest=hashlib.sha256(data).hexdigest()
        prepared.append((path,payload,data,digest))
    manifest['outputs'][:]=[o for o in manifest['outputs']if o['path']not in sources]
    for path,payload,data,digest in prepared:
        entries[payload]=data
        manifest['outputs'].append(dict(path=path,kind='file',source=None,payload=payload,sha256=digest,bytes=len(data),payloadSha256=digest))
    return dict(added_outputs=len(prepared),outputs=[dict(path=p,sha256=h,bytes=len(d))for p,_,d,h in prepared],owned_actor_pack_changed=False)
