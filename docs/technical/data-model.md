# Data model

The SQLite schema is implemented in `estoq.Infrastructure` (CPT42); see [[data-layer]] for the identifier scheme, indexes, constraints and writers. The app screens still use the CSV files below until they switch to the database.

## Naming rules (from CLAUDE.md)

- Table and column names in snake_case, short and descriptive.
- Identifiers end in `_id` and are integers (SQLite rowid) used for every join. People-facing numbers (receipt, return, SKU, barcode) are separate unique columns ([[data-layer]]). Describe them as "identifier".
- Foreign keys use the exact name of the referenced key.
- Booleans start with `is_` or `has_`. Dates end in `_date`, timestamps in `_at`, quantities in `_quantity` (never `qty_`).
- A column name shared by several tables has one identical description everywhere.

## Storage rules

- SQLite with `foreign_keys=ON`, `journal_mode=WAL`, `synchronous=NORMAL`, `busy_timeout`, set on every connection.
- Money and rates: integers scaled by 10,000 (4 decimals), rounded half away from zero.
- Timestamps UTC. Every table has `created_at` and `updated_at`.
- Names, SKUs and emails compared case-insensitively.
- History is never deleted: products, variants and users use `is_active` or a status; foreign keys restrict deletes.

## Development master-data CSVs

The current sample product editor loads the dropdown lists from `data/dummy_brands.csv`, `data/dummy_categories.csv` and `data/dummy_product_types.csv`. It reads display names and includes rows whose `is_active` value parses as true; inactive rows are omitted. These are development fixtures, not the future database implementation. CSVs are copied to the app output and, in a repository checkout, the CSV service resolves the repository copy so edits are visible without rebuilding.

When the add-product autocomplete has no matches, it offers `+ <typed value>`. Choosing that row only stages the value in the form. `DbCatalogService` writes it to the master-data tables only when the product is saved; canceling or closing the popup changes nothing. It generates the next unused `BRD-##`, `CAT-##` or `TYP-##` identifier. New brands and types also receive unique short `sku_code` values (initials for up to three words, or the first three alphanumeric characters for one word, with a numeric suffix on collisions). Other master-data columns remain blank; a later owner/manager master-data flow will manage them. Names are matched case-insensitively.

Product-type CSV rows currently provide names and `requires_size`; size choices come from `dummy_sizes.csv` (by `type_id`) until proper size-set records are managed through master data. Product type/category fixture metadata not consumed by the add-product form remains untouched.

## Development data files (`data/dummy_*.csv`)

Until the back end exists the app reads and writes plain CSV files, so every screen can be tested end to end with data that survives a restart. No screen holds sample data in code any more; every service reads the file fresh on each call (a hand edit shows without restarting) and writes back in one step (a temporary file is swapped in). In a repository checkout the app uses the files in `data/`; otherwise the copy beside the app. The services keep the shape of the future tables, so the SQLite/EF implementation replaces them without changing the screens.

| File | One row is | Read and written by |
|---|---|---|
| `dummy_staff.csv` | a person: `staff_id`, name, email, 6-digit `user_code`, `password_hash` (PBKDF2, only for people who sign in with email), role, status, photo | sign-in, Settings > Account and Staff, every "who" column |
| `dummy_store_settings.csv` | one store setting: `setting_key`, `setting_value`, `updated_at`, `staff_id` (store profile, base and accepted currencies, tax percent and mode, store language, low-stock threshold, inactivity minutes, return window days, receipt printer and paper, default location) | Settings > Store, setup wizard, till, returns, inactivity monitor |
| `dummy_exchange_rates.csv` | a recorded rate, append-only: currency, `rate_to_base`, `effective_at`, `staff_id` | Settings > Exchange rates, till, receipts |
| `dummy_discount.csv` | a discount percentage with `is_active` and one on/off column per role | Settings > Discounts, till |
| `dummy_user_preferences.csv` | one person's language, theme, date format, time format, first day of week, glass frost and transparency (keyed by `staff_id`) | Settings > Preferences, applied at sign-in |
| `dummy_sales.csv`, `dummy_sale_lines.csv`, `dummy_sale_payments.csv` | a sale (receipt number, time, `staff_id`, status, discount, tax snapshot, subtotal, tax, total, refunded), its lines (article, quantity, returned quantity, price and cost at the time) and its payments (method, currency, amount, rate at the time) | till (writes), Returns (updates), Sales page, receipts |
| `dummy_returns.csv` | a return or exchange: number `R-######`, receipt, `staff_id`, type, reason, note, refund | Returns |
| `dummy_stock_movements.csv` | a stock movement, append-only; now with `staff_id` (who made it) next to `receipt_number` | till, Returns, Stock adjustments, Add product, Inventory, Movements, Dashboard |
| `dummy_article.csv` and the master data (`dummy_brands`, `dummy_categories`, `dummy_product_types`, `dummy_sizes`, `dummy_colors`) | the article dimension and its choices | Add product, Inventory, till |
| `dummy_notifications.csv` | a notification or toast | notification bell |
| `dummy_audit_log.csv` | one audited setting or staff change: section, field, old value, new value, who, when. Kept, not shown in the app | Settings |
| `dummy_locations.csv` | a stock location (reference list of the codes used in the movements) | not read yet |

Rules that hold across the files (checked by `DummyDataTests` in `estoq.Core.Tests`): every sale has lines and payments; a sale line's quantity is the sale movements of that receipt and article, and its returned quantity the return movements; every `staff_id` and `article_id` that is referred to exists; there is exactly one owner and codes are unique; each person has at most one preferences row. Stock on hand is still the sum of an article's movements. New tables use `yyyy-MM-dd HH:mm:ss` local time; the older movement (`dd-MM-yy HH:mm`), discount (`dd-MM-yy`) and notification files keep their formats.

**Development sign-ins.** Owner code `100200` (or `carlos@estoq.example` with the dummy password `Estoq#Dev26`), manager code `482913` (`marta@estoq.example`, same dummy password), cashier code `570146`, inactive cashier `315208` (never signs in). The password column holds salted hashes, never the password. These are public development credentials: never reuse them. The setup wizard runs when `dummy_staff.csv` has no owner or `dummy_store_settings.csv` has no `store_name` (empty a file down to its header line to see the wizard again).

## User preferences (several people on one laptop)

Recommended 2026-12-02 and built that way in the dummy files. Preferences belong to the person, not to the laptop, so they live in a `user_preferences` table with one row per user (`user_id` as primary key and foreign key, `app_language`, `theme`, `date_format`, `time_format`, `first_day_of_week`, `glass_frost_percent`, `glass_transparency_percent`, `updated_at`), not in the `users` table and not in a settings file on the device.

- **Typed columns, not key/value.** The set is small and fixed, so each value gets a column with a default and a check constraint; adding a preference is a migration. The same is true of the dummy file.
- **No row means defaults.** A new user has no row until they save something. Their language then falls back to the store language (`store_settings`), theme to the system theme, formats to dd-MM-yyyy, 24-hour, Monday.
- **Applied at sign-in.** Sign-in applies the person's theme, language and glass look before the shell opens; changing theme or language while signed in saves to their row. Signing out leaves the last look on screen, so the sign-in page stays calm.
- **Store-wide values stay in `store_settings`** (store language, tax, currencies, timeouts), because they apply to everyone and only owners and managers change them.
- **Device-only values stay on the device** (window size and position, last-used sign-in language and theme for the sign-in screen, printer chosen on this PC). Windows `LocalSettings` or a small config file next to the database; they are not user data and are not backed up with it.
- **Audit.** Preference changes are low-risk and per person; the date and time formats are logged to the audit trail as before, language and theme are not.

## Tables

| Area | Table | Key columns |
|---|---|---|
| People | `users` | user_id, full_name, email (unique; required for the owner), user_code (6 digits, unique), password_hash, role_id, photo, is_active |
| | `user_preferences` | user_id (one row per user), app_language, theme, date_format, time_format, first_day_of_week, glass frost and transparency; see "User preferences" above |
| | `roles`, `permissions`, `role_permissions` | Owner, Manager, Cashier |
| Store | `store_settings` (one row) | store name, logo, registration number, address, store language, base and default currency, tax rate (default 0 %), discount cap, inactivity timeout, return window, low-stock default, receipt behaviour, backup schedule, is_pin_enabled |
| Catalogue | `categories`, `brands`, `product_types`, `sizes`, `size_sets`, `colors` | seeded, editable ([[master-data]]); `is_default`, sort order, colour hex; a product type has an optional size set. `product_types` and `sizes` carry `is_active` (migration `MasterDataActiveFlags`); the other three already had it |
| | `products` | product_id, product_name (generated, editable), model_label, product_type_id, category_id, brand_id, description, is_active, cost and selling price, low_stock_threshold_quantity; unique brand_id + product_type_id + model_label |
| | `product_variants` | variant_id, product_id, size_id, color_id, sku (unique), internal_barcode (unique), supplier_barcode, price overrides, on_hand_quantity (cached), needs_stock_correction |
| | `product_images` | product_image_id, product_id, image_path (master WebP, relative), thumbnail_path (relative), sort_order, is_main, image_name (descriptive name, see [[add-product]]), variant_id (nullable, the variant the picture shows; null = the whole product), created_at; rows cascade with the product; files live in `ProductImages\<product_id>\` ([[add-product]]) |
| Stock | `stock_adjustments` | adjustment_id, adjustment type, reason, reference, notes, user_id; one type per adjustment |
| | `stock_movements` | movement_id, variant_id, movement_type, change_quantity, after_quantity, adjustment_id, user_id, created_at; append-only |
| Money | `currencies` | any ISO currency the owner accepts (base chosen in setup, USD default); code, symbol, is_active |
| | `payment_methods` | Cash, Card, Transfer, Zelle, USDT, Mobile payment, PayPal, Other, with sort order |
| | `exchange_rates` | currency, rate to base, effective_at, user_id; append-only |
| Sales | `sales` | receipt number, status (completed, voided), totals, discount, tax, user_id, void reason, approver, voided_at; no customer data in the MVP |
| | `sale_items` | variant, quantity, price, cost and tax snapshots |
| | `payments` | sale or return, method, currency, amount, rate, base amount, direction (in, refund) |
| Returns | `returns`, `return_items` | original sale, type (refund, exchange), reason, note, is_no_receipt |
| System | `audit_logs` | audit_log_id, event_type, entity, entity_id, old_value, new_value, user_id, approver_user_id, created_at; append-only. Events: voids, refunds, adjustments, approvals, exports, every settings change, staff and role changes (user added, deactivated, activated, role changed, code regenerated) |
| | `notifications` | type, variant or source, message, is_read |

Movement types: opening_balance, stock_received, sale, customer_return, adjustment, void_reversal. Adjustment types: recount, sold_without_stock, damaged, lost.

On-hand quantity may go negative (sales are never blocked); a negative or oversold variant is flagged `needs_stock_correction` until an adjustment resolves it.

## Product edits and history

How the back end saves changes made in the Add product pop-up's edit mode ([[add-product]]). Decided 2026-11-28.

- **Stock movements are append-only.** A movement is a fact (what, when, how many, at what cost and price). Never update or delete one. Stock changes only by adding movements (sales, returns, receiving, adjustments); editing a product never writes a movement.
- **Product and variant edits are updates in place.** Changed details and prices are `UPDATE`s of the existing article rows of that product. Never delete and re-insert: the movements, sales lines and printed labels point at `article_id`, SKU and barcode, and those must not change. Descriptive attributes are overwritten (slowly changing dimension type 1).
- **Prices keep their history.** The article holds the current selling and cost price. Every sales line and movement stores the price and cost at the time of the event, so past sales and reports stay correct after a price change. A price change also writes an old/new entry to the audit log (or an `article_price_history` table if a price history screen is wanted later).
- **SKU and internal barcode never change after creation.** Editing brand, product type or model label changes the display name and grouping only; SKUs are not regenerated. Changing the product type does not change the variants' sizes.
- **One transaction per save.** All variant updates and the audit entries of one save commit together or not at all. Use a row version (or `updated_at`) check so a stale edit cannot silently overwrite a newer one.
- **Audit log.** One entry per changed field: product or variant, field, old value, new value, user, time. This is the same list the "Confirm changes" card shows. Edits are manager and owner only ([[roles-and-permissions]]).
- **Variants added or removed in edit mode.** Added variants insert new article rows with an opening-stock movement. A removed variant (stock 0 only) has `is_active` set to false in place; the article row is never deleted and it is no longer shown or sold. A variant with stock cannot be removed: the user books it off first.
- **No deletes.** Products leave the catalogue by being archived or having their stock booked off (stock adjustment), never by deleting rows.
