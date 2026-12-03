import sys
from pathlib import Path
import unittest
sys.path.insert(0,str(Path(__file__).resolve().parents[1]/'prototype_v010/tools'))
from passage_width_audit import cross_section_width


class PassageWidthNegativeControls(unittest.TestCase):
    def corridor(self,width):
        class World:
            def is_walkable(self,p):return p[1]==1 and 0<=p[0]<width and 0<=p[2]<8
        return World()

    def test_one_tile_bfs_route_is_not_a_broad_corridor(self):
        self.assertEqual(cross_section_width(self.corridor(1),(0,1,3),(0,1)),1)

    def test_two_tile_corridor_is_measured_as_two(self):
        self.assertEqual(cross_section_width(self.corridor(2),(0,1,3),(0,1)),2)

    def test_three_tile_corridor_includes_both_sides(self):
        self.assertEqual(cross_section_width(self.corridor(3),(1,1,3),(0,1)),3)


if __name__=='__main__':unittest.main()
