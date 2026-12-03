# Private v1.0 validation build notes
By RetchERezzed

Status: prepared for private validation only. Keep this repository, release drafts and both Workshop items private. The creator will subscribe to both items and test before deciding whether to authorize a public release. No public release or completed user playtest is claimed.

Target: Crystal Project Steam 1.7.1, Windows executable 1.7.1.3, build 26982536. Current Framework host: sequence 2026120303. Campaign target: sequence 2026120203, 48 reconstructed outputs. Workshop players can subscribe to both items, wait for downloads, open **Extended-Framework-Setup.exe** and click **Enable for Steam** once. Then use normal Steam Play. On a fresh setup with Hollow Star as the only installed campaign, it is already selected. With several campaigns, use **New Game > Mods > Apply**. Portable player assets are **Framework.zip** and **HollowStar.zip**; extract both into the same folder and open `Extended Framework/Extended Framework.exe`, then click **Play**. Start a fresh New Game for v1.0.

## What is included

Extended Framework remains a separate, campaign-independent package with signed package validation, dependency/conflict resolution, native Mods selection, isolated profiles and an optional Author SDK. The Hollow Star supplies its own world, companions, cinematics, content and gameplay extensions. The current campaign update replaces the final boss's battle appearance with custom artwork, restores exploration music and ambience, and updates readable production credits. The update also adds 20 cats and dogs across 10 town areas, with Meow, Bark and matching sound effects. The final closing game message is "Special thanks to You!".

The story opening, welcome scenes, eight regional victory scenes and 65-second ending belong to the campaign. API v1 does not expose generic functions for those gameplay systems.

## Release checks

The subscription-startup update passed 34 focused checks: 23 launcher integration cases, 4 installed-item discovery cases and 7 host-update cases. Seven packaging checks passed; the owned-native-loader check was skipped because the creator had uninstalled the game for the clean subscription test. The earlier one-click baseline passed 119 Framework tests and all 8 packaging cases before that uninstall. No fresh native-game launch is claimed for this subscription update.

A fresh setup selects its sole installed campaign automatically. Remembered explicit choices remain in effect; several campaigns still use the native Mods menu. A temporary stock default while downloads finish does not prevent later auto-selection. Discovery ignores leftover Workshop folders absent from Steam's installed-item list. Workshop packages no longer create discoverable local fallback copies, so they remain managed by Steam. The campaign package remains byte-identical to the prior private build.

Generic launcher compilation passed using the unchanged pinned input-file catalogue and an externally supplied signing key while the owned game was uninstalled. This is not a fresh verification of a reinstalled game.

Earlier baseline evidence includes 47 native cinematic playback/skip cases (40 regional and 7 ending), 700 CPU artwork-fitting cases, 28 ending GPU views across seven resolution/aspect cases, and intro/welcome GPU checks at 640x360, 800x600 stretch and 2560x1080 stretch. Full 65-second narrated ending playback and native voice-window skip/return passed for that earlier baseline. Those observations do not by themselves verify the latest final-boss art/audio update.

The final signed package and installed runtime verify all 48 outputs. Installation checks confirm 227 original game and save files unchanged. The current native GPU check shows Vardrek's complete battle silhouette without clipping, with targeting, stats and AI preserved. The ending flow was observed through native credits, Patricia's dedication, the centered "Special thanks to You!" closing message, its five-second hold and return to the main menu. Its completion autosave was reread with the victory flag present; manual save slots were unchanged. The final battle-framing correction changes only Vardrek's presentation scale and leaves the ending flow intact.

Cat interaction and the native mute setting were checked; two data tests and 11 runtime contract checks cover the pet helper. Final visual checks deliberately suppressed physical audio output. They are not a new listening review. The unmodified vanilla save-path method was also checked: campaign saves reside outside the vanilla save tree.

Independent source review found no important or critical issue in the scoped credits, pet audio and signed content checks. Both Workshop updates succeeded. Uncached owner API readback confirms both items remain Private, Hollow Star requires Extended Framework, both descriptions include GitHub links, and the YouTube trailer appears only on Hollow Star. The GitHub repository remains private and its release remains a draft. The creator's private subscription playtest is still required. Public publication remains on hold pending explicit later authorization.

No complete live campaign clear, universal mod compatibility, certified balance or play duration is claimed.

## Private drafts and Workshop test items

- [Private GitHub release drafts](https://github.com/RetchERez/Crystal-Project-Extended-Framework/releases)
- [Extended Framework Workshop item](https://steamcommunity.com/sharedfiles/filedetails/?id=3849953788)
- [The Hollow Star Workshop item](https://steamcommunity.com/sharedfiles/filedetails/?id=3849954078), requires Extended Framework
- [Trailer](https://www.youtube.com/watch?v=KRIyUM4xboI)

The setup window offers **Enable for Steam**, direct **Play** and **Restore vanilla**. It preserves custom launch options and refuses to close running games or force-kill Steam. Restore removes only its owned launch setting and preserves later unrelated preferences. Manual copy/paste remains an advanced fallback. The optional Author-SDK.zip is for mod authors.

The earlier independent Framework-only build passed from this sanitized source checkout with a signing key supplied externally. The subscription-startup compilation is described above. Full campaign rebuild limitations remain documented in [build notes](docs/BUILDING.md). No original game files, user saves, private keys or private production checkpoints are included.

The private title-label update replaces the count with `Extended Framework active!` and one `Name enabled!` line per enabled campaign/add-on. The real Steam launch integration is now enabled and both private subscriptions are installed. The actual prepared Hollow runtime confirms its campaign checkbox On and computes the exact two-line label. No game entrypoint or new save was used for this verification. Runtime tests24, native bridge/updater tests22 and packaging8 pass for this update. Native draw placement and newline handling are verified; no new live render is claimed.
