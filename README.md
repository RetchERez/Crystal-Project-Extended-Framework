# Extended Framework and The Hollow Star
By RetchERezzed

Extended Framework is a campaign-independent loader and author SDK for Crystal Project. The Hollow Star is a separate story campaign built on it. This private v1.0 validation build provides two player downloads, an optional Author SDK, and the source and guides in this repository. GitHub, release drafts and both Workshop items must remain private until the creator tests the build by subscribing to both items and explicitly authorizes publication.

## Test the private v1.0 build

1. Own and install Crystal Project on Steam. Supported input: Steam 1.7.1, Windows executable 1.7.1.3, build 26982536, on Windows x64 with .NET Framework 4.8. Exact owned-file hashes are checked
2. Open [private release drafts](https://github.com/RetchERez/Crystal-Project-Extended-Framework/releases). Download **Framework.zip** and **HollowStar.zip**, and extract both into the same folder, preserving their contents
3. Run `Extended Framework/Extended Framework.exe`. Choose **New Game > Mods > The Hollow Star > Apply** and allow the game to reload. Start a fresh New Game for v1.0
4. For optional normal Steam Play, run `Enable Extended Framework.cmd` once. Paste the exact launch option it supplies into Crystal Project > Properties > General > Launch Options. Preserve its quotes and `%command%` token. The helper does not edit Steam configuration automatically

For the requested private subscription test, subscribe to [Extended Framework on Steam Workshop](https://steamcommunity.com/sharedfiles/filedetails/?id=3849953788) and [The Hollow Star on Steam Workshop](https://steamcommunity.com/sharedfiles/filedetails/?id=3849954078), wait for both downloads, and follow the same enable-once and native Mods flow. These item pages require authorized private access. [Workshop guide](docs/STEAM_WORKSHOP.md).

The framework constructs an isolated runtime from your verified owned game. Original Steam files remain available for vanilla play. Remove the supplied Steam launch option to restore normal vanilla Steam Play. Each campaign and add-on set has a separate persistent profile. Select the same set to continue its saves; vanilla saves are not converted. Start a fresh campaign rather than moving saves between loadouts.

## Features

Extended Framework supports signed packages, trusted publishers, dependencies and minimum release sequences, conflict and supported-campaign declarations, a native Mods-menu bridge, separate loadout profiles, and verified host updates. Its API v1 provides initialization, content-ready and frame callbacks, game assembly access, active-package metadata, per-mod persistent data and logging.

The Hollow Star adds eight realms, 24 recruitable companions, regional towns and dungeons, eight Archdemons and Vardrek, voiced story cinematics, regional memory scenes and a 65-second ending. Its campaign extensions provide terrain and exploration refinements, wildlife, mounts, small jar pickups and 20 cats and dogs across 10 town areas, with Meow, Bark and matching sound effects. These gameplay extensions are campaign-owned and are not general Framework API methods. The final-boss artwork and restored exploration music and ambience are part of the current v1.0 update.

[Watch the trailer](https://www.youtube.com/watch?v=KRIyUM4xboI).

## Authors and source

- [Player guide and troubleshooting](framework/HOW_TO_USE.txt)
- [Complete author API reference](framework/sdk/API_REFERENCE.md), covering every exposed member, lifecycle behavior, package manifests and SDK tools
- [Build notes](docs/BUILDING.md), including prerequisites and signing
- [Contributing](CONTRIBUTING.md), [v1.0 release checks](RELEASE_V1.0.md), [licensing](LICENSING.md) and [credits](CREDITS.md)

The optional **Author-SDK.zip** release download contains the API reference, build/pack tools and logging sample. Players need only the two player ZIPs. Do not ship a second API DLL inside a mod or share a private signing key.

The Framework can be built independently. This source snapshot is not a complete reproducible build of the released Hollow Star campaign: private frozen checkpoints, approved production media and owned inputs are absent. No original game executable, bulk databases, stock worlds/textures, user saves or publisher private keys belong in this repository. Use the release assets for playing.

AI-Directed by Retch. Art, writing, programming and documentation include AI assistance. [Full production credits](CREDITS.md). No complete live campaign clear or certified play duration is claimed.
