# v1.0 - Extended Framework and The Hollow Star
By RetchERezzed

Released December 3, 2026, after the creator's private subscription playtest and explicit publication approval!

## Start playing!

1. Own and install Crystal Project on Steam
2. Subscribe to [Extended Framework](https://steamcommunity.com/sharedfiles/filedetails/?id=3849953788) and [The Hollow Star](https://steamcommunity.com/sharedfiles/filedetails/?id=3849954078), then wait for both downloads
3. Open **Extended-Framework-Setup.exe** and click **Enable for Steam** once, with running games closed
4. Use normal **Steam Play**! Hollow Star is selected automatically on a fresh setup when it is your only campaign

With several campaigns, choose **New Game > Mods > Apply**. Start a fresh New Game for v1.0. Setup also offers **Play** for direct launching and **Restore vanilla** to remove only its own Steam launch setting. Custom launch options are preserved.

Portable players can extract **Framework.zip** and **HollowStar.zip** into the same folder, then open **Extended Framework/Extended Framework.exe**. **Author-SDK.zip** is optional and intended for mod creators. **SHA256SUMS.txt** lists the download hashes.

[Read The Hollow Star F.A.Q.](https://github.com/RetchERez/Crystal-Project-Extended-Framework/blob/main/docs/HOLLOW_STAR_FAQ.md) for required downloads, setup, saves and troubleshooting!

## The Hollow Star

Explore eight realms in a story about lost memories and the people who remember one another! Recruit 24 fixed-job companions and build your own headquarters, with a Suikoden-like approach to recruitment. Expect exploration, minimal jumping and no puzzles.

The campaign includes voiced illustrated cutscenes, regional memory scenes, eight Archdemons, Vardrek's custom final-boss appearance, regional music and ambience, cats and dogs with interaction sounds, and an illustrated ending with credits. The final closing message is **Special thanks to You!**

[Watch the official trailer](https://www.youtube.com/watch?v=KRIyUM4xboI).

## Extended Framework

The separate framework loads signed campaigns and compatible code add-ons through the native Mods menu. It validates supported owned-game files, publishers, dependencies and conflicts, provides separate persistent save profiles for each loadout, and accepts verified host updates.

API v1 provides initialization, content-ready and frame callbacks, game assembly access, active-package metadata, per-mod persistent data and logging. The optional SDK documents every exposed member and includes an example and package tools. Hollow Star demonstrates custom cinematics, content and engine extensions; these are campaign-owned systems, not generic API v1 methods.

The title menu uses **Extended Framework active!** with each enabled campaign or add-on on its own **Name enabled!** line.

## Requirements and verification

Windows x64, .NET Framework 4.8 and an owned Crystal Project Steam 1.7.1 installation are required. The supported Windows executable is 1.7.1.3, build 26982536, with exact supported hashes. Game updates may require compatible package updates.

The release preserves the game binaries and signed campaign used in the private playtest. Framework host sequence: **2026120303**. Campaign sequence: **2026120203**, with 48 reconstructed outputs. Final focused checks passed: 24 runtime tests, 22 native bridge/updater tests and all 8 packaging checks. Earlier targeted checks covered cinematics, final-boss framing, credits and save isolation. The actual subscribed runtime confirms Hollow Star selected and On; the creator reported that the live build works.

This is not a claim of a complete witnessed campaign clear, certified balance, a certified play duration or universal mod compatibility. The final two-line label was verified through runtime/native checks; the agent did not complete its live title-menu screenshot check before the creator took over.

Original game files and vanilla saves remain untouched by the framework. Do not move saves between campaign/add-on profiles. Code add-ons run with your user permissions, so use publishers you trust. No original executable, bulk game archives, user saves or private signing keys are distributed. The framework source can be built independently; the campaign's private production checkpoints and media are not a complete reproducible source build. See [build notes](https://github.com/RetchERez/Crystal-Project-Extended-Framework/blob/main/docs/BUILDING.md).

## Production credits

AI-Directed by Retch

Art, writing, programming and documentation include assistance from ChatGPT / OpenAI. Early Claude / Anthropic assistance is credited as reported by Retch. Narration, original cinematic music and ambience use ElevenLabs. Original Crystal Project: Andrew Willman. See [full credits](https://github.com/RetchERez/Crystal-Project-Extended-Framework/blob/main/CREDITS.md).

## Special Thanks

Dedicated to my mom, Patricia
