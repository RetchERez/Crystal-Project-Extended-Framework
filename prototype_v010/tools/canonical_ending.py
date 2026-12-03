"""One guaranteed Hollow Star ending, authored downstream of regional/victory polish.

Only event scripts, finale outfits and one narration descriptor change. The movie
uses native narration zero; the campaign's Window redirect owns internal ID 308.
"""
import copy
import hashlib
import json
from pathlib import Path

from campaign_data import FINALE_WON
from campaign_reunion import HERO_IDS, STORY, REUNION_ANSWER, REUNION_SEEN, recruit_flag
from entity_authoring import action, ask, branch, cond_flag, cond_number, flag, say

ENDING_ID = 308
ENDING_PLAYING = 'HS_EndingCinematicPlaying'
PANELS = [
    dict(key='vardrek_death', frames=480,
         title='The Last Hollow Crown',
         text="Vardrek's crown breaks. The last stolen names rise from his open hands. At dawn, the keeper is finally still.",
         art="Use actual Vardrek boss art: an eight-second crown fracture and dissolution in the throne hall, releasing warm motes of remembered names. His death is final; no replacement boss or triumphant gore."),
    dict(key='restored_realms', frames=780,
         title='Names Return',
         text="The names came back. So did the stories. We could remember those we’d lost, and begin to live again.",
         art="Illustrated close/medium village reunion at sunrise: a parent and child recognize each other, neighbors restore names to a sign, and a memorial lamp remains lit. Hint at restored roots, water and bells without a busy panorama."),
    dict(key='companions', frames=780,
         title='The Roads Ahead',
         text="The companions carry those memories home. The dead do not return, but their names are spoken again. Friends mend bridges, share bread, and open the roads.",
         art="Illustrated hopeful companions rebuilding a road and sharing bread under a shelter, welcoming the fallen angel as an equal. Preserve canonical hero identities; gathering depicts friendship and future visits, never a recruitment checklist."),
    dict(key='nan', frames=900,
         title='The Prayer Answered',
         text="Nan: 'You heard a little girl’s prayer. Now, after everything you’ve carried… come inside, my dear. You’re home.'",
         art="Warm present-day portrait of elderly Nan holding a simple teacup inside Gaia's Spear. Match the approved opening's 1990s anime ink contours and limited flat cel shading exactly. No literal childhood inset or age transformation; her dialogue recalls the prayer she kept until the angel answered recently."),
    dict(key='home', frames=720,
         title='A Place at the Table',
         text="At the Hall, Nan sets another cup beside the kettle. The angel takes their place among friends. Outside, the bells ring for morning. There will be new stories to tell.",
         art="Illustrated Hall of Companions supper at dawn: elderly Nan, the angel and friends share a simple table, open door and warm lamplight. The angel has a home and a future. Keep a quiet memorial flower to honor loss."),
    dict(key='the_end', frames=240, title='The Hollow Star', text='THE END',
         art='White THE END on black within the same cinematic letterbox, with a gentle final instrumental resolution.'),
]


def walk(value):
    if isinstance(value, dict):
        yield value
        for child in value.values():
            yield from walk(child)
    elif isinstance(value, list):
        for child in value:
            yield from walk(child)


def _find_branch(steps, key):
    return [node for node in walk(steps)
            if node.get('ActionType') == 3
            and ((node['Data']['Condition'].get('Data') or {}).get('VariableKey') == key)
            and not node['Data']['Condition']['IsNegation']]


def _postgame_reaction(npc, lines):
    """Evaluate the saved victory at interaction time, avoiding cached native pages."""
    for page in npc['Pages']:
        if page['TriggerType'] != 0:
            continue
        steps = page['Actions']
        if not steps or steps[0]['ActionType'] != 0 or steps[-1]['ActionType'] != 2:
            raise ValueError('Unexpected NPC interaction envelope: ' + npc['Key'])
        page['Actions'] = [steps[0], branch(cond_flag(FINALE_WON),
                                          [say(line) for line in lines], steps[1:-1]), steps[-1]]


def _optional_reunion(npc):
    """A repeat visit with recruited friends, with no extra ending or cast threshold."""
    memory_intros=[copy.deepcopy(node) for node in walk(npc['Pages'])
                   if node.get('ActionType')==3
                   and str((node['Data']['Condition'].get('Data')or{}).get('VariableKey','')).startswith('THS_BOSS_')
                   and node['Data']['ConditionActionsTrue']==[]]
    exchange = [say('Friends and neighbors gather in the Hall. Nan puts the kettle on.')]
    exchange.extend(branch(cond_flag(recruit_flag(HERO_IDS[name])), [say(f'{name}: {text}')])
                    for name, text in STORY['reunion_exchanges'])
    exchange.extend([say('Nan: Keep a place for whoever comes tomorrow. There is plenty of tea.'),
                     say(STORY['reunion_closing']), flag(REUNION_SEEN)])
    ready = [ask('Sit with your friends for a while?', [('Share a Cup', 1), ('Later', 0)], REUNION_ANSWER),
             branch(cond_number(REUNION_ANSWER, 1), exchange)]
    npc['Pages'][0]['Actions'] = [action(0), *memory_intros, branch(cond_flag(FINALE_WON), ready,
        [say('This table will be waiting when the roads are safe again.')]), action(2)]


def add_canonical_ending(mod, music_cue=208):
    """Mutate an authored mod in place and return the complete movie/script manifest."""
    narrations = mod['System']['NarrationItems']
    if any(item['ID'] == ENDING_ID for item in narrations):
        raise ValueError('Canonical ending narration ID already occupied')
    rows = {entity['ID']: entity for entity in mod['Entities']}
    required = {99400, 99410, 100300, 100301, 100302, 100303}
    if not required.issubset(rows):
        raise ValueError('Canonical ending needs the existing Nan, reunion and finale NPCs')
    npc = rows[100300]['NpcData']
    if npc['Key'] != 'THS_HeartBelow':
        raise ValueError('Unexpected finale identity')
    wins = [node['Data']['ConditionActionsTrue'] for node in walk(npc['Pages'])
            if node.get('ActionType') == 3 and any(
                child.get('ActionType') == 6 and child['Data']['VariableKey'] == FINALE_WON
                and child['Data']['Flag'] for child in node['Data']['ConditionActionsTrue'])]
    if len(wins) != 1:
        raise ValueError('Expected exactly one finale battle victory continuation')
    win = wins[0]
    durable = [step for step in win if step['ActionType'] in (6, 7, 8, 16)]
    if [step for step in durable if step['ActionType'] == 8] != [
        action(8, {'LootType': 2, 'LootValue': 2116, 'Count': 1, 'Redirect': True})]:
        raise ValueError('Finale reward contract changed')
    if any(step['ActionType'] == 6 and step['Data']['VariableKey'] != FINALE_WON for step in durable):
        raise ValueError('Unexpected durable finale flags; inspect before replacing ending')
    # The boss flag and original relic are committed before native playback begins.
    # Both skip and missing-config fail-open return through these same cleanup steps.
    win[:] = [*durable, flag(ENDING_PLAYING), flag('HS_CutscenePlaying'),
              action(23, {'NarrationID': 0}), flag('HS_CutscenePlaying', False),
              flag(ENDING_PLAYING, False),
              action(48, {'NpcKey': npc['Key'], 'RefreshCurrentOutfit': True, 'RefreshCurrentPage': False})]
    cleared = _find_branch(npc['Pages'], FINALE_WON)
    if len(cleared) != 1:
        raise ValueError('Expected one already-cleared finale branch')
    cleared[0]['Data']['ConditionActionsTrue'] = [
        say('The crown lies quiet. The names it held have found their way home.'),
        say("The eight roads remain open. Nan and your friends are waiting at Gaia's Spear and Lantern Court.")]
    alive = npc['Outfits'][0]
    alive.update(Condition=cond_flag(FINALE_WON, False), KeepSpawned=False)
    restored = copy.deepcopy(alive)
    restored.update(Condition=cond_flag(FINALE_WON), TextureKey=None,
                    Name='Restored Heart of the Star', VoxelID=6, PlayerCollision=0, ShadowType=0)
    npc['Outfits'] = [alive, restored]

    nan = rows[99400]['NpcData']
    nan_branches = _find_branch(nan['Pages'], FINALE_WON)
    if len(nan_branches) != 1:
        raise ValueError('Expected one Nan finale closing branch')
    nan_branches[0]['Data']['ConditionActionsTrue'] = [
        say('I was the little girl who prayed, dear. I never forgot that prayer. Thank you for coming.'),
        say('The memories are home. Some will hurt, but we can carry them together now.'),
        say('There is tea at Lantern Court whenever you want company. You have a home here.'),
        say("The expedition records are here at Gaia's Spear. The collection and armory are still open at Lantern Court.")]
    _optional_reunion(rows[99410]['NpcData'])
    reactions = {
        100301: ["I remember signing these orders. The crown has no hold on us now.",
                 "The stairs and the north road are open. You can return to Gaia's Spear whenever you wish."],
        100302: ["I remember who needed that little stool. I think I'll leave it here a while.",
                 "The great stair leads up to the courtyard. Beyond it, the road home is clear."],
        100303: ['I remember the other footsteps now. They were my friends.',
                 'The lamps will stay lit for travelers. The road to the courtyard is open.'],
    }
    for ident, lines in reactions.items():
        _postgame_reaction(rows[ident]['NpcData'], lines)
    narrations.append(dict(ID=ENDING_ID, Contents=PANELS[0]['text'],
                           MusicCue=music_cue))
    # Reject any forgotten choice-dependent ending anywhere in the authored campaign.
    obsolete = {'THS_ENDING_RECORD', 'THS_ENDING_NEW', 'THS_ReunionRecruitCount'}
    if any(node.get('VariableKey') in obsolete for node in walk(mod['Entities'])):
        raise ValueError('Obsolete ending variant remains in an unexpected NPC')
    return dict(id=ENDING_ID, music_cue=music_cue, frames=3900, duration_seconds=65,
                panels=copy.deepcopy(PANELS), ending_variants=1, requires_all_companions=False,
                hidden_completion_requirements=False, epilogue_choice=False,
                rewards_before_cinematic=True, victory_flag=FINALE_WON,
                playing_flag=ENDING_PLAYING, native_narration_id=0,
                cinematic_once_only_existing_boss_flag=True, optional_reunion_has_no_reward=True,
                changed_existing_ids=sorted(required), new_entities=0, new_bosses=0,
                new_voices=0, combat_geometry_and_loot_unchanged=True,
                art_direction="Match existing approved 1990s anime frames exactly: confident ink contours, limited flat cel shading, restrained detail and readable close/medium framing. No glossy rendering, painterly gradients or diffuse concept-art finish. Cinematic black bars throughout.")


if __name__ == '__main__':
    root = Path(__file__).resolve().parents[2]
    source = root / 'work/victory_cinematics_20261122/Mod.json'
    destination = root / 'work/canonical_ending_20261123'
    mod = json.loads(source.read_text(encoding='utf8'))
    report = add_canonical_ending(mod)
    destination.mkdir(parents=True, exist_ok=True)
    output = destination / 'Mod.json'
    output.write_text(json.dumps(mod, ensure_ascii=False, indent=2) + '\n', encoding='utf8')
    report['source_sha256'] = hashlib.sha256(source.read_bytes()).hexdigest()
    report['output_sha256'] = hashlib.sha256(output.read_bytes()).hexdigest()
    (destination / 'report.json').write_text(json.dumps(report, ensure_ascii=False, indent=2) + '\n', encoding='utf8')
    print(json.dumps({key: report[key] for key in ('id', 'frames', 'ending_variants', 'changed_existing_ids', 'output_sha256')}))
