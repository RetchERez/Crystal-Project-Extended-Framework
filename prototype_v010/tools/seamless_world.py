#!/usr/bin/env python3
"""Deterministic, single-layer-of-the-world native Hollow Star geography.

By RetchERezzed. No stock terrain is copied. Indoor flags and furniture follow
verified native voxel Params. Geometry validation is not native gameplay proof.
"""
from __future__ import annotations

import hashlib
import io
import itertools
import json
import math
import struct
import zipfile
from collections import deque
from pathlib import Path

from fall_cave import build_fall_cave, cave_biome, export_fall_cave, fall_cave_chart
from world_hall_patch import AIR_WORD, EXPECTED_BASE_SHA256, fixed_entry, write_world

SIZE = 1024
FLOOR = 132
CANON = Path(__file__).resolve().parents[2] / 'canon'
CENTERS = {name: (round(x * 4 / 3), round(z * 4 / 3)) for name, x, z in (
    ('Thornwake',225,238), ('Glasswind',420,150), ('Astravale',605,235),
    ('Bellsunder',610,440), ('Sunchasm',590,615), ('Emberfall',375,610),
    ('Gloamfen',180,585), ('Duskwater',130,405))}
LANTERN = (400, 580)
GAIA = (487, 527)
CASTLE = (527, 413)
# floor, secondary natural floor, house, roof stair, plant, regional biome.
STYLES = {
    'Thornwake': (17,20,102,110,50,175), 'Glasswind': (19,24,104,112,37,176),
    'Astravale': (68,28,108,116,182,177), 'Bellsunder': (218,21,104,112,56,178),
    'Sunchasm': (2,21,104,112,37,179), 'Emberfall': (34,36,104,112,37,180),
    'Gloamfen': (20,21,130,110,82,181), 'Duskwater': (20,2,102,110,56,182),
}
TOWN_BIOMES = dict(zip(CENTERS, (172,173,167,168,171,170,174,169)))
DUNGEON_FLOORS = dict(zip(CENTERS, (29,24,28,143,126,34,119,122)))
DUNGEON_BIOMES = dict(zip(CENTERS, (157,154,150,151,156,153,155,152)))
INNER_BIOMES = dict(zip(CENTERS, (166,163,159,160,165,162,164,161)))
# Native house/step variants share atlas columns. Keep each settlement's
# masonry and shingles in the same family, with local window traditions.
ARCHITECTURE_PALETTES = {
    'Thornwake': (1,1,155), 'Glasswind': (2,2,14),
    'Astravale': (1,1,176), 'Bellsunder': (3,3,14),
    'Sunchasm': (1,1,14), 'Emberfall': (0,0,14),
    'Gloamfen': (1,1,155), 'Duskwater': (0,0,155),
    'Lantern Court': (1,1,155), "Gaia's Spear": (1,1,155),
}
GATES = {name: (round(x*4/3), round(z*4/3)) for name,x,z in (
    ('Thornwake',160,150), ('Glasswind',450,85), ('Astravale',680,150),
    ('Bellsunder',690,470), ('Sunchasm',655,680), ('Emberfall',365,700),
    ('Gloamfen',110,650), ('Duskwater',65,400))}


def word(tile, facing=0, indoor=False, variant=0):
    return AIR_WORD | tile | (0x300 if indoor else 0) | (facing << 12) | (variant << 14)


def line(a, b):
    """Cardinal continuous polyline, including both endpoints."""
    x,z = a
    yield x,z
    while (x,z) != b:
        if x != b[0]:
            x += 1 if b[0] > x else -1
        else:
            z += 1 if b[1] > z else -1
        yield x,z


class SeamlessWorld:
    size = SIZE

    def __init__(self):
        self.surface = {}
        self.blocks = {}
        self.regions = bytearray(SIZE * SIZE)
        self.buildings = []
        self.building_footprint = set()
        self.routes = set()
        self.bridge_cells = set()
        self.bridge_water = {}
        self.ramps = set()
        self.underground_walk = set()
        self.poi = {}
        self.anchors = {}
        self.quest_points = {}
        self.landmarks = []
        self.shore = set()
        self.trees = []
        self.harbors = []
        self.extra_sites = []
        self.local_map_ids = {name: STYLES[name][5] for name in CENTERS}
        self.local_map_ids.update(starting_town=183, headquarters=158, heart_below=184)
        self.start = (*LANTERN[:1], FLOOR+1, LANTERN[1])
        self._terrain()
        self._hydrology()
        self._roads()
        self._settlements()
        self._dungeons()
        self._landmarks()
        self._harbors()
        self._extra_sites()
        self._authored_relief()
        self._natural_steps()
        build_fall_cave(self)
        self._flora()
        self._gaia_sanctuary()
        self._architectural_polish()
        self._visibility_polish()
        self._repair_cinder_pier_approach()
        self.owl_roosts=[self.poi[n]['field2'] for n in ('Glasswind','Astravale')]
        self.site_points = {'Lantern Court':self.start, "Gaia's Spear":(GAIA[0],FLOOR+1,GAIA[1])}
        for realm in json.loads((CANON/'WORLD_PREVIEW.json').read_text(encoding='utf-8'))['realms']:
            for label,key in zip(realm['destinations'],('town','field1','dungeon_gate','field2','field3')):
                self.site_points[label]=self.poi[realm['name']][key]
        origins=json.loads((CANON/'HERO_ORIGIN_STARTS.json').read_text(encoding='utf-8'))
        counts={name:0 for name in CENTERS}
        for origin in origins:
            realm=origin['realm']; index=counts[realm]; counts[realm]+=1
            self.site_points[origin['name']]=self.poi[realm][f'companion{index}']
        self.anchors.update(self.poi)
        self.anchors['Lantern Court'] = {'town': self.start}
        self.anchors["Gaia's Spear"] = {'town': (GAIA[0],FLOOR+1,GAIA[1])}
        self.base_routes=set(self.routes)
        from outdoor_exploration import build_outdoor_exploration
        from jump_sections import build_jump_sections
        from landscape_landmarks import build_landscape_landmarks
        from world_secrets import build_world_secrets
        from natural_hops import build_natural_hops
        from environment_details import add_environment_details
        build_outdoor_exploration(self)
        build_jump_sections(self)
        build_landscape_landmarks(self)
        build_world_secrets(self)
        build_natural_hops(self)
        add_environment_details(self)

    def region_at(self,x,z):
        return tuple(CENTERS)[self.regions[x*self.size+z]]

    def _terrain(self):
        centers = list(CENTERS.values())
        for x in range(SIZE):
            for z in range(SIZE):
                region = min(range(8), key=lambda i: (x-centers[i][0])**2 + (z-centers[i][1])**2)
                self.regions[x*SIZE+z] = region
                name = tuple(CENTERS)[region]
                a,b,*_ = STYLES[name]
                coast = ((x-512)/500)**2 + ((z-512)/497)**2
                coast += .035*math.sin(x/36) + .025*math.sin(z/23)
                basin=((x-545)/75)**2+((z-645)/43)**2
                river=(name=='Bellsunder' and abs(x-(889+14*math.sin(z/57)))<4) or (name=='Gloamfen' and abs(x-(189+19*math.sin(z/67)))<3)
                if basin<1 or river:
                    self.surface[x,z]=(126,246)
                    continue
                if coast > 1:
                    self.surface[x,z] = (118,246)
                    continue
                # Broad coherent sediment/vegetation bands, without checkerboard noise.
                band = math.sin(x/51 + math.sin(z/73)) + .6*math.sin(z/39)
                tile = b if band > 1.05 else a
                # Regional ridges curve with the landscape. Terraces change every
                # four tiles, allowing a native ramp at every contour edge.
                ridge = abs(math.sin(x/113 + .65*math.sin(z/157)) * math.cos(z/137))
                rise = min(8, max(0, int((ridge-.62)*36)))
                if coast>.94:
                    self.surface[x,z]=(max(119,FLOOR-int((coast-.94)*215)),2)
                    self.shore.add((x,z))
                else:
                    self.surface[x,z] = (FLOOR,tile)
        # Town gardens and their approaches are level safe terrain.
        for name,(cx,cz) in (*CENTERS.items(),('Lantern Court',LANTERN),("Gaia's Spear",GAIA)):
            tile = STYLES.get(name,STYLES['Thornwake'])[0]
            for x in range(cx-61,cx+62):
                for z in range(cz-45,cz+46):
                    self.surface[x,z] = (FLOOR,tile)

    def _hydrology(self):
        # Meandering highland river opens west into the sea. The fen outlet
        # joins its own coastal estuary. Banks descend gradually to water.
        for nodes in (((565,95),(490,105),(390,140),(280,175),(170,235),(65,310),(0,330)),
                      ((190,740),(145,800),(95,850),(35,925),(0,950))):
            for a,b in zip(nodes,nodes[1:]):
                length=max(abs(a[0]-b[0]),abs(a[1]-b[1]))
                for t in range(length+1):
                    cx=round(a[0]+(b[0]-a[0])*t/length)
                    cz=round(a[1]+(b[1]-a[1])*t/length)
                    for dx in range(-19,20):
                        for dz in range(-19,20):
                            x,z=cx+dx,cz+dz
                            d=math.hypot(dx,dz)
                            if not (0<=x<SIZE and 0<=z<SIZE) or d>19:
                                continue
                            if any(abs(x-u)<65 and abs(z-v)<48 for u,v in (*CENTERS.values(),LANTERN,GAIA)):
                                continue
                            old,tile=self.surface[x,z]
                            if d<=4:
                                self.surface[x,z]=(118,246)
                            elif tile!=246:
                                height=min(FLOOR,118+int(d-3))
                                self.surface[x,z]=(min(old,height),2 if d<11 else 21)
                                self.shore.add((x,z))
        # An upland source tarn makes the northern river origin readable.
        for x in range(545,586):
            for z in range(75,116):
                if ((x-565)/20)**2+((z-95)/16)**2<1:
                    self.surface[x,z]=(118,246)

    def _repair_cinder_pier_approach(self):
        # The harbor excavates the older high road. Join its intact sides on
        # existing flat ground, without moving the pier, water, or any support.
        points=[(493,955),(493,941),(507,941),(507,955)]
        cells={(x+dx,z+dz) for a,b in zip(points,points[1:])
               for x,z in line(a,b) for dx in (-1,0,1) for dz in (-1,0,1)}
        assert all(self.surface[p][0]==FLOOR and self.is_walkable((p[0],FLOOR+1,p[1])) for p in cells)
        retired={(x,z) for x in (495,496,504,505) for z in range(954,957)}-cells
        for p in retired:
            self.routes.discard(p)
            self.surface[p]=(FLOOR,STYLES['Emberfall'][0])
        for p in cells:
            self.surface[p]=(FLOOR,21)
            self.routes.add(p)
        self.pier_approach_repair={'polyline':points,'width':3,
                                  'painted_cells':sorted(cells),'retired_stubs':sorted(retired),
                                  'height_changes':0,'ramp_changes':0}

    def _road(self, points, width=2):
        for a,b in zip(points,points[1:]):
            for x,z in line(a,b):
                for dx in range(-width,width+1):
                    for dz in range(-width,width+1):
                        p=x+dx,z+dz
                        if 0<=p[0]<SIZE and 0<=p[1]<SIZE:
                            old_height,old_tile=self.surface[p]
                            if old_tile==246:
                                self.bridge_cells.add(p)
                                self.bridge_water[p]=old_height
                                self.blocks[p[0],old_height,p[1]]=word(246)
                                for yy in range(old_height+1,FLOOR):
                                    self.blocks[p[0],yy,p[1]]=word(49) if p[0]%8==0 and p[1]%8==0 else AIR_WORD
                            self.surface[p]=(FLOOR,119 if old_tile==246 or p in self.bridge_cells else 21)
                            self.routes.add(p)

    def _roads(self):
        names=list(CENTERS)
        # Route junctions are east of all houses. The continent circuit and
        # four spokes provide alternate actual walking approaches.
        for i,name in enumerate(names):
            a=CENTERS[name]; b=CENTERS[names[(i+1)%8]]
            ja=(a[0]+64,a[1]); jb=(b[0]+64,b[1])
            middle=(ja[0], (ja[1]+jb[1])//2)
            self._road([a,ja,middle,(jb[0],middle[1]),jb,b])
        for name in ('Thornwake','Astravale','Sunchasm','Gloamfen'):
            c=CENTERS[name]; j=(c[0]+64,c[1])
            self._road([GAIA,(GAIA[0]+65,GAIA[1]),(GAIA[0]+65,j[1]),j,c])
        self._road([LANTERN,(LANTERN[0]+64,LANTERN[1]),(GAIA[0]+65,LANTERN[1]),(GAIA[0]+65,GAIA[1]),GAIA])
        self._road([GAIA,(GAIA[0]+65,GAIA[1]),(GAIA[0]+65,CASTLE[1]+15),(CASTLE[0],CASTLE[1]+15),CASTLE])
        for name,g in GATES.items():
            c=CENTERS[name]; j=(c[0]+64,c[1])
            self._road([c,j,(j[0],g[1]+22),(g[0],g[1]+22),g],1)

    def _house(self,region,index,cx,cz,name,function='home'):
        a,b,wall,roof,*_=STYLES.get(region,STYLES['Thornwake'])
        rx=5+(index%3); rz=5+((index+1)%3)
        xmin,xmax,zmin,zmax=cx-rx,cx+rx,cz-rz,cz+rz
        roof_points=[]; furniture=[]
        for x in range(xmin-1,xmax+2):
            for z in range(zmin-1,zmax+2):
                self.surface[x,z]=(FLOOR,119)
                self.building_footprint.add((x,z))
                if xmin<=x<=xmax and zmin<=z<=zmax:
                    self.blocks[x,FLOOR,z]=word(119,indoor=True)
                    for y in range(FLOOR+1,FLOOR+6):
                        boundary=x in (xmin,xmax) or z in (zmin,zmax)
                        door=z==zmax and x==cx and y<=FLOOR+2
                        tile=wall if boundary and not door else 0
                        if boundary and not door and y==FLOOR+3 and ((z in (zmin,zmax) and abs(x-cx)==3) or (x in (xmin,xmax) and abs(z-cz)==2)):
                            tile=155 if wall==102 else 14
                        self.blocks[x,y,z]=word(tile,indoor=bool(tile),variant=1 if tile==wall else 0)
                    # Native GetIndoorCeilY requires a TriggersIndoor solid
                    # ceiling. Stair meshes above it alone do not trigger it.
                    self.blocks[x,FLOOR+5,z]=word(119,indoor=True)
                # Pitched overhanging roof, native cutaway flags on every cell.
                y=FLOOR+6+(rx-min(rx,abs(x-cx)))//2
                # Seal both gable ends above the ceiling up to the pitched
                # roof. The room ceiling remains the native indoor trigger.
                if xmin<=x<=xmax and z in (zmin,zmax):
                    for gable_y in range(FLOOR+6,y):
                        self.blocks[x,gable_y,z]=word(wall,indoor=True,variant=1)
                p=x,y,z
                self.blocks[p]=word(roof,1 if x<cx else 3,True)
                roof_points.append(p)
        fixtures={
            'home':((-4,-3,152),(-4,-2,153),(3,0,156),(3,-4,150),(2,-4,151),(-1,-4,194),(4,3,195),(-4,3,215)),
            'inn':((-4,-3,152),(-4,-2,153),(-1,-3,152),(-1,-2,153),(3,-3,152),(3,-2,153),(3,1,156),(-4,3,215),(4,3,215),(3,-4,150)),
            'clinic':((-4,-3,152),(-4,-2,153),(-1,-3,152),(-1,-2,153),(3,-3,152),(3,-2,153),(3,1,156),(-4,3,215),(4,3,215),(3,-4,150),(2,-4,151)),
            'shop':((2,0,156),(3,0,156),(4,0,156),(-4,-4,150),(-3,-4,150),(-2,-4,151),(2,-4,150),(4,3,195),(3,3,195),(-4,3,215)),
            'workshop':((-3,-3,194),(-2,-3,194),(3,0,156),(3,2,156),(3,-4,150),(2,-4,150),(-4,2,195),(4,3,195),(-4,3,215)),
            'school':((-3,-1,156),(3,-1,156),(-4,-4,151),(-3,-4,151),(-2,-4,151),(3,-4,150),(4,3,215),(-4,3,215)),
            'office':((-3,-1,156),(3,-1,156),(-4,-4,151),(-3,-4,151),(-2,-4,151),(3,-4,150),(4,3,215),(-4,3,215)),
            'shrine':((0,-3,156),(-3,-3,201),(3,-3,201),(-4,-4,150),(4,-4,151),(-4,3,158),(4,3,215)),
            'kitchen':((-4,-3,194),(-3,-3,194),(2,-1,156),(3,-1,156),(4,-1,156),(3,-4,195),(4,-4,195),(-1,-4,150),(-4,3,215)),
            'warehouse':((-4,-3,195),(-3,-3,195),(-2,-3,195),(2,-3,195),(3,-3,195),(4,-3,195),(-4,-4,150),(-3,-4,150),(3,1,156),(-4,3,215)),
            'washhouse':((-4,-3,195),(-3,-3,195),(-2,-3,195),(3,-3,195),(3,0,156),(2,-4,194),(3,-4,150),(-4,3,215)),
        }
        house_fixtures=list(fixtures[function])
        if region=="Gaia's Spear" and index==1:
            # Preserve every resident/service slot, including the old clinic's
            # fallback companion cell at centerX-3, centerZ-1.
            house_fixtures=[(-4,-2,tile) if (dx,dz)==(-3,-1) else
                            (3,-2,tile) if (dx,dz)==(3,-1) else (dx,dz,tile)
                            for dx,dz,tile in house_fixtures]
        for dx,dz,tile in house_fixtures:
            p=cx+dx,FLOOR+1,cz+dz
            self.blocks[p]=word(tile,indoor=True,variant=1 if function=='clinic' and tile in (152,153) else 0)
            furniture.append(p)
        house={'region':region,'index':index,'name':name,'door':(cx,FLOOR+1,zmax),
               'interior':(cx,FLOOR+1,cz+1),'npc_spots':[(cx-2,FLOOR+1,cz),(cx+1,FLOOR+1,cz+2),(cx-2,FLOOR+1,cz+2)],
               'bounds':(xmin,zmin,xmax,zmax),'function':function,'furniture':furniture,'roof':roof_points}
        self.buildings.append(house)
        self._road([(cx,zmax+1),(cx,cz+22 if cz<self._town_z else cz-22),(self._town_x,self._town_z)],1)
        return house

    @staticmethod
    def _building_function(name,kind):
        kind={'trade':'shop','rest':'inn','bakery':'kitchen','boathouse':'warehouse'}.get(kind,kind)
        if kind in ('home','inn','clinic','shop','workshop','school','office','shrine','kitchen','warehouse','washhouse'):
            return kind
        text=name.lower()
        for function,tokens in (
            ('clinic',('clinic','infirmary','dispensary')),
            ('inn',('guest room',' inn',' rest')),
            ('shrine',('shrine','chapel','choir')),
            ('school',('school','class')),
            ('office',('archive','ledger','office','readers','listening','signal','watch','lens house')),
            ('workshop',('shed','weaver','foundry','quench','kiln','mender','bell-rope')),
            ('kitchen',('kitchen',)),('washhouse',('pump',)),
            ('warehouse',('seed house','cistern','keep'))):
            if any(token in text for token in tokens):
                return function
        return 'home'

    def _settlements(self):
        established=json.loads((CANON/'SETTLEMENTS.json').read_text(encoding='utf-8'))
        extras_path=CANON/'SEAMLESS_SETTLEMENTS.json'
        extras=json.loads(extras_path.read_text(encoding='utf-8')) if extras_path.exists() else {}
        for region,center in (*CENTERS.items(),('Lantern Court',LANTERN),("Gaia's Spear",GAIA)):
            cx,cz=center; self._town_x=cx; self._town_z=cz
            count=10 if region in CENTERS else 8 if region=='Lantern Court' else 4
            names=[entry[0] for entry in established.get(region,[])]
            kinds=[entry[1] for entry in established.get(region,[])]
            names += [entry['name'] for entry in extras.get(region,[])]
            kinds += [entry['kind'] for entry in extras.get(region,[])]
            for i in range(count):
                row,col=divmod(i,5 if count==10 else 4)
                hx=cx+(col-(2 if count==10 else 1.5))*20
                # Rows bend differently in each settlement around work courts.
                region_index=list(CENTERS).index(region) if region in CENTERS else 8
                hx += ((col*3+region_index)%5-2)*2
                hz=cz+(-24 if row==0 else 24)+((col+region_index)%3-1)*4
                name=names[i] if i<len(names) else f'{region} Household {i+1}'
                kind=kinds[i] if i<len(kinds) else ('shop','inn','workshop','school','home','home','home','home')[i] if region=='Lantern Court' else ('office','clinic','workshop','home')[i] if region=="Gaia's Spear" else 'home'
                if region=="Gaia's Spear":
                    name=("Hearthforge","The Vanguard Hall","The Provisioners' Workshop","The Lanternbough Inn")[i]
                    kind=('workshop','office','shop','inn')[i]
                self._house(region,i,int(hx),hz,name,self._building_function(name,kind))
            if region in CENTERS:
                self.poi[region]={'town':(cx,FLOOR+1,cz)}

    def _room(self,cx,cz,y,rx,rz,kind='oval',tile=9,ceiling=9):
        floor=set()
        for x in range(cx-rx,cx+rx+1):
            for z in range(cz-rz,cz+rz+1):
                if kind=='oval' and ((x-cx)/rx)**2+((z-cz)/rz)**2>1:
                    continue
                self.blocks[x,y,z]=word(tile,indoor=True)
                for h in range(y+1,y+6):
                    self.blocks[x,h,z]=AIR_WORD
                self.blocks[x,y+6,z]=word(ceiling,indoor=True)
                self.underground_walk.add((x,y+1,z)); floor.add((x,y+1,z))
        return floor

    def _tunnel(self,a,b,y,width=2,tile=9,ceiling=9):
        for x,z in line(a,b):
            self._room(x,z,y,width,width,'rect',tile,ceiling)

    def _dungeon(self,name,gate,castle=False):
        gx,gz=gate
        tile=DUNGEON_FLOORS.get(name,122)
        depth=24 if castle else 20
        # Broad open stairwell progresses into a roofed underground gallery.
        for t in range(depth+1):
            y=FLOOR-t
            for dx in range(-2,3):
                x,z=gx+dx,gz-t
                self.blocks[x,y,z]=word(tile,indoor=t>6)
                self.blocks[x,y+1,z]=word(112,2,indoor=t>6) if t else AIR_WORD
                self.ramps.add((x,y+1,z)) if t else None
                top=self.surface[x,z][0]
                for h in range(y+2,max(y+7,top+2) if t<7 else y+6):
                    self.blocks[x,h,z]=AIR_WORD
                self.underground_walk.add((x,y+1,z))
        bottom=FLOOR-depth
        az=gz-depth-5
        self._tunnel((gx,gz-depth),(gx,az),bottom,tile=tile,ceiling=tile)
        # Different room silhouettes, branch placement and gallery dimensions.
        idx=list(CENTERS).index(name) if name in CENTERS else 8
        dx=24 if idx%2==0 else -24
        kind='rect' if idx in (1,3,5,8) else 'oval'
        self._room(gx,az,bottom,9,7,kind,tile=tile,ceiling=tile)
        self._tunnel((gx,az),(gx+dx,az),bottom,tile=tile,ceiling=tile)
        self._room(gx+dx,az,bottom,9,11,kind,tile=tile,ceiling=tile)
        self._tunnel((gx+dx,az),(gx+dx,az-25),bottom,tile=tile,ceiling=tile)
        self._room(gx+dx,az-25,bottom,12,10,kind,tile=tile,ceiling=tile)
        self._tunnel((gx,az),(gx-dx,az-12),bottom,tile=tile,ceiling=tile)
        self._room(gx-dx,az-12,bottom,7,8,kind,tile=tile,ceiling=tile)
        # Restore the final treads after gallery carving overlaps the last two.
        for t in range(depth-2,depth+1):
            for offset in range(-2,3):
                x,z,y=gx+offset,gz-t,FLOOR-t
                self.blocks[x,y,z]=word(tile,indoor=True)
                self.blocks[x,y+1,z]=word(112,2,True)
                for h in range(y+2,y+5):
                    self.blocks[x,h,z]=AIR_WORD
        p=lambda x,z:(x,bottom+1,z)
        # A broad three-cell arch gives the gallery breathing room.
        gate_x=gx+dx//2
        # The stock1.9375-high door must meet a two-high story lintel;
        # an extra overhead voxel would let the small native player jump it.
        arch_height=2 if castle else 3
        for zz in range(az-2,az+3):
            for yy in range(bottom+1,bottom+6):
                self.blocks[gate_x,yy,zz]=AIR_WORD if abs(zz-az)<=1 and yy<=bottom+arch_height else word(122,indoor=True)
        anchors={'dungeon_gate':(gx,FLOOR+1,gz+2),'outer_boss':p(gx,az),
                 'inner_gate':p(gate_x,az),'inner_gate_cells':[p(gate_x,az+offset) for offset in (-1,0,1)],'inner_arrival':p(gx+dx,az),
                 'inner_boss':p(gx+dx,az-25),'inner_treasure':p(gx-dx,az-12),
                 'inner_exit':p(gx,gz-depth),'inner_enemies':[p(gx+dx,az-6),p(gx+dx,az-16),p(gx-dx,az-6)]}
        if not castle:
            # A separate signed field approach reaches the exploration wing.
            # It never crosses the Archdemon's chamber or a story-locked door.
            # Reserve both the road and surface anchor before relief/flora.
            self._road([(gx,gz+8),(gx+dx,gz+8),(gx+dx,gz)],1)
            self._site_stairs((gx+dx,FLOOR+1,gz),(0,-1),depth,sky=True)
            anchors['secondary_entrance']=(gx+dx,FLOOR+1,gz+2)
            anchors['secondary_stair_top']=(gx+dx,FLOOR+1,gz)
            anchors['secondary_stair_bottom']=(gx+dx,bottom+1,gz-depth)
        return anchors

    def _dungeons(self):
        for name,g in GATES.items():
            self.poi[name].update(self._dungeon(name,g))
        c=self._dungeon('Hollow Crown Castle',CASTLE,True)
        self.castle={'entrance':c['dungeon_gate'],'arrival':c['inner_arrival'],'boss':c['inner_boss'],
                     'exit':c['inner_exit'],'patrol':c['inner_enemies'],'cache':c['inner_treasure'],'gate':c['inner_gate']}
        self.castle['gate_cells']=c['inner_gate_cells']
        self.castle['bounds']=(CASTLE[0]-40,CASTLE[1]-80,CASTLE[0]+45,CASTLE[1]+15)
        self.anchors['castle']=self.castle
        # A real castle exterior surrounds the central descent.
        for x in range(CASTLE[0]-14,CASTLE[0]+15):
            for z in range(CASTLE[1]-12,CASTLE[1]+13):
                if x in (CASTLE[0]-14,CASTLE[0]+14) or z==CASTLE[1]-12:
                    for y in range(FLOOR+1,FLOOR+9):
                        self.blocks[x,y,z]=word(122,indoor=True)

        # Four tall crenellated corner towers and a gatehouse make the castle
        # visible above the basin rather than just a low three-sided enclosure.
        for tx,tz in ((CASTLE[0]+dx,CASTLE[1]+dz) for dx in (-14,14) for dz in (-12,12)):
            for x in range(tx-4,tx+5):
                for z in range(tz-4,tz+5):
                    edge=max(abs(x-tx),abs(z-tz))==4
                    for y in range(FLOOR+1,FLOOR+16):
                        if edge or y==FLOOR+14:
                            self.blocks[x,y,z]=word(122,indoor=True)
                    if edge and (x+z)%2==0:
                        self.blocks[x,FLOOR+16,z]=word(122,indoor=True)
        for x in range(CASTLE[0]-14,CASTLE[0]+15):
            z=CASTLE[1]+12
            for y in range(FLOOR+1,FLOOR+10):
                self.blocks[x,y,z]=AIR_WORD if abs(x-CASTLE[0])<=2 and y<=FLOOR+4 else word(122,indoor=True)
            if x%2==0:
                self.blocks[x,FLOOR+10,z]=word(122,indoor=True)

    def _landmarks(self):
        for idx,(name,(cx,cz)) in enumerate(CENTERS.items()):
            p=self.poi[name]
            # Field loops are outside the safe settlement perimeter.
            for i,(dx,dz) in enumerate(((85,50),(95,-55),(-80,60))):
                x,z=cx+dx,cz+dz
                self._road([(cx+64,cz),(cx+64,z),(x,z)],1)
                for xx in range(x-5,x+6):
                    for zz in range(z-5,z+6):
                        self.surface[xx,zz]=(FLOOR,STYLES[name][0])
                p[f'field{i+1}']=(x,FLOOR+1,z)
                p[f'companion{i}']=(x-3,FLOOR+1,z+3)
            # Visible low ruins: open court, columns, workbench and trail loop.
            x,z=cx-80,cz+60
            for dx,dz in ((-6,-6),(6,-6),(-6,6),(6,6)):
                for y in range(FLOOR+1,FLOOR+4+(idx%2)):
                    self.blocks[x+dx,y,z+dz]=word(122)
            self.blocks[x+5,FLOOR+1,z]=word(156)
            side=self._side_cave(p['field1'],name)
            self.quest_points[name]={'giver':(cx-7,FLOOR+1,cz-3),'site':side,'site2':(x,FLOOR+1,z)}
            self.landmarks.append({'region':name,'point':(x,FLOOR+1,z),'kind':('root garden','wind terrace','astral ruin','bell court','caravan cistern','cold forge','memorial court','tidal ledger')[idx]})

    def _side_cave(self,entry,region=None):
        gx,_,gz=entry
        tile=DUNGEON_FLOORS[region or self.region_at(gx,gz)]
        bottom=FLOOR-12
        before=set(self.underground_walk)
        self._room(gx+22,gz,bottom,10,8,tile=tile,ceiling=tile)
        self._tunnel((gx+12,gz),(gx+22,gz),bottom,tile=tile,ceiling=tile)
        self._tunnel((gx+22,gz),(gx+22,gz+17),bottom,tile=tile,ceiling=tile)
        self._room(gx+22,gz+17,bottom,7,6,tile=tile,ceiling=tile)
        # Descend east into the hillside, then turn south to the work chamber.
        for t in range(13):
            y=FLOOR-t
            for dz in range(-2,3):
                x,z=gx+t,gz+dz
                self.blocks[x,y,z]=word(tile,indoor=t>6)
                self.blocks[x,y+1,z]=word(112,3,True) if t else AIR_WORD
                if t:
                    self.ramps.add((x,y+1,z))
                for h in range(y+2,max(y+6,self.surface[x,z][0]+2) if t<7 else y+6):
                    self.blocks[x,h,z]=AIR_WORD
                self.underground_walk.add((x,y+1,z))
        # A coastal room may project beyond its court. Enclose that existing
        # footprint with rock cheeks down to the seabed, rather than leaving
        # a detached ceiling slab above water. Do not repaint/raise terrain:
        # that would perturb the global relief quota and unrelated ramps.
        carved={(x,z) for x,_,z in self.underground_walk-before}
        perimeter={(x+dx,z+dz) for x,z in carved
                   for dx,dz in ((1,0),(-1,0),(0,1),(0,-1))}-carved
        for x,z in sorted(perimeter):
            if (x,z) not in self.surface or self.surface[x,z][0]>=bottom+7:
                continue
            low=self.surface[x,z][0]
            # Existing explicit air belongs to authored stairs/bridge/cave
            # clearances and is never filled by architectural support work.
            if any((x,y,z) in self.blocks for y in range(low,bottom+7)):
                continue
            for y in range(low,bottom+7):
                self.blocks[x,y,z]=word(9,indoor=y>bottom)
        return gx+22,bottom+1,gz+17

    def _harbors(self):
        specs=(('Mirelight West Pier','Duskwater',(66,540),(-1,0),44),
               ('Cinder Coast Landing','Emberfall',(500,945),(0,1),63))
        for name,region,start,direction,length in specs:
            dx,dz=direction; sx,sz=start
            town=CENTERS[region]
            self._road([town,(sx if dx else town[0],town[1]),start],2)
            for t in range(length+1):
                x,z=sx+dx*t,sz+dz*t
                height=FLOOR-min(14,t)
                for side in range(-3,4):
                    xx,zz=x+dz*side,z+dx*side
                    self.surface[xx,zz]=(height,119)
                    self.routes.add((xx,zz));self.shore.add((xx,zz))
                    self.blocks[xx,height,zz]=word(119)
                    # Clear the whole descent and its deck, keeping old shore
                    # blocks and optional contour steps from obstructing it.
                    for yy in range(height+1,FLOOR+4):
                        self.blocks[xx,yy,zz]=AIR_WORD
                    if 0<t<=14:
                        p=xx,height+1,zz
                        self.blocks[p]=word(112,1 if dx else 0)
                        self.ramps.add(p)
                    # Timber piles under the open deck.
                    if t>14 and t%8==0 and abs(side)==3:
                        for yy in range(110,height):
                            self.blocks[xx,yy,zz]=word(49)
            # Water beside the pier shares the deck elevation for native boats.
            ex,ez=sx+dx*length,sz+dz*length
            wx,wz=ex+dx,ez+dz
            for u in range(-7,8):
                for v in range(1,12):
                    xx,zz=ex+dx*v+dz*u,ez+dz*v+dx*u
                    if 0<=xx<SIZE and 0<=zz<SIZE:
                        self.surface[xx,zz]=(118,246)
            land=(ex,119,ez)
            npc=(ex-dx*8+dz*2,119,ez-dz*8+dx*2)
            self.harbors.append({'name':name,'region':region,'land':land,'npc':npc,'water':(wx,119,wz),'approach':(sx,133,sz)})

    def _site_stairs(self,start,direction,depth,ascending=False,sky=False):
        sx,sy,sz=start; dx,dz=direction
        face=((0,-1),(1,0),(0,1),(-1,0)).index(direction if ascending else (-dx,-dz))
        for t in range(depth+1):
            y=sy-1+(t if ascending else -t)
            for side in range(-1,2):
                x,z=sx+dx*t+dz*side,sz+dz*t+dx*side
                self.blocks[x,y,z]=word(119,indoor=True)
                for yy in range(y+1,max(y+4,self.surface[x,z][0]+3) if sky else y+4):
                    self.blocks[x,yy,z]=AIR_WORD
                stair=(t<depth) if ascending else t>0
                if stair:
                    self.blocks[x,y+1,z]=word(112,face,True)
                    self.ramps.add((x,y+1,z))
                self.underground_walk.add((x,y+1,z))

    def _tower(self,name,cx,cz):
        for x in range(cx-9,cx+10):
            for z in range(cz-12,cz+13):
                self.surface[x,z]=(FLOOR,122)
                self.routes.add((x,z))
                for y in range(FLOOR+1,FLOOR+24):
                    boundary=x in (cx-9,cx+9) or z in (cz-12,cz+12)
                    door=z==cz+12 and x==cx and y<=FLOOR+2
                    tile=122 if boundary and not door else 0
                    if boundary and abs(x-cx)==4 and (y-FLOOR)%8==4:
                        tile=168
                    self.blocks[x,y,z]=word(tile,indoor=bool(tile))
                for y in (FLOOR,FLOOR+8,FLOOR+16,FLOOR+24):
                    self.blocks[x,y,z]=word(119,indoor=True)
                    if y<FLOOR+24:
                        self.underground_walk.add((x,y+1,z))
        self._site_stairs((cx+5,FLOOR+1,cz+7),(0,-1),8,True)
        self._site_stairs((cx-5,FLOOR+9,cz-7),(0,1),8,True)
        for y in (FLOOR+1,FLOOR+9,FLOOR+17):
            for dx,dz,tile in ((-7,6,150),(7,-8,151),(4,-9,156),(-7,-8,215)):
                self.blocks[cx+dx,y,cz+dz]=word(tile,indoor=True)
        for x in range(cx-9,cx+10):
            for z in (cz-12,cz+12):
                if x%2==0:
                    self.blocks[x,FLOOR+25,z]=word(122,indoor=True)
        return (cx,FLOOR+1,cz+12),(cx,FLOOR+17,cz),(cx+3,FLOOR+17,cz-5),[(cx,FLOOR+9,cz)]

    def _extra_sites(self):
        labels=('Greenwatch Tower','Northwind Signal Tower','Orrery Survey Tower','The Unrung Bell Tower',
                'The Buried Caravanserai','Old Quench Quarry','The Chapel Under Reeds','The Wreckkeeper Cistern')
        for index,(region,points) in enumerate(self.poi.items()):
            field=points['field2'] if index<4 else points['field3']
            cx,cz=field[0]-25,field[2]-32 if index<4 else field[2]+30
            if region=='Gloamfen':
                cx,cz=field[0]+40,field[2]+70
            # Leave a readable courtyard and connecting trail around each site.
            self._road([(field[0],field[2]),(cx,field[2]),(cx,cz+16)],1)
            for x in range(cx-27,cx+28):
                for z in range(cz-26,cz+27):
                    if 0<=x<SIZE and 0<=z<SIZE:
                        self.surface[x,z]=(FLOOR,STYLES[region][0])
                        self.routes.add((x,z))
            if index<4:
                entrance,objective,cache,optional=self._tower(labels[index],cx,cz)
                kind='tower'
            elif index==4:
                # Caravanserai court above a three-room buried cool store.
                for x in range(cx-14,cx+15):
                    for z in (cz-13,cz+13):
                        for y in range(FLOOR+1,FLOOR+5):
                            if abs(x-cx)>2:
                                self.blocks[x,y,z]=word(126,indoor=True)
                objective=self._side_cave((cx,FLOOR+1,cz),region)
                entrance=(cx,FLOOR+1,cz)
                cache=(objective[0]+3,objective[1],objective[2])
                optional=[(cx-8,FLOOR+1,cz+5)];kind='caravan crypt'
            elif index==5:
                # Open stepped quarry, retaining visible high cliff faces.
                for x in range(cx-12,cx+17):
                    for z in range(cz-13,cz+14):
                        self.surface[x,z]=(FLOOR-12,34);self.shore.add((x,z))
                        for yy in range(FLOOR-11,FLOOR+4):
                            self.blocks[x,yy,z]=AIR_WORD
                entrance=(cx-24,FLOOR+1,cz)
                self._site_stairs(entrance,(1,0),12,sky=True)
                objective=(cx+6,FLOOR-11,cz);cache=(cx+9,FLOOR-11,cz+8)
                self.blocks[cx+12,FLOOR-11,cz-8]=word(194)
                optional=[(cx-4,FLOOR-11,cz-8)];kind='quarry'
            elif index==6:
                # Roofless chapel above a separate memorial gallery.
                for x in range(cx-12,cx+13):
                    for z in range(cz-11,cz+12):
                        if x in (cx-12,cx+12) or z==cz-11:
                            for y in range(FLOOR+1,FLOOR+7):
                                self.blocks[x,y,z]=word(168 if y==FLOOR+4 and x%4==0 else 122,indoor=True)
                self._room(cx-5,cz-19,FLOOR-12,10,8,'rect',119)
                self._tunnel((cx-5,cz-7),(cx-5,cz-19),FLOOR-12)
                entrance=(cx,FLOOR+1,cz+11)
                self._site_stairs((cx-5,FLOOR+1,cz+5),(0,-1),12,sky=True)
                objective=(cx-5,FLOOR-11,cz-19);cache=(cx+1,FLOOR-11,cz-20)
                optional=[(cx+6,FLOOR+1,cz)];kind='chapel gallery'
            else:
                # Tide-fed cistern with a dry perimeter and visible water pool.
                self._room(cx,cz,FLOOR-14,15,13,'rect',119)
                for x in range(cx-5,cx+6):
                    for z in range(cz-4,cz+5):
                        self.blocks[x,FLOOR-13,z]=word(246)
                        self.underground_walk.discard((x,FLOOR-13,z))
                entrance=(cx-23,FLOOR+1,cz+8)
                self._tunnel((cx-9,cz+8),(cx,cz+8),FLOOR-14)
                self._site_stairs(entrance,(1,0),14,sky=True)
                objective=(cx+10,FLOOR-13,cz+7);cache=(cx+10,FLOOR-13,cz-7)
                optional=[(cx,FLOOR-13,cz-9)];kind='tidal cistern'
            self.extra_sites.append({'region':region,'name':labels[index],'kind':kind,'entrance':entrance,'objective':objective,'cache':cache,'optionalpoints':optional})

    def _authored_relief(self):
        # Select coherent regional ridges by contour, targeting 22% of the
        # complete outdoor land after roads and town courts are laid out.
        scores=[]
        anchor_ground=set()
        for points in self.poi.values():
            for p in points.values():
                if isinstance(p,tuple) and len(p)==3 and p[1]==FLOOR+1:
                    for dx in range(-6,7):
                        for dz in range(-6,7):
                            anchor_ground.add((p[0]+dx,p[2]+dz))
        land=sum(t!=246 and p not in self.building_footprint for p,(h,t) in self.surface.items())
        for (x,z),(height,tile) in self.surface.items():
            if tile==246 or (x,z) in self.shore or (x,z) in anchor_ground or (x,z) in self.building_footprint or (x,z) in self.routes:
                continue
            if any(abs(x-cx)<65 and abs(z-cz)<48 for cx,cz in (*CENTERS.values(),LANTERN,GAIA,CASTLE)):
                continue
            name=self.region_at(x,z)
            cx,cz=CENTERS[name]; dx=x-cx; dz=z-cz
            if name=='Thornwake':
                score=.5+.5*math.sin(x/47+.7*math.sin(z/73))
            elif name=='Glasswind':
                score=.5+.5*math.cos((z+.24*x)/38)
            elif name=='Astravale':
                score=.5+.5*math.cos(math.hypot(dx-45,dz+60)/31)
            elif name=='Bellsunder':
                score=.5+.5*math.sin((x+22*math.sin(z/65))/42)
            elif name=='Sunchasm':
                score=.5+.5*math.sin((z+.4*x+17*math.sin(x/47))/46)
            elif name=='Emberfall':
                score=.5+.5*math.cos(math.hypot(dx+30,dz-65)/34)
            elif name=='Gloamfen':
                score=.5+.5*math.sin(x/39+1.2*math.sin(z/81))
            else:
                score=.5+.5*math.sin((x-18*math.sin(z/55))/32)
            scores.append((score,x,z))
            self.surface[x,z]=(FLOOR,tile)
        scores.sort(reverse=True)
        fixed=sum(h!=FLOOR and t!=246 and p not in self.building_footprint for p,(h,t) in self.surface.items())
        selected=scores[:max(1,round(land*.22)-fixed)]
        threshold=selected[-1][0]
        for score,x,z in selected:
            _,tile=self.surface[x,z]
            self.surface[x,z]=(FLOOR+min(8,1+int((score-threshold)*28)),tile)

    def _natural_steps(self):
        # Every 1-block contour receives a collision ramp on the low side.
        # Required routes remain level; these ramps open the optional slopes.
        for (x,z),(height,tile) in self.surface.items():
            if tile==246 or (x,z) in self.building_footprint or (x,z) in self.routes:
                continue
            for dx,dz,facing in ((0,-1,0),(1,0,1),(0,1,2),(-1,0,3)):
                other=self.surface.get((x+dx,z+dz))
                if other and other[0]==height+1 and (x,height+1,z) not in self.blocks:
                    self.blocks[x,height+1,z]=word(217,facing)
                    self.ramps.add((x,height+1,z)); break

    def _flora(self):
        protected=set()
        for x,z in self.routes:
            for dx in range(-3,4):
                for dz in range(-3,4):
                    protected.add((x+dx,z+dz))
        for points in self.poi.values():
            for p in points.values():
                if isinstance(p,tuple) and len(p)==3:
                    for dx in range(-9,10):
                        for dz in range(-9,10):
                            protected.add((p[0]+dx,p[2]+dz))
        for sample_x in range(42,SIZE-42,9):
            for sample_z in range(42,SIZE-42,9):
                x=sample_x+((sample_x*31+sample_z*17)%7)-3
                z=sample_z+((sample_x*13+sample_z*29)%7)-3
                name=self.region_at(x,z)
                # Regionally clustered woodland, with sparse dry-country rocks.
                density={'Thornwake':8,'Gloamfen':6,'Duskwater':4,'Bellsunder':3,'Glasswind':1,'Astravale':1,'Emberfall':1,'Sunchasm':0}[name]
                scatter=(x*29+z*43+x*z)%10
                forest=scatter<density and math.sin(x/63)+math.cos(z/57)>-.8
                if not forest and scatter!=9:
                    continue
                if any((x+dx,z+dz) in protected or (x+dx,z+dz) in self.building_footprint for dx in range(-3,4) for dz in range(-3,4)):
                    continue
                if any(abs(x-cx)<72 and abs(z-cz)<52 for cx,cz in (*CENTERS.values(),LANTERN,GAIA,CASTLE)):
                    continue
                height,tile=self.surface[x,z]
                if tile==246 or (x,z) in self.shore or any((x,height+h,z) in self.blocks for h in range(1,9)):
                    continue
                if not forest:
                    self.blocks[x,height+1,z]=word(37 if name in ('Sunchasm','Emberfall','Glasswind','Astravale') else 56)
                    continue
                trunk=4+(x+z)%3
                for h in range(1,trunk+1):
                    self.blocks[x,height+h,z]=word(49)
                leaves=50 if name=='Thornwake' else 56
                crown=0
                for dy in range(trunk-2,trunk+3):
                    radius=3 if dy<=trunk else 2 if dy==trunk+1 else 1
                    for dx in range(-radius,radius+1):
                        for dz in range(-radius,radius+1):
                            if abs(dx)+abs(dz)>radius+1 or (dx==dz==0 and dy<=trunk):
                                continue
                            self.blocks[x+dx,height+dy,z+dz]=word(leaves)
                            crown+=1
                self.trees.append({'region':name,'base':(x,height+1,z),'height':trunk,'crown_cells':crown})
                if name=='Gloamfen':
                    # Hanging willow fronds stay away from authored paths.
                    for dx,dz in ((-3,0),(3,0),(0,-3),(0,3)):
                        for dy in (trunk-3,trunk-2):
                            self.blocks[x+dx,height+dy,z+dz]=word(56)

    def _gaia_sanctuary(self):
        from gaia_tree import build_gaia_tree
        build_gaia_tree(self)

    def _architectural_polish(self):
        """Flush material detailing; preserve all room volumes and actor cells.

        Native full-cube floors and masonry retain the exact collision shape.
        Existing roofs keep their facing, silhouette and indoor cutaway flags.
        """
        for house in self.buildings:
            if house.get('embedded_tree'):
                continue
            region=house['region']; xmin,zmin,xmax,zmax=house['bounds']
            wall,roof=STYLES.get(region,STYLES['Thornwake'])[2:4]
            wall_variant,roof_variant,window=ARCHITECTURE_PALETTES[region]
            for x in range(xmin,xmax+1):
                for z in range(zmin,zmax+1):
                    for y in range(FLOOR+1,FLOOR+10):
                        p=x,y,z; value=self.blocks.get(p,AIR_WORD);tile=value&255
                        if tile==wall:
                            self.blocks[p]=(value&~0xC000)|(wall_variant<<14)
                        elif tile in (14,155,168,176):
                            self.blocks[p]=(value&~255)|window
                    # Interior floors follow the room's everyday use. Keep
                    # Gaia's authored inn carpet and sanctuary palette intact.
                    if region!="Gaia's Spear" and xmin<x<xmax and zmin<z<zmax:
                        variant=3 if house['function'] in ('clinic','workshop','washhouse') else 1
                        self.blocks[x,FLOOR,z]=word(143,indoor=True,variant=variant)
                        self.surface[x,z]=(FLOOR,143)
            for p in house['roof']:
                value=self.blocks[p]
                # The sanctuary's inn deliberately has its own warm town roof.
                variant=1 if region=="Gaia's Spear" and house['function']=='inn' else roof_variant
                self.blocks[p]=(value&~0xC000)|(variant<<14)
            if region!="Gaia's Spear":
                # A one-tile stone apron reads as a foundation. A flush timber
                # threshold clearly marks the existing two-high front door.
                for x in range(xmin-1,xmax+2):
                    for z in range(zmin-1,zmax+2):
                        if x in (xmin-1,xmax+1) or z in (zmin-1,zmax+1):
                            self.surface[x,z]=(FLOOR,122)
                cx=house['door'][0]
                for x in range(cx-1,cx+2):
                    self.surface[x,zmax+1]=(FLOOR,119)
            house['architecture_palette']={'wall_variant':wall_variant,
                                           'roof_variant':roof_variant,'window':window}

    def _visibility_polish(self):
        """Clear three demonstrated default-side view obstructions only.

        Keep trunks, roofs, gates and actor supports intact. Positive Z is
        the established foreground; native CField's default pitch is 56 deg.
        """
        pruned=[]
        for x,y,z in ((229,133,260),(904,133,282)):
            for offset in (-.5,0,.5):
                for step in range(1,49):
                    distance=step/4
                    p=(math.floor(x+.5+offset),
                       math.floor(y+.75+distance*math.tan(math.radians(56))),
                       math.floor(z+.5+distance))
                    if self.blocks.get(p,AIR_WORD)&255 in (50,56):
                        del self.blocks[p];pruned.append(p)
        for tree in self.trees:
            x,y,z=tree['base'];height=tree['height']
            removed=sum(abs(px-x)<=3 and abs(pz-z)<=3 and
                        y+height-3<=py<=y+height+1 for px,py,pz in pruned)
            if removed:tree['crown_cells']-=removed
        # The western low pier's +Z bank previously rose into the landing's
        # view rays. Lower this small sandy fan, keeping the entire pier,
        # approach, resident and boat-water cells at their existing heights.
        changed=[];retired=[]
        for x in range(18,27):
            for z in range(541,553):
                old,tile=self.surface[x,z]
                maximum=118+int((z-540)*math.tan(math.radians(56)))
                if old<=maximum or tile==246 or (x,z) in self.routes or (x,z) in self.building_footprint:
                    continue
                p=x,old+1,z
                if p in self.ramps and self.blocks[p]&255==217:
                    del self.blocks[p];self.ramps.remove(p);retired.append(p)
                self.surface[x,z]=(maximum,2)
                self.shore.add((x,z));changed.append((x,z,old,maximum))
        self.visibility_design={'pruned_leaf_cells':pruned,
                                'pier_shore_relief':changed,
                                'retired_optional_shore_ramps':retired,
                                'preserved':'All trunks, actor supports, roads, cave air, gates and pier/boat anchors.'}

    def voxel(self,x,y,z):
        if not (0<=x<self.size and 0<=z<self.size and 0<=y<256):
            return AIR_WORD
        explicit=self.blocks.get((x,y,z))
        if explicit is not None:
            return explicit
        height,tile=self.surface[x,z]
        if y==height:
            return word(tile)
        if 96<=y<height:
            return word(9)
        return AIR_WORD

    def is_walkable(self,p):
        x,y,z=p
        if not (0<=x<self.size and 0<=z<self.size):
            return False
        if self.voxel(x,y-1,z)&255 in (0,249):
            return False
        tile=self.voxel(x,y,z)&255
        return (tile==0 or (p in self.ramps and tile in (112,170,216,217,250,251,252))) and all((self.voxel(x,y+h,z)&255)==0 for h in (1,))

    def walk_positions(self):
        result={ (x,y+1,z) for (x,z),(y,tile) in self.surface.items() if tile!=246 and self.is_walkable((x,y+1,z)) }
        result.update(p for p in self.underground_walk if self.is_walkable(p))
        return result

    def reachable(self,start):
        remaining=self.walk_positions(); seen={start}; queue=deque([start])
        while queue:
            x,y,z=queue.popleft()
            for dx,dz in ((1,0),(-1,0),(0,1),(0,-1)):
                for dy in (0,-1,1):
                    q=x+dx,y+dy,z+dz
                    if q in remaining and q not in seen:
                        # Height changes must have an actual native step mesh.
                        lower=q if dy<0 else (x,y,z)
                        if dy:
                            if lower not in self.ramps or self.voxel(*lower)&255 not in (112,170,216,217,250,251,252):
                                continue
                            facing=(self.voxel(*lower)>>12)&3
                            direction=((0,-1),(1,0),(0,1),(-1,0))[facing]
                            ascending=(-dx,-dz) if dy<0 else (dx,dz)
                            if direction!=ascending:
                                continue
                        seen.add(q);queue.append(q)
        return seen

    def independent_region_paths(self):
        """Export repeatable walking witnesses with every Archdemon blocked.

        Secondary witnesses explicitly visit their own field entrance. Native
        verification decodes every resulting tread/clearance cell again.
        """
        blocked={p['outer_boss'] for p in self.poi.values()}|set(self.castle['gate_cells'])|set(self.fall_cave['exit_gate_cells'])
        available=self.walk_positions()-blocked
        def path(start, goals, broad_approach=False):
            previous={start:None};queue=deque([start]);end=None
            while queue:
                point=queue.popleft()
                if point in goals:
                    end=point;break
                x,y,z=point
                for dx,dz in ((1,0),(-1,0),(0,1),(0,-1)):
                    for dy in (0,-1,1):
                        n=x+dx,y+dy,z+dz
                        if n not in available or n in previous:continue
                        if broad_approach:
                            if n[1]!=FLOOR+1:continue
                            # Prefer a genuinely broad walking approach. Paint
                            # alone is not collision geometry; coastal scenery
                            # also permits harmless shortcuts narrower than the
                            # authored route. Do not certify those shortcuts as
                            # the required dungeon approach.
                            width=1
                            for sign in (-1,1):
                                for step in (1,2):
                                    q=n[0]-dz*sign*step,n[1],n[2]+dx*sign*step
                                    if q not in available:break
                                    width+=1
                            if width<3:continue
                        if dy:
                            lower=n if dy<0 else point
                            if lower not in self.ramps or self.voxel(*lower)&255 not in (112,170,216,217,250,251,252):continue
                            face=(self.voxel(*lower)>>12)&3
                            if ((0,-1),(1,0),(0,1),(-1,0))[face] != ((-dx,-dz) if dy<0 else (dx,dz)):continue
                        previous[n]=point;queue.append(n)
            if end is None:raise ValueError('Independent route is unreachable: '+str((start,goals)))
            result=[]
            while end is not None:
                result.append(end);end=previous[end]
            return list(reversed(result))
        def neighbors(point):
            x,y,z=point
            return {(x+dx,y,z+dz) for dx,dz in ((1,0),(-1,0),(0,1),(0,-1))}&available
        report={}
        for region,p in self.poi.items():
            entry=path(p['town'],{p['secondary_entrance']},broad_approach=True)
            survey=path(p['secondary_entrance'],neighbors(p['inner_boss']))
            main_entry=path(p['town'],{p['dungeon_gate']},broad_approach=True)
            main_inside=path(p['dungeon_gate'],neighbors(p['outer_boss']))
            report[region]={'main':main_entry+main_inside[1:],'main_entrance':p['dungeon_gate'],
                            'secondary':entry+survey[1:],'secondary_entrance':p['secondary_entrance']}
        return report

    def biome_at(self,x,y,z):
        balcony=getattr(self,'gaia_design',{}).get('balcony')
        if balcony and y>=balcony['floor_y']-4:
            left,top,right,bottom=balcony['bounds']
            if left-8<=x<=right+8 and top-8<=z<=bottom+8:
                return 158
        opening_biome = cave_biome(self,x,y,z)
        if opening_biome is not None:
            return opening_biome
        if y<FLOOR-8 and self.surface.get((x,z),(FLOOR,0))[0]>y+4:
            if abs(x-CASTLE[0])<65 and abs(z-CASTLE[1])<100:
                return 184
            nearest=min(GATES,key=lambda n:(x-GATES[n][0])**2+(z-GATES[n][1])**2)
            gx,gz=GATES[nearest]
            index=list(CENTERS).index(nearest)
            inner_x=gx+(24 if index%2==0 else -24)
            return INNER_BIOMES[nearest] if abs(x-inner_x)<17 and z<gz-17 else DUNGEON_BIOMES[nearest]
        if abs(x-LANTERN[0])<62 and abs(z-LANTERN[1])<45:
            return 183
        if abs(x-GAIA[0])<62 and abs(z-GAIA[1])<45:
            return 158
        for i,(name,(cx,cz)) in enumerate(CENTERS.items()):
            if abs(x-cx)<62 and abs(z-cz)<45:
                return TOWN_BIOMES[name]
        return STYLES[self.region_at(max(0,min(self.size-1,x)),max(0,min(self.size-1,z)))][5]

    def clear_spot(self,point,occupied=(),radius=10):
        occupied=set(occupied)
        x,y,z=point
        for distance in range(radius+1):
            for dx in range(-distance,distance+1):
                for dz in range(-distance,distance+1):
                    if max(abs(dx),abs(dz))!=distance:
                        continue
                    p=x+dx,y,z+dz
                    if p not in occupied and p not in self.ramps and self.is_walkable(p):
                        return p
        raise ValueError(f'No clear actor spot near {point}')

    def biome_octants(self,cx,cz,layer):
        return tuple(self.biome_at(cx*16+x,layer*16+y,cz*16+z) for x,y,z in itertools.product((4,12),repeat=3))

    def atlas(self):
        from natural_slopes import chart_material
        # Surface charts show actual authored visible columns, including roofs,
        # trees, towers and workyards rather than just their ground paint.
        visible={p:(chart_material(tile),height+1) for p,(height,tile) in self.surface.items()}
        for (x,y,z),value in self.blocks.items():
            if value&255 and y+1>visible[x,z][1]:
                visible[x,z]=(chart_material(value),y+1)
        surface_charts=self.surface_charts(visible) if hasattr(self,'surface_charts') else {}

        def area(prefix,biome,x0,z0,width,depth,sample):
            out={f'{prefix}/meta.dat':struct.pack('<B9i',2,biome,x0,z0,width,depth,32,32,(width+31)//32,(depth+31)//32)}
            for rx in range((width+31)//32):
                for rz in range((depth+31)//32):
                    data=bytearray((2,))
                    for x in range(x0+rx*32,min(x0+(rx+1)*32,x0+width)):
                        for z in range(z0+rz*32,min(z0+(rz+1)*32,z0+depth)):
                            tile,height=sample.get((x,z),(0,0))
                            data.extend((tile,height,0))
                    out[f'{prefix}/region_{rx}_{rz}.dat']=bytes(data)
            return out

        def dungeon_chart(points,extra_anchors=()):
            anchors=[value for value in points.values() if isinstance(value,tuple) and len(value)==3]
            anchors.extend(points.get('inner_enemies',()))
            anchors.extend(extra_anchors)
            xmin=min(p[0] for p in anchors)-18; xmax=max(p[0] for p in anchors)+18
            zmin=min(p[2] for p in anchors)-18; zmax=max(p[2] for p in anchors)+18
            candidates={p for p in self.underground_walk if p[1]<FLOOR+1 and xmin<=p[0]<=xmax and zmin<=p[2]<=zmax and self.is_walkable(p)}
            gx,_,gz=points['dungeon_gate']
            # The threshold and first three approach rows are outdoors, but
            # belong on the local cave chart so the descent is readable.
            for x in range(gx-2,gx+3):
                for z in range(gz-2,gz+1):
                    p=x,FLOOR+1,z
                    if self.is_walkable(p):
                        candidates.add(p)
            start=points['dungeon_gate'];seen={start};queue=deque([start])
            while queue:
                x,y,z=queue.popleft()
                for dx,dz in ((1,0),(-1,0),(0,1),(0,-1)):
                    for dy in (0,-1,1):
                        q=x+dx,y+dy,z+dz
                        if q not in candidates or q in seen:
                            continue
                        if dy:
                            lower=q if dy<0 else (x,y,z)
                            if lower not in self.ramps or self.voxel(*lower)&255 not in (112,170,216,217,250,251,252):
                                continue
                            facing=(self.voxel(*lower)>>12)&3
                            if ((0,-1),(1,0),(0,1),(-1,0))[facing]!=((-dx,-dz) if dy<0 else (dx,dz)):
                                continue
                        seen.add(q);queue.append(q)
            columns={}
            for x,y,z in seen:
                tile=chart_material(self.voxel(x,y-1,z))
                height=y
                if (x,y,z) in self.ramps:
                    tile=chart_material(self.voxel(x,y,z));height=y+1
                if (x,z) not in columns or columns[x,z][1]<height:
                    columns[x,z]=(tile,height)
            # Bounds cover every encounter/cache even where native octant
            # biomes straddle the outer/inner boundary. Both chart IDs show
            # the physically connected complex, avoiding a false black wing.
            extent=[(x,z) for x,z in columns]
            extent.extend((p[0],p[2]) for p in anchors)
            x0=max(0,(min(p[0] for p in extent)-8)//32*32)
            z0=max(0,(min(p[1] for p in extent)-8)//32*32)
            x1=min(self.size,((max(p[0] for p in extent)+9+31)//32)*32)
            z1=min(self.size,((max(p[1] for p in extent)+9+31)//32)*32)
            return x0,z0,x1-x0,z1-z0,columns

        out=area('map/map_world',-1,0,0,self.size,self.size,visible)
        for name,(cx,cz) in CENTERS.items():
            bounds=getattr(self,'exterior_chart_bounds',{}).get(name)
            if bounds:
                x0,z0,x1,z1=bounds;width,depth=x1-x0,z1-z0
            else:
                x0,z0=max(0,cx-145),max(0,cz-145);width,depth=min(290,self.size-x0),min(290,self.size-z0)
            for biome in (STYLES[name][5],TOWN_BIOMES[name]):
                out.update(area(f'map/map_biome{biome}',biome,x0,z0,width,depth,surface_charts.get(biome,visible)))
            x0,z0,width,depth,columns=dungeon_chart(self.poi[name],list(getattr(self,'dungeon_chart_anchors',{}).get(name,()))+[tuple(p)for e in getattr(self,'dungeon_expeditions',{}).get('expeditions',[])if e['region']==name for p in e.get('flow_added_floor',[])])
            for biome in (DUNGEON_BIOMES[name],INNER_BIOMES[name]):
                out.update(area(f'map/map_biome{biome}',biome,x0,z0,width,depth,columns))
        for key,center in (('starting_town',LANTERN),('headquarters',GAIA)):
            biome=self.local_map_ids[key]
            out.update(area(f'map/map_biome{biome}',biome,center[0]-80,center[1]-100,160,180,surface_charts.get(biome,visible)))
        castle_points={'dungeon_gate':self.castle['entrance'],'inner_arrival':self.castle['arrival'],
                       'inner_boss':self.castle['boss'],'inner_exit':self.castle['exit'],'inner_treasure':self.castle['cache'],
                       'inner_enemies':self.castle['patrol'],'inner_gate':self.castle['gate']}
        x0,z0,width,depth,columns=dungeon_chart(castle_points)
        out.update(area('map/map_biome184',184,x0,z0,width,depth,columns))
        x0,z0,width,depth,columns=fall_cave_chart(self)
        biome=self.local_map_ids['opening_cave']
        out.update(area(f'map/map_biome{biome}',biome,x0,z0,width,depth,columns))
        return out

    def chunk(self,cx,cz):
        # Native loader accepts absent empty layers. Keep only layers that can
        # contain solid terrain, carved galleries or authored roofs.
        top=max(self.surface[x,z][0] for x in range(cx*16,cx*16+16) for z in range(cz*16,cz*16+16))
        top=max(top,getattr(self,'_chunk_tops',{}).get((cx,cz),top))
        stream=io.BytesIO()
        with zipfile.ZipFile(stream,'w',compression=zipfile.ZIP_DEFLATED,compresslevel=6) as archive:
            for layer in range(6,top//16+1):
                words=[self.voxel(cx*16+x,layer*16+y,cz*16+z) for x in range(16) for y in range(16) for z in range(16)]
                header=struct.pack('<Bi8B',7,-1 if any(w&255 for w in words) else 0,*self.biome_octants(cx,cz,layer))
                archive.writestr(fixed_entry(f'y{layer}.dat'),header+struct.pack('<4096I',*words),compresslevel=6)
        return stream.getvalue()

    def export(self,directory):
        directory=Path(directory); directory.mkdir(parents=True,exist_ok=True)
        terrain=[h for p,(h,t) in self.surface.items() if t!=246 and p not in self.building_footprint]
        report={'author':'By RetchERezzed','size':self.size,'floor':FLOOR,'start':self.start,'centers':CENTERS,
                'outdoor_exploration':self.outdoor_exploration,'jump_sections':self.jump_sections,'environment_details':self.environment_details,
                'landscape_landmarks':self.landscape_landmarks,
                'world_secrets':self.world_secrets,
                'natural_hops':self.natural_hops,
                'gaia_design':self.gaia_design,'visibility_design':self.visibility_design,'pier_approach_repair':self.pier_approach_repair,'poi':self.poi,'quest_points':self.quest_points,'castle':self.castle,'landmarks':self.landmarks,
                'buildings':self.buildings,'extra_sites':self.extra_sites,'harbors':self.harbors,'owl_roosts':self.owl_roosts,'trees':self.trees,'outdoor_relief_ratio':sum(h!=FLOOR for h in terrain)/len(terrain),
                'route_tiles':len(self.routes),'bridge_tiles':len(self.bridge_cells),'ramps':len(self.ramps),
                'independent_region_paths':self.independent_region_paths(),
                'native_validation':'Pending Windows collision, camera, roof cutaway and gameplay checks'}
        (directory/'seamless_geometry.json').write_text(json.dumps(report,indent=2),encoding='utf-8')
        export_fall_cave(self,directory)
        return report


def build_world(source,output,export,*,world_factory=None):
    source,output=Path(source),Path(output)
    if source.resolve()==output.resolve():
        raise ValueError('Input overwrite prohibited')
    original=hashlib.sha256(source.read_bytes()).hexdigest()
    if original!=EXPECTED_BASE_SHA256:
        raise ValueError('Unsupported original field.dat; refusing world build')
    world=(world_factory or SeamlessWorld)()
    world._chunk_tops={}
    for (x,y,z),value in world.blocks.items():
        if value&255:
            key=x//16,z//16
            world._chunk_tops[key]=max(y,world._chunk_tops.get(key,0))
    config=(f'Wrap=False\r\nBounds.Left=0\r\nBounds.Right={world.size//16-1}\r\nBounds.Top=0\r\nBounds.Bottom={world.size//16-1}\r\n'
            f'InitialFocusPos.X={LANTERN[0]+.5}\r\nInitialFocusPos.Y={FLOOR+1}.0\r\nInitialFocusPos.Z={LANTERN[1]+.5}\r\nDatGenID=Empty\r\n').encode()
    chunks={(x,z):world.chunk(x,z) for x,z in itertools.product(range(world.size//16),repeat=2)}
    final=write_world(output,config,chunks,world.atlas())
    report=world.export(export)
    if hashlib.sha256(source.read_bytes()).hexdigest()!=original:
        raise RuntimeError('Original source changed while building')
    return {'source_sha256':original,'sha256':hashlib.sha256(final).hexdigest(),'chunks':len(chunks),
            'buildings':len(world.buildings),'size':world.size,'outdoor_relief_ratio':report['outdoor_relief_ratio']}
