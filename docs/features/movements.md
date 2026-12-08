# Movements

Page. See every stock movement in one friendly history: what moved, how many, when, why and who made it. No mockup yet; it follows [[sales]] and [[inventory]].

## Layout

- Sidebar entry "Movements" after Sales (swap icon). Title "Movements", subtitle. No page action: movements are created by the sale, return, adjustment and Add product flows, never edited here (stock movements are append-only, [[data-model]]).
- KPI cards over everything the filters match (not only the rows loaded): movements, units in, units out, net change.
- Filter bar, same as [[inventory]] and [[sales]], in this order: sort | date filter ([[ui-implementation]] "Date filter", the last 30 days by default; every filter, the date included, also drives the KPI cards and the footer count), type, staff | search in movements | Clear all. Type and staff are multi-select dropdowns. Search looks at the movement id, product name, SKU, size, colour, receipt, description and staff name.
- Table, the standard full-bleed list table in a card ([[ui-implementation]]), columns: product (the variant's picture, else the product picture, else the placeholder letters, with the colour dot at the bottom right; name, size and colour below), type (status badge), date and time, staff, quantity (signed, green when stock goes up, red when it goes down). Receipt and description are only in the detail card. Lazy load in batches of 25 as the table is scrolled; footer "Showing X of Y movements" with an Export button on the right (managers and owners). Row banding and hover tint as everywhere; empty state "No movements found". Every batch is read from the database ([[data-layer]], "Paging"); filters, search and sort run in SQL, and the KPI cards and the "Y" of the footer are SQL aggregates that fill in a moment after the rows (a dash until then). A jump from a notification clears the filters, resets the sort to newest first and reads just enough rows to show the movement.
- Detail card (standard row detail, [[ui-implementation]] "Detail pop-up pattern", 460 px): movement id and type badge, date and time, staff, location, product with swatch and SKU, signed quantity, unit price, unit cost (hidden from cashiers), value, receipt or reference, and the description. Sales and returns also offer "View sale", which opens [[sales]] with that receipt selected; every type offers "View product", which opens [[inventory]] with that article's product selected. Sales and returns show the two buttons side by side; every other type shows "View product" alone, full width. Both leave this page. A double click on a row does the same without opening the card: a sale goes to its sale, any other type to its product.
- The page that opens is narrowed to that one record: Sales searches for the receipt number, Inventory for the product name, so the table shows a single row and "Clear all" brings the full list back. This applies to every jump to a record (top bar search, notifications and this page).

## Types

| Type | Code | Stock | Comes from |
|---|---|---|---|
| Stock added | `add` | in | [[add-product]] (opening stock) |
| Sale | `sale` | out | [[point-of-sale]]; the new items of an exchange |
| Return | `return` | in | [[returns-and-voids]] |
| Recount | `recount` | in or out | [[stock-adjustments]] |
| Correction | `correction` | in or out | [[stock-adjustments]] (sold without stock) |
| Damaged | `defect` | out | [[stock-adjustments]] |
| Lost | `lost` | out | [[stock-adjustments]] |
| Stock found | `found` | in | existing dummy data |

A row with a code this version does not know is not listed.

## Rules

- All roles may browse movements, like [[inventory]]. Unit cost is hidden from cashiers ([[roles-and-permissions]], "See costs and margins").
- Prices on a movement are the price and cost at the time of the event, so the page stays correct after a price change.
- The staff column shows the person on the movement (`staff_id` in `data/dummy_stock_movements.csv`, looked up in the staff table); a movement without one shows "—" (back end: a user id on the movement, [[data-model]]).
- Sorting: date and time (default, newest first), type, product, quantity, staff, with an ascending/descending toggle; ties fall back to newest first.
- Clear all shows only while a filter, the search or a date range other than the last 30 days is active; it resets the date range to the last 30 days and keeps the sort. Changing the language clears the type ticks.

## Opening a movement from elsewhere

`IMovementNavigator.Open(movementId)` opens this page with that movement selected and its detail card open (filters cleared, rows loaded until it is listed). Notifications about a stock adjustment or a return use it ([[app-shell]]). A pending id is dropped at sign-out (`IScreenReset`); the page itself is rebuilt on every visit, so its filters and open card never survive a sign-out. An id that is not listed is ignored.

## Export

Export (footer, managers and owners, `Permission.ExportCsv`) writes every movement the filters match, not only the rows loaded, to a CSV file of the person's choice (`ICsvExportService`, the file name is "movements-<date>"). Columns: movement id, date and time, type, product, SKU, size, colour, staff, location, quantity, unit price, unit cost (only when the person may see costs), value, receipt or reference, description. Like the [[sales]] export, dates are ISO (`yyyy-MM-dd HH:mm`) and numbers use a dot, so the file reads the same in any spreadsheet. A toast confirms the count and file name. The audit entry for an export arrives with the back end.

## From a product's History tab

The History tab of the [[inventory]] detail has a "View in Movements" button. It calls `IMovementNavigator.OpenForProduct(name)`, which opens this page with the filters cleared and the search filled with the product's name, so only that product's movements are listed; "Clear all" brings the full list back (same single-record pattern as the other jumps).

## Dates

Dates in the table, detail card, date filter label and range picker follow Settings > Preferences ([[settings]]).
