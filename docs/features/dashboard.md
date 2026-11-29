# Dashboard

Visual reference: `8 - Estoq Analytics Dashboard Overview.png`. Landing page after [[sign-in]]. A quick, trustworthy overview of the shop for a chosen period.

## Layout

- Title "Dashboard", subtitle, "Export report" (CSV of the figures shown).
- Date filter in the page header: the shared date range picker (Today, This week, This month, This year, or any From and To). Default: this month. Every card, chart and list follows it. Days to come are left out, so the period ends today.
- KPI cards with change vs the previous period of the same length: Transactions (how many sales), Sales (total amount), Refunds (total amount refunded), Items sold (units), Gross profit (managers and owners).
- Sales over time: area chart. The granularity chips follow the period: Hourly for one day; Daily for 2 to 92 days; Weekly from 14 days; Monthly from 60 days. With a single option the chips are hidden. Default: Hourly for 1 day, Daily up to 31 days, Weekly 32 to 179, Monthly from 180; the choice is kept while the period still offers it.
- Top brands: top five brands by units sold, as horizontal bars (the first is full, the others scaled to it; the sales amount is in the tooltip).
- Store product types: header with the title and "Total stock: N units"; one horizontal stacked bar of the units on hand per product type (the ten biggest, the rest as "Other types"), each segment in its own colour (largest first) and labelled with its share when wide enough; hover a segment for a card with name, units and share. Below the bar the legend lists every entry (dot, name, units; biggest first, Other types last) in one to three columns with dividers (one up to 3 entries, two up to 6, three from 7). Current stock, not date-filtered; managers and owners; full width.

Tabs in the visual reference (Sales, Inventory, Products, Staff) come after the MVP; the MVP ships the overview only.

Amounts in the default currency. Empty states when data is thin.

## By role

| Element | Cashier | Manager | Owner |
|---|---|---|---|
| Transactions, sales, refunds, items sold | Own | Whole shop | Whole shop |
| Gross profit | No | Yes | Yes |
| Charts (sales over time, top brands, stock by product type) | No | Yes | Yes |
| Export report | No | Yes | Yes |

Gross profit is hidden from cashiers because it reveals cost. Every figure comes from the same transaction data as [[sales]] so they never disagree.

## Build status (CPT12)

Built on sample data: title with the period, the shared date range picker, the KPI cards (Transactions, Sales, Refunds, Items sold, and Gross profit for managers and owners) with the change against the previous period of the same length, sales over time (Hourly, Daily, Weekly (Monday to Sunday) or Monthly, by period length), top five brands by units, store product types (stacked bar), and Export report (a CSV of the figures shown). The role table above is enforced by `DashboardAccess` from the permission matrix. All figures come from `Estoq.Core.Dashboard`, tested without a database, over the sale and return rows of `dummy_stock_movements.csv`.

Sample-data limits: the movements keep no seller, so a cashier's "own" figures are empty until sales carry their seller.
