# ADR-001: .NET 8 + WPF

**Decision:** C#/.NET 8, WPF for the overlay, Win32 P/Invoke for hooks/clipboard/input, WinRT `Windows.Media.Ocr` for OCR.

**Why:** click-through topmost windows, low-level hooks, SendInput, screen capture and OCR are all native Windows APIs, reachable without native addons. Translation data comes from Exiled Exchange 2's NDJSON files (MIT), which any language can read.

**Verified in M0 (2026-12-19):**
- `Windows.Media.Ocr` pt-BR works in an unpackaged exe (no MSIX needed): 3 lines in 18 ms.
- poe.ninja `leagues` → `[0].id` = "Conquerors of Wraeclast"; exchange and stash overviews return prices in Divine, with `core.rates.exalted`.
- EE2 `pt/items.ndjson` schema: `name` (pt), `refName` (en), `namespace` (ITEM/UNIQUE/GEM), `tradeTag`, `unique.base`. All poe.ninja Currency/Runes/Essences/Expedition/UncutGems names match a `refName`.

**Deviation from the original plan:** the price cache is JSON files + ETag on disk (`%APPDATA%\Poe2OverlayPtBr\cache`), not SQLite. SQLite comes in M3, when session history needs it.
