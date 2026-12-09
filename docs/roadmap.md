# Roadmap

The single place for what is planned and what is built. Replaces the former `Development plan.md`. Tick an item when its work is merged and its doc is updated. Mockups in `docs/mockups/` are visual references only; behaviour is in the linked docs.

## Order

1. **Front end, with core rules alongside.** Every screen built on sample data, in the checklist order below. View models depend on service interfaces from the start; the first implementation of each returns sample data, so the back end can replace it without changing screens. Business rules are built in parallel in `estoq.Core` (pure code, unit-tested, no database) and the sample-data services use them, so screens show real numbers from day one.
2. **Back end.** Encryption spike first, then the SQLite data layer (encrypted from the first migration), application services and permission checks. Screens switch from sample data to real services one by one. See [[architecture]] and [[data-model]].
3. **Extra features.** Scheduled Google Drive [[backup]]. [[label-printing]] through the Windows print driver (CPT57).

## Checklist

### Front end

- [x] App shell: sidebar, top bar, F1 to F4 pop-up frame, theme toggle, placeholder pages ([[app-shell]], [[ui-implementation]])
- [x] Splash screen, 2 seconds ([[app-shell]])
- [x] Setup wizard ([[setup-wizard]]); mockup `0 - Elegant Dark Store Setup Wizard.png`
- [x] Sign-in screen, log out (button, F12) and inactivity log out ([[sign-in]]); mockups `1 - Premium Dark Gold Login Screen.png`, `1.1 - estoQ Dark Login Screen.png`
- [x] Pop-ups
    - [x] Point of sale, F1 ([[point-of-sale]]); mockup `3 - Dark Mode Point of Sale Interface.png`
    - [x] Add product, F2 ([[add-product]]); mockup `2 - Dark Gold-Accented Product Form.png`
    - [x] Stock adjustments, F3 ([[stock-adjustments]]); mockup `4 - Stock Adjustment Modal Dashboard.png`
    - [x] Returns, F4, and voids ([[returns-and-voids]]); mockup `5 - Dark Return Process Modal.png`
- [x] Pages
    - [x] Inventory ([[inventory]]); mockup `6 - inventory mock up.png`
    - [x] Sales ([[sales]]); mockup `7 - sales mockup.png`
    - [x] Movements ([[movements]]); no mockup, follows Inventory and Sales
    - [x] Dashboard ([[dashboard]]); mockup `8 - Estoq Analytics Dashboard Overview.png`
- [x] Notifications panel ([[app-shell]]), mock data
- [x] Dark and light theme, all screens ([[app-shell]])
- [x] Settings pop-up ([[settings]])
    - [x] Account; mockup `9 - Dark Estoq Account Settings Modal.png`
    - [x] Store; mockup `10 - Dark EstoQ Store Settings Modal.png`
    - [x] Staff; mockup `11 - Dark Staff Management Settings Modal.png`
    - [x] Exchange rates
    - [x] Defaults and rules: owner-configurable inactivity timeout (setting `ISecuritySettings.InactivityTimeout`, default 3 minutes; [[sign-in]])
    - [x] Discounts (CPT21): table of discount percentages, active and on or off per role, read by the POS ([[settings]])
- [ ] English and Spanish resource files for every screen (done for the setup wizard; mechanism in [[ui-implementation]])

### Core rules (alongside the front end)

Build each rule before or with the first screen that needs it.

- [x] Money and currency: conversion with rate snapshots and rounding done (`Money`, `ExchangeRates`); scaled integer storage done in the data layer (`Scaled`) ([[decisions]] 3, 13)
- [x] Cart totals: discounts, discount cap and approval threshold, tax, split payments, change ([[point-of-sale]])
- [x] Refund and exchange limits ([[returns-and-voids]])
- [x] Stock rules: sale-side check and units sold without stock done (`StockCheck`); movement types and signs done (`StockAdjustmentRules`)
- [x] Product rules: generated name, duplicate check, SKU and internal barcode generation ([[add-product]])
- [x] Roles and permissions matrix ([[roles-and-permissions]])
- [x] Sign-in rules: code input, lockout, inactivity policy ([[sign-in]])
- [x] Setup rules: owner email, password, store fields, six-digit user code, currency codes and accepted list, tax default 0 % and tax included or not ([[setup-wizard]])
- [x] Dashboard figures: periods and previous-period change, totals, series, top brands, low stock, stock by product type, role access, report CSV ([[dashboard]])
- [x] Audit events: what each action and settings change records ([[data-model]])

### Back end

- [x] Encryption spike ([[encryption]])
- [x] SQLite data layer and migrations, encrypted from the start ([[data-layer]], [[encryption]]); all screens on the SQLite services (CPT43)
- [x] Application services, permissions and approval ([[roles-and-permissions]])
- [x] Audit log for sensitive actions, settings and staff changes ([[data-model]])
- [x] Product image storage: WebP master and thumbnail on disk, `product_images` table ([[add-product]]) (CPT55; included in backup and restore, [[backup]])

### Extra features

- [x] Scheduled Google Drive backup and restore ([[backup]]) (CPT50; to be checked on Windows with a real Google account)
- [ ] Product catalog on Google Drive: folders by store, type and product with JPG pictures and a PDF sheet, updated with each backup ([[catalog]]) (CPT61; built, to be checked on Windows with a real Google account; tick when merged)

## Status notes

| Area | Status |
|---|---|
| WinUI shell | Built; first run on Windows still to verify |
| Setup wizard | Built on sample data; builds clean, UI not yet run on Windows |
| Sign-in | Built on sample accounts; app builds and launches, layout not yet checked by eye |
| Point of sale | Built on sample data; app builds clean, UI not yet run on Windows |
| Core rules | `estoq.Core` started: roles and permissions, setup rules, sign-in rules, sale rules, product rules (name, duplicate check, variants, SKU, barcode, margin, validation); `tests/estoq.Core.Tests` |
| Add product (F2) | Built on sample data (CPT6); not yet compiled or run on Windows. Tick the Add product and Product rules items when merged ([[add-product]]) |
| Sales page | Built on sample data (CPT11); builds in CI, not yet run on Windows. Rules in `estoq.Core/Sales` (history, paging, CSV) with tests. "Return items" opens the Returns pop-up with the receipt looked up. Tick the Sales item when merged ([[sales]]) |
| Movements page | Built on sample data (CPT34): sidebar entry, KPI row, sort, date, type and staff filters, search, lazy-loaded table, detail card, "View sale", `IMovementNavigator` deep link, CSV export and the Inventory History link (CPT38). Rules in `estoq.Core/Movements` with tests. The app project has not been compiled or run on Windows. Tick the Movements item when merged ([[movements]]) |
| Inventory page | Built on sample data (CPT10): clickable KPI filters, filters, sort, lazy load on scroll, row hover, detail panel, CSV export; Core rules `StockLevels` and `CsvText` tested. The app project has not been compiled or run on Windows. Select box, Edit, Import and archive are left out (no archive: stock is booked off) until their flows are specified |
| Stock adjustments (F3) | Built on sample data (CPT8); not yet compiled or run on Windows. Rules in `estoq.Core/Stock` with tests. Tick the Stock adjustments and Stock rules items when merged ([[stock-adjustments]]) |
| Returns (F4) | Refund and exchange built on sample data (CPT9); not compiled or run on Windows. Rules in `estoq.Core/Returns` with tests. Voids and "View sale" wait for the Sales page. Tick the Returns item when merged ([[returns-and-voids]]) |
| Dummy data wiring (CPT35) | Every screen reads and writes `data/dummy_*.csv` instead of in-code sample data: staff and sign-in, store settings, exchange rates, discounts, per-person preferences, a sale ledger shared by the till, Sales and Returns, a returns log, and `staff_id` on every stock movement. Services keep their interfaces for the later SQLite swap; `DummyDataTests` checks the files agree. WinUI project not compiled in the cloud ([[data-model]]) |
| Back end projects | `estoq.Infrastructure` built (CPT42): encrypted SQLite, EF model, migration, writers, dummy-data import, integration tests ([[data-layer]]). Screens not switched yet; Application layer not started |
| Documentation | Consolidated 2026-11-21; open items in [[open-questions]] |

## Beyond the MVP

[[label-printing]], purchasing and supplier orders, Transactions page, dashboard tabs beyond the overview, customer data and email receipts, full onboarding, PIN sign-in, SSO, OneDrive or Dropbox backup, sync and cloud features, business types other than clothing.
