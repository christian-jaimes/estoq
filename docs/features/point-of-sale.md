# Point of sale (F1)

Visual reference: `3 - Dark Mode Point of Sale Interface.png`. Pop-up. Scan, adjust, take payment, done.

Entry: F1, or "New sale" on [[sales]].

## Layout

Header: wordmark, "Point of Sale", currency chips (USD, EUR, Bs. VES, COP; the selected one is gold), close.

Left: scan or search field (focused on open), cart table (#, image with colour dot, name, barcode (SKU when the variant has none), price, quantity stepper, line total, delete). An empty cart shows an icon, "Your sale is empty" and a hint.

Right:
- Payment method grid first, ordered by completed store usage (most used first; ties follow Cash, Card, Transfer, Zelle, USDT, Mobile payment, PayPal, Other).
- Sale summary below it: item count, "Add discount", subtotal, discount, tax (rate and info icon), total, then payment rows and amount to return when payments exist.
- Complete sale (gold, full width; key: [[open-questions]] Q16).

## Behaviour in the app

- The pop-up has its own layout and does not use the shared frame ([[ui-implementation]], Pop-up pattern).
- Scan field: Enter submits only the field value. An exact barcode or SKU match is added directly; otherwise the first search match is added. Typing two or more characters searches article names, barcodes and SKUs and lists up to six matches; suggestions show the product picture (or its first letter, as in the cart and [[inventory]] tables) with a colour dot at its bottom right when the variant has a colour (the cart table shows the same dot), then the name, SKU, barcode and stock. Click one to add it. No match shows a message under the field. This follows the app-wide scanner and Enter behavior ([[ui-implementation]]).
- Quantity: stepper, or type a number (1 to 9999); 0 removes the line.
- Add discount is a standard secondary button (2 px gold hover border, gold tint when pressed, dimmed when no discount is offered) and opens a compact flyout with one horizontal row of the discounts offered to the signed-in role, followed by a divider and a hint. Each preset button has equal width; the flyout resizes with the active preset count. Selecting an allowed preset applies it immediately and recalculates the sale.
- Selecting a payment tile opens a numeric amount flyout below it with the currency symbol and submit icon. Enter or the submit icon records only that amount under the selected method; it does not complete the sale. Sale completion remains Ctrl+Enter or the Complete sale button. Invalid characters follow the shared input feedback rule ([[ui-implementation]]). Selecting another method adds another payment. Adding a payment with the same method and currency as an existing row adds the amount to that row instead of creating a new one (a different currency stays its own row, since the amounts are not in the same unit). Payment rows show a delete icon, method and right-aligned amount.
- Cart rows follow the shared table pattern: elevated header, aligned columns, full-width alternating row bands and thin row separators ([[ui-implementation]]).
- The summary shows a payment log with aligned method and amount headers and full-width alternating row bands after Total's divider. Payment rows follow the table standard like the cart: method, amount and an always-visible red trash button in its own column, with the shared row hover tint. Show "Amount to return" only when change is due and "Remaining to pay" only while a nonzero balance remains after payment rows are added. Allow sale completion as soon as payments cover the total, even when cash change is due; show the overpayment reminder so the cashier knows to return the change in cash.
- The Complete sale button stays pinned below the scrolling payment and summary cards. The cart panel has no footer divider.
- Complete sale: Ctrl+Enter or the button. Its Ctrl+Enter hint floats under the button once per login (see [[ui-implementation]].) Enabled when the cart has items and payments cover the total. It does not save: it opens the confirmation overlay (over the whole pop-up) with a receipt-style, scrollable list of line items (article name, unit price and quantity) and recorded payments (method and amount), followed by tax, sale total, amount paid and change due.
- Confirmation buttons: "Cancel" (also Esc) returns to the sale with everything kept; "Confirm sale" saves the sale to the system and prints the receipt automatically. On confirm the button shows a check mark for a moment, then morphs into "New sale" (clears the pop-up and starts a new sale), while Cancel morphs into "Close" (closes the pop-up). "Reprint receipt" (for when the first print failed) appears at the far left so Close and New sale do not move. The title changes to "Sale completed" and shows the sale number. Fades are 100 ms ([[ui-implementation]], Confirm button morph).
- Closing the POS with its close button, the scrim, Esc or F1 clears the in-progress cart, payments and discount. F1 toggles the POS pop-up. There is no "Clear sale" button: Esc and the X are the way out.
- Out-of-stock or partial-stock lines show a warning under the item name; completing raises a "sold without stock" notification ([[app-shell]]).
- Cart rows show the thumbnail of the variant's own picture when one is linked to it, else the product's main picture ([[add-product]], "Product images"); the photo square shows the brand and model label initials (e.g. "ZC") when there is none.
- "Add discount" is a gold-tint button, not a second gold fill: one gold primary per view ([[ui-implementation]]).
- Zelle, USDT and PayPal use a letter on a brand-colour disc, the only fixed colours besides the scrim.

## Core rules

All in `estoq.Core/Sales`, unit-tested in `SaleRulesTests`:

| Rule | Type |
|---|---|
| Rounding: two decimals, half away from zero | `Money` |
| Rates per base unit, conversion both ways, amount that covers a balance | `ExchangeRates` |
| Cart: add or raise quantity, set, remove, subtotal | `SaleCart` |
| Subtotal, discount, tax (added or included), total; discount before tax | `SaleTotals` |
| Discount list: active percentages per role | `DiscountPolicy`, `DiscountSettings` |
| Paid, remaining, change; cashier returns change in cash | `PaymentSettlement` |
| Enough, partial or no stock; units sold without stock | `StockCheck` |
| Payment method tie order | `PaymentMethods` |

## Stubs until the back end and sign-in

`IPointOfSaleService` (`DbPointOfSaleService`) loads the sellable variants from the database (active, supplier barcode may be empty), plus the store settings (currencies, rates, tax, discounts), the signed-in role and the sale save. Stock on hand is the cached `on_hand_quantity` (never below zero). Names and barcodes are searchable; exact barcode or SKU entry adds the item directly, and partial matches appear in suggestions. A completed sale is saved in one transaction by `SaleWriter` (sale, lines with price and cost, payments with the rate of the day, change taken out of the cash, `sale` movements, next receipt number from `number_counters`); the payment-method counts that sort the method tiles are counted from the stored sales. See [[data-layer]]. The dummy store charges 16 % tax, prices included; the setup default stays 0 %.

## Rules

- A scan matches the internal or supplier barcode; scanning again raises the quantity.
- Currency chips switch the display currency; prices are stored in base currency and converted at the current rate ([[settings]] Exchange rates).
- Discounts are percentages only. Managers and owners keep the list in [[settings]] Discounts (percentage, active, on or off per role). The flyout shows the active percentages switched on for the signed-in role; there is no approval code. A role with none cannot discount and Add discount is dimmed. The list is read every time the POS opens.
- Split payments: add payment lines in any method and currency; the app shows what is still owed. The sale completes once payments, converted to base currency, cover the total. If overpaid, the cashier returns the change in cash.
- Every method except cash is recorded as paid externally; no card data is stored.
- Tax: prices are tax-exclusive; one store rate, default 0 %, set in the [[setup-wizard]] and changed in [[settings]].
- Selling an out-of-stock variant is allowed with a clear warning; it raises a notification and flags the variant "needs stock correction" ([[stock-adjustments]]).
- Completing saves sale, items, payments and stock movements in one transaction, then resets for the next sale.
- No customer data is captured in the MVP.

## Receipt

Printed by default, in the store language. Printing goes through `ISaleReceiptPrinter` (`Services/SaleReceiptPrinter.cs`): the point of sale calls it once after Confirm sale and again on Reprint receipt. `WindowsReceiptPrinter` sends it to the Windows default thermal printer ([[receipts]], Printing). A print failure never undoes the saved sale. Email receipts: deferred, to be decided later ([[open-questions]] Q20). Layout: [[receipts]]. Printer: R2.
