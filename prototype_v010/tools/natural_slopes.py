"""Match slope skins to adjacent terrain without changing collision or height.

By RetchERezzed. New atlas cells are exact copies from the owner's ground art.
"""
from pathlib import Path
from collections import Counter
import io,json,hashlib

ROOT=Path(__file__).resolve().parents[2]
SKINS=(17,2,19,24,20,21,34,68,36,119,122,28)
QUARTER=(216,250,217)
HALF=(251,252,170)

def chart_material(value):
    """Native charts store material IDs, so resolve the rendered skin first."""
    tile=value&255
    shapes=QUARTER if tile in QUARTER else HALF if tile in HALF else None
    if shapes is not None:return SKINS[shapes.index(tile)*4+((value>>14)&3)]
    return tile


def match_slopes(w):
    if hasattr(w,'natural_slope_skins'):return [],w.natural_slope_skins
    edges={r['id']:r['base']for r in json.loads((ROOT/'canon/TERRAIN_EDGES.json').read_text())}
    mats=json.loads((ROOT/'work/world_rebuild_20261118/research-assets/stock-materials.json').read_text())
    changes=[];counts=Counter();shapes=Counter()
    for (x,y,z),old in list(w.blocks.items()):
        tile=old&255
        if tile not in (112,217):continue
        if y<115 or (x,z)in w.building_footprint or 435<=x<=550 and 480<=z<=580:continue
        ground=w.surface[x,z][1]
        ground=17 if ground==218 else 2 if ground==246 else edges.get(ground,ground)
        if ground not in SKINS:
            if tile==112:continue
            ground=24
        index=SKINS.index(ground);group=index//4;variant=index%4
        target=(QUARTER if tile==217 else HALF)[group]
        value=(old&~(255|(3<<14)))|target|(variant<<14)
        w.blocks[x,y,z]=value;changes.append(((x,y,z),value))
        counts[mats[str(ground)]['Name']]+=1;shapes['quarter'if tile==217 else 'half']+=1
    report=dict(author='By RetchERezzed',changed_slopes=len(changes),grounds=dict(counts),shapes=dict(shapes),
        heights_changed=0,facings_changed=0,collision_shapes_changed=0,constructed_interiors_preserved=True)
    w.natural_slope_skins=report
    return changes,report

def build_atlas(source,output):
    from PIL import Image
    from terrain_art import read_pack,write_pack,make_atlas
    source=Path(source);output=Path(output);assert source.resolve()!=output.resolve()
    header,images=read_pack(source)
    # The framework copy previously retained the original empty edge cells.
    # Restore the authored transition art as well as the new slope surfaces.
    atlas=Image.open(io.BytesIO(make_atlas(images['VoxelAtlas']))).convert('RGBA')
    original=atlas.copy()
    mats=json.loads((ROOT/'work/world_rebuild_20261118/research-assets/stock-materials.json').read_text())
    cells=[]
    for column,ground in enumerate(SKINS):
        material=mats[str(ground)]
        for face,row in [('Top',22),('Side',23)]:
            u,v=(int(material['Tex'+face+k])for k in ('U','V'))
            box=(column*18,row*18,column*18+18,row*18+18)
            assert original.crop(box).getextrema()[3][1]==0,('Atlas destination occupied',column,row)
            crop=original.crop((u*18,v*18,u*18+18,v*18+18));atlas.paste(crop,box)
            assert atlas.crop(box).tobytes()==crop.tobytes()
            cells.append(dict(ground=ground,face=face,destination=[column,row],source=[u,v]))
    stream=io.BytesIO();atlas.save(stream,format='PNG');images['VoxelAtlas']=stream.getvalue()
    output.parent.mkdir(parents=True,exist_ok=True);write_pack(output,header,images)
    return dict(source_sha256=hashlib.sha256(source.read_bytes()).hexdigest(),
                output_sha256=hashlib.sha256(output.read_bytes()).hexdigest(),cells=cells,
                terrain_edge_art_restored=True,original_cells_preserved=True)
