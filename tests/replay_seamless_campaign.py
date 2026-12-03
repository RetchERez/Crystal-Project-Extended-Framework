"""Model quest progress in the real connected layout; combat uses native trace evidence."""
import csv
import json
from pathlib import Path
import sys
sys.path.insert(0,str(Path(__file__).resolve().parents[1]/'prototype_v010/tools'))
from campaign_data import lore,QUEST,FINALE_WON,FINALE_OPEN,read_database
from campaign_player import PLAYER_COMMITTED,PLAYER_NAMED
from campaign_region_quests import REPLAY as ACTIVITIES
from campaign_radiant import JOB,ACTIVE,DONE
from seamless_sidequests import REPLAY as SIDEQUESTS
from seamless_world import SeamlessWorld
from simulate_rc5_playthrough import Replay,coords
from voxel_world import WorldVoxelData


def main():
    stage=Path(sys.argv[1]);game=Path(sys.argv[2]);ending=sys.argv[3]
    mod=json.loads((stage/'mod.json').read_text(encoding='utf-8'))
    world=WorldVoxelData(stage/'hollowstar.dat');layout=SeamlessWorld()
    trace=list(csv.reader((stage.parent/'final_pass_20261118/Campaign_Trace.txt').read_text(encoding='utf-8-sig').splitlines()))
    battles=[(int(slot),int(level),int(attempt),won=='True',int(turns),int(gold),','.join(name))
             for marker,slot,level,attempt,won,turns,gold,*name in (r for r in trace if r and r[0]=='TRACE_BATTLE')]
    growth=[int(r[1]) for r in trace if r and r[0]=='TRACE_GROWTH']
    replay=Replay(mod,world,battles,stock_items=read_database(game,'item'),active_jobs=(11,17,19),growth=growth)
    seen=layout.reachable(layout.start)
    destinations=set()
    def walk(destination,near=False):
        x,y,z=destination
        candidates={(x,y,z)} if not near else {(x+dx,y+dy,z+dz) for dx,dz in ((0,1),(1,0),(0,-1),(-1,0)) for dy in (0,-1,1)}
        if not candidates&seen:raise ValueError('No no-jump approach to '+str(destination))
        replay.pos=next(iter(candidates&seen));destinations.add(destination)
    replay.walk=walk
    replay.flags.update({PLAYER_COMMITTED:True,PLAYER_NAMED:True,'HS_TitleArrival':True})
    replay.talk('HS_Ledger')
    replay.talk('HS_HeadquartersSteward',1)
    for job in range(24):replay.talk(f'HS_Hero_{job:02d}',1)
    for visits in ACTIVITIES.values():
        for key,answers in visits:replay.talk(key,*answers)
    for visits in SIDEQUESTS.values():
        for key,answers in visits:replay.talk(key,*answers)
    replay.talk('HS_CourtResident_0',1)
    replay.talk('THS_Resident_Duskwater_5_1')
    replay.talk('HS_CourtResident_2')
    replay.talk('THS_Discovery_Owl')
    replay.talk('HS_GaiaCompanion_23',1 if ending=='record' else 2)
    replay.talk('HS_GaiaCompanion_09',1)
    # Twenty-four repeatable requests are separately tested; exercise the full
    # real Nan/target integration here and prove a second claim pays nothing.
    replay.talk('HS_HeadquartersSteward',2,1,1)
    job=replay.variables[2,JOB];region=layout.extra_sites[(job-1)//3]['region']
    replay.talk('THS_ExtraSite_'+region)
    replay.talk('HS_HeadquartersSteward',2,2,1)
    after=replay.gold,replay.loot.copy()
    replay.talk('HS_HeadquartersSteward',2,2)
    assert (replay.gold,replay.loot)==after
    realms=list(lore()['realms'])
    for slot,*_ in battles:
        if slot<16:
            if slot%2:replay.talk(f'THS_Threshold_{slot//2}')
            replay.talk(f'THS_First_{slot//2}' if slot%2==0 else f'THS_Inner_{slot//2}',1)
        elif 17<=slot<=19:
            if not replay.flags.get(FINALE_OPEN):replay.talk('HS_HeadquartersSteward',1,1)
            replay.talk('THS_HeartDoor')
            replay.fight(1991+slot-17)
            if slot==17:replay.flags['THS_CROWN_PASSAGE_CLEARED']=True
        elif slot==16:
            replay.talk('THS_KeepersLedger')
            replay.talk('THS_HeartBelow',1,1 if ending=='record' else 2)
    assert replay.flags.get(FINALE_WON)
    reunion=next(key for key in replay.npcs if 'Reunion' in key and key!='THS_KeepersLedger')
    replay.talk(reunion,1)
    for row in replay.caches:replay.collect(row)
    assert len(replay.caches_opened)==len(replay.caches)==115
    assert sum(replay.flags.get(f'HS_Recruited_{i:02d}',False) for i in range(24))==24
    assert sum(replay.flags.get('THS_SideQuest_'+realm+'_Done',False) for realm in realms)==8
    report={'ending':ending,'recruited':24,'regional_activities':8,'new_sidequests':8,
            'caches':len(replay.caches_opened),'radiant_turn_in_once':True,
            'reachable_no_jump_nodes':len(seen),'verified_interaction_destinations':len(destinations),
            'gold_remaining':replay.gold,'combat_trace_battles':len(battles),
            'limitation':'Quest/route replay using native combat trace; no live playthrough or camera certification.'}
    (stage/('Replay_'+ending+'.json')).write_text(json.dumps(report,indent=2)+'\n')
    print(json.dumps(report,indent=2))


if __name__=='__main__':main()
