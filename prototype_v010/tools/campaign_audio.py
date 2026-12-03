"""Authored score/ambience routing and offline private-copy audio installation."""
import argparse
import hashlib
import json
import re
import shutil
from pathlib import Path

ROOT = Path(__file__).resolve().parents[2]
# Music, battle, boss, outdoor ambience, dungeon ambience, settlement music.
REGIONS = {
    'Thornwake': (None, 14, 15, 112, 120, 40),
    'Glasswind': (38, 29, 17, 113, 122, 74),
    'Duskwater': (55, 16, 17, 114, 121, 64),
    'Emberfall': (None, 23, 20, 115, 122, 51),
    'Astravale': (46, 24, 30, 116, 123, 41),
    'Gloamfen': (None, 22, 30, 117, 120, 53),
    'Sunchasm': (50, 16, 15, 118, 122, 51),
    'Bellsunder': (None, 29, 20, 119, 122, 74),
}


def routes(world):
    result = {}
    for realm, identifier in world.realm_biome_ids.items():
        music, battle, boss, ambience, _, _ = REGIONS[realm]
        result[identifier] = dict(music=music, battle=battle, boss=boss, ambience=ambience)
    for key, identifier in world.local_map_ids.items():
        if key in ('headquarters', 'starting_town', 'heart_below'):
            music, battle, boss, ambience = {
                'headquarters': (32, 14, 15, 125),
                'starting_town': (40, 14, 15, 124),
                'heart_below': (None, 23, 20, 126),
            }[key]
        else:
            realm = next(name for name in REGIONS if key.endswith('_' + name.lower()))
            field_music, battle, boss, outdoor, dungeon, town = REGIONS[realm]
            if key.startswith(('dungeon_', 'inner_')):
                music, ambience = None, dungeon
                if key.startswith('inner_'):
                    boss = 30 if realm in ('Astravale', 'Gloamfen', 'Bellsunder') else 20
            else:
                music, ambience = town, outdoor
        result[identifier] = dict(music=music, battle=battle, boss=boss, ambience=ambience)
    result[185] = dict(music=42, battle=14, boss=15, ambience=96)
    return result


def apply_routes(world, biomes):
    for biome in biomes:
        spec = routes(world).get(biome['ID'])
        if spec:
            biome.update(MusicCue=spec['music'], BattleMusicCue=spec['battle'], BossMusicCue=spec['boss'])


FIELD_MUSIC_GAINS = {'Z1_SpawningMeadows': .54, 'Z2_Delende': .63, 'Z32_CobblestoneCrag': .46}


def rebalance_field_music(config):
    """Match measured field tracks to the approved opening without changing media."""
    def adjust(match):
        cue = match.group(1)
        if cue not in FIELD_MUSIC_GAINS:
            return match[0]
        return re.sub(r'(?m)^Volume=.*$', f'Volume={FIELD_MUSIC_GAINS[cue]:.3f}', match[0])
    return re.sub(r'(?m)^MusicCue=([^\n]+)\n.*?(?=\n(?:MusicCue|AmbienceCue)=|\Z)', adjust, config, flags=re.S)


def build_config(original, clips):
    def final_battle(match):
        block = re.sub(r'(?m)^PlayStart=.*$', 'PlayStart=86.236', match[0])
        return re.sub(r'(?m)^Volume=.*$', 'Volume=0.85', block)
    # Start at the native track's existing combat loop, preserving credits.
    result = re.sub(r'MusicCue=BattleFinal\n.*?(?=\n(?:MusicCue|AmbienceCue)=|\Z)',
                    final_battle, rebalance_field_music(original), flags=re.S)
    for clip in clips:
        result += ('\n\nAmbienceCue=' + clip['enum'] + '\n'
                   f"Path=HollowStar/{clip['key']}.mp3\nTitle={clip['title']}\n"
                   'Artist=ElevenLabs sound effects for The Hollow Star\n'
                   'PlayStart=0.000\nLoopStart=0.000\nLoopEnd=20.000\n'
                   f"Volume={clip['volume']:.3f}\n")
    return result


def install(game, destination):
    if game.resolve() == destination.resolve():
        raise ValueError('Audio requires a separate private game copy')
    clips = json.loads((ROOT / 'canon/AMBIENCE_LOOPS.json').read_text(encoding='utf-8'))
    assets = ROOT / 'assets/ambience/mixed'
    manifest = json.loads((assets / 'mix.json').read_text(encoding='utf-8'))['clips']
    for clip in clips:
        source = assets / (clip['key'] + '.mp3')
        if hashlib.sha256(source.read_bytes()).hexdigest() != manifest[clip['key']]['sha256']:
            raise ValueError('Ambience asset hash differs: ' + clip['key'])
    target = destination / 'Content/Audio/BGM/HollowStar'
    target.mkdir(parents=True, exist_ok=True)
    for clip in clips:
        shutil.copyfile(assets / (clip['key'] + '.mp3'), target / (clip['key'] + '.mp3'))
    original = (game / 'Content/Audio/bgm.config').read_text(encoding='utf-8')
    from prologue_media import install as install_prologue
    cinematic_config = install_prologue(destination)
    (destination / 'Content/Audio/bgm.config').write_text(build_config(original, clips) + cinematic_config, encoding='utf-8')
    print('Installed fifteen ambience loops and the verified cinematic images/two continuous tracks')


if __name__ == '__main__':
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument('game', type=Path)
    parser.add_argument('destination', type=Path)
    args = parser.parse_args()
    install(args.game, args.destination)
