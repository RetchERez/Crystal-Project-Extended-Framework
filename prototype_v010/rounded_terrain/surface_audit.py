"""Offline outdoor surface vertex overhead audit (not full native/GPU certification)."""
from pathlib import Path
import sys,pickle,json,hashlib
from collections import Counter
ROOT=Path(__file__).resolve().parents[2];sys.path.insert(0,str(ROOT/'prototype_v010/tools'))
import rounded_terrain as r
model=ROOT/'work/visual_map_polish_20261120/world.pkl'
w=pickle.loads(model.read_bytes());surface=w.surface
grounds={point:(h,r.ground(tile))for point,(h,tile)in surface.items()if r.ground(tile)>=0}
changed=Counter();tops=Counter();families=Counter()
for (x,z),(y,own)in grounds.items():
 chunk=(x//16,y//16,z//16);tops[chunk]+=1
 for dx,dz in ((-1,-1),(0,-1),(1,-1),(-1,0),(1,0),(-1,1),(0,1),(1,1)):
  other=grounds.get((x+dx,z+dz))
  if other and other[0]==y and other[1]!=own:
   changed[chunk]+=1;families[r.GROUND_IDS[own]]+=1;break
max_chunk,max_changed=max(changed.items(),key=lambda p:p[1])
report=dict(kind='outdoor model surface-only budget',model_sha256=hashlib.sha256(model.read_bytes()).hexdigest(),natural_surface_columns=len(grounds),boundary_surface_columns=sum(changed.values()),boundary_by_material=dict(families),affected_chunks=len(changed),max_boundary_tops_per_chunk=max_changed,max_additional_vertices_per_chunk=12*max_changed,max_additional_triangles_per_chunk=6*max_changed,worst_chunk=max_chunk,native_default_vertex_queue=49152,full_native_chunk_mesh_measured=False,limitation='Counts outdoor model surface boundaries. Native side faces, underground surfaces, props and runtime occlusion still require normal full-scene checks.')
(ROOT/'work/rounded_terrain_20261123/surface-audit.json').write_text(json.dumps(report,indent=2));print(json.dumps(report,indent=2))
