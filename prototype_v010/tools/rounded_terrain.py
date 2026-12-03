"""Campaign-only rounded natural top skins. By RetchERezzed.

256 local four-material junctions in four orientations share unused atlas cells.
The native helper samples four quarter faces only while constructing chunk meshes.
No world words, material registrations, collision fields, or map pixels are edited.
"""
from pathlib import Path
import hashlib, io, json, subprocess
from PIL import Image
from terrain_art import read_pack, write_pack, catalog

ROOT = Path(__file__).resolve().parents[2]
SOURCE = ROOT / 'prototype_v010/rounded_terrain'
GROUND_IDS = (1, 17, 20, 21)
GROUND_UV = ((0, 0), (0, 2), (3, 2), (5, 2))
EXTRA_SKINS = ((2,'sand'),(19,'snow'),(24,'rock'),(34,'ash'),(68,'pink grass'),(119,'lumber'),(122,'brick'),(28,'metal'))
ALIASES = {218: 17, **{r['id']: r['base'] for r in catalog() if r['family'] in ('trail', 'woodland')}}

def ground(tile):
    tile = ALIASES.get(tile, tile)
    return GROUND_IDS.index(tile) if tile in GROUND_IDS else -1

def pattern(a, b, c, d):
    return a + 4*b + 16*c + 64*d

def surface_variant(x,z):
    n=((x*73856093)&0xffffffff)^((z*19349663)&0xffffffff)
    n^=n>>16;n=(n*0x7feb352d)&0xffffffff;n^=n>>15;n=(n*0x846ca68b)&0xffffffff;n^=n>>16
    return n&3

def weights(code, x, y):
    """Four smooth tile-center fields, evaluated in a center-to-corner quarter.

    Smoothstep makes an isolated tile nearly circular, with continuous tangents
    at joins. Linear fields would leave a visibly diamond-shaped small patch.
    """
    x=x*x*(3-2*x);y=y*y*(3-2*y)
    result = [0.] * 4
    for i, w in enumerate(((1-x)*(1-y), x*(1-y), (1-x)*y, x*y)):
        result[(code >> (2*i)) & 3] += w
    return result

def source_palettes(textures):
    return [sorted({texture.getpixel((x,y))for y in range(texture.height)for x in range(texture.width)},key=lambda p:(p[0]*3+p[1]*6+p[2],p)) for texture in textures]

def quarter_color(code, x, y, textures, quadrant=3, palettes=None):
    scores = weights(code, (x+.5)/16, (y+.5)/16)
    order = sorted(range(4), key=lambda i: (scores[i], i), reverse=True)
    a, b = order[:2]
    sx=7-x if quadrant%2==0 else 8+x
    sy=7-y if quadrant//2==0 else 8+y
    color=textures[a].getpixel((sx,sy));gap=scores[a]-scores[b]
    if gap>=.6:return color
    palettes=palettes or source_palettes(textures)
    # Crisp original palette clusters. Shared source-pixel phase anchors detail
    # across quarter boundaries, instead of randomizing each packed atlas cell.
    seed=(sx*37+sy*19+((sx//3)^(sy//2))*11)%113
    grass=(1,2);earth=(0,3)
    if a in grass and b in earth and gap<.18 and seed%5!=0:
        # A broken one-pixel dark grass lip, never a white all-around outline.
        return palettes[2][0]
    if a in earth and b in grass and gap<.16 and seed%13 in (0,1):
        # Sparse blade tips project one pixel over the earth edge.
        return palettes[b][min(1,len(palettes[b])-1)]
    if a in earth and seed in (0,1):return palettes[a][-1]
    if a in earth and seed==2:return palettes[0][-1]
    return color

def full_variant(texture,palette,ground_index,variant):
    """Subtle source-palette pixel clusters; retain the exact native pixel border."""
    result=texture.copy();dark,mid,light=palette[0],palette[len(palette)//2],palette[-1]
    for cluster in range(2+variant%3):
        seed=(ground_index*83+variant*47+cluster*71+19)
        x,y=3+(seed*7)%10,3+(seed*13//7)%10
        if ground_index in (1,2):
            for dx,dy,color in ((-1,0,dark),(0,1,dark),(1,0,mid),(-1,-1,light)):
                result.putpixel((x+dx,y+dy),color)
        else:
            for dx,dy,color in ((0,0,light),(1,0,mid),(0,1,dark)):
                result.putpixel((x+dx,y+dy),color)
    if ground_index in (0,3) and variant in (1,3):
        # Small worn patches have uneven ends and never cross a tile border.
        for i in range(6):result.putpixel((5+i,7+(i+variant)//3),mid if i%3 else dark)
    return result

def extra_variant(texture,palette,kind,variant):
    result=texture.copy();dark,mid,light=palette[0],palette[len(palette)//2],palette[-1]
    x,y=(5,6) if variant==0 else (9,9)
    if kind=='pink grass':return full_variant(texture,palette,1,variant+1)
    motifs={
      'sand':[(0,0,light),(1,0,light),(2,1,mid),(3,1,mid),(1,1,dark)],
      'snow':[(0,0,light),(-1,-1,light),(1,1,light),(1,0,mid),(0,1,dark)],
      'rock':[(0,0,dark),(1,0,dark),(1,1,dark),(2,2,dark),(0,-1,light)],
      'ash':[(0,0,dark),(1,0,mid),(0,-1,light),(4,3,dark),(5,3,mid)],
      'lumber':[(0,0,dark),(1,-1,dark),(2,0,dark),(1,1,mid),(1,0,light)],
      'brick':[(0,0,light),(1,0,light),(1,1,dark),(3,3,mid)],
      'metal':[(0,0,light),(1,1,light),(2,2,mid),(2,3,dark)],
    }
    for dx,dy,color in motifs[kind]:result.putpixel((x+dx,y+dy),color)
    return result

def build_atlas(source, output, manifest=None):
    source, output = Path(source), Path(output)
    if source.resolve() == output.resolve(): raise ValueError('In-place atlas write prohibited')
    header, images = read_pack(source)
    atlas = Image.open(io.BytesIO(images['VoxelAtlas'])).convert('RGBA')
    if atlas.size != (432,432): raise ValueError('Expected native 24x24-cell atlas')
    before = atlas.copy()
    reserved = {(r['u'],r['v']) for r in catalog()} | {(u,v) for u in range(12) for v in (22,23)}
    textures = [before.crop((u*18+1,v*18+1,u*18+17,v*18+17)) for u,v in GROUND_UV]
    palettes=source_palettes(textures)
    # Dedupe the patterns that have the same visible winner. Keeping all four
    # source-texture phases avoids a mirrored checker pattern around boundaries.
    lookup=[];unique=[];by_bytes={}
    for quadrant in range(4):
        for code in range(256):
            pixels=bytes(channel for y in range(8) for x in range(8) for channel in quarter_color(code,x,y,textures,quadrant,palettes))
            if pixels not in by_bytes: by_bytes[pixels]=len(unique);unique.append(pixels)
            lookup.append(by_bytes[pixels])
    transition_count=(len(unique)+3)//4;count=transition_count+32
    cells = [(u,v) for v in range(24) for u in range(24)
             if (u,v) not in reserved and atlas.crop((u*18,v*18,u*18+18,v*18+18)).getextrema()[3][1] == 0][:count]
    if len(cells) != count: raise ValueError('Insufficient empty original atlas cells')
    transition_cells=cells[:transition_count];full_cells=cells[transition_count:]
    for index,pixels in enumerate(unique):
        u,v = cells[index//4]; q = index%4; qx,qy = q%2*8,q//2*8
        for y in range(8):
            for x in range(8): atlas.putpixel((u*18+1+qx+x,v*18+1+qy+y),tuple(pixels[(y*8+x)*4:(y*8+x+1)*4]))
    for g in range(4):
        for variant in range(4):
            u,v=full_cells[g*4+variant]
            atlas.paste(full_variant(textures[g],palettes[g],g,variant),(u*18+1,v*18+1))
    material_path=ROOT/'work/world_rebuild_20261118/research-assets/stock-materials.json'
    materials=json.loads(material_path.read_text())
    for extra,(tile,kind) in enumerate(EXTRA_SKINS):
        material=materials[str(tile)]
        if material['PrimitiveBuilder']!=1:raise ValueError('Extra skin must remain a native solid')
        u,v=int(material['TexTopU']),int(material['TexTopV'])
        texture=before.crop((u*18+1,v*18+1,u*18+17,v*18+17));palette=source_palettes([texture])[0]
        for variant in range(2):
            du,dv=full_cells[16+extra*2+variant]
            atlas.paste(extra_variant(texture,palette,kind,variant),(du*18+1,dv*18+1))
    for u,v in cells:
        for p in range(18):
            t=min(16,max(1,p))
            atlas.putpixel((u*18+p,v*18),atlas.getpixel((u*18+t,v*18+1)))
            atlas.putpixel((u*18+p,v*18+17),atlas.getpixel((u*18+t,v*18+16)))
            atlas.putpixel((u*18,v*18+p),atlas.getpixel((u*18+1,v*18+t)))
            atlas.putpixel((u*18+17,v*18+p),atlas.getpixel((u*18+16,v*18+t)))
    changed=[]
    for v in range(24):
        for u in range(24):
            box=(u*18,v*18,u*18+18,v*18+18)
            if before.crop(box).tobytes()!=atlas.crop(box).tobytes(): changed.append((u,v))
    assert set(changed)==set(cells)
    stream=io.BytesIO();atlas.save(stream,format='PNG');images['VoxelAtlas']=stream.getvalue()
    output.parent.mkdir(parents=True,exist_ok=True);write_pack(output,header,images)
    data=dict(schema=3,author='By RetchERezzed',source_sha256=hashlib.sha256(source.read_bytes()).hexdigest(),output_sha256=hashlib.sha256(output.read_bytes()).hexdigest(),cells=transition_cells,full_cells=full_cells,total_new_cells=len(cells),lookup=lookup,patterns=1024,unique_quarters=len(unique),full_tile_variants=32,extra_skin_ids=EXTRA_SKINS,material_schema_sha256=hashlib.sha256(material_path.read_bytes()).hexdigest(),style='crisp owner-source palette, broken dark grass lip, sparse grass tips, clumps, earth wear and context-specific biome/building pixel details',source_palette_only=True,original_nonempty_cells_preserved=True,ground_ids=GROUND_IDS,aliases=ALIASES,world_changes=0,collision_changes=0)
    if manifest: Path(manifest).write_text(json.dumps(data,indent=2))
    return data

def build_engine(input_engine, output_engine, atlas_manifest, expected_sha256):
    source,target=Path(input_engine).resolve(),Path(output_engine).resolve()
    if source==target or hashlib.sha256(source.read_bytes()).hexdigest()!=expected_sha256: raise ValueError('Unexpected input engine or in-place patch')
    target.parent.mkdir(parents=True,exist_ok=True)
    helper=target.parent/'HollowStar.RoundedTerrain.dll'
    subprocess.run(['dotnet','build',str(SOURCE/'RoundedPatcher.csproj'),'-c','Release','--nologo','-v','quiet'],check=True)
    patcher=SOURCE/'bin/Release/net6.0/RoundedPatcher.dll'
    reference=target.parent/'RoundedTerrain.compile-reference.exe'
    subprocess.run(['dotnet',str(patcher),'ref',str(source),str(reference)],check=True)
    fx=Path('C:/Windows/Microsoft.NET/Framework64/v4.0.30319');game=Path('C:/Program Files (x86)/Steam/steamapps/common/Crystal Project')
    args=['dotnet','C:/Program Files/dotnet/sdk/6.0.428/Roslyn/bincore/csc.dll','/noconfig','/nostdlib+','/target:library','/optimize+','/deterministic+','/out:'+str(helper)]
    args += ['/reference:'+str(fx/(x+'.dll')) for x in ('mscorlib','System','System.Core','System.Web.Extensions')]
    args += ['/reference:'+str(game/'FNA.dll'),'/reference:'+str(reference),str(SOURCE/'Runtime.cs')]
    subprocess.run(args,check=True)
    scope=target.parent/'rounded-scope.json'
    subprocess.run(['dotnet',str(patcher),str(source),str(target),str(helper),str(scope),expected_sha256],check=True)
    config=json.loads(Path(atlas_manifest).read_text())
    (target.parent/'HollowStar.RoundedTerrain.json').write_text(json.dumps(dict(schema=3,cells=config['cells'],full_cells=config['full_cells'],lookup=config['lookup']),separators=(',',':')))
    return json.loads(scope.read_text())
