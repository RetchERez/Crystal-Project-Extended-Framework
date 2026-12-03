"""Negative controls for semantic QA, including legitimate detached crowns."""
from pathlib import Path
import sys
import unittest

ROOT=Path(__file__).resolve().parents[1]
sys.path.insert(0,str(ROOT/'prototype_v010/tools'))
from architecture_audit import audit_architecture, audit_visibility
from seamless_world import word


class SmallWorld:
    size=8
    def __init__(self):
        self.surface={(x,z):(0,9) for x in range(8) for z in range(8)}
        self.blocks={};self.buildings=[];self.trees=[];self.bridge_cells=set()
    def voxel(self,x,y,z):
        if not (0<=x<8 and 0<=z<8 and 0<=y<256):return 0
        return self.blocks.get((x,y,z),word(self.surface[x,z][1]) if y==0 else 0)


MATERIALS={str(t):{'Name':str(t),'Collides':t!=82,'IsLiquid':t==246,
                  'IsWindow':False,'MaxVariant':0,'Visible':True} for t in (9,49,50,82,246)}


class ArchitectureAuditTests(unittest.TestCase):
    def errors(self,world):
        return {e['check'] for e in audit_architecture(world,MATERIALS)['errors']}

    def test_supported_canopy_and_trunkless_ground_bush_are_valid(self):
        w=SmallWorld()
        for y in range(1,5):w.blocks[3,y,3]=word(49)
        for x in range(1,6):w.blocks[x,4,3]=word(50)
        w.blocks[6,1,6]=word(82)
        self.assertFalse(self.errors(w))

    def test_single_stray_tile_is_rejected(self):
        w=SmallWorld();w.blocks[3,4,3]=word(9)
        self.assertIn('anchored_components',self.errors(w))

    def test_whole_floating_slab_is_rejected_without_singletons(self):
        w=SmallWorld()
        for x in range(2,6):
            for z in range(2,6):w.blocks[x,4,z]=word(9)
        result=audit_architecture(w,MATERIALS)
        self.assertEqual(result['counts']['unanchored_components'],1)
        self.assertIn('anchored_components',{e['check'] for e in result['errors']})

    def test_water_does_not_anchor_a_floating_support(self):
        w=SmallWorld();w.surface={(x,z):(0,246) for x in range(8) for z in range(8)}
        w.blocks[3,1,3]=word(49)
        self.assertIn('anchored_components',self.errors(w))

    def test_legal_material_id_with_illegal_variant_is_rejected(self):
        w=SmallWorld();w.blocks[3,1,3]=word(9,variant=1)
        self.assertIn('legal_variant',self.errors(w))

    def test_noncolliding_decoration_cannot_be_a_land_floor(self):
        w=SmallWorld();w.surface[3,3]=(0,82)
        self.assertIn('solid_land_surface',self.errors(w))

    def visibility_world(self,indoor=False):
        w=SmallWorld()
        keys=('town','dungeon_gate','secondary_entrance','field1','field2','field3')
        w.poi={'test':{key:(3,133,3) for key in keys}}
        w.extra_sites=[];w.harbors=[]
        w.independent_region_paths=lambda:{'test':{'main':[(3,133,3)],'secondary':[(3,133,3)]}}
        for x in (3,4):w.blocks[x,135,4]=word(9,indoor=indoor)
        if indoor:w.blocks[3,140,3]=word(9,indoor=True)
        return w

    def test_default_side_foreground_wall_is_detected(self):
        result=audit_visibility(self.visibility_world(),MATERIALS)
        self.assertFalse(result['passed'])
        self.assertEqual(len(result['raw_fully_blocked_targets']),8)

    def test_indoor_cutaway_dependency_is_counted_explicitly(self):
        result=audit_visibility(self.visibility_world(indoor=True),MATERIALS)
        self.assertTrue(result['passed'])
        self.assertEqual(result['native_indoor_cutaway_dependent_rays'],24)


    def test_flagged_foreground_wall_does_not_activate_cutaway_by_itself(self):
        w=self.visibility_world(indoor=True);del w.blocks[3,140,3]
        self.assertFalse(audit_visibility(w,MATERIALS)['passed'])


if __name__=='__main__':unittest.main()
