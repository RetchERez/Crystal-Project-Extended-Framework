"""Register campaign-owned Vardrek art through the native mod texture loader."""
from pathlib import Path
import hashlib

ROOT = Path(__file__).resolve().parents[2]
ART_PATH = ROOT / 'assets/monsters/vardrek/HS_Vardrek.png'
TEXTURE_KEY = 'Monster/HS_Vardrek'
OUTPUT_PATH = 'Content/Mods/The Hollow Star v1.0/Monster/HS_Vardrek.png'
PAYLOAD = 'payload/vardrek-boss.png'
VISUAL_FIELDS = dict(TexturePath=TEXTURE_KEY, TextureFocusX=244, TextureFocusY=74,
                     TextureBubbleX=282, TextureBubbleY=45)


def apply_art(mod):
    """Change only the existing final boss visual registration and loader flag."""
    bosses = [m for m in mod['Monsters'] if m['ID'] == 1990]
    if len(bosses) != 1:
        raise ValueError('Expected exactly one existing Vardrek monster1990')
    bosses[0].update(VISUAL_FIELDS)
    mod['HasCustomContent'] = True
    validate_contract(mod)
    return dict(monster_id=1990, texture=TEXTURE_KEY, dimensions=[463, 394],
                focus=[244, 74], bubble=[282, 45], output=OUTPUT_PATH)


def validate_contract(mod):
    boss = next((m for m in mod['Monsters'] if m['ID'] == 1990), None)
    if mod.get('HasCustomContent') is not True or not boss:
        raise ValueError('Vardrek custom art requires the native custom content loader')
    if any(boss.get(k) != v for k, v in VISUAL_FIELDS.items()):
        raise ValueError('Vardrek texture or registration differs from the approved art')


def add_package_art(manifest, entries):
    """Add one original PNG payload, safely replacing its own prior manifest row."""
    data = ART_PATH.read_bytes()
    sha = hashlib.sha256(data).hexdigest()
    rows = [o for o in manifest['outputs'] if o['path'] == OUTPUT_PATH]
    if len(rows) > 1:
        raise ValueError('Duplicate Vardrek art outputs')
    if rows and rows[0]['payload'] != PAYLOAD:
        raise ValueError('Vardrek output uses an unexpected payload')
    manifest['outputs'][:] = [o for o in manifest['outputs'] if o['path'] != OUTPUT_PATH]
    manifest['outputs'].append(dict(path=OUTPUT_PATH, kind='file', source=None,
        payload=PAYLOAD, sha256=sha, bytes=len(data), payloadSha256=sha))
    entries[PAYLOAD] = data
    return dict(path=OUTPUT_PATH, sha256=sha, bytes=len(data))
