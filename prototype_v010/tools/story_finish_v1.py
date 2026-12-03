"""Remove one optional route-survey interaction while preserving world entities."""
import copy

from entity_authoring import action, say


PREFIX = 'THS_SideQuest_Glasswind_'
TARGETS = {
    107010: ('giver', (
        "Neme: The baker asked me to walk to his kitchen. Twelve steps. I may ask to be paid in rolls.",
        "A warm loaf makes a fine excuse to visit a friend.",
    )),
    107011: ('site', (
        "NORTH ROUTE: The level path passes through a narrow gate to an exposed loading shelf. Keep clear of the edge.",
    )),
    107012: ('site2', (
        "RESERVOIR ROAD: A broad gate leads to a covered unloading bay. The signed level path returns to Bellstep.",
    )),
}


def _references(value, path=()):
    if isinstance(value, str):
        if PREFIX in value:
            yield path, value
    elif isinstance(value, dict):
        for key, item in value.items():
            if isinstance(key, str) and PREFIX in key:
                yield path + (key,), key
            yield from _references(item, path + (key,))
    elif isinstance(value, list):
        for index, item in enumerate(value):
            yield from _references(item, path + (index,))


def apply_story_finish(mod):
    """Replace only target NPC page Actions in-place and return a bounded report.

    Validation precedes mutation. An external reference or changed/missing target
    fails closed so the caller can review progression dependencies. Entity keys,
    page/outfit conditions, positions, collision and all other fields are retained.
    Reapplying the helper produces the same data. No file or game access occurs.
    """
    entities = mod.get('Entities', [])
    found = {}
    for index, entity in enumerate(entities):
        identifier = entity.get('ID')
        if identifier not in TARGETS:
            continue
        if identifier in found:
            raise ValueError('Duplicate story-finish entity: ' + str(identifier))
        npc = entity.get('NpcData') or {}
        if npc.get('Key') != PREFIX + TARGETS[identifier][0]:
            raise ValueError('Unexpected story-finish entity key: ' + str(identifier))
        pages = npc.get('Pages')
        if not isinstance(pages, list) or not pages or any(
                not isinstance(page, dict) or not isinstance(page.get('Actions'), list)
                for page in pages):
            raise ValueError('Missing story-finish page/actions: ' + str(identifier))
        found[identifier] = (index, entity)
    if set(found) != set(TARGETS):
        raise ValueError('Missing story-finish entities: ' + str(sorted(set(TARGETS) - set(found))))

    target_indexes = {value[0] for value in found.values()}
    references = list(_references(mod))
    external = [(path, text) for path, text in references if not (
        len(path) >= 2 and path[0] == 'Entities' and path[1] in target_indexes)]
    if external:
        raise ValueError('Route-survey references outside the three targets: ' + repr(external))

    snapshots = {identifier: copy.deepcopy(entity) for identifier, (_, entity) in found.items()}
    page_count = 0
    for identifier, (_, entity) in found.items():
        for page in entity['NpcData']['Pages']:
            page['Actions'] = [action(0)] + [say(line) for line in TARGETS[identifier][1]] + [action(2)]
            page_count += 1

    # Compare everything except the intentionally replaced action arrays.
    for identifier, (_, entity) in found.items():
        restored = copy.deepcopy(entity)
        before = snapshots[identifier]
        for page, old_page in zip(restored['NpcData']['Pages'], before['NpcData']['Pages']):
            page['Actions'] = old_page['Actions']
        if restored != before:
            raise AssertionError('Story finish modified entity metadata: ' + str(identifier))

    return {
        'entityIds': sorted(found),
        'pageCount': page_count,
        'referencesAudited': len(references),
        'externalReferences': 0,
        'conditionsPreserved': True,
        'spatialMetadataPreserved': True,
        'replacementActionTypes': [0, 1, 2],
        'questFlagsWritten': [],
        'rewardsAdded': 0,
    }
