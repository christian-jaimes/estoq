# Dashboard

Visual reference: `8 - Estoq Analytics Dashboard Overview.png`. Landing page after [[sign-in]]. A quick, trustworthy overview of the shop for a chosen period.

## Layout

- Title "Dashboard", subtitle, "Export report" (CSV of the figures shown).
- Date filter in the page header: the shared date range picker (Today, This week, This month, This year, or any From and To). Default: this month. Every card, chart and list follows it. Days to come are left out, so the period ends today.
- KPI cards with change vs the previous period of the same length: Transactions (how many sales), Sales (total amount), Refunds (total amount refunded), Items sold (units), Gross profit (managers and owners).
- Sales over time: area chart. The granularity chips follow the period: Hourly for one day; Daily for 2 to 92 days; Weekly from 14 days; Monthly from 60 days. With a single option the chips are hidden. Default: Hourly for 1 day, Daily up to 31 days, Weekly 32 to 179, Monthly from 180; the choice is kept while the period still offers it.
- Top brands: top five brands by units sold, as horizontal bars (the first is full, the others scaled to it; the sales amount is in the tooltip).
- Store product types: one horizontal stacked bar of the sales of each product type in the period: the ten biggest, the rest as "Other types" (the types add up to the Sales figure; sales are what customers paid, returns not subtracted). Each segment is in its own colour (largest first) and labelled with its share of sales when wide enough; hover a segment for a card with its colour dot and name, then Sales, Quantity (units sold, the same rule as the Items sold figure) and Share, labels on the left and values on the right. Below the bar a legend lists every entry (dot and name; biggest first, Other types last) in rows of up to six equal-width cells, fewer per row when the card is narrow. Follows the date range, a picked time bucket and a picked brand, but not its own type pick. Managers and owners; full width.
- Cross-filtering: click in any visualization to filter the others, and combine picks to drill down (for example a day, then a brand, then a product type). Three dimensions, one pick each: a time bucket (a trendline point; the bucket is the granularity shown: hour, day, week or month; a click anywhere in the plot picks the bucket under the pointer), a brand (a row of Top brands) and a product type (a segment or legend entry of the stock bar; "Other types" filters by every type it stands for). Picking another item in the same visualization replaces its pick; picking the selected one again clears it. A visualization is filtered by the other two dimensions but not its own, so it keeps showing what you can pick from, with the pick highlighted: the trendline shows every bucket (the pick marked with a dot and a guide line), Top brands keeps the picked brand in the list, and the product types bar and legend show every type, filtered by the date range, the time bucket and the brand. The KPI cards use all three; with a bucket picked they compare with the bucket just before it (the same length), with the brand and type filters applied to both. Active filters are chips in the page header (click one to remove it, "Clear all" removes them all). Esc or a click on empty space clears every filter. Brand and type picks survive date range and granularity changes; a time pick is dropped when its bucket is no longer shown. Filters are cleared when the page is reopened. The CSV report lists the active filters.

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
