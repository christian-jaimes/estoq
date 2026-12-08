# Stock adjustments (F3)

Visual reference: `4 - Stock Adjustment Modal Dashboard.png`. Pop-up. Correct stock when the system count differs from the shelf, with a record of why.

Entry: F3, or a "sold without stock" notification, which opens with that item already added. Managers and owners only.

## One adjustment, one type

An adjustment has one type and reason that apply to every item in it. Items of another type need their own adjustment: apply the current one, then start a new one.

## Steps

1. Choose the adjustment type and reason (required), from a fixed list:

   | Type | Reasons |
   |---|---|
   | Recount | Stock count difference |
   | Sold without stock | Correction after an out-of-stock sale |
   | Damaged | Damaged, unsellable |
   | Lost | Lost or stolen |

2. Scan or search items to add them. Each row shows the product (image, name, colour · size), current stock, an input for the counted quantity and a +/- stepper. Typing the counted quantity sets the difference; the stepper changes it directly. New stock is shown.
3. Optional reference (for example a count sheet number) and notes.
4. Review the summary (increases, decreases, net change) and press Apply adjustment. This opens a confirmation with the table of changes (was, change, now) and the totals. Nothing is saved yet.
5. Confirm saves the adjustment. The button shows a check, then becomes "New adjustment".

Cancel or Esc in the confirmation goes back to the form with everything kept. After saving, New adjustment clears the pop-up and keeps it open for the next adjustment; Cancel has become Close and closes it.

## Rules

- Every item writes a stock movement, never an overwrite; type, reason, user and time recorded; audit-logged.
- All items in one adjustment are saved in one transaction.
- Applying clears the "needs stock correction" flag and its notification for those items.
- Unsellable returned items are written off here with the Damaged type ([[returns-and-voids]]).

## Build notes (CPT8)

- The type is chosen with four chips instead of a dropdown, since the list is fixed. Each type has one fixed reason, applied automatically and recorded with the adjustment (no separate field on screen). Layout: the Stock Adjustment items on the left, summary (increases, decreases, net change) and details on the right.
- The counted quantity is the new stock, so there is no separate "new stock" column: the input column is the new stock, and the stepper and the difference beside it stay in step with it.
- Damaged and Lost can only decrease stock (counted quantity cannot be above current stock). Recount and Sold without stock may go either way. Stock never goes below zero.
- Scanning or choosing an item that is already in the list does not add it twice.
- The search results look like the point of sale search ([[point-of-sale]]): picture (or first letter) with the variant's colour dot at its bottom right, the name with colour and size, SKU, barcode and stock on hand.
- Sample data: each changed item appends one row to `data/dummy_stock_movements.csv` with movement type `recount`, `correction` (sold without stock), `defect` (damaged) or `lost`, and the signed difference as `stock_quantity`. Items without a difference write nothing. The reference and notes go in `movement_description` and the signed-in person in `staff_id`; the reason is kept by the back end's audit log.
- Confirm step (CPT26): Apply adjustment opens the "Confirm adjustment" overlay over the whole pop-up with the changed items; only Confirm writes to the sample data. Same button morph as the sale and Add product confirmations ([[point-of-sale]], [[add-product]]; "Confirm button morph" in ui-implementation.md): Confirm, check (about 0.7 s), "New adjustment"; Cancel becomes Close. Phases live in `AdjustmentConfirmPhase` on `StockAdjustmentViewModel`; Esc steps back before saving and closes after.
- Not built yet: opening the pop-up from a "sold without stock" notification with that item already added (notifications do not carry the article yet).

Sample data: each adjusted item is appended to `data/dummy_stock_movements.csv` with `movement_description` set to `<reference> - <note>` (one of them alone when the other is empty).
The adjustment table shows the same picture and colour dot as the search results: the first picture linked to the variant, else the product picture, else the placeholder letters.
