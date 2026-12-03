# Steam Workshop
By RetchERezzed

## Players, after publication

1. Subscribe to **Extended Framework** and **The Hollow Star**, then wait for both downloads.
2. Run **Enable Extended Framework.cmd** once from the downloaded Framework item. Paste the launch option it supplies into Crystal Project's Steam Properties > General > Launch Options.
3. Start Crystal Project using Steam Play. Select **New Game > Mods > The Hollow Star > Apply** if it is not selected, then begin a fresh game. Allow the game to close and reload into its separate campaign profile.

Subscription alone does not enable the external framework. The one-time helper prepares a stable launcher; it does not edit Steam configuration automatically. Ordinary vanilla Play is restored by removing that launch option. Existing vanilla saves remain separate.

## Publisher preparation

There are **two Workshop items**, managed from this one project. The draft GitHub release includes **Steam-Workshop-Upload-Kit.zip** for the publisher. Players using GitHub need only Framework.zip and HollowStar.zip.

- Framework item content: `Upload Folders/Extended Framework`.
- Campaign item content: `Upload Folders/The Hollow Star`.
- Review the descriptions, previews and VDF templates in `Publisher Files`.
- Keep both items private during final testing. Create/upload the Framework item first, record its real Workshop ID, then create the campaign item and add that Framework item under required items.
- Re-stage with those exact distinct IDs before final publication. Do not publish placeholder IDs or placeholder links. The signed campaign package must remain unchanged.
- Upload the prepared raw item folders. Do not use an editor publisher that rebuilds a native campaign header from this code-mod package.
- Test subscription from a clean supported installation, the one-time enable flow, current native Mods selection, update/restart and vanilla fallback before making the items public.

No Workshop items have been created or published by this repository upload. No subscription links are available yet. Local staging and GitHub publishing do not establish a Steam dependency relationship.

The creator's private signing key, original game files, saves, and research checkpoints must stay outside upload folders. Credits accompany the campaign item. Future host updates require valid publisher signatures.
