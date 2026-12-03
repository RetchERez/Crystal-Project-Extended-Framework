"""Install verified offline cinematic assets into the private game copy."""
from pathlib import Path
import hashlib
import json
import shutil

ROOT=Path(__file__).resolve().parents[2]

def configuration():
    manifest=json.loads((ROOT/'assets/prologue/mixed/mix.json').read_text(encoding='utf-8'))
    timings=manifest['scenes']
    welcome_index=len(timings)-1
    result=[]
    for index,scene in enumerate(timings):
        title='The Falling Star' if index<welcome_index else "Nan's Welcome"
        credit='ElevenLabs score and narration for The Hollow Star' if index<welcome_index else 'ElevenLabs narration for The Hollow Star'
        result.append(f"\n\nMusicCue=HSPrologue{index}\nPath={scene['path']}\nTitle={title}\n"
                      f"Artist={credit}\n"
                      f"PlayStart=0.000\nLoopStart=0.000\nLoopEnd={manifest['prologue_seconds'] if index<welcome_index else scene['seconds']:.3f}\nVolume=1.000\n")
    return ''.join(result)

def install(destination):
    destination=Path(destination).resolve()
    if 'steamapps/common' in destination.as_posix().lower():
        raise ValueError('Cinematics must be installed to a separate private copy')
    art=json.loads((ROOT/'assets/prologue/final/art_manifest.json').read_text(encoding='utf-8'))
    mixes=json.loads((ROOT/'assets/prologue/mixed/mix.json').read_text(encoding='utf-8'))['tracks']
    timings=json.loads((ROOT/'canon/PROLOGUE_TIMING.json').read_text(encoding='utf-8'))['scenes']
    for index,scene in enumerate(mixes):
        source=ROOT/'assets/prologue/mixed'/scene['file']
        if hashlib.sha256(source.read_bytes()).hexdigest()!=scene['sha256']:
            raise ValueError('Cinematic audio hash mismatch')
        target=destination/'Content/Audio/BGM/HollowStar/Prologue'/source.name
        target.parent.mkdir(parents=True,exist_ok=True);shutil.copyfile(source,target)
    for index in sorted({row['image_index'] for row in timings}):
        source=ROOT/'assets/prologue/final'/f'scene_{index}.png'
        # Verify against the selected final file, including any framing revision.
        candidates=[row for row in art['assets'] if row.get('file','').endswith(source.name)
                    or row.get('filename','')==source.name or row.get('scene')==index or row.get('index')==index]
        if len(candidates)!=1:
            raise ValueError('Ambiguous final art manifest entry: '+source.name)
        if hashlib.sha256(source.read_bytes()).hexdigest()!=candidates[0]['sha256']:
            raise ValueError('Cinematic art hash mismatch: '+source.name)
        target=destination/'Content/Textures/HSPrologue'/source.name
        target.parent.mkdir(parents=True,exist_ok=True);shutil.copyfile(source,target)
    return configuration()
