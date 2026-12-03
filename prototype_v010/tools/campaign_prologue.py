"""Native opening narration and the two fixed Fallen Star Cavern encounters.

By RetchERezzed. Terrain is authored in fall_cave.py; this module only adds
native campaign records. Native WindowNarration owns watch/skip timing.
"""
from __future__ import annotations

import copy
import json
import textwrap

from campaign_data import CANON, chart_id, lore
from campaign_events import encounter, inn
from entity_authoring import action, branch, cond_default, cond_flag, entity, flag, outf, page, say, teleport_from

PROLOGUE_SEEN = 'HS_PrologueSeen'
CUTSCENE_PLAYING = 'HS_CutscenePlaying'
NAN_WELCOME_PLAYING = 'HS_NanWelcomePlaying'
SUPPLIES_TAKEN = 'HS_TutorialSuppliesTaken'
RECOVERED = 'HS_TutorialRecovered'
BATTLE_FLAGS = ('HS_TutorialBattle1Won', 'HS_TutorialBattle2Won')
EXIT_READY = 'HS_TutorialExitReady'
NAN_WELCOMED = 'HS_NanWelcomed'
NAN_IDENTITY_TOLD = 'HS_NanIdentityTold'
TUTORIAL_COMPLETE = 'HS_TutorialComplete'
INTRO_KEY = 'THS_PrologueTrigger'
RECOVERY_KEY = 'THS_TutorialRecovery'
GATE_CONTROL_KEY = 'THS_TutorialGateControl'
NAN_KEY = 'THS_NanWelcome'
FIRST_ENTITY = 114000
MONSTER_IDS = (4600, 4601)
SPARK_ID = 4600


def all_conditions(*conditions):
    """Native Operation/And, verified against ConditionDataOperation."""
    result = conditions[0]
    for other in conditions[1:]:
        result = {'ConditionType': 2, 'Data': {'LHS': result, 'Op': 0, 'RHS': other}, 'IsNegation': False}
    return result


def _refresh(key):
    return action(48, {'NpcKey': key, 'RefreshCurrentOutfit': True, 'RefreshCurrentPage': True})


def _npc(identifier, position, key, name, actions, biome, *, voxel=None, texture=None):
    row = entity(identifier, position, key, name, actions, texture=texture, biome=biome)
    costume = row['NpcData']['Outfits'][0]
    costume.update(VoxelID=voxel, PlayerCollision=0 if texture is None and voxel is None else 3,
                   NpcCollision=0, ShadowType=0 if texture is None and voxel is None else 2)
    row['Comments'] = 'The Hollow Star authored opening tutorial. By RetchERezzed.'
    return row


def _monster(template, identifier, name):
    row = copy.deepcopy(template)
    row.update(ID=identifier, Name=name, SortOrder=identifier, LocationBiomeID=186,
               Comments='One-time solo opening tutorial opponent.', Level=1, IsBoss=False,
               NoAuto=True, HP=18, MP=0, Str=1, Vit=1, Dex=1, Agi=1, Mnd=1, Spi=1,
               Spd=9, Lck=1, PAtk=4, PPen=0, PDef=0, MDef=0, MPen=0,
               PAccRating=8, PEvaRating=0, PCritChance=0, PCritDmg=0,
               PVariance=0, Exp=8, JP=4, Money=1, ItemDrops=[], ItemSteals=[], StatMods=[])
    row['Actions'] = [copy.deepcopy(next(a for a in template['Actions'] if a['AbilityID'] == 0))]
    row['Actions'][0].update(Priority=0, Weight=100, Conds=[], HasDialogue=False, Dialogue=None)
    return row


def add_prologue(mod, world):
    """Append a self-contained native opening to an adapted continuous campaign."""
    records = mod['Entities']
    if any(FIRST_ENTITY <= r['ID'] <= FIRST_ENTITY + 10 for r in records):
        raise ValueError('Opening tutorial entity IDs114000..114010 are already occupied')
    if any(m['ID'] in MONSTER_IDS for m in mod['Monsters']):
        raise ValueError('Opening tutorial monster IDs4600..4601 are already occupied')
    # Restore the approved illustrated opening. Native narration 0 remains the
    # scene entry; the patched narration window selects internal pages from100 through the welcome.
    plan = json.loads((CANON / 'PROLOGUE.json').read_text(encoding='utf-8'))
    narrations = mod['System'].setdefault('NarrationItems', [])
    scene_count = len(plan['scenes']) + 1
    narration_ids = list(range(100, 100 + scene_count))
    narrations[:] = [r for r in narrations if r['ID'] not in narration_ids]
    for index, scene in enumerate(plan['scenes'] + [plan['welcome']]):
        narrations.append(dict(ID=100+index, Contents=textwrap.fill(scene['text'], 72), MusicCue=200+index))

    cave = world.fall_cave
    x, y, z = world.opening_spawn
    start = mod['System']['TeleportPoints'][0]
    start.update(Name='Lantern Court', Coord={'X': x, 'Y': y, 'Z': z + 1})
    biome = copy.deepcopy(next(b for b in mod['Biomes'] if b['ID'] == 157))
    biome.update(ID=186, Name='Fallen Star Cavern', SortOrder=186, BaseID=0,
                 MusicCue=32,
                 MapLayer=4, IsMapOnly=False, IsMapAlt=False,
                 MapCenterXOverride=None, MapCenterYOverride=None)
    mod['Biomes'] = [b for b in mod['Biomes'] if b['ID'] != 186] + [biome]
    chart = copy.deepcopy(next(i for i in mod['Items'] if i.get('MapForBiomeID') == 157))
    chart.update(ID=chart_id(186), Name='Fallen Star Cavern Chart', SortOrder=chart_id(186),
                 MapForBiomeID=186, LocationBiomeID=186, Cost=0, IsSellable=False,
                 Comments='Opening cave chart, sampled from its actual floor and native stairs.')
    mod['Items'] = [i for i in mod['Items'] if i['ID'] != chart['ID']] + [chart]

    # Null texture is explicitly invisible in EntityNpc.RefreshCurrentOutfit.
    # The valid outfit still permits its independent Auto page to execute.
    trigger = _npc(FIRST_ENTITY, (x + 1, y, z + 1), INTRO_KEY, '', [
        action(0), flag(PROLOGUE_SEEN), flag('HS_TitleArrival', False),
        flag(NAN_WELCOME_PLAYING, False),
        flag(CUTSCENE_PLAYING), action(23, {'NarrationID': 0}),
        flag(CUTSCENE_PLAYING, False), action(2)], 186)
    trigger['NpcData']['Pages'][0].update(Condition=cond_flag('HS_TitleArrival'), TriggerType=2, Context=2)

    # StartingSuppliesPatch places two tonics and two aether flasks directly in
    # the confirmed New Game inventory. No pickup entity or empty crate exists.

    recovery = _npc(FIRST_ENTITY + 2, cave['recovery'], RECOVERY_KEY, 'Sheltered Spring', [
        action(0), branch(cond_flag(RECOVERED, False), [
            say('Cool water gathers beneath the lantern. Take a moment to recover before the last chamber.'),
            inn(), flag(RECOVERED)], [say('You have already rested at this sheltered spring.')]), action(2)],
        186, voxel=6, texture='Actor/Actor_0_M')

    gate_condition = all_conditions(*(cond_flag(f) for f in BATTLE_FLAGS), cond_flag(EXIT_READY, False))
    # Native pages cache their condition at spawn. The unconditional explicit
    # victory callback evaluates current flags inside its action branch instead.
    unlock_actions = [flag(EXIT_READY), _refresh(NAN_KEY)]
    controller = _npc(FIRST_ENTITY + 3, (331, y, 587), GATE_CONTROL_KEY, '',
                      [*unlock_actions, action(2)], 186)
    controller['NpcData']['Pages'][0].update(Condition=gate_condition, TriggerType=2)
    callback = page([branch(gate_condition, unlock_actions), action(2)])
    callback.update(TriggerType=4)
    controller['NpcData']['Pages'].append(callback)

    # Two authored encounters, with short room-scale patrols and visible pursuit.
    # Unique victories remain permanent; no random spawn or repeat farming.
    spark = copy.deepcopy(next(s for s in mod['Sparks'] if s['ID'] == 1800))
    spark.update(ID=SPARK_ID, Name='Opening cave fixed encounter', SortOrder=SPARK_ID,
                 WanderType=1, WanderRadius=1.5, WanderSpeed=0.018, WanderAccel=0.003,
                 WanderRoute=None, JumpHeight=0, AlertSpeed=0.035, AggroSpeed=0.055,
                 WithdrawSpeed=0.045, RequiresLos=True, RequiresMovement=False,
                 AlertDist=5.5, AggroDist=4.0, RunsAway=False)
    mod['Sparks'].append(spark)
    encounters = []
    source_monsters = {m['ID']: m for m in mod['Monsters']}
    for index, (source, name) in enumerate(((4001, 'Dazed Cave Bat'), (4002, 'Pale Cave Slime'))):
        identifier = MONSTER_IDS[index]
        monster = _monster(source_monsters[source], identifier, name)
        if index == 1:
            monster.update(HP=14, PAtk=5)
        mod['Monsters'].append(monster)
        troop = {'ID': identifier, 'Name': name, 'SortOrder': identifier, 'ScaledOrder': 0,
                 'Members': [{'MonsterID': identifier, 'PosX': 0.5, 'PosY': 0.0, 'PosZ': -1.0,
                              'BeginBattleDead': False}]}
        if index == 1:
            troop.update(Name='Pale Cave Slime Pair', Members=[
                dict(MonsterID=identifier, PosX=side, PosY=0.0, PosZ=-1.0, BeginBattleDead=False)
                for side in (-0.75, 0.75)])
        mod['Troops'].append(troop)
        row = encounter(FIRST_ENTITY + 4 + index, (0, 0), identifier, name, SPARK_ID)
        row.update(Coord=dict(zip('XYZ', cave['encounters'][index])), BiomeID=186)
        row['SparkData'].update(IsUnique=True, SetGlobalFlagOnVictory=BATTLE_FLAGS[index],
                                GlobalFlagOnVictoryIsTrue=True, GlobalFlagOnVictoryIsTemp=False,
                                UnSetGlobalFlagOnSpawn=False, TriggerNpcOnVictory=GATE_CONTROL_KEY)
        encounters.append(row)

    gate = entity(FIRST_ENTITY + 6, cave['exit_gate'], None, 'Cavern exit gate', [])
    gate.update(EntityType=3, BiomeID=186, NpcData=None,
                Comments='Opening gate requires both permanent tutorial victories.',
                DoorData={'DoorType': 3, 'IsLocked': True, 'RequiredItemID': None,
                          'RequiredGlobalFlag': EXIT_READY, 'RequiredGlobalFlagIsNegation': False})

    # The cave exit is a controller, not a second Nan. Hand off to the real
    # tree interior before the short illustrated welcome. Keep one Context2
    # queue through typed identity, outward walk and guaranteed Quintar gift.
    from campaign_mounts import gaia_first_arrival_steps
    design=world.gaia_design
    def nan_says(text):
        result=say(text);result['ActionType']=65
        result['Data']['NpcKey']='HS_HeadquartersSteward'
        return result
    identity=[line.removeprefix("I'm Nan. ") for line in lore()['nan_first_meeting']]
    nan = _npc(FIRST_ENTITY + 7, cave['greeting'], NAN_KEY, '', [
        flag(NAN_WELCOMED), flag(TUTORIAL_COMPLETE),
        teleport_from(dict(zip('XYZ',cave['greeting'])),dict(zip('XYZ',design['arrival']))),
        _refresh('HS_HeadquartersSteward'),
        flag(NAN_WELCOME_PLAYING), flag(CUTSCENE_PLAYING),
        action(23, {'NarrationID': 0}),
        flag(CUTSCENE_PLAYING, False), flag(NAN_WELCOME_PLAYING, False),
        *[nan_says(text) for text in identity],flag(NAN_IDENTITY_TOLD),
        *gaia_first_arrival_steps(design['quintar_gift']['keeper'],design['first_arrival_walk'],
                                 action_anchor=cave['greeting'],at_nan=True),
        _refresh(NAN_KEY), action(2)], 183)
    nan['NpcData']['Outfits'][0]['Condition'] = cond_flag(NAN_WELCOMED, False)
    nan['NpcData']['Pages'][0].update(
        Condition=all_conditions(cond_flag(EXIT_READY), cond_flag(NAN_WELCOMED, False)),
        TriggerType=1, TriggerProximityRadius=6.0, Context=2)

    sign = entity(FIRST_ENTITY + 8, (309, y, 565), None, 'Cavern trail', [])
    sign.update(EntityType=1, BiomeID=186, NpcData=None,
                Comments='Readable tutorial basics before the first battle.',
                SignData={'Title': 'Cavern Trail', 'Facing': 5, 'SignType': 0,
                          'Message': "You broke Heaven's ward to answer a fading prayer. The fall stripped away your wings, but not your resolve. Red sparks begin battles and nearby enemies will pursue you. Attack is always available. Skills may require AP, MP or a suitable weapon. Use your starting supplies from Item to recover health or mana. Rest at the spring before facing the pair of slimes. Defeat both groups to open the daylight gate."})

    # Nan remains one person at the tree; the cave controller enables her
    # before arrival. Preserve the existing alternate-start availability.
    for row in records:
        npc = row.get('NpcData') or {}
        if npc.get('Key') == 'HS_HeadquartersSteward':
            legacy = all_conditions(cond_flag(PROLOGUE_SEEN, False), cond_flag('HS_TitleArrival', False))
            available = {'ConditionType': 2, 'Data': {'LHS': cond_flag(NAN_WELCOMED),
                         'Op': 1, 'RHS': legacy}, 'IsNegation': False}
            for costume in npc['Outfits']:
                costume['Condition'] = all_conditions(costume['Condition'], available)

    gate_wings=[]
    for identifier,offset in ((FIRST_ENTITY+9,-1),(FIRST_ENTITY+10,1)):
        wing=copy.deepcopy(gate);wing['ID']=identifier
        wing['Coord']['Z']+=offset
        wing['Comments']='Opening gate wing shares both permanent tutorial victories.'
        gate_wings.append(wing)
    additions = [trigger, recovery, controller, *encounters, gate, *gate_wings, nan, sign]
    occupied = {tuple(r['Coord'][a] for a in 'XYZ') for r in records}
    for row in additions:
        position = tuple(row['Coord'][a] for a in 'XYZ')
        if position in occupied or not world.is_walkable(position):
            raise ValueError(f'Tutorial entity has no clear native placement: {row["ID"]}, {position}')
        occupied.add(position)
    records.extend(additions)
    if len([r for r in records if r.get('SparkData') and r['BiomeID'] == 186]) != 2:
        raise ValueError('The opening cave must contain exactly two fixed encounters')
    return {'narration_ids': narration_ids, 'monster_ids': list(MONSTER_IDS),
            'entity_ids': [r['ID'] for r in additions], 'biome': 186,
            'encounter_policy': 'two_permanent_fixed_unique_sparks'}
