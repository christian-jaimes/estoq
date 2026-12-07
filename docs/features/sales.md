# Sales

Visual reference: `7 - sales mockup.png`. Page. Look back at sales, returns and voids and export them.

## Layout

- Title "Sales", subtitle; action: "New sale F1" (Export lives in the table footer).
- KPI cards, in this order: transactions, items sold, sales, gross profit (gross profit is hidden from cashiers; it is the amount before tax less the cost of the goods).
- A receipt chosen in the top bar search opens this page with that sale selected and its detail open (filters and date range cleared, rows loaded until it is listed). The page search below only filters this table.
- Filter bar, same as [[inventory]], in this order: sort | date filter ([[ui-implementation]] "Date filter"), payment method, staff | search in sales (receipt number, staff, product) | Clear all. Payment method and staff are multi-select dropdowns (checkboxes with a search field). There is no status filter: returned and voided sales show their status badge in the table and the status column can be sorted. The date filter is a button with the From and To pickers.
- Table: the standard full-bleed list table in a card, same look as [[inventory]] ([[ui-implementation]]): receipt number, date and time, staff, payment method badge, status badge, items, tax (the tax amount of the sale), total (last column). No row menu: every action (print receipt, return / exchange, void) is in the sale detail, opened by clicking the row.
- Detail pop-up (standard row detail, see [[ui-implementation]]: opens on a row click over the page at full height, slides in from the right, closes on the close button, a click outside or a click on the open row): receipt number, status, date, staff, items as a small table without a header row (product with SKU below, unit price, quantity shown as x<N> only when above 1, line total), subtotal, discount, tax, total, payments with currencies and rates, and three buttons at the bottom: "Print receipt (F8)", "Return / exchange" (opens the returns pop-up with this receipt looked up; disabled when the sale has nothing left to return) and "Void sale" (same-day completed sales, see [[returns-and-voids]]). No three-dots menu in the detail.

## Rules

- No customer column: customers are not captured in the MVP.
- Cashiers see their own sales; managers and owners see the whole shop.
- Returns and voids appear in the same list, filtered by status; voided sales remain visible.
- Export (manager, owner) sits in the table footer, on the right. It writes exactly the filtered table (every sale the filters match, not only the rows loaded so far) and is audit-logged.
- Figures use the same transaction data as the [[dashboard]] so they never disagree.
- Starting a return: [[returns-and-voids]].
- KPI cards count completed sales only, over everything the filters match (not just the visible page); voided and returned sales stay in the list but are not revenue.
- Date filter: the last 30 days by default (today and the 29 days before), shown as "Date: first – last". The KPI cards, the footer count, the table and the export all follow it with every other filter. The picker offers quick select (Today, This week, This month, This year, Last 30 days) and a From/To range with two month calendars. A shortcut applies at once; a typed or picked range is applied by Apply. The flyout never scrolls. Weeks start on Monday. Clear all returns to the last 30 days; the date button's clear icon shows all dates. A receipt opened from the top bar search clears the range to all dates so the sale is listed. There are no period tabs.
- No pagination: rows load in batches of 25 as the table is scrolled near its end, each batch read from the database ([[data-layer]], "Paging"). The footer shows "Showing X of Y sales" on the left; Y and the KPI cards come from SQL aggregates and fill in a moment after the rows (a dash until then). Rows highlight on hover; the open sale is tinted gold.
- Filters sit in a card toolbar above the table.
- Sort options: date and time (default, newest first), receipt number, staff, total, items, tax, status, with an ascending/descending toggle. Sorting applies to every filtered sale before rows load on scroll; ties fall back to newest first.
- Several ticked values in one filter match any of them; different filters combine. Each filter button shows its single value, or "N selected".
- Clear all shows only when a filter, the search or a date range other than the last 30 days is active. It clears filters and search, resets the date range to the last 30 days and keeps the sort. Changing the language clears the payment method ticks.
- Export writes UTF-8 CSV with fixed numbers and ISO dates, and cells starting with `=`, `+`, `-` or `@` are neutralised.
- "Return / exchange" in the detail opens the returns pop-up with the receipt preloaded. "Void sale" sits at the top right of the detail, under the status and Close, and is shown only while a void is allowed (role, completed sale, sold today); otherwise it is not shown. It opens the void confirmation.
