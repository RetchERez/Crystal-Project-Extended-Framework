"""Small changes demonstrated by actual native background captures.

By RetchERezzed. Native light levels are 0..15, not RGB 0..255.
"""
from seamless_world import word

LIGHTING={153:(12,10,9),158:(12,11,9),159:(10,10,13)}
CANOPY_LANTERNS=((478,133,548),(497,133,548),(478,133,552),(497,133,552))

def improve_lighting(mod):
    changed={}
    for biome in mod['Biomes']:
        if biome['ID']not in LIGHTING:continue
        rgb=LIGHTING[biome['ID']]
        for key,value in zip(('WorldR','WorldG','WorldB'),rgb):biome[key]=value
        changed[biome['ID']]=rgb
    return changed

def add_canopy_lights(world,mod):
    changes=[]
    for p in CANOPY_LANTERNS:
        x,y,z=p
        if world.voxel(*p)&255==6:continue
        assert world.voxel(*p)&255==0 and world.voxel(x,y-1,z)&255
        assert (x,z)not in world.routes
        assert all(abs(e['Coord']['X']-x)>4 or abs(e['Coord']['Z']-z)>4 or abs(e['Coord']['Y']-y)>=5 for e in mod['Entities'])
        value=word(6);world.blocks[p]=value;changes.append((p,value))
    return changes
