"""Large connected RPG sections over preserved native coordinates. By RetchERezzed."""
from __future__ import annotations
import json,math
from pathlib import Path
CANON=Path(__file__).resolve().parents[2]/'canon'/'ZONE_SECTIONS.json'
EPSILON=1e-6

def in_rectangle(point,rect):
 x,z=math.floor(point[0]),math.floor(point[2]);a,b,c,d=rect
 return a<=x<=c and b<=z<=d

def in_convex_hull(point,vertices):
 x,z=point[0],point[2];positive=False;negative=False
 for a,b in zip(vertices,vertices[1:]+vertices[:1]):
  cross=(b[0]-a[0])*(z-a[1])-(b[1]-a[1])*(x-a[0])
  positive|=cross>EPSILON;negative|=cross < -EPSILON
  if positive and negative:return False
 return len(vertices)>=3

def zone_from_spec(spec,point):
 for row in spec['height_overrides']:
  if row['min_foot_y']<=point[1]<=row['max_foot_y'] and in_rectangle(point,row['bounds_xz']):return row['zone_id']
 for zone in spec['zones']:
  if any(in_rectangle(point,r) for r in zone['rectangles_xz']) or any(in_convex_hull(point,p) for p in zone['convex_hulls_xz']):return zone['id']
 return -1

def zone_at(world,point):
 spec=getattr(world,'world_zones',None)
 if spec is None:spec=json.loads(CANON.read_text(encoding='utf8'))
 return zone_from_spec(spec,point)

def build_world_zones(world):
 previous=getattr(world,'world_zones',None)
 if previous is not None:return previous
 spec=json.loads(CANON.read_text(encoding='utf8'))
 if spec['version']!=1 or {z['id'] for z in spec['zones']}!=set(range(15)):raise ValueError('Exactly15stable sections are required')
 links=spec['links'];bykey={link['npc_key']:link for link in links}
 if len(links)!=56 or len(bykey)!=56:raise ValueError('Exactly28pairedroadlinks are authored')
 for link in links:
  reverse=bykey[link['reverse_npc_key']]
  if (reverse['from_zone_id'],reverse['to_zone_id'])!=(link['to_zone_id'],link['from_zone_id']):raise ValueError('Roadreturndoesnotmatchitsoutboundlink')
  if link['facing'] not in (0,2,3,5):raise ValueError('RoadarrivalrequiresactualnativehorizontalCommon.Dir')
  for key,owner in [('source','from_zone_id'),('arrival','to_zone_id')]:
   x,y,z=link[key]
   if zone_from_spec(spec,(x+.5,y,z+.5))!=link[owner]:raise ValueError('Roadpadsectionownershipmismatch:'+link['id']+key)
  x,y,z=link['arrival']
  for u in range(-3,4):
   for v in range(-3,4):
    if world.surface[x+u,z+v][0]!=132 or world.surface[x+u,z+v][1] in (246,249) or not world.is_walkable((x+u,133,z+v)) or world.voxel(x+u,135,z+v)&255:raise ValueError('Roadarrivalrequiresdry7x7floorand3highclearance:'+link['id'])
  box=reverse['trigger_bounds'];dx=max(box['XNeg']-(x+.5),0,(x+.5)-box['XPos']);dz=max(box['ZNeg']-(z+.5),0,(z+.5)-box['ZPos'])
  if max(dx,dz)<5:raise ValueError('Roadarrivaloverlapsreverseproximity:'+link['id'])
 main_paths=world.independent_region_paths()
 main_points={tuple(p) for row in main_paths.values() for key in ('main','secondary') for p in row[key]}
 world._zone_main_columns={(p[0]+u,p[2]+v) for p in main_points for u in range(-2,3) for v in range(-2,3)}
 main_words={p:tuple(world.voxel(p[0],p[1]+dy,p[2]) for dy in (-1,0,1)) for p in main_points}
 original_blocks=dict(world.blocks);original_ramps={p:world.voxel(*p) for p in world.ramps};original_surface=dict(world.surface);original_trees=json.dumps(world.trees,sort_keys=True)
 image=_ownership_image(spec)
 roads,retired,paint,protected=_curved_outer_roads(world,spec,image)
 towns=_town_identity(world,spec,image,protected)
 details,newcells,plazas=_natural_boundaries(world,spec,image,protected,roads,retired)
 preservation=dict(main_witness_words_changed=sum(tuple(world.voxel(p[0],p[1]+dy,p[2]) for dy in (-1,0,1))!=v for p,v in main_words.items()),existing_voxel_words_changed=sum(world.blocks.get(p)!=v for p,v in original_blocks.items()),existing_ramp_words_changed=sum(world.voxel(*p)!=v for p,v in original_ramps.items()),existing_tree_records_changed=int(json.dumps(world.trees,sort_keys=True)!=original_trees),surface_height_changes=sum(world.surface[p][0]!=v[0] for p,v in original_surface.items()))
 if any(preservation.values()):raise ValueError('Sectionauthoringchangedprotectedgeometry:'+str(preservation))
 land=[h for p,(h,t) in world.surface.items() if t!=246 and p not in world.building_footprint];ratio=sum(h!=132 for h in land)/len(land)
 if ratio>.25:raise ValueError('Sectionselevationexceeds25percent')
 graph={i:set() for i in range(15)}
 for link in links:graph[link['from_zone_id']].add(link['to_zone_id'])
 seen={0};todo=[0]
 while todo:
  for nxt in graph[todo.pop()]-seen:seen.add(nxt);todo.append(nxt)
 if len(seen)!=15:raise ValueError('Sectionroadgraphisdisconnected')
 crossings={}
 for region,data in world.outdoor_exploration['regions'].items():
  for kind in ('loop','shortcut'):
   path=data[kind];rows=[]
   for index,(a,b) in enumerate(zip(path,path[1:]),1):
    za=zone_from_spec(spec,(a[0]+.5,a[1],a[2]+.5));zb=zone_from_spec(spec,(b[0]+.5,b[1],b[2]+.5))
    if za!=zb:rows.append(dict(index=index,from_zone_id=za,to_zone_id=zb,near=a,far=b))
   crossings[region+':'+kind]=rows
 report={**spec,'optional_route_section_crossings':crossings,'exploration_route_budget':world.natural_hops['route_budget'],'outer_roads':roads,'retired_outer_paving':sorted(retired),'new_road_paint_columns':sorted(paint),'boundary_landmarks':details,'new_boundary_voxels':newcells,'regional_entry_clearings':plazas,'town_finishes':towns,'preservation':preservation,'outdoor_elevation_ratio':ratio,'road_graph_reachable_sections':sorted(seen),'native_live_verified':False,'limits':'Same-worldlogicalsectionswithactualterrain-awareorganictravelroadsandlowapproachlandmarks.Adjacentsceneryremainsvisible.Nativeeventsandair/water-preservingoverlayareverifiedseparately.'}
 world.world_zones=report
 return report


def _ownership_image(spec):
 from PIL import Image,ImageDraw
 image=Image.new('L',(1024,1024),255);draw=ImageDraw.Draw(image)
 for zone in reversed(spec['zones']):
  for rect in zone['rectangles_xz']:draw.rectangle(tuple(rect),fill=zone['id'])
  for polygon in zone['convex_hulls_xz']:draw.polygon([(x-.5,z-.5) for x,z in polygon],fill=zone['id'])
 for override in reversed(spec['height_overrides']):
  if override['min_foot_y']<=133<=override['max_foot_y']:draw.rectangle(tuple(override['bounds_xz']),fill=override['zone_id'])
 # Correct only raster edge pixels with the authoritative raw-world rule.
 # This keeps source/native inclusive hulls identical without evaluating all
 # fifteen polygons at every interior pixel during routing.
 from PIL import ImageFilter
 low=image.filter(ImageFilter.MinFilter(3)).tobytes();high=image.filter(ImageFilter.MaxFilter(3)).tobytes();pixels=image.load()
 for index,(a,b) in enumerate(zip(low,high)):
  if a!=b:
   x,z=index%1024,index//1024;pixels[x,z]=zone_from_spec(spec,(x+.5,133,z+.5))
 return image


def _surface_protection(world):
 from outdoor_exploration import _points
 protected=set(world.building_footprint)|set(world.bridge_cells)|set(getattr(world,'_zone_main_columns',set()))
 def reserve(x,z,r):protected.update((x+dx,z+dz) for dx in range(-r,r+1) for dz in range(-r,r+1))
 for x,y,z in world.ramps:reserve(x,z,2)
 for key in ('poi','quest_points','site_points','harbors','castle','fall_cave'):
  for x,y,z in _points(getattr(world,key,{})):reserve(x,z,7)
 for place in world.outdoor_exploration['discoveries']:
  for key in ('point','reward_point'):x,y,z=place[key];reserve(x,z,5)
 packages=[*world.jump_sections['courses'],*world.landscape_landmarks['features'],*world.world_secrets['secrets'],*world.natural_hops['hops']]
 for item in packages:
  a,b,c,d=item['bounds_xz'];protected.update((x,z) for x in range(a-5,c+6) for z in range(b-5,d+6))
 for a,b,c,d in ((976,410,1023,450),(0,570,90,620)):
  protected.update((x,z) for x in range(a-8,c+9) for z in range(b-8,d+9))
 return protected


def _curved_outer_roads(world,spec,image):
 """Replace long exposed grid paint with broad terrain-aware walking roads."""
 from outdoor_exploration import _OutdoorBuilder,outdoor_step_allowed
 from seamless_world import STYLES
 owners=image.load();protected=_surface_protection(world);retired=[]
 for p in list(world.routes):
  x,z=p;h,t=world.surface[p]
  if owners[x,z] not in (10,11,12,13) or p in protected or t not in (21,122) or (x,h,z) in world.blocks:continue
  world.surface[p]=(h,STYLES[world.region_at(x,z)][0]);world.routes.discard(p);retired.append(p)
 router=object.__new__(_OutdoorBuilder);router.w=world;router.graph();whole=router.ground;roads=[];paint=set()
 # Actor/secret/ramp protection controls painting; it does not turn an old
 # physically open field into an artificial impassable routing wall.
 blocked=set()
 for item in [*world.jump_sections['courses'],*world.landscape_landmarks['features'],*world.world_secrets['secrets'],*world.natural_hops['hops']]:
  a,b,c,d=item['bounds_xz'];blocked.update((x,z) for x in range(a-4,c+5) for z in range(b-4,d+5))
 for a,b,c,d in ((976,410,1023,450),(0,570,90,620)):blocked.update((x,z) for x in range(a-8,c+9) for z in range(b-8,d+9))
 def wide(a,b):
  dx,dz=b[0]-a[0],b[2]-a[2]
  for side in range(-1,2):
   aa=router.ground.get((a[0]-dz*side,a[2]+dx*side));bb=router.ground.get((b[0]-dz*side,b[2]+dx*side))
   if aa is None or bb is None or abs(aa[1]-a[1])>1 or abs(bb[1]-b[1])>1 or not outdoor_step_allowed(world,aa,bb):return False
   if aa[1]!=bb[1]:
    lower=aa if aa[1]<bb[1] else bb
    if world.voxel(*lower)&255 not in (112,216,217):return False
  return True
 router.wide_step=wide
 for owner in (10,11,12,13):
  router.ground={p:q for p,q in whole.items() if owners[p[0],p[1]]==owner and p not in blocked}
  router.clearance_cache={};router.view_cache={}
  nodes=sorted({tuple(link[k]) for link in spec['links'] for k,zonekey in [('source','from_zone_id'),('arrival','to_zone_id')] if link[zonekey]==owner})
  if not nodes:continue
  connected={nodes[0]};remaining=set(nodes[1:]);edges=[]
  while remaining:
   _,a,b=min((abs(a[0]-b[0])+abs(a[2]-b[2]),a,b) for a in connected for b in remaining)
   edges.append((a,b));remaining.remove(b);connected.add(b)
  # A broad return loop through each wilderness, rather than only a tree of
  # corridors. The extra edge is an ordinary travel connection, not a course.
  if len(nodes)>2:
   choices=[(abs(a[0]-b[0])+abs(a[2]-b[2]),a,b) for i,a in enumerate(nodes) for b in nodes[i+1:] if (a,b) not in edges and (b,a) not in edges]
   if choices:_,a,b=max(choices);edges.append((a,b))
  for number,(start,end) in enumerate(edges):
   length=abs(end[0]-start[0])+abs(end[2]-start[2]);control=[]
   if length>=64:
    dx,dz=end[0]-start[0],end[2]-start[2];norm=max(1,math.hypot(dx,dz));side=1 if (number+owner)%2 else -1
    for fraction,offset in ((.30,14),(.65,-10)):
     x=round(start[0]+dx*fraction-dz/norm*offset*side);z=round(start[2]+dz*fraction+dx/norm*offset*side)
     found=None
     for _,u,v in sorted((u*u+v*v,u,v) for u in range(-24,25,2) for v in range(-24,25,2)):
      q=router.ground.get((x+u,z+v))
      if q is not None and router.wide_square(q) and router.clear_view(q):found=q;break
     if found is not None:control.append(found)
   points=[]
   try:
    for a,b in zip([start,*control],[*control,end]):
     segment=router.path(a,b,limit=160000);points.extend(segment if not points else segment[1:])
   except ValueError:
    control=[];points=router.path(start,end,limit=240000)
   if any(zone_from_spec(spec,(x+.5,y,z+.5))!=owner for x,y,z in points):raise ValueError('Road raster/exact native section ownership disagree')
   roads.append(dict(zone_id=owner,from_point=start,to_point=end,points=points,width=3,paint_width=5,control_points=control))
   for x,y,z in points:
    world.routes.add((x,z))
    for u in range(-2,3):
     for v in range(-2,3):
      p=x+u,z+v
      if p in protected or p not in router.ground or owners[p[0],p[1]]!=owner:continue
      h,t=world.surface[p]
      if t in (246,249) or (p[0],h,p[1]) in world.blocks:continue
      world.surface[p]=(h,21);paint.add(p)
 return roads,retired,paint,protected


def _natural_boundaries(world,spec,image,protected,roads,retired):
 """Sparse supported outcrops and regional entry clearings, never sealed walls."""
 from seamless_world import word,STYLES
 from outdoor_exploration import _VIEW_RAY
 owners=image.load();forbidden=set(protected)|{(x,z) for x,y,z in world.blocks}
 from outdoor_exploration import _points
 for key in ('poi','gaia_design','fall_cave','world_secrets','landscape_landmarks','jump_sections','natural_hops'):
  for x,y,z in _points(getattr(world,key,{})):
   for _,dz in _VIEW_RAY:
    for side in (0,1):forbidden.add((x+side,z+dz))
 # Conservatively protect complete foreground columns for every old/new road
 # and every broad arrival, so a flagged boulder cannot fake cutaway proof.
 for x,z in world.routes|set(retired):
  for u in range(-2,3):
   for v in range(-2,3):forbidden.add((x+u,z+v))
  for _,dz in _VIEW_RAY:
   for side in (0,1):forbidden.add((x+side,z+dz))
 for link in spec['links']:
  for key in ('source','arrival'):
   x,y,z=link[key]
   for u in range(-7,8):
    for v in range(-7,8):forbidden.add((x+u,z+v))
 groups=[];new=[];plazas=[]
 # Material silhouettes differ by regional approach. Keep every prop at
 # least8tiles from the7wide walking mouth, with an open central clearing.
 for index,link in enumerate(spec['links']):
  zi=link['from_zone_id']
  if not 2<=zi<=9:continue
  x,y,z=link['source'];region=spec['zones'][0]['name']
  region=next(a['name'] for a in spec['zones'] if a['id']==zi)
  plazas.append(dict(zone_id=zi,source=link['source'],style=region+' native ground and local stone',radius=7))
  tile=126 if zi==6 else 34 if zi==7 else 122 if zi in (5,9) else 24
  for distance in (10,14,18):
   cx,cz=x+((-1 if index%2 else 1)*distance),z-8
   footprint={(cx+u,cz+v) for u in range(-2,3) for v in range(-2,3) if u*u+v*v<=5}
   if any(p in forbidden or p not in world.surface or world.surface[p][0]!=132 or world.surface[p][1] in (246,249) or owners[p[0],p[1]]!=zi for p in footprint):continue
   cells=[]
   for xx,zz in sorted(footprint):
    height=max(1,3-max(abs(xx-cx),abs(zz-cz)))
    for yy in range(133,133+height):
     p=xx,yy,zz
     if p in world.blocks:raise ValueError('Boundary outcrop would overwrite an old voxel')
     world.blocks[p]=word(tile);cells.append(p);new.append(p)
   forbidden.update((xx+u,zz+v) for xx,zz in footprint for u in range(-3,4) for v in range(-3,4))
   groups.append(dict(zone_id=zi,region=region,material_id=tile,cells=cells,role='Low native stone outcrop at a generous regional approach'))
   break
 # Broadly spaced low ridgeline fragments make outer seams visible without
 # enclosing the world in continuous walls. All old/new foreground columns
 # and the reserved swim/glide coasts are excluded by the same guard above.
 for zi in (10,11,12,13):
  polygon=next(z for z in spec['zones'] if z['id']==zi)['convex_hulls_xz'][0];placed=0
  for a,b in zip(polygon,polygon[1:]+polygon[:1]):
   dx,dz=b[0]-a[0],b[1]-a[1];length=math.hypot(dx,dz)
   if length<40:continue
   tx,tz=dx/length,dz/length;nx,nz=-tz,tx
   for along in range(24,int(length)-16,40):
    cx=round(a[0]+tx*along+nx*8);cz=round(a[1]+tz*along+nz*8)
    footprint={(round(cx+tx*t+nx*v),round(cz+tz*t+nz*v)) for t in range(-4,5) for v in (-1,0,1)}
    if any(p in forbidden or p not in world.surface or not(2<=p[0]<1022 and 2<=p[1]<1022) or world.surface[p][0]!=132 or world.surface[p][1] in (246,249) or owners[p[0],p[1]]!=zi for p in footprint):continue
    region=world.region_at(cx,cz);tile=34 if region=='Emberfall' else 126 if region=='Sunchasm' else 28 if region=='Astravale' else 24 if region=='Glasswind' else 122
    cells=[]
    for x,z in sorted(footprint):
     distance=abs((x-cx)*tx+(z-cz)*tz);height=max(1,3-int(distance/2))
     for y in range(133,133+height):world.blocks[x,y,z]=word(tile);cells.append((x,y,z));new.append((x,y,z))
    forbidden.update((x+u,z+v) for x,z in footprint for u in range(-4,5) for v in range(-4,5))
    groups.append(dict(zone_id=zi,region=region,material_id=tile,cells=cells,role='Spaced native ridgeline fragment; open off-trail margins remain'))
    placed+=1
    if placed>=2:break
   if placed>=2:break
 return groups,new,plazas


def _town_identity(world,spec,image,protected):
 """Flush regional court patterns; fixed people, doors and houses stay put."""
 from seamless_world import STYLES
 owners=image.load();records=[]
 for index,(name,poi) in enumerate(world.poi.items()):
  cx,_,cz=poi['town'];zi=index+2;changes=[];palette=STYLES[name][1]
  for dx in range(-15,16):
   for dz in range(-13,14):
    distance=(dx/(13 if index%2 else 15))**2+(dz/(11 if index%2 else 13))**2
    # Broken perimeter bands keep broad radial approaches and the actual
    # central7x7crystal square open; this is not a ring-shaped walking maze.
    if not .40<=distance<=1 or abs(dx)<3 or abs(dz)<3:continue
    p=cx+dx,cz+dz
    if p in protected or owners[p[0],p[1]]!=zi:continue
    h,t=world.surface[p]
    if t in (246,249) or (p[0],h,p[1]) in world.blocks or not world.is_walkable((p[0],h+1,p[1])):continue
    if t!=palette:world.surface[p]=(h,palette);changes.append(p)
  records.append(dict(region=name,zone_id=zi,center=poi['town'],native_material=palette,painted_columns=changes,role='Regional court perimeter; wide open centre and unchanged actor approaches'))
 return records
