# Extended Framework and The Hollow Star
By RetchERezzed

Extended Framework is a campaign-independent loader and author SDK for Crystal Project. The Hollow Star is a separate story campaign built on that framework. This repository contains their source and authoring material. Player downloads belong in GitHub Releases as two separate assets: Framework.zip and HollowStar.zip.

Features include signed campaign and add-on packages, dependency and version checks, a native Mods-menu bridge, and separate campaign save profiles. The Hollow Star adds an authored world, companions, regional stories, cinematic presentation, and campaign-specific engine patches. Those gameplay patches are not general Framework APIs.

## Play v1.0

1. Own Crystal Project on Steam and install Steam version 1.7.1 (Windows executable 1.7.1.3), build 26982536. This release supports that version only and checks input hashes.
2. Open this repository's Releases and download Framework.zip and HollowStar.zip from the private v1.0 release-candidate draft. Extract both into the same folder, preserving their contents.
3. Run Extended Framework/Extended Framework.exe. Choose Hollow Star through New Game > Mods and Apply if it is not already selected. Start a fresh New Game for v1.0.
4. To use normal Steam Play, run the included Enable Extended Framework.cmd once, or the launcher's --enable-steam helper. Paste the exact launch option it displays into Crystal Project > Properties > General > Launch Options. Preserve the quotes and %command% token. The helper does not edit Steam configuration automatically.

The framework reconstructs its runtime from your verified owned installation. Steam game files remain the vanilla fallback. Remove the supplied Steam launch option to return normal Steam Play to vanilla. Framework campaign profiles are separate; keep your existing saves and do not move campaign saves into vanilla.

[Steam Workshop publishing guide](docs/STEAM_WORKSHOP.md). Two separate Steam Workshop items are planned: Extended Framework, and The Hollow Star with Extended Framework as a required dependency. They are unpublished. No Workshop IDs, subscription links, or completed dependency relationship are available yet. GitHub source and release staging do not publish Workshop items.

## Source and authoring

- [Build notes](docs/BUILDING.md) explain prerequisites, signing, and the limits of the public campaign sources.
- [Contributing](CONTRIBUTING.md) explains safe changes and useful bug reports.
- [v1.0 release notes](RELEASE_V1.0.md) distinguish automated checks from live play evidence.
- [Licensing](LICENSING.md) and [credits](CREDITS.md) describe ownership and third-party notices.

The verified release ZIPs are the recommended player path. This source snapshot is not a complete reproducible build of the released Hollow Star package: private frozen checkpoints, approved media, and owned game inputs are absent. It contains no original game executable, game databases, stock worlds/textures, user saves, or publisher private key.
