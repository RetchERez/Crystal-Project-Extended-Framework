"""Reproduce the approved Hollow Star base on the owned Steam 1.7.1 build.

Only the patcher's exact assembly identity guards change, in a private copy.
No frozen engine, authored inputs, installed game, or profile is overwritten.
Downstream encounter/terrain/pot/cinematic passes remain separate.
"""
from pathlib import Path
import hashlib
import json
import shutil
import subprocess

ROOT = Path(__file__).resolve().parents[2]
WORK = ROOT / 'work/release_hardening_20261202/rebase'
GAME = Path('C:/Program Files (x86)/Steam/steamapps/common/Crystal Project')
SOURCE_SHA256 = '718e43e25668c373247c56e32f2028b8a5cef3d80deb0517d628881d9f09158e'
BASE_SHA256 = '3193542ecb8a2f1a944cbb92c043ba3f110a059ab9731d971c7f6ad96c0c7c2a'
OLD_SOURCE_SHA256 = 'bd1ad18037edaa96250c52446e83c4cbc44cff0e833edbeaf570ed328748cff4'
INPUT_AGGREGATE_SHA256 = '7caffa1afb0deea1e019636b7b9ba61e70e899e6208d2734535aff888789fd68'
CANON_FILES = (
    'HERO_ROSTER_CANONICAL.json', 'AMBIENCE_LOOPS.json', 'AUDIO_ROUTING.json',
    'TERRAIN_EDGES.json', 'PROLOGUE_TIMING.json', 'JUMP_SECTIONS.json',
    'NATURAL_HOPS.json', 'ZONE_SECTIONS.json', 'CAMPAIGN_V29.json',
)


def digest(path):
    return hashlib.sha256(Path(path).read_bytes()).hexdigest()


def input_pins():
    source = ROOT / 'prototype_v010/native_patch'
    paths = sorted(source.glob('*.cs')) + sorted(source.glob('*.csproj'))
    paths += [ROOT / 'canon' / name for name in CANON_FILES]
    paths += [ROOT / 'work/zoned_world_20261119/travel-encounters.txt']
    files = {p.relative_to(ROOT).as_posix(): digest(p) for p in paths}
    aggregate = hashlib.sha256(json.dumps(files, sort_keys=True, separators=(',', ':')).encode()).hexdigest()
    if aggregate != INPUT_AGGREGATE_SHA256:
        raise ValueError('Full-engine patcher or frozen authored inputs changed: ' + aggregate)
    return dict(aggregate_sha256=aggregate, files=files)


def build_base(target=None, game=GAME):
    """Return a pinned 1.7.1 base executable, ready for downstream passes."""
    target = Path(target or WORK / 'engine171.exe').resolve()
    # Keep this helper's artifacts inside its dedicated rebase workspace.
    if not target.is_relative_to(WORK.resolve()):
        raise ValueError('Rebase output must stay inside ' + str(WORK))
    original = Path(game).resolve() / 'Crystal Project.exe'
    if target == original:
        raise ValueError('Input overwrite prohibited')
    if digest(original) != SOURCE_SHA256:
        raise ValueError('Unsupported owned Steam assembly: ' + digest(original))
    pins = input_pins()
    WORK.mkdir(parents=True, exist_ok=True)
    private_source = WORK / 'native_patch'
    private_source.mkdir(exist_ok=True)
    for relative in pins['files']:
        source = ROOT / relative
        if source.parent == ROOT / 'prototype_v010/native_patch':
            shutil.copy2(source, private_source / source.name)
    program = private_source / 'Program.cs'
    text = program.read_text(encoding='utf-8-sig')
    if text.count(OLD_SOURCE_SHA256) != 1 or text.count('"1.7.0.1"') != 1:
        raise ValueError('Expected exact original source identity guards once')
    text = text.replace(OLD_SOURCE_SHA256, SOURCE_SHA256).replace('"1.7.0.1"', '"1.7.1.3"')
    program.write_text(text, encoding='utf-8')
    project = private_source / 'HollowStar.Patcher.csproj'
    commands = [
        ['dotnet', 'build', str(project), '-c', 'Release', '--nologo', '-v', 'quiet'],
        ['dotnet', str(private_source / 'bin/Release/net6.0/HollowStar.Patcher.dll'),
         str(original), str(target), str(ROOT / 'canon/HERO_ROSTER_CANONICAL.json'),
         str(ROOT / 'work/zoned_world_20261119/travel-encounters.txt')],
    ]
    logs = []
    for command in commands:
        result = subprocess.run(command, cwd=ROOT, capture_output=True, text=True)
        logs.append(dict(command=command, returncode=result.returncode,
                         stdout=result.stdout, stderr=result.stderr))
        if result.returncode:
            (WORK / 'build-base-log.json').write_text(json.dumps(logs, indent=2) + '\n')
            raise RuntimeError(result.stdout + result.stderr)
    if digest(target) != BASE_SHA256:
        raise ValueError('Non-reproducible Steam 1.7.1 base: ' + digest(target))
    if digest(original) != SOURCE_SHA256 or input_pins() != pins:
        raise ValueError('Read-only source changed during rebase')
    report = dict(passed=True, source=str(original), source_sha256=SOURCE_SHA256,
                  source_clr_version='1.7.1.3', output=str(target), output_sha256=BASE_SHA256,
                  original_source_guard=OLD_SOURCE_SHA256,
                  private_source_changes=['expected SHA256', 'CLR version'],
                  inputs=pins, game_launched=False, installed_game_written=False,
                  personal_profile_written=False, static_scope_audit='current_patch_scope/three-way.json',
                  limitation='Full-engine base only; downstream patches and release verification are separate.')
    (WORK / 'build-base-log.json').write_text(json.dumps(logs, indent=2) + '\n')
    (WORK / 'build-base-QA.json').write_text(json.dumps(report, indent=2) + '\n')
    return target


if __name__ == '__main__':
    print(build_base())
