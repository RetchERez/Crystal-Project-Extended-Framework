# Steam Workshop
By RetchERezzed

v1.0 release: Framework host sequence 2026120303 and Hollow Star sequence 2026120203. The creator completed the private subscription playtest and approved publication on December 3, 2026. Hollow Star requires Framework item 3849953788. The trailer belongs only to Hollow Star.

## Players

Subscribe to [Extended Framework](https://steamcommunity.com/sharedfiles/filedetails/?id=3849953788) and [The Hollow Star](https://steamcommunity.com/sharedfiles/filedetails/?id=3849954078). Wait for both downloads. The two-item arrangement keeps the framework independent of the campaign.

1. After both downloads finish, download and open the single-file **Extended-Framework-Setup.exe** from the [v1.0 release](https://github.com/RetchERez/Crystal-Project-Extended-Framework/releases/tag/v1.0.0), or open **Extended Framework.exe** from the downloaded Workshop Framework folder. Both open the same setup window; the single-file route avoids folder hunting
2. Close running games, then click **Enable for Steam** in the setup window. Setup saves a backup, updates Crystal Project's launch setting and restarts Steam when needed
3. Thereafter start the game through normal **Steam Play**
4. On a fresh setup with Hollow Star as your only installed campaign, it is already selected! Start a fresh New Game for v1.0. With several campaigns, choose **New Game > Mods > The Hollow Star > Apply** and allow the reload

Subscribe and finish downloads before setup. Subscription downloads the files; the one-time setup enables the external framework. Enable checks available downloads and your supported owned game before changing Steam settings; finish any missing download and retry if prompted. Normal setup needs no copy/paste or administrator access. Existing custom launch options are not replaced; setup explains the conflict and keeps **Play** available for portable/direct launch. Setup does not force-close games or force-kill Steam. Without the enabled framework, the native campaign entry is an information-only notice and does not load the campaign. Different campaign/add-on selections use separate save profiles. Keep the same selection when continuing. Original vanilla saves are not imported or converted.

Supported: Windows x64, .NET Framework 4.8, owned Crystal Project Steam 1.7.1 / Windows executable 1.7.1.3, build 26982536, with exact supported input hashes. Updates to the game can require compatible package updates. Only run code and publisher keys you trust. Reopen setup through `Enable Extended Framework.cmd` or `Extended Framework.exe --setup`. Click **Restore vanilla** to remove only the Framework-owned Steam launch setting. Restore preserves later unrelated Steam preferences and refuses to replace a later custom launch setting. Original game files and vanilla saves remain untouched. The [player guide](../framework/HOW_TO_USE.txt) retains manual launch-option copy/paste only as an advanced fallback.

GitHub users can instead download **Framework.zip** and **HollowStar.zip** from the [v1.0 release](https://github.com/RetchERez/Crystal-Project-Extended-Framework/releases/tag/v1.0.0), extract both into the same folder, and open `Extended Framework/Extended Framework.exe`, then click **Play** for direct launch without changing Steam launch settings. [Player troubleshooting](../framework/HOW_TO_USE.txt), [author API reference](../framework/sdk/API_REFERENCE.md), [trailer](https://www.youtube.com/watch?v=KRIyUM4xboI).

## Publisher records and final checks

The assigned item IDs are **3849953788** for Extended Framework and **3849954078** for The Hollow Star. The campaign's required-item relationship must point to that Framework item. A local source update, GitHub upload or prepared VDF does not establish that Steam relationship.

The publisher upload kit has separate `Upload Folders/Extended Framework` and `Upload Folders/The Hollow Star` content folders, plus previews, descriptions and VDF files in `Publisher Files`. Upload the prepared raw item folders. Do not use an editor publisher that rebuilds a native campaign header from the signed code-mod package. Keep signing keys, original game files, user profiles and research checkpoints outside all upload folders.

Description templates under `framework/workshop/` retain explicit publisher substitution tokens for the two item links. Their generated upload descriptions must contain the actual item URLs, real line breaks, production credits, campaign features and GitHub links. The YouTube trailer belongs only on The Hollow Star item; the Framework description must not contain a trailer link or video. Never publish a description with unresolved tokens or literal escaped newline text.

Before reporting publication complete, verify public visibility for both existing item IDs, the campaign required-item relationship, descriptions and uploaded payloads. Preserve the signed binaries and campaign package tested privately. The creator has now approved public v1.0 publication. Targeted release checks and their limits are recorded in [release checks](../RELEASE_V1.0.md).
