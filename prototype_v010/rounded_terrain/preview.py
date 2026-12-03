"""Offline top-surface contract preview, using the exact generated atlas quarters."""
from pathlib import Path
import sys,io,json,pickle
from PIL import Image,ImageDraw,ImageFont
ROOT=Path(__file__).resolve().parents[2]
sys.path.insert(0,str(ROOT/'prototype_v010/tools'))
import rounded_terrain as r
from terrain_art import read_pack

OUT=ROOT/'work/rounded_terrain_20261123'
manifest=json.loads((OUT/'atlas.json').read_text())
atlas=Image.open(io.BytesIO(read_pack(OUT/'Voxel.dat')[1]['VoxelAtlas'])).convert('RGBA')
source=Image.open(io.BytesIO(read_pack(ROOT/'work/terrain_slopes_20261122/Voxel.dat')[1]['VoxelAtlas'])).convert('RGBA')
mat=json.loads((ROOT/'work/world_rebuild_20261118/research-assets/stock-materials.json').read_text())

def render(surface,size,after,origin=(0,0)):
 image=Image.new('RGBA',(size*16,size*16),(30,32,35,255))
 for (x,z),(height,tile) in surface.items():
  if not(0<=x<size and 0<=z<size):continue
  own=r.ground(tile)
  uv=(mat.get(str(tile))or mat[str(r.GROUND_IDS[own] if own>=0 else 9)])
  u,v=int(uv['TexTopU']),int(uv['TexTopV'])
  # Original transition aliases are native-authored campaign cells.
  alias=next((a for a in r.catalog() if a['id']==tile),None)
  if alias:u,v=alias['u'],alias['v']
  image.paste(source.crop((u*18+1,v*18+1,u*18+17,v*18+17)),(x*16,z*16))
  if not after or own<0:continue
  def neighbor(dx,dz):
   other=surface.get((x+dx,z+dz))
   if other is None or other[0]!=height:return own
   g=r.ground(other[1]);return own if g<0 else g
  if all(neighbor(dx,dz)==own for dx,dz in ((-1,-1),(0,-1),(1,-1),(-1,0),(1,0),(-1,1),(0,1),(1,1))):
   u,v=manifest['full_cells'][own*4+r.surface_variant(x+origin[0],z+origin[1])]
   image.paste(atlas.crop((u*18+1,v*18+1,u*18+17,v*18+17)),(x*16,z*16));continue
  for qz in range(2):
   for qx in range(2):
    dx,dz=(-1 if qx==0 else 1),(-1 if qz==0 else 1)
    code=r.pattern(own,neighbor(dx,0),neighbor(0,dz),neighbor(dx,dz));slot=manifest['lookup'][(qz*2+qx)*256+code];u,v=manifest['cells'][slot//4];q=slot%4
    tx=u*18+1+(q%2)*8;ty=v*18+1+(q//2)*8
    patch=atlas.crop((tx,ty,tx+8,ty+8))
    if qx==0:patch=patch.transpose(Image.Transpose.FLIP_LEFT_RIGHT)
    if qz==0:patch=patch.transpose(Image.Transpose.FLIP_TOP_BOTTOM)
    image.paste(patch,(x*16+qx*8,z*16+qz*8))
 return image.convert('RGB')

size=20
surface={(x,z):(0,17) for x in range(size) for z in range(size)}
for x,z in ((3,3),(7,3),(8,3),(12,3),(13,3),(12,4),(13,4)):surface[x,z]=(0,1)
for x in range(2,9):surface[x,8]=(0,21)
for z in range(8,16):surface[8,z]=(0,21)
for x in range(12,18):
 for z in range(9,16):
  if (x,z)not in ((12,9),(17,15),(15,12)):surface[x,z]=(0,20)

world=pickle.load(open(ROOT/'work/visual_map_polish_20261120/world.pkl','rb'))
# Choose a real same-height path/woodland sample with numerous visible joins.
candidates=[]
for x in range(200,481,10):
 for z in range(200,481,10):
  score=0
  for xx in range(x,x+20):
   for zz in range(z,z+20):
    h,t=world.surface[xx,zz];h2,t2=world.surface[xx+1,zz]
    if h==h2 and r.ground(t)>=0 and r.ground(t2)>=0 and r.ground(t)!=r.ground(t2):score+=1
  candidates.append((score,x,z))
_,ox,oz=max(candidates)
real={(x-ox,z-oz):world.surface[x,z] for x in range(ox-1,ox+size+1) for z in range(oz-1,oz+size+1)}
canvas=Image.new('RGB',(1344,1490),(22,27,31));draw=ImageDraw.Draw(canvas)
font=ImageFont.truetype('C:/Windows/Fonts/segoeui.ttf',24);small=ImageFont.truetype('C:/Windows/Fonts/segoeui.ttf',17)
for row,(name,s) in enumerate((('Corner contract: isolated patches, connected paths, inner corners',surface),(f'Actual authored surface crop: x={ox}..{ox+19}, z={oz}..{oz+19}',real))):
 y=20+row*716;draw.text((20,y),name,font=font,fill='white')
 for col,after in enumerate((False,True)):
  xx=20+col*672;draw.text((xx,y+40),'ROUNDED' if after else 'CURRENT',font=small,fill=(180,213,188) if after else (204,205,208))
  canvas.paste(render(s,size,after,(ox,oz) if row else (0,0)).resize((640,640),Image.Resampling.NEAREST),(xx,y+68))
draw.text((20,1462),'Offline atlas contract preview; no scene props, lighting, camera, geometry or gameplay altered.',font=small,fill=(183,189,195))
canvas.save(OUT/'before-after.png')
tiles=Image.new('RGB',(920,1950),(22,27,31));td=ImageDraw.Draw(tiles)
td.text((20,16),'RPG ground palette - 32 authored full tiles',font=font,fill='white')
td.text((20,52),'Matching crisp edge quarters use the same owner-source colors.',font=small,fill=(183,189,195))
for col,label in enumerate(('Native','Clumps / 1','Clumps / 2','Clumps / 3','Wear / 4')):td.text((245+col*130,88),label,font=small,fill='white')
for g,label in enumerate(('Dirt','Meadow grass','Woodland grass','Worn earth path')+tuple(kind.capitalize() for _,kind in r.EXTRA_SKINS)):
 y=125+g*150;td.text((20,y+42),label,font=font,fill='white')
 if g<4:u,v=r.GROUND_UV[g]
 else:
  material=mat[str(r.EXTRA_SKINS[g-4][0])];u,v=int(material['TexTopU']),int(material['TexTopV'])
 tiles.paste(source.crop((u*18+1,v*18+1,u*18+17,v*18+17)).resize((112,112),Image.Resampling.NEAREST),(245,y))
 for variant in range(4 if g<4 else 2):
  slot=g*4+variant if g<4 else 16+(g-4)*2+variant
  u,v=manifest['full_cells'][slot];tiles.paste(atlas.crop((u*18+1,v*18+1,u*18+17,v*18+17)).resize((112,112),Image.Resampling.NEAREST),(375+variant*130,y))
tiles.save(OUT/'tile-catalog.png')
(OUT/'preview.json').write_text(json.dumps(dict(kind='offline exact-atlas top-surface preview',actual_surface_crop=[ox,oz,20,20],world_model=str(ROOT/'work/visual_map_polish_20261120/world.pkl'),gpu_capture=False),indent=2))
print(OUT/'before-after.png')
