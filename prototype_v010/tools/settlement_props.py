"""Useful-looking native town clutter, kept out of circulation. By RetchERezzed."""
from collections import Counter
from pathlib import Path
import json
from seamless_world import word

def add_settlement_props(w,mod):
    if hasattr(w,'settlement_props'):return [],w.settlement_props
    blocked=set()
    def protect(x,z,r):blocked.update((x+dx,z+dz)for dx in range(-r,r+1)for dz in range(-r,r+1))
    for x,z in w.routes:protect(x,z,3)
    contract=json.loads((Path(__file__).resolve().parents[2]/'work/dungeon_architecture_20261119/Geometry/seamless_geometry.json').read_text())
    for row in contract['independent_region_paths'].values():
        for key in ('main','secondary'):
            for x,y,z in row[key]:protect(x,z,3)
    for e in mod['Entities']:protect(e['Coord']['X'],e['Coord']['Z'],5)
    for path in w.outdoor_exploration['regions'].values():
        for key in ('loop','shortcut'):
            for x,y,z in path[key]:protect(x,z,3)
    for link in w.world_zones['links']:
        x0,z0,x1,z1=link['arrival_pad_bounds']
        for x in range(x0-3,x1+4):
            for z in range(z0-3,z1+4):blocked.add((x,z))
    for r in getattr(w,'micro_discoveries',{}).get('discoveries',[]):
        for x,y,z in r['approach']:protect(x,z,3)
    palettes={'home':(80,195,159),'inn':(195,195,160,80),'shop':(159,164,195,162),'kitchen':(164,162,195),'workshop':(159,160,195),'clinic':(80,162,195),'shrine':(80,6,93)}
    edits=[];placements=[];counts=Counter()
    for b in w.buildings:
        if b.get('embedded_tree')or b['region']=="Gaia's Spear":continue
        x0,z0,x1,z1=b['bounds'];y=b['interior'][1];tiles=palettes.get(b['function'],(195,159,80))
        candidates=[(x0-2,z1-2),(x1+2,z1-5),(x0-2,z1-6),(x1+2,z1-2),(x0-3,z1+2),(x1+3,z1+2)]
        n=0
        for x,z in candidates:
            if (x,z)in blocked or(x,z)in w.building_footprint:continue
            if w.surface.get((x,z),(-1,0))[0]!=y-1:continue
            if any(w.voxel(x,y+dy,z)&255 for dy in range(3)):continue
            tile=tiles[n%len(tiles)];v=word(tile);w.blocks[x,y,z]=v;edits.append(((x,y,z),v));counts[tile]+=1
            placements.append(dict(region=b['region'],function=b['function'],point=(x,y,z),tile=tile));protect(x,z,1);n+=1
            if n>=3:break
    # One native crate model throughout the campaign, including old props.
    crate_ids={7,8,13,159,160,161,162,163,164,165};normalized=0
    for point,old in list(w.blocks.items()):
        if old&255 in crate_ids and (old&255!=159 or old&(3<<14)):
            value=(old&~(255|(3<<14)))|159;w.blocks[point]=value;edits.append((point,value));normalized+=1
    for row in placements:
        if row['tile']in crate_ids:row['tile']=159
    report=dict(author='By RetchERezzed',normalized_crates=normalized,crate_style=159,barrel_style=195,count=len(placements),barrels=counts[195],crates=sum(counts[k]for k in (159,160,162,164)),ornamental_plants=counts[80]+counts[93],pots=counts[158],placements=placements,route_changes=0,entity_changes=0)
    w.settlement_props=report;return edits,report
