import sys
import unittest
from pathlib import Path
from types import SimpleNamespace

ROOT = Path(__file__).resolve().parents[1]
sys.path.insert(0, str(ROOT / 'prototype_v010/tools'))
from campaign_mounts import BASIC, OFFERS, HOMES, owned, stable_steps, add_quintar_exit_gift, VISITED_GAIA, GIFT_LINES, NAN_ARRIVAL_LINES
from campaign_data import QUEST
from entity_authoring import entity
from simulate_rc5_playthrough import Replay


def customer(gold=0, flags=(), region=None):
    npc = entity(103200, (1, 229, 1), 'Stable', 'Keeper', stable_steps(region), 'Actor/Npc_OldManA')
    mod = dict(Version='1.0', Entities=[npc], Items=[], Equipment=[], Monsters=[], Troops=[], Abilities=[],
               System=dict(TeleportPoints=[dict(Coord=dict(X=1, Y=229, Z=1))], StartingLoot=[]))
    replay = Replay(mod, SimpleNamespace(index={(0, 0): 0}), [])
    replay.walk = lambda *args, **kwargs: None
    replay.gold = gold
    replay.flags = dict.fromkeys(flags, True)
    return replay


class QuintarPurchases(unittest.TestCase):
    def test_stables_do_not_offer_or_grant_the_automatic_gift(self):
        locked = customer()
        locked.talk('Stable')
        self.assertFalse(locked.flags.get(BASIC))
        rider = customer(flags=[BASIC])
        rider.talk('Stable', 1)
        self.assertTrue(rider.flags[BASIC])
        self.assertEqual((rider.mount, rider.gold), (1, 0))

    def test_first_arrival_walks_nan_then_keeper_and_grants_original_provisions_once(self):
        import copy
        from campaign_data import STARTING_GOLD, SUPPLY_IDS, SCROLL_ID
        rider=customer()
        row=rider.npcs['Stable'];row['NpcData']['Key']='THS_QuintarStable_0'
        mod={'Entities':[row]}
        inside=dict(XNeg=485.5,YNeg=132.75,ZNeg=542.,XPos=489.5,YPos=135.5,ZPos=544.5)
        outside={**inside,'ZNeg':546.,'ZPos':548.}
        route={'trigger_bounds':inside,'enter_waypoints':[(487,133,543),(489,133,543),(489,133,534),(487,133,534)],
               'exit_waypoints':[(487,133,534),(489,133,534),(489,133,542),(487,133,542),(487,133,547)]}
        add_quintar_exit_gift(mod,keeper=(491,133,549),inside_bounds=inside,exit_bounds=outside,arrival_walk=route)
        event=next(p for p in row['NpcData']['Pages'] if p['TriggerType']==1)
        self.assertEqual(event['Context'],2)
        actions=event['Actions'][0]['Data']['ConditionActionsTrue']
        moves=[a for a in actions if a['ActionType']==34]
        self.assertEqual(len(moves),len(route['enter_waypoints'])+len(route['exit_waypoints']))
        self.assertTrue(all(a['Data']['WaitType']==1 and not a['Data']['CollisionFree'] and a['Data']['Speed']==.08 for a in moves))
        self.assertFalse(any(a['ActionType'] in (14,23,42,51,53) for a in actions))
        self.assertTrue(all(a['Data']['NpcKey']=='HS_HeadquartersSteward' for a in actions if a['ActionType']==65))
        gift_at=next(i for i,a in enumerate(actions) if a['ActionType']==6 and a['Data']['VariableKey']==BASIC)
        self.assertGreater(gift_at,max(i for i,a in enumerate(actions) if a['ActionType']==34))
        self.assertEqual(actions[gift_at+1]['Data']['MountType'],1)
        def run_scene():
            from entity_authoring import cond_default
            event_row=copy.deepcopy(row);event_row['NpcData']['Pages']=[copy.deepcopy(event)]
            event_row['NpcData']['Pages'][0]['Condition']=cond_default()
            def strip(steps):
                result=[]
                for a in steps:
                    if a['ActionType'] in (4,34,48,60):continue
                    if a['ActionType']==3:
                        for field in ('ConditionActionsTrue','ConditionActionsFalse'):a['Data'][field]=strip(a['Data'][field])
                    result.append(a)
                return result
            event_row['NpcData']['Pages'][0]['Actions']=strip(event_row['NpcData']['Pages'][0]['Actions'])
            rider.npcs={'Stable':event_row};rider.talk('Stable')
        run_scene()
        self.assertEqual([r['text'] for r in rider.log if r['event']=='dialogue'],list(NAN_ARRIVAL_LINES)+list(GIFT_LINES))
        self.assertTrue(rider.flags[BASIC]);self.assertTrue(rider.flags[QUEST]);self.assertTrue(rider.flags[VISITED_GAIA])
        self.assertEqual((rider.mount,rider.gold),(1,STARTING_GOLD))
        expected={(1,SUPPLY_IDS[0]):4,(1,SUPPLY_IDS[1]):2,(1,SUPPLY_IDS[2]):1,(1,SCROLL_ID):4}
        self.assertEqual(dict(rider.loot),expected)
        rider.mount=0;rider.log.clear();run_scene()
        self.assertEqual((rider.mount,rider.gold),(0,STARTING_GOLD));self.assertEqual(dict(rider.loot),expected)
        self.assertFalse(any(r['event']=='dialogue' for r in rider.log))

    def test_every_appearance_is_paid_once_then_free_at_any_stable(self):
        for i, (kind, _, cost, _, _) in enumerate(OFFERS):
            with self.subTest(kind=kind):
                rider = customer(cost, [BASIC], HOMES[kind])
                rider.talk('Stable', 2, i + 10, 1)
                self.assertEqual((rider.gold, rider.mount), (0, kind))
                self.assertTrue(rider.flags[owned(kind)])
                rider.talk('Stable', 3)
                self.assertEqual(rider.mount, 0)
                rider.talk('Stable', 2, i + 10, 1)
                self.assertEqual((rider.gold, rider.mount), (0, kind))

    def test_gift_uses_supplied_tree_positions_and_world_boxes(self):
        import copy
        row=customer().npcs['Stable'];row['NpcData']['Key']='THS_QuintarStable_0'
        for keeper in ((30,17,50),(410,157,620)):
            mod={'Entities':[copy.deepcopy(row)]}
            x,y,z=keeper
            inside=dict(XNeg=x-5.5,YNeg=y-.25,ZNeg=z-7.,XPos=x-1.5,YPos=y+2.5,ZPos=z-4.5)
            outside={**inside,'ZNeg':z-3.,'ZPos':z-1.}
            route={'trigger_bounds':inside,'enter_waypoints':[(x-4,y,z-6),(x-4,y,z-10)],'exit_waypoints':[(x-4,y,z-10),(x-4,y,z-2)]}
            result=add_quintar_exit_gift(mod,keeper=keeper,inside_bounds=inside,exit_bounds=outside,arrival_walk=route)
            self.assertEqual(tuple(result['Coord'][a] for a in 'XYZ'),keeper)
            for p in result['NpcData']['Pages']:
                if p['TriggerType']!=1:continue
                expected=inside
                absolute={field:value+keeper['XYZ'.index(field[0])]+.5 for field,value in p['TriggerProximityBox'].items()}
                self.assertEqual(absolute,expected)
            animal=next(r for r in mod['Entities'] if r['NpcData']['Key']=='THS_QuintarGiftMount')
            self.assertEqual(tuple(animal['Coord'][a] for a in 'XYZ'),(x-1,y,z))

    def test_declines_and_insufficient_gold_never_charge_or_grant_ownership(self):
        for i, (kind, _, cost, _, _) in enumerate(OFFERS):
            rider = customer(cost, [BASIC], HOMES[kind])
            rider.talk('Stable', 2, i + 10, 0)
            self.assertEqual(rider.gold, cost)
            self.assertFalse(rider.flags.get(owned(kind)))
            poor = customer(cost - 1, [BASIC], HOMES[kind])
            with self.assertRaisesRegex(ValueError, 'cannot afford'):
                poor.talk('Stable', 2, i + 10, 1)
            self.assertEqual(poor.gold, cost - 1)
            self.assertFalse(poor.flags.get(owned(kind)))

    def test_uniform_cosmetic_prices_and_distinct_regional_homes(self):
        self.assertEqual([row[2] for row in OFFERS], [100]*6)
        self.assertEqual({row[0] for row in OFFERS}, {8,10,11,12,13,14})
        self.assertEqual(set(HOMES),{row[0] for row in OFFERS})
        self.assertEqual(len(set(HOMES.values())),6)
        self.assertTrue(all(not row[4] for row in OFFERS))
        self.assertEqual(len({row[3] for row in OFFERS}),1)

    def test_unowned_skin_sold_only_in_its_home_region_and_owned_rides_everywhere(self):
        for i,(kind,_,cost,_,_) in enumerate(OFFERS):
            wrong=next(home for home in HOMES.values() if home!=HOMES[kind])
            outsider=customer(cost,[BASIC],wrong)
            with self.assertRaisesRegex(ValueError,'offers'):
                outsider.talk('Stable',2,10+i,1)
            self.assertEqual(outsider.gold,cost)
            self.assertFalse(outsider.flags.get(owned(kind)))
            buyer=customer(cost,[BASIC],HOMES[kind])
            buyer.talk('Stable',2,10+i,1)
            saved=dict(buyer.flags)
            for region in (None,wrong,HOMES[kind]):
                visitor=customer(0,saved,region)
                visitor.talk('Stable',2,10+i,1)
                self.assertEqual((visitor.mount,visitor.gold),(kind,0))

    def test_generated_stables_have_six_unique_regional_catalogs(self):
        from campaign_events import issue_chart, npc
        from travel_overworld import travel_entities
        from world_preview import Overworld, coord
        layout=Overworld()
        rows=travel_entities(layout,[],issue_chart,coord,npc)
        stables=[r for r in rows if r.get('NpcData') and r['NpcData']['Key'].startswith('THS_QuintarStable_')]
        regions=[site.realm for site in layout.travel.entries if site.kind in ('Headquarters','Town','Waystation')]
        self.assertEqual(len(stables),9)
        seen={kind:[] for kind,*_ in OFFERS}
        for row,region in zip(stables,regions):
            for i,(kind,_,cost,*_) in enumerate(OFFERS):
                buyer=customer(cost,[BASIC])
                buyer.npcs={'Stable':row}
                if HOMES[kind]==region:
                    buyer.talk('Stable',2,10+i,1)
                    self.assertEqual((buyer.mount,buyer.gold),(kind,0))
                    seen[kind].append(region)
                else:
                    with self.assertRaisesRegex(ValueError,'offers'):
                        buyer.talk('Stable',2,10+i,1)
        self.assertEqual(seen,{kind:[home] for kind,home in HOMES.items()})


if __name__ == '__main__':
    unittest.main()
