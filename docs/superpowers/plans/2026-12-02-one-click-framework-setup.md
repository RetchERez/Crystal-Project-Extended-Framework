# One-click Framework Setup Implementation Plan

> **For agentic workers:** REQUIRED SUB-SKILL: Use superpowers:subagent-driven-development or superpowers:executing-plans to implement this plan task-by-task.

**Goal:** Enable and undo normal Steam Play through a clear setup window with no manual copy/paste.
**Architecture:** Separate lossless Steam preference editing from process coordination and WinForms UI. Reuse stable launcher preparation, existing native Mods and isolated profiles.
**Tech Stack:** C#/.NET Framework4.8, WinForms, existing Python unittest build harness.
**Spec:** docs/superpowers/specs/2026-12-02-one-click-framework-setup.md

## Global Constraints

- Keep GitHub and both Workshop items private until creator approval
- No em dashes; no original game/save modifications; no live Steam setting writes or restarts in automated tests
- Preserve --headless --enable-steam preparation-only behavior and existing direct campaign/Steam launch routes
- Do not overwrite custom launch options or other apps/accounts; never force-close Steam or running games

## Review Focus

- Ambiguous active account or duplicate VDF keys must not write
- Steam running or changed config data must not be overwritten
- Restore must preserve preferences changed after enabling
- Setup failures must remain recoverable without forcing game closure
- Fresh, already-enabled and portable players must have useful launch routes

## Task1: Safe preference transaction

Files: framework/SteamSetup.cs; framework/tests/test_steam_setup.py
Interfaces: backend Discover/Inspect/Enable/Restore types agreed before frontend integration. Backend accepts explicit synthetic target paths in tests and owns VDF parsing, backups, atomic narrow mutation and verification; it never starts/stops Steam.
- [x] Add compiled C# fixture tests; observe failure against absent backend
- [x] Implement minimal strict parser and guarded transaction
- [x] Prove enable/idempotence/restore, other-account/app preservation, custom/duplicate/malformed/reparse/concurrent cases
- [x] Review changes before integration

## Task2: Setup and restart UI

Files: framework/SteamSetupWindow.cs; framework/SteamSetupProcess.cs; framework/Program.cs; framework/SteamEnable.cs
- [x] Add tests for dispatch/preparation-only behavior and injectable process lifecycle
- [x] Implement explicit Enable for Steam, Play and Restore vanilla controls
- [x] Guard running games, graceful shutdown timeout, active-account recheck and restart; no forced termination
- [x] Render/check actual form at 620x420 and 530x300 client sizes, without game startup

## Task3: Private delivery

Files: player guides, Workshop descriptions, packaging/build integration and release notes
- [x] Run relevant full Framework and Workshop suites and independent build
- [x] Prove campaign HSpack and protected files unchanged
- [x] Refresh independent Framework ZIP, signed host update, private source/draft assets and private Workshop description/content
- [x] Verify hidden status, dependency/trailer preservation and concise player instructions
