"""Three optional short native jump courses. By RetchERezzed.

Canon owns every bound consumed by this builder and the native recovery patch.
The main outdoor circuits and all24walking rewards are preserved.
"""
from __future__ import annotations
import json
from collections import deque
from pathlib import Path

CANON=Path(__file__).resolve().parents[2]/'canon'/'JUMP_SECTIONS.json'


def _inside(point,rectangle):
 x,z=point;x0,z0,x1,z1=rectangle
 return x0<=x<=x1 and z0<=z<=z1


def _bypass(world,course,void):
 from seamless_world import line
 from outdoor_exploration import outdoor_step_allowed
 x0,z0,x1,z1=course['bounds_xz'];start=tuple(course['entry']);end=tuple(course['exit'])
 waypoints=[(start[0],start[2]),(x0+2,z0+2),(x1-2,z0+2),(end[0],end[2])]
 path=[start]
 for a,b in zip(waypoints,waypoints[1:]):
  path.extend((x,world.surface[x,z][0]+1,z) for x,z in list(line(a,b))[1:])
 for a,b in zip(path,path[1:]):
  dx,dz=b[0]-a[0],b[2]-a[2]
  for p in (a,b):
   for offset in (-1,0,1):
    q=p[0]-dz*offset,p[1],p[2]+dx*offset
    if not world.is_walkable(q):raise ValueError('Course bypass lane blocked: '+str(q))
  if not outdoor_step_allowed(world,a,b):raise ValueError('Course bypass needs a jump: '+course['name'])
 for a,b,c in zip(path,path[1:],path[2:]):
  if (b[0]-a[0],b[2]-a[2])!=(c[0]-b[0],c[2]-b[2]):
   if not all(world.is_walkable((b[0]+dx,b[1],b[2]+dz)) for dx in range(-2,3) for dz in range(-2,3)):
    raise ValueError('Course bypass corner is too tight: '+course['name'])
 return path


def build_jump_sections(world):
 existing=getattr(world,'jump_sections',None)
 if existing is not None:return existing
 from seamless_world import word,AIR_WORD
 spec=json.loads(CANON.read_text(encoding='utf8'))
 if len(spec['courses'])!=3:raise ValueError('Exactly3optional courses are authored; never grow this implicitly')
 void=spec['void_voxel_id'];all_pits=set();platforms=set();courses=[]
 original=dict(world.blocks);old_surfaces={};protected_routes=set(world.routes)
 for course in spec['courses']:
  x0,z0,x1,z1=course['bounds_xz'];pits=set();deck=set()
  for x in range(x0,x1+1):
   for z in range(z0,z1+1):
    if any(_inside((x,z),r) for r in course['platform_rectangles']+course['walking_bypass_rectangles']):deck.add((x,z))
    else:pits.add((x,z))
    if world.surface[x,z]!=(spec['floor_y'],world.surface[x,z][1]) or world.surface[x,z][1]==246:
     raise ValueError('Course requires its audited dry flat ground: '+str((course['name'],x,z)))
    if (x,z) in protected_routes or any((x,y,z) in world.blocks for y in range(96,256)):
     raise ValueError('Course collides with an existing route or explicit column: '+str((course['name'],x,z)))
  all_pits.update(pits);platforms.update(deck)
  courses.append((course,pits,deck))
 # Main walking centerlines,3parallel lanes, and their5x5bends cannot be carved.
 loop_checked=0
 for region,row in getattr(world,'outdoor_exploration',{}).get('regions',{}).items():
  for key in ('loop','shortcut'):
   path=row[key]
   for a,b in zip(path,path[1:]):
    dx,dz=b[0]-a[0],b[2]-a[2]
    for p in (a,b):
     if any((p[0]-dz*o,p[2]+dx*o) in all_pits for o in (-1,0,1)):
      raise ValueError('Optional pit intersects a primary walking lane: '+region)
    loop_checked+=1
   for a,b,c in zip(path,path[1:],path[2:]):
    if (b[0]-a[0],b[2]-a[2])!=(c[0]-b[0],c[2]-b[2]):
     if any((b[0]+dx,b[2]+dz) in all_pits for dx in range(-2,3) for dz in range(-2,3)):
      raise ValueError('Optional pit intersects a primary roomy bend: '+region)
 for course,pits,deck in courses:
  for x,z in pits:
   old_surfaces[x,z]=world.surface[x,z]
   for y in range(96,spec['floor_y']+1):world.blocks[x,y,z]=word(void) if y==spec['plane_y'] else AIR_WORD
   world.surface[x,z]=(spec['plane_y'],void)
  course=dict(course);course['pit_columns']=sorted(pits);course['platform_columns']=len(deck)
  course['walking_bypass']=_bypass(world,course,void)
  course['walking_bypass_tiles']=len(course['walking_bypass'])-1
  course['platform_sizes']=[[r[2]-r[0]+1,r[3]-r[1]+1] for r in course['platform_rectangles']]
  course['north_south_pit_margin_tiles']=3
  courses[courses.index(next(row for row in courses if row[0]['id']==course['id']))]=(course,pits,deck)
 if any(world.blocks.get(p)!=value for p,value in original.items()):raise ValueError('Optional course changed a preexisting explicit voxel')
 report={'author':spec['author'],'courses':[c for c,_,_ in courses],'void_voxel_id':void,'plane_y':spec['plane_y'],
  'pit_columns':len(all_pits),'platform_columns':len(platforms),'main_walking_steps_preserved':loop_checked,
  'preserved_existing_blocks':len(original),'existing_blocks_changed':0,'new_bosses':0,'new_encounters':0,'new_rewards':0,
  'recovery_y':spec['recovery_y'],'damage_percent':spec['damage_percent'],
  'native_live_verified':False,'scope':'Optional short courses; all story destinations and24outdoor pockets retain walking routes.'}
 world.jump_sections=report
 return report
