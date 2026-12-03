"""Eight local contacts, each tracking a main lair and an independent survey.

By RetchERezzed. Native global flags persist the journal; no boss, activity or
quest acceptance gates either walking route. Existing town contacts stay put.
"""
from __future__ import annotations

import json

from campaign_data import CANON, lore, outer_flag
from entity_authoring import action, ask, branch, cond_flag, cond_number, entity, flag, say

SECONDARY_NAMES = {
    'Thornwake': 'The Seedkeeper Gallery', 'Glasswind': 'The Anchorwright Gallery',
    'Astravale': 'The Unpainted Observatory', 'Bellsunder': 'The Bellfounders Gallery',
    'Sunchasm': 'The Cistern of Names', 'Emberfall': 'The Cooling Halls',
    'Gloamfen': 'The Daykeeper Archive', 'Duskwater': 'The Tidekeepers Gallery',
}
_REGIONS = json.loads((CANON/'WORLD_PREVIEW.json').read_text(encoding='utf-8'))['realms']
SITES = {r['name']: r['destinations'][2] for r in _REGIONS}
TOWNS = {r['name']: r['destinations'][0] for r in _REGIONS}
SURVEY_LINES = {
    'Thornwake': 'The planting ledger lists seed shared between neighbors, with a different hand beside every harvest.',
    'Glasswind': 'The anchor plans include the names of the crews who repaired the walking spans.',
    'Astravale': 'The plain observing plate records the sky as it was, without a painted star.',
    'Bellsunder': 'A work sheet records the hands that cast the common bell and the pitch each worker tested.',
    'Sunchasm': 'The old cistern marks count cups for travelers, with a family name beside each donated jar.',
    'Emberfall': 'The cooling ledger records tools made for fields and kitchens between the furnace shifts.',
    'Gloamfen': 'The archive keeps a page for each ordinary day someone was afraid would be forgotten.',
    'Duskwater': 'The tide book records boats that returned, beside the names of the people waiting on the quay.',
}


def guide_flag(region): return 'THS_LocalRoutes_' + region + '_Accepted'
def survey_flag(region): return 'THS_LocalRoutes_' + region + '_Surveyed'


def stronghold_direction_steps(story, region):
    """Shared facts for original authoring and old-project adaptation."""
    return [
        say(story['realms'][region]['boss']+" holds "+region+"'s Star-Seal in "+SITES[region]+'. Descend the entrance stair, cross the upper gallery, then take the lower stair into the stronghold.'),
        say('Follow the side-road sign to '+SECONDARY_NAMES[region]+"'s field stair. The record table is at the end of the gallery."),
    ]


def journal_steps(region):
    data=lore()['realms'][region]
    return [
        say(f"{region}: from {TOWNS[region]}, follow the stronghold road to {SITES[region]}. The signed side road leads to {SECONDARY_NAMES[region]}."),
        say('Travel with three companions. Bring healing and spare tonics. A Free Rest Lantern waits in a sheltered room of the lower stronghold; it restores HP and MP.'),
        branch(cond_flag(outer_flag(data)), [say('Archdemon objective complete: '+data['boss']+'. The local memories and Star-Seal are restored.')],
               [say('Archdemon objective: defeat '+data['boss']+' in '+SITES[region]+" to restore "+region+"'s memories and Star-Seal. From the entrance, cross the upper gallery and descend the lower stair.")]),
        branch(cond_flag(survey_flag(region)), [say('Exploration objective complete: the record from '+SECONDARY_NAMES[region]+' is copied.')],
               [say('Exploration objective: copy the names in '+SECONDARY_NAMES[region]+'. Take the signed side road to its separate field stair, then follow the gallery to the record table. Return by the same stair.')]),
        say("The two entrances meet in the upper gallery. For these directions again, ask Nan at Gaia's Spear: Concord Matters, then Route Journal, then choose this region."),
    ]


def add_region_guides(mod, world):
    rows=mod['Entities']; by_key={(r.get('NpcData') or {}).get('Key'):r for r in rows if r.get('NpcData')}
    occupied={tuple(r['Coord'][a] for a in 'XYZ') for r in rows}
    for index,(region,data) in enumerate(lore()['realms'].items()):
        guide=by_key['THS_Activity_'+region+'_Home']; answer='THS_LocalRoutesAnswer_'+region
        intro=[
            branch(cond_flag(guide_flag(region)), [say('Your two errands are in my book. Let me see what still needs doing.')],
                   [say('The stronghold needs a brave visitor, and our old gallery has a record worth saving. Shall I put your name beside both?'),
                    ask('Track both local objectives?', [('Track Quest',1),('Directions Only',0)], answer),
                    branch(cond_number(answer,1), [flag(guide_flag(region)),say('Your name is down for both. I will keep your place in the book.')])]),
            *journal_steps(region),
        ]
        # Existing optional errands and their contextual clues remain intact.
        page=guide['NpcData']['Pages'][0]
        insert=1 if page['Actions'] and page['Actions'][0]['ActionType']==0 else 0
        page['Actions'][insert:insert]=intro
        point=tuple(world.poi[region]['inner_boss'])
        if point in occupied or point in world.ramps:
            point=world.clear_spot(point,occupied|world.ramps,radius=8)
        occupied.add(point)
        row=entity(115100+index,point,'THS_RegionSurvey_'+region,SECONDARY_NAMES[region]+' Record',[
            action(0),say(SURVEY_LINES[region]),branch(cond_flag(survey_flag(region)),
                [say('The copy is safe in your notes.')],
                [flag(survey_flag(region)),say('You copy the page carefully, including the names in the margin.')]),action(2)],
            texture='Actor/Npc_OldManA',biome=world.biome_at(*point))
        row['NpcData']['Outfits'][0].update(TextureKey=None,VoxelID=156,ShadowType=0)
        row['Comments']='Independent regional exploration record / '+region+' / no battle or boss prerequisite'
        rows.append(row)
        # Readable signs at the shared field fork and each separate entrance.
        for offset,(label,p,text) in enumerate((
            ('route junction',world.poi[region]['dungeon_gate'],region+' routes. '+SITES[region]+': '+data['boss']+' and the Star-Seal. Entrance stair, upper gallery, then lower stair. '+SECONDARY_NAMES[region]+': take the signed side road to its separate field stair. Both routes return to '+TOWNS[region]+'.'),
            ('exploration entrance',world.poi[region]['secondary_entrance'],SECONDARY_NAMES[region]+'. Descend these stairs to the old record table. The same stair returns to the field.'),
        )):
            p=world.clear_spot(tuple(p),occupied|world.ramps,radius=6);occupied.add(p)
            sign=entity(115200+index*2+offset,p,None,region+' '+label,[])
            sign.update(EntityType=1,NpcData=None,SignData={'Title':region+' '+label,'Message':text,'Facing':5,'SignType':0},
                        Comments='Independent route direction sign / '+region)
            rows.append(sign)
    return {'guides':8,'surveys':8,'signs':16}
