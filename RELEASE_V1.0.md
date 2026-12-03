# v1.0 release notes
By RetchERezzed

Target: Crystal Project Steam 1.7.1.3, build 26982536. Campaign sequence: 2026120201. Two player assets: Framework.zip and HollowStar.zip. Extract them into the same folder and run Extended Framework/Extended Framework.exe, then choose Hollow Star through the native Mods menu. Fresh New Game is the supported v1.0 route.

The campaign package has 42 reconstructed outputs. Framework remains a separate, campaign-independent package. No original Steam executable, stock databases/worlds/textures, or saves are included in this repository. Binaries belong in release attachments.

Release-workspace evidence reports 75 Framework tests, 8 Workshop packaging tests, native route/collision/door/progression checks, and 47 native cinematic playback/skip cases (40 regional and 7 ending). Two independent CPU art-fitting matrices cover 364 and 336 cases, 700 total. Ending GPU review covers 28 art views across 7 resolution/aspect cases; intro and welcome GPU review also passed at 640x360, 800x600 stretch, and 2560x1080 stretch. Full 65-second narrated ending and native voice-window skip/return passed. These numbers describe release-workspace checks, not a fresh run from this sanitized checkout. No complete live campaign clear or certified play duration is claimed.

The public source checkout has known build limits documented in docs/BUILDING.md. Recommended player installation uses the verified release assets, not a rebuild of historical campaign checkpoints. Steam Workshop publication is planned as two separate items with the campaign requiring Extended Framework; neither item has a published ID yet.

The independent `framework/build.py --framework-only` build also passed from this sanitized source checkout with the private signing key supplied externally. Hollow Star remains a separate package; this does not remove the campaign rebuild limitations.
