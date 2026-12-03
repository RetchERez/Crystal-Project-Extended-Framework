# Clean subscription startup plan

> **For agentic workers:** Use superpowers:executing-plans for this focused change

**Goal:** A fresh subscription-only setup starts its sole installed campaign automatically, with no obsolete local test packages involved

**Architecture:** Use Steam's installed Workshop manifest to exclude leftover item folders. Choose the sole signed campaign on first Framework launch; preserve an explicit remembered choice and the existing multiple-campaign picker. Archive local fallback packages outside discovery without changing saves

**Tech stack:** Existing C# launcher and Python compiled-fixture tests

## Constraints

- Keep all releases and Workshop items private
- Preserve original game files. User subsequently requested all active saves cleared too; archive all42 save/backup files outside game discovery, retaining a recovery copy and settings
- No forced Steam shutdown, automatic subscription changes or live game launch
- No campaign rebuild or content changes, no em dashes
- Campaign auto-selection is available after Framework's one-time setup; subscriptions alone cannot execute the external launcher

## Tasks

- [x] Add failing tests for stale Workshop folders and sole-campaign selection
- [x] Restrict package and host discovery to installed Workshop item IDs
- [x] Default a fresh launch to the sole non-stock campaign, preserving remembered and explicit choices
- [x] Archive local fallback packages; then honor the later all-saves-clear request, retaining verified recovery copies
- [x] Run focused integration, updater and packaging checks, review, then privately update source, setup executable and both Workshop instructions

The v0.10 screenshot comes from Slot14's historical save header, ID c9ae41e4-b58e-4979-a186-5e6bf667e4ac, SteamWorkshopFileID0. A clean test uses New Game. Per the later explicit request, all active saves are cleared with a recovery archive

The final cache regression proves that a Workshop package prepares successfully without creating a local fallback. Portable/manual packages retain their existing cache behavior. Final host sequence2026120302
