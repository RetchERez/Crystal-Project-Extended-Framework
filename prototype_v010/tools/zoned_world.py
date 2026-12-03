"""Build linked RPG sections from the guarded native geography template."""
from pathlib import Path
import json
from seamless_world import SeamlessWorld,CENTERS,DUNGEON_BIOMES


class ZonedWorld(SeamlessWorld):
    def __init__(self):
        super().__init__()
        from world_zones import build_world_zones
        from dungeon_expeditions import build_dungeon_expeditions
        from mount_exploration import build_mount_exploration
        build_world_zones(self)
        build_dungeon_expeditions(self)
        build_mount_exploration(self)
        self.exterior_chart_bounds=self._exterior_bounds()
        self.dungeon_chart_anchors=self._dungeon_chart_anchors()

    def _dungeon_chart_anchors(self):
        # Both native cave chart IDs must show all side rooms and the full
        # descent, rather than clipping new wings to the old boss anchors.
        return {row['region']:tuple({tuple(p) for path in row['paths'].values() for p in path}
                    |{tuple(room['center']) for room in row['rooms']})
                for row in self.dungeon_expeditions['expeditions']}

    def surface_charts(self,visible):
        # Native GetMapAt chooses highest terrain, then the lowest biome ID
        # for a tie. Full overlapping rectangles therefore hide later towns.
        # Give every surface column to its actual local biome; map_world
        # retains the complete contiguous overview and all coastal scenery.
        from seamless_world import STYLES,TOWN_BIOMES
        charts={biome:{}for biome in (158,183,*TOWN_BIOMES.values(),*[r[5]for r in STYLES.values()])}
        for (x,z),value in visible.items():
            biome=self.biome_at(x,self.surface[x,z][0]+1,z)
            if biome not in charts:biome=STYLES[self.region_at(x,z)][5]
            charts[biome][x,z]=value
        return charts

    def section_at(self,point):
        from world_zones import zone_at
        return zone_at(self,(point[0]+.5,point[1],point[2]+.5))

    def biome_at(self,x,y,z):
        for expedition in getattr(self,'dungeon_expeditions',{}).get('expeditions',[]):
            rule=expedition['height_override'];left,top,right,bottom=rule['bounds_xz']
            # Native chunks sample each8x8x8 octant at its centre. Cover the
            # whole octant containing a room edge, even when its sample lies
            # just outside the carved footprint. The height cap stays below
            #116, so nearby coastal surface water keeps its exterior biome.
            left,top=(left//8)*8,(top//8)*8
            right,bottom=(right//8+1)*8-1,(bottom//8+1)*8-1
            if rule['min_foot_y']<=y<=rule['max_foot_y'] and left<=x<=right and top<=z<=bottom:
                return DUNGEON_BIOMES[expedition['region']]
        return super().biome_at(x,y,z)

    def _exterior_bounds(self):
        # Region charts must include their coastal water and mount discoveries,
        # rather than retaining the old fixed290tile crop around each town.
        extents=[[self.size,self.size,0,0] for _ in CENTERS]
        for x in range(self.size):
            for z in range(self.size):
                row=extents[self.regions[x*self.size+z]]
                row[0]=min(row[0],x);row[1]=min(row[1],z)
                row[2]=max(row[2],x+1);row[3]=max(row[3],z+1)
        return {name:(max(0,b[0]-8),max(0,b[1]-8),min(self.size,b[2]+8),min(self.size,b[3]+8))
                for name,b in zip(CENTERS,extents)}

    def export(self,directory):
        report=super().export(directory)
        for name in ('world_zones','dungeon_expeditions','mount_exploration','exterior_chart_bounds'):
            report[name]=getattr(self,name)
        directory=Path(directory)
        report['layout']='Fifteen linked RPG sections, with native road fades and water/air-preserving boundary fades.'
        report['traversal_budget']=self.mount_exploration['traversal_budget']
        (directory/'seamless_geometry.json').write_text(json.dumps(report,indent=2)+'\n',encoding='utf-8')
        return report
