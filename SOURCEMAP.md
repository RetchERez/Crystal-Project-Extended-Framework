# Source map
By RetchERezzed

This source snapshot preserves authored code. It excludes owned game inputs, media, private release checkpoints, provider credentials and private voice identifiers. It does not reproduce the complete released campaign from a clean checkout. Use the verified release ZIPs to play.

| Repository path | Source purpose and original layout |
| --- | --- |
| framework/ | Campaign-independent launcher, SDK, bootstrap, runtime and source tests. The independent build route is documented in docs/BUILDING.md. |
| prototype_v010/native_patch/ | Campaign engine patches retained in their authoring layout. |
| prototype_v010/encounter_patch/ | Campaign encounter patcher. |
| prototype_v010/victory_cinematics/ | Regional victory and ending patcher/runtime. |
| prototype_v010/rounded_terrain/ | Campaign rounded terrain rendering. |
| prototype_v010/tools/ and canon/ | Authored world/content tools and canonical specifications. |
| campaign/extensions/liftable_pots/ | Authored C#, project files, build helper, native probes and particle baseline probe relocated from work/liftable_pots_20261122/. |
| campaign/extensions/terrain_slopes/ | Authored slope patcher, project files, build helper and native probe relocated from work/terrain_slopes_20261122/. |
| campaign/audio/ | Offline ending mixer and source checks relocated from work/release_hardening_20261202/audio/. ROOT is adjusted to the repository root; generated QA.json now lives beside the mixer. |
| tools/ | Authored optional generation clients and offline media preparation. |

Relocated extension helpers use their own directory for projects and generated outputs. Their pinned engine input hashes, .NET SDK/Mono.Cecil paths and native-probe fixture assumptions remain tied to the authoring pipeline. Other builders may still refer to their historical work/ paths. Resolve those paths deliberately when integrating the relocated sources; do not treat old private checkpoints as public dependencies or bypass input-hash guards. No patcher was built or executed for this source relocation.

Audio mixing needs the separately supplied approved media and alignment/provenance files, Python NumPy and FFmpeg (or imageio-ffmpeg). The ending audio checks require a locally generated campaign/audio/QA.json and HOLLOW_STAR_VOICE_ID set to the expected author-owned provider voice. Original provider identifiers were removed. Restore your own voice configuration and provenance before generation; no provider account is included.

Optional .mjs tools require Node.js and the external @elevenlabs/elevenlabs-js library. Supply ELEVENLABS_API_KEY through your own local environment. The historical npm commands and .env.local mentioned by some scripts refer to the private authoring workspace; no package scripts, credentials or node_modules are included here. Generation makes external API requests and may incur charges. Offline preparation uses no generation API and accepts --ffmpeg rather than a private user installation path.

Framework can be built independently with locally configured prerequisites and your own external signing identity. Hollow Star still depends on excluded frozen release checkpoints, prepared owned inputs and approved media. Preserving these sources does not change that limitation.
