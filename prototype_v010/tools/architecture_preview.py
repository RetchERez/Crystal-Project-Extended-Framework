"""Private static diagnostics decoded from built native .dat, not AI art.

Atlas colors and exact box coordinates aid comparison. The native mesh
renderer, sprites, lighting and camera fade are deliberately not simulated.
"""
import argparse
from functools import lru_cache
import hashlib
import json
from pathlib import Path
from PIL import Image, ImageDraw, ImageFont
from voxel_world import WorldVoxelData


def render(world_path,metadata_path,assets,output):
    world=WorldVoxelData(world_path)
    metadata=json.loads(Path(metadata_path).read_text())
    materials=json.loads((assets/'stock-materials.json').read_text())
    atlas=Image.open(assets/'VoxelAtlas.png').convert('RGBA')
    output.mkdir(parents=True,exist_ok=True)
    font=ImageFont.truetype('C:/Windows/Fonts/segoeui.ttf',21)
    small=ImageFont.truetype('C:/Windows/Fonts/segoeui.ttf',16)
    @lru_cache(maxsize=8192)
    def layer(cx,cz,yy):
        try:return world.slice_values(cx,cz,yy)[1]
        except KeyError:return (0,)*4096
    def voxel(x,y,z):return layer(x//16,z//16,y//16)[((x%16)*16+y%16)*16+z%16]
    @lru_cache(maxsize=2048)
    def color(tile,variant,face):
        m=materials.get(str(tile))
        if not m:return (124,147,100) if tile==218 else (141,136,127)
        u=int(m['Tex'+face+'U'])+min(variant,m['MaxVariant']);v=int(m['Tex'+face+'V'])
        crop=atlas.crop((u*18+1,v*18+1,u*18+17,v*18+17))
        pixels=[p for p in crop.get_flattened_data() if p[3]>64]
        return tuple(round(sum(p[i] for p in pixels)/len(pixels)) for i in range(3)) if pixels else (155,174,181)
    def view(filename,title,bounds,yrange,scale,section=False):
        x0,z0,x1,z1=bounds;y0,y1=yrange
        image=Image.new('RGB',(1440,1040),(220,229,230));draw=ImageDraw.Draw(image)
        def project(x,y,z):
            return (720+(x-(x0+x1+1)/2-z+(z0+z1+1)/2)*scale,
                    540+(x-(x0+x1+1)/2+z-(z0+z1+1)/2)*scale/2-(y-y0)*scale)
        cubes=[]
        for x in range(x0,x1+1):
            for z in range(z0,z1+1):
                for y in range(y0,y1+1):
                    value=voxel(x,y,z);tile=value&255
                    if not tile:continue
                    if section and (y>=137 or ((x==x1-2 or z==z1-2) and y>=133)):continue
                    m=materials.get(str(tile),{})
                    ns=[voxel(x+dx,y+dy,z+dz)&255 for dx,dy,dz in ((1,0,0),(0,0,1),(0,1,0))]
                    if all(materials.get(str(t),{}).get('OccludesGeometry') for t in ns) and not section:continue
                    boxes=m.get('BoundingBoxes') or [dict(XNeg=0,YNeg=0,ZNeg=0,XPos=1,YPos=1,ZPos=1)]
                    if tile in (14,155,168,176):
                        side=bool(voxel(x-1,y,z)&255 or voxel(x+1,y,z)&255)
                        boxes=[dict(XNeg=0 if side else .47,YNeg=0,ZNeg=.47 if side else 0,XPos=1 if side else .53,YPos=1,ZPos=.53 if side else 1)]
                    for b in boxes:
                        points=[]
                        for xx,zz in ((b['XNeg'],b['ZNeg']),(b['XNeg'],b['ZPos']),(b['XPos'],b['ZNeg']),(b['XPos'],b['ZPos'])):
                            if m.get('HasFacing'):xx,zz=((xx,zz),(1-zz,xx),(1-xx,1-zz),(zz,1-xx))[(value>>12)&3]
                            points.append((xx,zz))
                        box=(x+min(t[0] for t in points),y+b['YNeg'],z+min(t[1] for t in points),x+max(t[0] for t in points),y+b['YPos'],z+max(t[1] for t in points))
                        cubes.append((sum(box[:3]),box,tile,(value>>14)&3))
        for _,(xa,ya,za,xb,yb,zb),tile,variant in sorted(cubes):
            top=color(tile,variant,'Top');side=color(tile,variant,'Side')
            faces=[([(xa,ya,zb),(xb,ya,zb),(xb,yb,zb),(xa,yb,zb)],tuple(int(c*.78) for c in side)),
                   ([(xb,ya,za),(xb,ya,zb),(xb,yb,zb),(xb,yb,za)],tuple(int(c*.9) for c in side)),
                   ([(xa,yb,za),(xb,yb,za),(xb,yb,zb),(xa,yb,zb)],top)]
            for vertices,c in faces:draw.polygon([project(*v) for v in vertices],fill=c)
        draw.rectangle((0,0,1440,93),fill=(29,43,52));draw.text((25,18),title,font=font,fill='white')
        draw.text((25,55),'Actual built native voxels + owned atlas colors | By RetchERezzed',font=small,fill=(200,216,224))
        draw.rectangle((0,948,1440,1040),fill=(29,43,52))
        draw.text((25,964),'Static diagnostic, not a gameplay screenshot. Native mesh detail, lighting and cutaway are unverified.',font=small,fill='white')
        draw.text((25,999),'World SHA256 '+hashlib.sha256(world.full).hexdigest(),font=small,fill=(185,203,215))
        image.save(output/filename)
    for region in ('Lantern Court','Glasswind','Astravale','Emberfall'):
        buildings=[b for b in metadata['buildings'] if b['region']==region]
        b=buildings[0];x0,z0,x1,z1=b['bounds']
        for section in (False,True):
            name=region.lower().replace(' ','_')+('_interior' if section else '_exterior')+'.png'
            view(name,region+' | '+b['name']+(' | diagnostic cutaway' if section else ' | exterior'),
                 (x0-2,z0-2,x1+2,z1+2),(131,146),25,section)
    view('caravanserai_coast.png','Buried Caravanserai | Existing cave coastline and retaining rock',
         (866,870,900,903),(117,134),15)
    view('mirelight_pier.png','Mirelight West Pier | Foreground shoreline / landing',
         (17,532,39,555),(117,137),20)


if __name__=='__main__':
    p=argparse.ArgumentParser(description=__doc__)
    for arg in ('world','metadata','assets','output'):p.add_argument(arg,type=Path)
    a=p.parse_args();render(a.world,a.metadata,a.assets,a.output)
