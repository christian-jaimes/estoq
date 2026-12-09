# Settings

Visual reference: `9 - Dark Estoq Account Settings Modal.png`, `10 - Dark EstoQ Store Settings Modal.png`, `11 - Dark Staff Management Settings Modal.png`. Pop-up opened from Account settings at the bottom of the sidebar ([[app-shell]]). Left list of sections, right content, footer Cancel and Save changes.

## Sections and access

| Section | Cashier | Manager | Owner | In plan |
|---|---|---|---|---|
| Account | Yes | Yes | Yes | Yes |
| Store | No | Yes | Yes | Yes |
| Staff | No | Yes | Yes | Yes |
| Exchange rates | Yes | Yes | Yes | Yes |
| Discounts | No | Yes | Yes | Yes (CPT21) |
| Defaults and rules (rest) | No | View | Yes | Proposed ([[open-questions]] Q12) |
| Security | No | No | Yes | Yes (CPT45) |
| Data | No | No | Yes | Yes (CPT50, [[backup]]) |

## Change history

Every saved change in Store, Staff, Defaults and rules and Data writes an audit log entry: field, old value, new value, user and time. Exchange rates keep their own append-only history. Each section has a "History" link (owner and manager) listing its changes, newest first. The trail is written to `data/dummy_audit_log.csv` and kept, but it is not shown in the app.

## Account

Profile photo (change, remove; initials when empty), role (read only), full name (required), email (required for the owner, optional for staff), change password, six-digit user code (masked, with reveal), app language (English, Spanish), theme (light, dark, system), Log out button (also F12).

## Store

The Store section is split into titled subsections, each with a short description: Store profile (logo and contact details), Language, currency and tax, Receipts, Labels, Sign-out and stock alerts, and Window (owner only: "Close to the system tray", on by default; off makes the window's close button exit the app; audited as `CloseToTray`; see [[app-shell]] "Window").

Store logo (change, remove; once added it shows on its own in its proportions at the height of the sidebar brand, 28 px, not inside a box), store name (required), registration number / tax ID, address, phone, email, store language (receipts and labels), tax rate (default 0 %, first set in the [[setup-wizard]]), and the **receipt printer** and **paper width** (owner and manager): a dropdown of the printers Windows has installed (PDF, XPS, OneNote and Fax are not offered) with "Windows default printer" first, and 58 mm or 80 mm paper (default 80 mm). Saved with Save changes, audited as `ReceiptPrinter` and `ReceiptPaper`; see [[receipts]], Printing. Below it: **label printer**, **label size**, **print labels automatically**, a **label content** switch per line and the **barcode on the label** (internal by default; see [[label-printing]], including how to choose and set up the printer); audited as `LabelPrinter`, `LabelSize`, `LabelAutoPrint`, `LabelBarcode` and `LabelFields`.

Google Drive catalog (owner only, CPT61): a separate card at the bottom of Store with a "Create a Google Drive catalog" switch, "In stock only" and a table to order the folder levels. Applies at once, not part of Save changes. See [[catalog]].

## Staff

Search by name or email, status filter, "Add staff". Table: avatar, name, email, role badge (Owner, Manager, Cashier), status badge (Active, Inactive), edit, more menu (regenerate code, deactivate or activate). Add or edit: full name, role, optional email and password, generated six-digit code.

Rules: an inactive account cannot sign in; a manager cannot change or deactivate the owner; there is exactly one owner.

## Exchange rates

List of currencies (the base currency chosen in the [[setup-wizard]], USD unless changed, plus the accepted ones) with the current rate to base, last updated and by whom; "Update rate" adds a new rate with an effective time. History per currency. Rates are never overwritten. Open to all roles because border-shop rates change often.

## Saving

Save changes keeps the pop-up open. After a successful save the button shows a check and "Saved" until something is edited again; with nothing to save it is disabled. Account, Preferences and Store are saved together (Staff, Discounts and Exchange rates apply at once); if one has a problem, that section is selected and nothing is closed. Opening Settings always selects Account (highlighted in the list) and starts every section at the top; switching sections scrolls the section back to the top. Pattern: [[ui-implementation]] "Save feedback".

## Date and time preferences

Preferences holds each person's date format (dd-MM-yyyy default, dd/MM/yyyy, MM/dd/yyyy, yyyy-MM-dd), time format (24-hour default or 12-hour) and first day of the week (Monday default, Sunday or Saturday). They apply at sign-in and the moment Preferences is saved, through `IDisplayFormat` (`Services/DisplayFormat.cs`), to: the Sales, Movements and Inventory tables and detail cards, the date filter (From/To fields, calendar first column, "This week"), the Dashboard dates and chart axis, notifications, the Returns receipt lookup, exchange rate "last updated", the top bar search and receipts. Open screens write their dates again on save. CSV exports keep ISO dates on purpose, and the Dashboard's weekly buckets stay ISO weeks (Monday). Month names follow the app language.

## Discounts

A table like Staff. Managers and owners edit it; cashiers do not see the section. No heading, as in the other sections. Changes apply at once (no Save changes) and are audited.

- Add: type a percentage (above 0 up to 100, at most two decimals, no duplicates) and press Add discount or Enter. A new discount is active and on for every role.
- Table columns: discount, status (Active, Inactive), one on/off switch each for cashier, manager and owner, then Activate or Deactivate and a red remove icon.
- A discount is offered at the till to a role only when it is active and switched on for that role. Inactive discounts are hidden for everyone. A role with nothing switched on cannot discount (Add discount is dimmed).
- Starting list: 5, 10, 15, 20, 25 and 30 %, all active; cashiers get 5 and 10 %, managers and owners all. There is no approval step: a role that needs a bigger discount is given the switch by a manager or owner.
- Audit: one entry per percentage changed (`Discount 10 %`, old and new state such as "Active; cashier on, manager on, owner on"); a removed percentage is logged as "Removed". Rules: `DiscountSettings` and `DiscountPolicy.Evaluate(role, percent, settings)` in `estoq.Core/Sales` (tests `DiscountSettingsTests`).
- The point of sale reads the saved list (`ISettingsService.GetDiscounts` through `IPointOfSaleService.GetSettings`) each time it opens, so a change applies to the next sale. See [[point-of-sale]].
- Typed approval codes are gone from the flow (the flyout code is unused). The till acts as the signed-in role.

## Defaults and rules (proposed)

Low stock threshold (owners and managers, whole number of units, 0 or more, default 5; one value for every product, read through `IStockSettings`; changing it is audited and the Inventory statuses and counts follow it), Default currency, cashier discount cap (now the Discounts section), configurable POS discount presets (initial defaults: 5 %, 10 %, 15 %, 20 %, 25 %, 30 %), inactivity timeout (default 3 minutes, 1 to 60; owner only; see [[sign-in]]), return window (with no limit), receipt behaviour, default low-stock threshold.

## Data (owner only)

Recovery key, Google Drive connection, schedule, Back up now, the list of backups and Restore. Everything applies at once (no Save changes). Details in [[backup]].

## Security (owner only)

Rotate database key: replaces the key that encrypts the database with a new random one. A confirmation comes first (it explains that estoq must be closed on other Windows accounts and that earlier backups need a new one); then a busy pill, a toast "Database key rotated" and an audit row. Applies at once; not part of Save changes. Failure (database in use) shows a message under the button and keeps the old key. How it works: [[encryption]].

## Data (with backup)

Backup schedule and Google Drive connection, back up now, last successful backup with a stale warning, restore, app version and diagnostics. See [[backup]].

## Build status (CPT13, dummy data files)

Built: the pop-up with the section list (only the sections the role may open), Account, Store, Staff and Exchange rates, plus the History list (owner and manager, Store and Staff). Rules are in `estoq.Core/Settings` with unit tests (`SettingsTests`): section access, audit diff, store validation, staff directory (one owner, manager cannot touch the owner, unique codes), append-only exchange rate book. `ISettingsService` (`SettingsService`, on the encrypted SQLite database, see [[data-layer]]) saves every change and writes an audit entry for it; staff and passwords are the same rows sign-in checks, and each person's preferences are their own row.

- Account and Store edits wait for "Save changes"; the app language and theme apply on save. Staff and Exchange rates apply as they are made and are audited at once.
- Store holds the owner-only automatic log out time (1 to 60 minutes, `ISecuritySettings`); it is audited as a Store change.
- New and regenerated staff codes are shown once in a notice; the audit log stores them masked.
- Exchange rates: a new rate starts "now" (no effective time picker yet); a currency has no rate until one is set.
- Not built: Defaults and rules, Data (backup), real photo and logo storage, password storage, effective time picker. The staff list is the table sign-in checks (`data/dummy_staff.csv`).
- Icons reuse glyphs already in the font subset (no pencil, store or group icon yet); add them with the font instancing steps in [[ui-implementation]] if wanted.

### Low stock threshold (added after CPT13)

Stock status has three values: In stock, Low stock and No stock. Owners and managers set the low-stock threshold in the Store section ( whole number 1 to 10,000). On hand of 0 or less is No stock; at or below the threshold is Low stock; above it is In stock. Names used: setting key and audit field `LowStockThreshold`, default `5` (`LowStockPolicy.SettingKey` and `LowStockPolicy.DefaultThreshold` in `estoq.Core/Settings/LowStockPolicy.cs`, which also has `Classify(onHand, threshold)` and the `StockLevel` enum). The app reads it from `ISettingsService.LowStockThreshold`. Changes are audited as a Store change. Inventory (CPT10) should call `LowStockPolicy.Classify` with that value once the branches are merged.

Explanations in every section (photo, password, appearance, label content, printers, currencies, timeout, discounts, backups) are shown as a tooltip on an information icon (i) beside the title, not as hint lines. See "Info tips" in [[ui-implementation]].
