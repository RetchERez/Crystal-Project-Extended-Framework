"""Native travel records must match exact authored pads and have safe returns."""
import copy,sys,unittest
from pathlib import Path
from types import SimpleNamespace
sys.path.insert(0,str(Path(__file__).resolve().parents[1]/'prototype_v010/tools'))

class ZoneTransitionAuthoringTests(unittest.TestCase):
    def world(self):
        links=[]
        for i,(a,b,source,arrival) in enumerate(((0,10,[10,133,20],[40,133,50]),(10,0,[40,133,44],[10,133,26]))):
            links.append(dict(id='road_'+str(i),npc_key='THS_ZoneExit_'+str(i),from_zone_id=a,to_zone_id=b,
                source=source,arrival=arrival,facing=2,reverse_npc_key='THS_ZoneExit_'+str(1-i),
                trigger_bounds=dict(XNeg=source[0]-2,XPos=source[0]+3,YNeg=132,YPos=138,ZNeg=source[2],ZPos=source[2]+1)))
        return SimpleNamespace(world_zones=dict(links=links,transition=dict(arrival_grace_marker='HS_ZoneArrivalGrace')),
            is_walkable=lambda p:p[1]==133,biome_at=lambda *p:175)

    def test_native_links_use_final_spawn_offsets_and_nonblocking_proximity(self):
        from campaign_zone_transitions import add_zone_transitions
        world=self.world();mod={'Entities':[]}
        report=add_zone_transitions(mod,world)
        self.assertEqual(len(report),2)
        for link,row in zip(world.world_zones['links'],mod['Entities']):
            npc=row['NpcData'];outfit=npc['Outfits'][0];page=npc['Pages'][0]
            self.assertIsNone(outfit['TextureKey']);self.assertIsNone(outfit['VoxelID'])
            self.assertEqual(outfit['PlayerCollision'],0);self.assertTrue(outfit['KeepSpawned'])
            self.assertEqual((page['TriggerType'],page['Context']), (1,0))
            for key,bound in link['trigger_bounds'].items():
                self.assertEqual(page['TriggerProximityBox'][key],bound-link['source']['XYZ'.index(key[0])]-.5)
            warp=next(a for a in page['Actions'] if a['ActionType']==51)
            self.assertEqual([warp['Data']['Offset'][a]+row['Coord'][a] for a in 'XYZ'],link['arrival'])
            self.assertEqual(warp['Data']['PostMoveFacing'],link['facing'])
            flags=[a['Data'] for a in page['Actions'] if a['ActionType']==6]
            self.assertEqual([(a['VariableKey'],a['Flag']) for a in flags],[('HS_ZoneArrivalGrace',True),('HS_ZoneArrivalGrace',False)])
            self.assertLess(page['Actions'].index(warp),next(i for i,a in enumerate(page['Actions']) if a['ActionType']==6))
            self.assertFalse(any(a['ActionType'] in (1,14,27) for a in page['Actions']))

    def test_rejects_unsafe_arrival_or_reverse_link_before_mutating_mod(self):
        from campaign_zone_transitions import add_zone_transitions
        for failure in ('unsafe','reverse','bounce','occupied'):
            world=self.world();mod={'Entities':[dict(ID=88,Coord=dict(X=70,Y=133,Z=80),NpcData=None)]}
            if failure=='unsafe':world.is_walkable=lambda p:False
            elif failure=='reverse':world.world_zones['links'][0]['reverse_npc_key']='missing'
            elif failure=='bounce':world.world_zones['links'][0]['arrival']=[40,133,44]
            else:mod['Entities'][0]['Coord']=dict(zip('XYZ',world.world_zones['links'][0]['source']))
            before=copy.deepcopy(mod)
            with self.assertRaises(ValueError):add_zone_transitions(mod,world)
            self.assertEqual(mod,before)

    def test_reapplying_is_idempotent_and_connected_template_is_unchanged(self):
        from campaign_zone_transitions import add_zone_transitions
        world=self.world();mod={'Entities':[]}
        add_zone_transitions(mod,world);before=copy.deepcopy(mod)
        self.assertEqual(add_zone_transitions(mod,world),[]);self.assertEqual(mod,before)
        template=SimpleNamespace();self.assertEqual(add_zone_transitions(mod,template),[])

if __name__=='__main__':unittest.main()
