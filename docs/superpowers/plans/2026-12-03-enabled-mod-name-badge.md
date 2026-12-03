# Enabled mod name badge

**Goal:** Show `Extended Framework active!` at top right, with each enabled campaign/add-on name on its own `Name enabled!` line below, without a count

**Approach:** Keep the existing native top-right draw call. Cache the multiline text after validating runtime metadata. Omit the stock base-game package from the mod-name list. Verify native font newline rendering and preserve activation/subscription fixes

- [x] Observe failing exact-label tests, then implement cached name text
- [x] Verify multiple names, stock-only display, native placement and font newline handling
- [x] Build and verify the real subscribed startup, with no save creation or manual package cache
- [x] Update private Framework content, source and draft attachments, retaining both hidden items

Keep the signed Hollow Star campaign package unchanged. No em dashes. Actual Steam integration is now enabled with backed-up narrow configuration changes; user requested this running setup fix

The real subscribed campaign was prepared through the stable Steam host: native menu reports Hollow Star On, and the actual runtime StatusText evaluates to the requested two lines. No new live GPU render was captured. Both actual subscriptions and the Steam launch option are now enabled
