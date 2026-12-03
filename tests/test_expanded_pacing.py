import unittest
from expanded_pacing import WalkingGraph, PacingReplay, aggro_distance, contact_candidates, native_level
from collections import Counter


class TinyWorld:
    routes = set()
    ramps = {(1, 1, 0)}
    def walk_positions(self): return {(0, 1, 0), (1, 1, 0), (2, 2, 0), (3, 2, 0)}
    def voxel(self, x, y, z): return (1 << 12) | 112 if (x, y, z) in self.ramps else 0


class ExpandedPacingTests(unittest.TestCase):
    def test_native_weak_enemy_aggro_reduction_and_cutoff(self):
        spec = {'AggroDist': 2, 'RunsAway': False}
        self.assertEqual(aggro_distance(spec, 2, 6), 2)
        self.assertEqual(aggro_distance(spec, 2, 7), 1.5)
        self.assertEqual(aggro_distance(spec, 2, 12), 0)
        self.assertEqual(aggro_distance(spec, 2, 12, True), 2)

    def test_native_thresholds_are_cumulative(self):
        data={'xp_thresholds':{'1':{'cumulative':0},'2':{'cumulative':150},'3':{'cumulative':350}}}
        self.assertEqual(native_level(149,data),1)
        self.assertEqual(native_level(150,data),2)
        self.assertEqual(native_level(350,data),3)

    def test_directed_tread_route_and_closed_gate(self):
        world=TinyWorld();gate={'Coord':dict(X=1,Y=1,Z=0),'DoorData':{'RequiredGlobalFlag':'open'}}
        graph=WalkingGraph(world,[gate])
        with self.assertRaises(ValueError):graph.path((0,1,0),(3,2,0),{},False)
        self.assertEqual(graph.path((0,1,0),(3,2,0),{'open':True},False),
                         ((0,1,0),(1,1,0),(2,2,0),(3,2,0)))

    def test_required_jump_is_rejected(self):
        world=TinyWorld();world.ramps=set();graph=WalkingGraph(world,[])
        with self.assertRaises(ValueError):graph.path((0,1,0),(3,2,0),{},False)

    def test_surface_cannot_contact_distant_underground_spark(self):
        spark={'ID':1,'Coord':dict(X=0,Y=1,Z=0),'SparkData':{'SparkID':1}}
        spec={1:{'AggroDist':2,'WanderRadius':1}}
        self.assertEqual(contact_candidates([(0,21,0)],[spark],spec,TinyWorld()),[])

    def test_wall_blocks_line_of_sight(self):
        spark={'ID':1,'Coord':dict(X=0,Y=1,Z=0),'SparkData':{'SparkID':1}}
        spec={1:{'AggroDist':2,'WanderRadius':1}}
        world=TinyWorld();world.voxel=lambda x,y,z: 9 if x==1 else 0
        self.assertEqual(contact_candidates([(2,1,0)],[spark],spec,world),[])

    def test_visible_second_approach_is_not_hidden_by_blocked_closest(self):
        spark={'ID':1,'Coord':dict(X=0,Y=1,Z=0),'SparkData':{'SparkID':1}}
        spec={1:{'AggroDist':2,'WanderRadius':1}}
        world=TinyWorld();world.voxel=lambda x,y,z:9 if x==1 else 0
        contacts=contact_candidates([(2,1,0),(0,1,3)],[spark],spec,world)
        self.assertEqual(len(contacts),1)
        self.assertEqual(contacts[0][0],1)

    def test_recovery_uses_carried_supplies_without_remote_spending(self):
        run=PacingReplay.__new__(PacingReplay)
        run.loot=Counter({(1,1800):2,(1,1803):1,(1,1801):1})
        run.supply_shortfalls=0;run.supply_used=Counter();run.gold=100
        run.consume_recovery(50,10)
        self.assertEqual(run.gold,100)
        self.assertEqual(run.loot[1,1800],1)
        self.assertEqual(run.loot[1,1803],1)
        self.assertEqual(run.loot[1,1801],0)
        run.consume_recovery(250,20)
        self.assertEqual(run.loot[1,1803],0)
        self.assertEqual(run.supply_shortfalls,1)


if __name__=='__main__':unittest.main()
