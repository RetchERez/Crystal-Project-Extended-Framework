"""Automatic native road exits between authored sections. By RetchERezzed."""
import math
from entity_authoring import action,entity,flag,teleport_from


def add_zone_transitions(mod,world):
    design=getattr(world,'world_zones',None)
    if not design:return []
    if design['transition'].get('road_mode')=='continuous_mask':
        # Roads already connect in the native world. The position-preserving
        # section mask handles their crossings, with no teleport trigger to
        # catch held movement and send the player back through the same seam.
        if any((r.get('NpcData')or{}).get('Key')in{p['npc_key']for p in design['links']}for r in mod['Entities']):
            raise ValueError('Continuous road build contains retired teleport controllers; use a clean campaign build')
        return []
    links=design['links'];marker=design['transition']['arrival_grace_marker']
    keys=[p['npc_key'] for p in links]
    if len(keys)!=len(set(keys)):raise ValueError('Duplicate zone exit key')
    by_key={p['npc_key']:p for p in links}
    prior={r['NpcData']['Key']:r for r in mod['Entities'] if (r.get('NpcData') or {}).get('Key') in keys}
    fixed=[r for r in mod['Entities'] if (r.get('NpcData') or {}).get('Key') not in keys]
    occupied={tuple(r['Coord'][a] for a in 'XYZ') for r in fixed}
    ids={r['ID'] for r in fixed};prepared=[];source_points=set()
    owner=getattr(world,'section_at',None)
    for index,link in enumerate(links):
        source=tuple(link['source']);arrival=tuple(link['arrival'])
        reverse=by_key.get(link['reverse_npc_key'])
        if reverse is None or reverse['from_zone_id']!=link['to_zone_id'] or reverse['to_zone_id']!=link['from_zone_id']:
            raise ValueError('Zone exit lacks a matching return: '+link['npc_key'])
        if source in occupied or source in source_points or 117000+index in ids:
            raise ValueError('Zone exit overlaps an existing actor or ID: '+link['npc_key'])
        source_points.add(source)
        if not world.is_walkable(source) or arrival in occupied:
            raise ValueError('Zone exit source/arrival is obstructed: '+link['npc_key'])
        for dx in range(-3,4):
            for dz in range(-3,4):
                p=arrival[0]+dx,arrival[1],arrival[2]+dz
                if not world.is_walkable(p) or (hasattr(world,'voxel') and world.voxel(p[0],p[1]-1,p[2])&255 in (0,246,249)):
                    raise ValueError('Zone arrival needs a dry seven-wide level pad: '+link['npc_key'])
        if owner and (owner(source)!=link['from_zone_id'] or owner(arrival)!=link['to_zone_id']):
            raise ValueError('Zone exit owner does not match its actual endpoint: '+link['npc_key'])
        bounds=link['trigger_bounds'];opposite=reverse['trigger_bounds']
        if set(bounds)!={'XNeg','XPos','YNeg','YPos','ZNeg','ZPos'} or not all(math.isfinite(v) for v in bounds.values()):
            raise ValueError('Invalid zone exit trigger box')
        if any(bounds[a+'Neg']>=bounds[a+'Pos'] for a in 'XYZ'):
            raise ValueError('Empty zone exit trigger box')
        # Body overlap, not just the center, fires native proximity triggers.
        # Five whole tiles of separation also give held input a clear arrival.
        if all(opposite[a+'Neg']-5<arrival[i]+.5<opposite[a+'Pos']+5 for i,a in enumerate('XYZ') if a!='Y'):
            raise ValueError('Zone arrival is too close to its return trigger: '+link['npc_key'])
        # Player-facing uses Common.Dir, not the four-way voxel stair encoding.
        if link['facing'] not in (0,2,3,5):raise ValueError('Zone exit needs an inward native cardinal facing')
        row=entity(117000+index,source,link['npc_key'],'Road to the next area',[],biome=world.biome_at(*source))
        row['Comments']='Automatic section exit: '+str(link['id'])
        outfit=row['NpcData']['Outfits'][0]
        # Keep the controller alive across the chunk shift: despawning changes
        # GenerationIndex and invalidates its queued post-teleport actions.
        outfit.update(TextureKey=None,VoxelID=None,ShadowType=0,PlayerCollision=0,NpcCollision=0,KeepSpawned=True)
        page=row['NpcData']['Pages'][0]
        warp=teleport_from(row['Coord'],dict(zip('XYZ',arrival)))
        warp['Data']['PostMoveFacing']=link['facing']
        page.update(TriggerType=1,Context=0,TriggerProximityRadius=0.,TriggerOnExitProximity=False,
            TriggerProximityBox={key:float(v)-source['XYZ'.index(key[0])]-.5 for key,v in bounds.items()},
            Actions=[action(0),warp,flag(marker),flag(marker,False),action(2)])
        prepared.append(row)
    if prior:
        if len(prior)==len(prepared) and all(prior.get(r['NpcData']['Key'])==r for r in prepared):return []
        raise ValueError('Existing zone exits differ; rebuild from the clean campaign')
    mod['Entities'].extend(prepared)
    return [dict(npc_key=r['NpcData']['Key'],entity_id=r['ID']) for r in prepared]
