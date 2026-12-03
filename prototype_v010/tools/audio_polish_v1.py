"""Fill omitted exploration music while preserving the separate ambience channel.

Native GetFieldCue returns a biome's nullable MusicCue directly: null does not
inherit another biome's music. Reuse the owner's existing score, never generate,
replace, remix or redistribute stock recordings. By RetchERezzed.
"""

# ID, native TrackCue enum, exact owned bgm.config title, scene rationale.
TRACKS = {
    32: ('Z1_SpawningMeadows', 'Woodland Murmur', 'Temperate woodland exploration'),
    47: ('Z22_TheSequoia', 'Forgotten Land', 'Ancient living-root halls'),
    49: ('Z24_CapitalPipeline', 'Oppressive Ambiance', 'Restrained industrial forge interior'),
    53: ('Z30_AncientReservoir', 'nightWalk', 'Reflective marsh exploration'),
    54: ('Z32_CobblestoneCrag', 'Windsong Cavern', 'Rock, wind and sheltered mountain/ash landscape'),
    57: ('Z35_TheDeepSea', 'Tidal Tribute', 'Submerged observatory and tidal ruins'),
    66: ('Z90_IceLibrary', 'Clockwork, part two', 'Quiet observatory mechanisms'),
    67: ('Z58_CastleSequoia', 'Bells', 'Solemn bell-tower and cathedral identity'),
    69: ('Z56_AncientLabyrinth', 'The Chronicle', 'Ancient desert palace and cistern'),
    70: ('Z57_CastleRamparts', 'Will of Wisp', 'Final ruined-castle approach without battle fanfare'),
    73: ('Z154_JadeCavern', 'Jade Caverns', 'Deep marsh sepulcher stone chambers'),
}

# Main dungeon and sanctum retain one continuous local score across thresholds.
MUSIC_BY_BIOME = {
    175: 32, 178: 67, 180: 54, 181: 53,
    157: 47, 166: 47, 154: 54, 163: 54,
    150: 66, 159: 66, 151: 67, 160: 67,
    156: 69, 165: 69, 153: 49, 162: 49,
    155: 73, 164: 73, 152: 57, 161: 57,
    184: 70, 186: 54,
}


def apply_music(mod):
    """Fill 21 null MusicCue fields and use a cavern score in biome186.

    Validate the whole target set first, so an unexpected source fails atomically.
    A second application is harmless. Ambience, battle/boss and cinematics are
    deliberately outside this data-only helper's mutation surface.
    """
    biomes = {b['ID']: b for b in mod['Biomes']}
    for identifier, cue in MUSIC_BY_BIOME.items():
        if identifier not in biomes:
            raise ValueError(f'Missing audio-polish biome: {identifier}')
        previous = 32 if identifier == 186 else None
        if biomes[identifier].get('MusicCue') not in (previous, cue):
            raise ValueError(f'Unexpected existing music for biome {identifier}')
    changes = []
    for identifier, cue in MUSIC_BY_BIOME.items():
        biome = biomes[identifier]
        if biome.get('MusicCue') == cue:
            continue
        enum, title, rationale = TRACKS[cue]
        changes.append(dict(biome_id=identifier, name=biome['Name'], before=biome.get('MusicCue'),
                            after=cue, enum=enum, title=title, rationale=rationale))
        biome['MusicCue'] = cue
    return dict(changed_biomes=len(changes), changes=changes,
                ambience_channel_changed=False, audio_assets_changed=False,
                paid_generations=0, battle_or_story_changed=False)
