# Extended Framework and The Hollow Star
By RetchERezzed

Extended Framework is a campaign-independent loader and author SDK for Crystal Project. The Hollow Star is a separate story campaign built on it. This private v1.0 validation build provides a single-file setup download, two portable player ZIPs, an optional Author SDK, and the source and guides in this repository. GitHub, release drafts and both Workshop items must remain private until the creator completes the private subscription playtest of both items and explicitly authorizes publication.

## Test the private v1.0 build

The setup window is implemented, tested and included in the private Framework update. Keep this candidate private until the creator completes the subscription playtest.

1. Own and install Crystal Project on Steam. Supported input: Steam 1.7.1, Windows executable 1.7.1.3, build 26982536, on Windows x64 with .NET Framework 4.8. Exact owned-file hashes are checked
2. Subscribe to [Extended Framework on Steam Workshop](https://steamcommunity.com/sharedfiles/filedetails/?id=3849953788) and [The Hollow Star on Steam Workshop](https://steamcommunity.com/sharedfiles/filedetails/?id=3849954078). Wait for both downloads. These item pages require authorized private access
3. After both downloads finish, download and open the single-file **Extended-Framework-Setup.exe** from the [private release list](https://github.com/RetchERez/Crystal-Project-Extended-Framework/releases), or open **Extended Framework.exe** from the downloaded Workshop Framework folder. Both open the same setup window; the single-file route avoids folder hunting. Close running games, then click **Enable for Steam**. Setup saves a backup, updates Crystal Project's launch setting and restarts Steam when needed
4. Thereafter use normal **Steam Play**. On a fresh setup, Hollow Star is already selected when it is your only installed campaign. Start a fresh New Game for v1.0. With several campaigns, choose one through **New Game > Mods > Apply**

Subscribe and finish the selected downloads before setup. Enable checks available downloads and your supported owned game before changing Steam settings; finish any missing download and retry if prompted. Normal setup needs no manual copy/paste or administrator access. Existing custom launch options are not replaced; setup explains the conflict and keeps **Play** available. It does not force-close games or force-kill Steam. [Workshop guide](docs/STEAM_WORKSHOP.md).

For portable/direct launch, download **Framework.zip** and **HollowStar.zip** from the [private release drafts](https://github.com/RetchERez/Crystal-Project-Extended-Framework/releases), extract both into the same folder, preserving their contents, and open `Extended Framework/Extended Framework.exe`. Click **Play** in the setup window, then use the same native Mods flow. Play does not change Steam launch settings.

Reopen setup through `Enable Extended Framework.cmd` or `Extended Framework.exe --setup`. Click **Restore vanilla** to remove only the Framework-owned Steam launch setting. Restore preserves later unrelated Steam preferences and refuses to replace a later custom launch setting. The [player guide](framework/HOW_TO_USE.txt) retains a manual launch-option procedure only as an advanced fallback.

The framework constructs an isolated runtime from your verified owned game. Original game files and vanilla saves remain untouched. Each campaign and add-on set has a separate persistent profile. Select the same set to continue its saves; vanilla saves are not converted. Start a fresh campaign rather than moving saves between loadouts.

## Features

Extended Framework supports signed packages, trusted publishers, dependencies and minimum release sequences, conflict and supported-campaign declarations, a native Mods-menu bridge, separate loadout profiles, and verified host updates. Its API v1 provides initialization, content-ready and frame callbacks, game assembly access, active-package metadata, per-mod persistent data and logging.

The Hollow Star adds eight realms, 24 recruitable companions, regional towns and dungeons, eight Archdemons and Vardrek, voiced story cinematics, regional memory scenes and a 65-second ending. Its campaign extensions provide terrain and exploration refinements, wildlife, mounts, small jar pickups and 20 cats and dogs across 10 town areas, with Meow, Bark and matching sound effects. These gameplay extensions are campaign-owned and are not general Framework API methods. The final-boss artwork and restored exploration music and ambience are part of the current v1.0 update.

[Watch the trailer](https://www.youtube.com/watch?v=KRIyUM4xboI).

## Authors and source

- [Player guide and troubleshooting](framework/HOW_TO_USE.txt)
- [Complete author API reference](framework/sdk/API_REFERENCE.md), covering every exposed member, lifecycle behavior, package manifests and SDK tools
- [Build notes](docs/BUILDING.md), including prerequisites and signing
- [Contributing](CONTRIBUTING.md), [v1.0 release checks](RELEASE_V1.0.md), [licensing](LICENSING.md) and [credits](CREDITS.md)

The optional **Author-SDK.zip** release download contains the API reference, build/pack tools and logging sample. Portable players need only the two player ZIPs; Workshop players subscribe to both items. Do not ship a second API DLL inside a mod or share a private signing key.

The Framework can be built independently. This source snapshot is not a complete reproducible build of the released Hollow Star campaign: private frozen checkpoints, approved production media and owned inputs are absent. No original game executable, bulk databases, stock worlds/textures, user saves or publisher private keys belong in this repository. Use the release assets for playing.

AI-Directed by Retch. Art, writing, programming and documentation include AI assistance. [Full production credits](CREDITS.md). No complete live campaign clear or certified play duration is claimed.

Workshop discovery follows Steam's installed-item list. Leftover folders after
unsubscribing are ignored. Portable packages remain available until removed.
An explicit remembered campaign choice is preserved. A temporary stock default
while downloads finish does not prevent the later campaign from auto-selecting.

The title screen shows **Extended Framework active!** at the top right, with each
enabled campaign/add-on name on its own **Name enabled!** line underneath. The
stock base-game package is not listed as an extra mod.
