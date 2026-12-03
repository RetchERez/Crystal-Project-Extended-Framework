"""Deterministic habitat pools for the released Hollow Star world.

Owned monster art is referenced locally. These are ordinary campaign creatures,
not the inactive postgame archive's boss/rival copies. No terrain or event edits.
"""
from collections import Counter
from copy import deepcopy

MONSTER_BASE = 5000
TROOP_BASE = 5000
ABILITY_BASE = 6000
# Canonical combat order, independent of expedition entity numbering.
REGIONS = (
    ('Thornwake', 175, 157, 166), ('Glasswind', 176, 154, 163),
    ('Duskwater', 182, 152, 161), ('Emberfall', 180, 153, 162),
    ('Astravale', 177, 150, 159), ('Gloamfen', 181, 155, 164),
    ('Sunchasm', 179, 156, 165), ('Bellsunder', 178, 151, 160),
)
# Native art ID, campaign name, characteristic native move. First four live
# outdoors, last four inhabit the caves and ruins. Every art source is nonboss.
SPECIES = (
    ((5,'Bramble Nutkin',256),(6,'Lantern Carreat',258),(10,'Bark Grub',252),(14,'Briar Wolf',361),
     (33,'Grotto Shroomer',282),(36,'Pale Fungers',265),(15,'Rootbed Mantrap',280),(71,'Heartroot Moss',282)),
    ((25,'Ridge Itachi',265),(26,'Bluecrest Itachitori',258),(234,'Snowcap Bird',258),(20,'Crag Prowler',361),
     (19,'Spire Earth Spirit',282),(130,'Rime Construct',319),(131,'Ridge Ice Elemental',395),(246,'Skyhook Armiger',64)),
    ((21,'Tidal Jelly',270),(104,'Reef Shelldin',265),(106,'Shore Pincer',306),(154,'Mist Skimmer',434),
     (75,'Lantern Jelly',14),(72,'Silt Cave Hunter',306),(152,'Cistern Sea Snake',252),(157,'Drowned Cantor',270)),
    ((60,'Cinder Salamander',5),(238,'Basalt Hot Shell',294),(181,'Ashwing Fire Bug',252),(279,'Coal Flameling',294),
     (64,'Ember Cave Onion',265),(61,'Forge Rock Lizard',64),(182,'Kiln Star Flame',5),(239,'Iron Mettal Beak',258)),
    ((180,'Starlit Bush',6),(185,'Fallen Star Spark',273),(3,'Lake Wisp',6),(183,'Orbit Revorb',5),
     (147,'Orrery Marionette',14),(151,'Brass Observatory Drone',273),(195,'Lens Watchman',6),(166,'Astral Burden',319)),
    ((76,'Mire Green Legs',306),(240,'Lanternfen Snail',265),(56,'Peat Walker',252),(103,'Bog Capper',270),
     (140,'Sepulcher Risen',261),(141,'Clockless Dead Mage',319),(132,'Crypt Spit Skull',465),(133,'Lost Wrensoul',395)),
    ((101,'Dune Cactooer',265),(105,'Oasis Cactim',274),(108,'Mirage Dust Devil',264),(115,'Glass Sand Claw',306),
     (116,'Palace Sand Blaster',14),(112,'Mirror Gaulem',279),(111,'Unbound Bandages',252),(113,'Weathered Mask',282)),
    ((62,'Ravine Axebeak',258),(235,'Bellgrass Rabbite',361),(128,'Vale Sabertooth',252),(257,'Slate Landrunner',64),
     (118,'Hushed Vagrant',64),(119,'Bell Tower Archer',274),(120,'Resonant Dark Mage',6),(55,'Chained Bell Warden',261)),
)
# HP / outgoing damage / speed percent, applied after existing Normal budget
# calibration. No immunity, instant-death, transformation or summon mechanics.
ROLES = ((85,90,115),(100,100,100),(115,85,85),(90,100,110),
         (110,95,95),(90,100,110),(110,90,90),(90,100,100))
BOSS_IDS = {1902 + i*10 for i in range(8)} | {1990}
# Two existing patrols on each of the five outer islands. Coastal group slots
# are separate from mainland/depth pools; never put burrowing ruins fauna here.
COAST_MEMBERS = {1: ((2,), (2,'sentry')), 4: ((2,), (2,1)),
                 3: ((1,), (1,0)), 6: ((1,), (1,2)), 5: ((1,), (1,0))}


def _move(stock, source_id):
    a = deepcopy(stock[source_id])
    a.update(ID=ABILITY_BASE+source_id, SortOrder=ABILITY_BASE+source_id,
             Comments='Hollow Star ordinary wildlife move; bounded single-target variant.',
             Flavor=None, Description='', Scope=0, Target=0,
             HPCost=0, MPCost=4 if a['IsMAbil'] else 0, APCost=0,
             CTCost=0, CDCost=0, TargetStatuses=[], UserStatuses=[], AbilityMods=[],
             BasePower=min(60,max(0,a['BasePower'])), BaseAcc=0,
             BaseCritChance=0, BaseCritDmg=0, BaseVar=0,
             ScalingPower=min(110,a['ScalingPower']) if a['ScalingPower'] is not None else None,
             ScalingPAtkRate=min(75,a['ScalingPAtkRate']) if a['ScalingPAtkRate'] is not None else None)
    return a


def _group(template, id, name, members):
    t = deepcopy(template)
    t.update(ID=id, SortOrder=id, Name=name, Members=[])
    for i, member in enumerate(members):
        slot = deepcopy(template['Members'][0])
        slot.update(MonsterID=member, BeginBattleDead=False,
                    PosX=0.0 if len(members)==1 else (-1.5 if i==0 else 1.5),
                    PosY=0.0, PosZ=0.0 if len(members)==1 else (-0.6 if i==0 else 0.6))
        t['Members'].append(slot)
    return t


def _walk(value):
    if isinstance(value,dict):
        yield value
        for child in value.values():
            yield from _walk(child)
    elif isinstance(value,list):
        for child in value:
            yield from _walk(child)


def apply_variety(mod, stock_monsters, stock_abilities):
    """Return an independent, idempotently populated mod and placement evidence."""
    result = deepcopy(mod)
    # Replace our own generated rows on a repeat build, never unrelated IDs.
    new_monsters = {MONSTER_BASE+r*10+j for r in range(8) for j in range(8)}
    new_groups = set()
    used_moves = {row[2] for region in SPECIES for row in region} | {279}
    new_abilities = {ABILITY_BASE+i for i in used_moves}
    for key, ids in (('Monsters',new_monsters),('Abilities',new_abilities)):
        result[key] = [x for x in result[key] if x['ID'] not in ids]
    result['Troops'] = [x for x in result['Troops'] if not TROOP_BASE <= x['ID'] < TROOP_BASE+160]
    base_monsters = {x['ID']:x for x in mod['Monsters']}
    template = next(x for x in mod['Troops'] if x['ID']==1900)
    result['Abilities'].extend(_move(stock_abilities, i) for i in sorted(used_moves))
    for r, (name, outdoor, dungeon, sanctum) in enumerate(REGIONS):
        for j, (source, label, move) in enumerate(SPECIES[r]):
            art = stock_monsters[source]
            if art['IsBoss'] or art['IsPvp'] or not art['TexturePath']:
                raise ValueError('Non-wildlife art source: '+str(source))
            m = deepcopy(base_monsters[1900+r*10])
            for key, value in art.items():
                if key.startswith(('Texture','HasShadow','HasBreathing')) or key=='AttackAnimationID':
                    m[key] = deepcopy(value)
            m.update(ID=MONSTER_BASE+r*10+j, SortOrder=MONSTER_BASE+r*10+j,
                     Name=label, LocationBiomeID=outdoor if j<4 else dungeon,
                     Comments=f'Hollow Star habitat: {name}; native art {source}; role {j}.',
                     IsBoss=False, IsPvp=False, NoAuto=True, StatMods=[],
                     ItemDrops=[], ItemSteals=[], Money=9)
            basic = deepcopy(base_monsters[1900+r*10]['Actions'][0])
            basic.update(AbilityID=0, Priority=0, Weight=70, Conds=[], HasDialogue=False, Dialogue=None,
                         TargetTypeOverride=None, AllyMonsterIDFilter=None,
                         ApplyMonsterIDFilterToConds=False, ApplyMonsterIDFilterToTargets=False)
            special = deepcopy(basic)
            special.update(AbilityID=ABILITY_BASE+move, Weight=30)
            m['Actions'] = [basic, special]
            result['Monsters'].append(m)
        species = [MONSTER_BASE+r*10+j for j in range(8)]
        old = [1900+r*10,1901+r*10]
        formations = ([(x,) for x in species[:4]] + [(species[0],species[2]),(species[1],species[3])] +
                      [(x,) for x in species[4:]] + [(species[4+i],old[i%2]) for i in range(4)])
        for i, members in enumerate(formations):
            id = TROOP_BASE+r*20+i
            new_groups.add(id)
            habitat = 'trail' if i<6 else 'depths'
            result['Troops'].append(_group(template,id,f'{name} {habitat} {i+1}',members))
        if r in COAST_MEMBERS:
            for i, formation in enumerate(COAST_MEMBERS[r]):
                members = tuple(old[0] if x=='sentry' else species[x] for x in formation)
                id = TROOP_BASE+r*20+14+i
                new_groups.add(id)
                result['Troops'].append(_group(template,id,f'{name} shore {i+1}',members))
    by_biome = {b:(r,b!=row[1]) for r,row in enumerate(REGIONS) for b in row[1:]}
    counters = Counter()
    changed = []
    placements = []
    for e in sorted(result['Entities'], key=lambda x:x['ID']):
        spark = e.get('SparkData')
        if not spark or e['BiomeID'] not in by_biome:
            continue
        # Bosses are events rather than ordinary sparks; also protect any
        # future unique/special spark explicitly rather than replacing it.
        if spark['IsUnique'] or any(p['TroopID'] in BOSS_IDS for p in spark['TroopPages']):
            continue
        r, interior = by_biome[e['BiomeID']]
        coast = 122000 <= e['ID'] < 122250
        habitat = 'coast' if coast else 'dungeon' if interior else 'outdoor'
        n = counters[(r,habitat)]
        counters[(r,habitat)] += 1
        # An expedition's eight chambers receive all eight depth formations.
        # Earlier cave sparks use their own counter and cannot displace this.
        if coast:
            if r not in COAST_MEMBERS:
                raise ValueError('Unknown coastal habitat: '+str(e['ID']))
            index = 14+n%2
        elif 118000 <= e['ID'] < 118080:
            index = 6 + e['ID']%10
        else:
            index = (6+n%8) if interior else n%6
        id = TROOP_BASE+r*20+index
        # Preserve all original page conditions, replacing each outcome with
        # the same bounded habitat formation instead of losing progression.
        for p in spark['TroopPages']:
            p['TroopID'] = id
        e['Comments'] = f'{REGIONS[r][0]} {habitat} encounter {index+1}'
        changed.append(e['ID'])
        placements.append(dict(entity=e['ID'],region=REGIONS[r][0],habitat=habitat,group=id))
    troops = {x['ID']:x for x in result['Troops']}
    monsters = {x['ID']:x for x in result['Monsters']}
    refs = {v['TroopID'] for e in result['Entities'] for v in _walk(e) if isinstance(v.get('TroopID'),int)}
    placed_species = {m['MonsterID'] for id in refs for m in troops[id]['Members']}
    bosses = sorted(id for id in placed_species if monsters[id]['IsBoss'])
    if set(bosses) != BOSS_IDS:
        raise ValueError('Placed boss set changed: '+str(bosses))
    region_reports = []
    for r,(name,*_) in enumerate(REGIONS):
        rows = [p for p in placements if p['region']==name]
        groups = {p['group'] for p in rows}
        region_reports.append(dict(name=name,
            species=len({m['MonsterID'] for id in groups for m in troops[id]['Members']}),
            outdoor_groups=len({p['group'] for p in rows if p['habitat']=='outdoor'}),
            dungeon_groups=len({p['group'] for p in rows if p['habitat']=='dungeon'}),
            encounters=len(rows)))
    return result, dict(new_monsters=sorted(new_monsters),new_groups=sorted(new_groups),
        placed_groups=sorted(new_groups & refs),placed_new_monsters=sorted(new_monsters & placed_species),
        placed_bosses=bosses,changed_entities=changed,regions=region_reports,placements=placements,
        total_distinct_placed_groups=len(refs),total_distinct_placed_monsters=len(placed_species))
