# Speed check

CPT48. Timings of every list, search and total on a store far bigger than a real one, and the fixes it led to. Related: [[data-layer]], [[sales]], [[movements]], [[dashboard]], [[inventory]].

## Test store

`tools/estoq.SpeedSeed` fills the wizard-created database: 50,000 variants (4,706 products), 500,000 sales, 2,000,000 movements, staff, master data, dates spread over years, consistent `on_hand_quantity` and receipt counters. It refuses to run on a database that already has sales, and never commits a database file. `restore.ps1` puts back the newest `pre-speed-*` backup it made first. Modes: `seed`, `time [group]`, `plan` (EXPLAIN QUERY PLAN), `sql`.

## Results

First = cold, repeat = warm. Milliseconds unless noted.

| Screen / query | Before | After |
|---|---:|---:|
| Dashboard on sign-in (this month + previous) | 37 s / 20 s | 1.2 s / 5 ms |
| Dashboard, same period, next filter click | 20 s | 1 ms |
| Dashboard, 12 months | not run | 4.6 s |
| Dashboard low-stock count | with the stock load | 62 / 46 |
| Movements, first page | 180 / 3 | 189 / 4 |
| Movements, KPIs + count, all dates | 30 s / 78 s | 1.7 s / 1.1 s |
| Movements, last 30 days (default) | 1.3 s | 51 / 45 |
| Movements, staff filter | 17 s / 14 s | 1.1 s / 0.5 s |
| Movements, type filter | 2.2 s | 92 / 87 |
| Movements, text search | 49 s / 18 s | 1.3 s / 1.1 s |
| Movements, sort by quantity | not run | 0.6 s |
| Movements export, 30 days | 1.5 s | 1.8 s |
| Sales, first page | 4 | 349 / 10 |
| Sales, KPIs + count, all dates | 1.3 s | 3.0 s / 3.5 s |
| Sales, last 30 days (default) | 46 to 83 | 194 / 116 |
| Sales, receipt text search | 1.3 s | 1.1 s / 0.5 s |
| Sales, export 30 days / 1 year | 0.6 s / 7.4 s | 0.9 s / 5.7 s |
| Inventory load | 1.3 to 3.3 s | 3.1 s cold, 35 ms warm; later changes re-read only the touched products |
| Top-bar product search | 1.4 to 2 s | 1.3 s cold, 67 ms warm |
| POS barcode / SKU / name search | 77 / 77 / 25 | 62 / 3 / 24 |
| POS payment-method usage | 0.55 s | 1.1 s first, then cached 10 min |
| Master data pages | at most 260 | at most 254 |

Notes: the Sales and Movements first-page and all-dates figures vary with the operating system file cache (the database is about 1 GB); compare cold to cold. Sort by product on all 2M movements still takes about 40 s; with the default 30-day range it is a few thousand rows.

## Fixes

- Dashboard reads only the chosen period and the one before it (`IDashboardService.LoadLines(window)`), joins only what it shows, caches by period, user and the newest movement id, and counts low stock in SQL.
- Sales and Movements open on the last 30 days (`QuickRange.Last30Days`, [[sales]], [[movements]]). Every filter, the date included, drives the table, the KPI cards and the count.
- Movements start from the `stock_movements` table alone: the filters, text search (resolved first into variant, sale and staff ids), KPIs, count, order and paging all run there. Names are added only for the rows shown, by a few primary-key lookups (`MovementQueries.Describe`). Sorts by product, reference and staff still join per row.
- Indexes `ix_stock_movements_movement_type_created_at` and `ix_stock_movements_user_id_created_at` (migration `MovementFilterIndexes`). Building them on 2M rows takes a while the first time the database opens.
- Sales text search resolves variants and staff to ids first, then reads sales through their indexes.
- `CatalogQueries.VariantRow` is built with an object initializer: EF Core cannot filter through a constructor-built row.
- Inventory keeps its catalogue in memory and, after a sale or edit, re-reads only the products whose variant or product row changed (stock changes stamp `updated_at`); a full read happens at most every 5 minutes.
- POS payment-method usage (only the button order) is counted without a join and cached for 10 minutes.

## Rules

- A page reads one page of rows; a total is one SQL aggregate over the same filters, never a sum over loaded rows.
- Text is matched where it lives (catalogue, staff, receipts) and turned into ids; the big tables are then read through their indexes.
- Never join names onto millions of rows to sort or filter by a movement's own columns.
- A screen that reads everything must load only its period.

## Open

- Dashboard over a year or all dates still reads every line (4.6 s and 13 s); the next step is SQL aggregation per day, product, brand and staff.
- Sales KPIs and sort by items over all dates are 2 to 3 s; the 30-day default hides it.
- Product search in the top bar still loads the whole catalogue once.
