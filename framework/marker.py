"""Produce the native, gameplay-inert Hollow Star notice.

This identity belongs only to the notice. Never use the real campaign ID here:
vanilla saves that explicitly select the notice must remain foreign to Hollow
Star's saved-header guard. The signed .hspack is loaded by Extended Framework.
"""
import argparse
import hashlib
import json
from pathlib import Path
import zlib

MARKER_ID = '779423f9-8781-480d-9d0a-5faf6812d047'
CAMPAIGN_ID = 'c9ae41e4-b58e-4979-a186-5e6bf667e4ac'
TITLE = 'The Hollow Star (requires Extended Framework)'
EMPTY_TABLES = ('Abilities', 'Animations', 'Biomes', 'Difficulties', 'Equipment',
                'Genders', 'Items', 'Jobs', 'Monsters', 'Passives', 'Recipes',
                'Sparks', 'Statuses', 'Troops', 'Entities')


def produce(outputpath):
    """Write one deterministic native JSON notice; return its identity and hashes."""
    path = Path(outputpath)
    record = dict(
        ID=MARKER_ID, Title=TITLE, Author='RetchERezzed', Version='1.0',
        EditorVersion=35, Timestamp='2026-11-20T00:00:00Z', System=None,
        Description=(
            'By RetchERezzed. This is an information-only entry; normal Steam Play stays vanilla. '
            'Selecting this entry does not load The Hollow Star campaign or change gameplay. '
            'Enable Extended Framework once, then start Crystal Project through Steam and select The Hollow Star in the in-game Mods menu. '
            'If explicitly selected in vanilla, this notice may be recorded in native save mod metadata. '
            'It is not the campaign and does not make that save compatible with Hollow Star. '
            'No save import or migration is performed.'),
    )
    # Native HMods.Populate* dereferences each array even for a no-op mod.
    record.update({name: [] for name in EMPTY_TABLES})
    raw = (json.dumps(record, indent=2, ensure_ascii=False) + '\n').encode('utf-8')
    path.parent.mkdir(parents=True, exist_ok=True)
    path.write_bytes(raw)
    return dict(id=MARKER_ID, title=TITLE, path=str(path.resolve()),
                sha256=hashlib.sha256(raw).hexdigest(), crc32=f'{zlib.crc32(raw):08x}', bytes=len(raw))


if __name__ == '__main__':
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument('outputpath', type=Path)
    print(json.dumps(produce(parser.parse_args().outputpath), indent=2))
