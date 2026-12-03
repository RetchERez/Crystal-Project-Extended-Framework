"""Full-size square geography with distinct native regional dungeon architecture."""
from pathlib import Path
import json
from zoned_world import ZonedWorld
from seamless_world import CENTERS


def extend_section_bounds(world):
    """Keep fifteen stable sections while covering the new east/south coast."""
    spec=world.world_zones
    for identifier,bounds in ((11,[1024,0,world.size-1,1023]),(12,[0,1024,world.size-1,world.size-1])):
        row=next(z for z in spec['zones']if z['id']==identifier)
        if bounds not in row['rectangles_xz']:row['rectangles_xz'].append(bounds)
    for expedition in world.dungeon_expeditions['expeditions']:
        identifier=2+list(CENTERS).index(expedition['region'])
        rule=next(r for r in spec['height_overrides']if r['zone_id']==identifier and r['min_foot_y']==103)
        rule['bounds_xz']=list(expedition['height_override']['bounds_xz'])
    return spec


class GrandWorld(ZonedWorld):
    def __init__(self):
        super().__init__()
        self.finish_architecture()

    def finish_architecture(self):
        from dungeon_architecture import add_dungeon_architecture
        from coastal_expansion import expand_coast
        add_dungeon_architecture(self)
        expand_coast(self)
        extend_section_bounds(self)
        self.exterior_chart_bounds=self._exterior_bounds()
        self.dungeon_chart_anchors=self._dungeon_chart_anchors()

    def export(self,directory):
        report=super().export(directory)
        report.update(dungeon_architecture=self.dungeon_architecture,coastal_expansion=self.coastal_expansion)
        report['layout']='1408-square world with five additional coastal exploration areas and eight distinct dungeon architectures.'
        directory=Path(directory)
        (directory/'seamless_geometry.json').write_text(json.dumps(report,indent=2)+'\n',encoding='utf8')
        return report
