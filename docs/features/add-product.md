# Add product (F2)

Visual reference: `2 - Dark Gold-Accented Product Form.png`. Pop-up. Owners never work out a product name, SKU or barcode: they pick master data and estoq builds the rest. Also how stock is received; there is no separate receiving flow in the MVP.

Entry: F2, the "Add Product" button on [[inventory]], or "Edit" on a product.

## Steps

1. Pick master data: product type, category and brand from seeded, editable lists (create inline if missing). The product type limits sizes to its size set, or none for one-size items.
2. Enter the model label: a short design name such as "Red graphic". The one thing the owner types.
3. Duplicate check: if brand, product type and model label already exist, offer to open that product to add variants or stock. A different model label is a new product.
4. Automatic name from brand, product type and model label, for example "Hugo Boss T-shirt, Red graphic". Size and colour are never in the name. The name stays editable.
5. Optional description, supplier barcode (scanned) and images.
6. Select sizes and colours with a searchable picker; only ticked combinations become variants.
7. Automatic identifiers per variant: SKU (overridable, unique) and barcode (unique, [[barcodes]]).
8. Prices: cost and selling price in the default currency, set once for the product, overridable per variant. Estimated margin shown.
9. Optional opening stock per variant.
10. Save creates the product and variants in one transaction.
11. Print labels: one sticker per unit received, automatically when a label printer is set ([[label-printing]]); the confirmation also has a Print labels button.

Worked example: two Hugo Boss T-shirts, both black and size S, one with a blue graphic and one with a red graphic, are two products. Entering "Red graphic" again is flagged as existing.

## Edit mode

Opened from the Edit icon in the Inventory detail panel or by double-clicking a row there; managers and owners only. It is the same pop-up and form, loaded with the product (`AddProductViewModel.PrepareEdit`, then `IsEditing`).

- Editable: product type, category, brand, model label, name, description, supplier barcode, and the cost and selling price, plus a different price for any single variant.
- Variants: the size and colour picker is shown, with the product's current sizes and colours ticked, and the table lists its existing variants. Existing variants keep their SKU, barcode and stock; the stock column shows the units as text (stock changes are booked as stock adjustments, [[stock-adjustments]]) and only their prices can change.
- Adding variants: tick a size or colour the product did not have. Every newly ticked value is combined with the ticked values on the other side and the new combinations appear as editable rows (SKU and barcode generated, price from the product price, opening stock stepper). Combinations the product already had, or that use only values it already had, are not offered. A new row with 0 opening stock is not saved, as when adding a product.
- Removing and stock: an existing variant is never removed in the edit form (no trash button; unticking its size or colour puts the tick back with a red note under the Variants heading). Variants added in the same edit can still be taken back. Stock changes only through Stock adjustments: the **Adjust stock** button at the top right of the Variants section closes the form and opens Stock adjustments with this product's variants added (with unsaved changes it first asks "Discard unsaved changes?"). See [[stock-adjustments]] and [[ui-implementation]].
- The duplicate check ignores the product itself and still flags a clash with a different product.
- The pop-up opens with every field filled in and all suggestion lists closed; they open only when the user clicks into a field or types.
- Saving is two steps. "Save changes" opens a "Confirm changes" card over the pop-up with a table of every change: product / variant (the product name for a product field, the variant for a variant price), field, before, an arrow, after. A variant is listed only when its own price changed, not when it just follows the product price. Added variants are listed as "Variant added" (with the opening stock) and removed ones as "Variant removed".
- Three choices on the card: "Discard changes" (left) throws the changes away and closes the pop-up without saving; "Keep editing" closes only the card and the form stays as it was; "Confirm and save" saves, closes the pop-up and returns to Inventory with nothing open. With no changes the card says so and Confirm is disabled.
- Inventory always starts with nothing selected (no detail panel), and the detail panel closes when the edit pop-up opens, so after saving, discarding or closing the user lands on a clean table.
- Title "Edit product", primary button "Save changes". Saving updates the article rows (`ICatalogService.UpdateProductAsync`), closes the pop-up and the Inventory page refreshes. Not yet audit-logged (back end).
- The Inventory table shows the product name built from brand, product type and model label, so editing the free-text name alone does not change what the table shows.

## Receiving stock

Same pop-up, started from an existing item.

- **Open existing item:** a button at the top right of General appears when the form points at an item that already exists: the same brand, product type and model label (which also blocks Save), or a supplier barcode already booked on a variant. A barcode only points at the item and never blocks, because two different items can arrive with the same barcode ([[barcodes]]).
- **Question first:** the button opens "Is this the same item?" with the item's picture, details and its variants with stock on hand. "Start from scratch" returns to the form unchanged; "Add stock to this item" rebuilds the form from the item.
- **Receiving mode:** title and button read "Add stock". It behaves like [[add-product#Edit mode]], and each existing variant's stock field starts at what is on hand. A total can go up; the minus button is disabled at the on-hand quantity, and typing a lower total turns the field red with a shake, shows an error beside Variants and blocks saving (`StockReceiptRules`). Taking stock off is a stock adjustment ([[stock-adjustments]]). Ticking a new size or colour still adds a variant with opening stock.
- **Saving:** the confirmation lists "Stock received" rows (before, after and the units added). Each increase is one `add` movement on that variant ([[movements]]), recorded with `ProductEdit.Receipts`; stickers print for the units received when automatic printing is on ([[label-printing]]). Toast: "Stock added".

New products record opening balance movements.

## Layout guidance

The popup body is constrained between the shell's fixed header and footer and resizes with the popup. Sections stay inside their assigned containers: the left column contains General and Pricing, with General expanding to use available height and Pricing remaining content-height; the right column has Product image and Size and colour side by side. Future sections added below must fit and resize within the same body rather than extending behind the footer. Keep scrolling local to content that grows, such as a long list. See [[ui-implementation]] for container sizing rules.

## Rules

- Cost price and margin are hidden from cashiers; editing an existing product's details and prices is manager and owner only ([[roles-and-permissions]]).
- Products are active or archived; archiving happens in [[inventory]].

## Front end build notes

Built on sample data (`ICatalogService`, `DbCatalogService`); the rules are in `estoq.Core` (`Products/`, unit-tested) and the pop-up body is `Views/AddProduct/AddProductView` driven by `AddProductViewModel`.

- Product type, category and brand are autocomplete fields populated from `data/dummy_product_types.csv`, `data/dummy_categories.csv` and the active rows of `data/dummy_brands.csv`. Typing filters the suggestion list. When there are no matches, a `+ <typed value>` suggestion lets the owner stage a new value in that field. Staging does not modify master data; only saving the product appends the new value to its CSV. Canceling or closing the product popup discards it. New values receive a unique ID (`TYP-##`, `CAT-##` or `BRD-##`); new brands and product types also receive a unique short SKU code. Other master-data columns remain empty for the future master-data flow. The type's size choices are every active size of that type in the sizes catalog (`sizes.product_type_id`), whatever its `requires_size` flag says. The "Add size" control adds one more size for this product; on save a size the type does not have yet is added to the catalog under that product type (also when editing a product), so it is offered next time. Editing a product ticks the sizes its variants already use.
- Variants are every ticked colour with every ticked size. Nothing ticked leaves the variants table empty. Deleting a row removes that combination until its size or colour is ticked again. Rows keep their stock and SKU while the ticks change.
- SKU is built from the product type, colour and size (for example `TS-WHT-S`), made unique with `-2`, `-3`; typing over it keeps the typed value. The barcode is the product's main barcode plus a variant number ([[barcodes]]), so it exists only once the variant is saved. The variants table shows "Assigned on save" for new rows and the real barcode for existing ones.
- Prices are entered in the store's base currency. Margin is the selling price minus cost, also as a percentage of the selling price. Cashiers see neither cost nor margin.
- A duplicate (same brand, type and model label, so the generated name is unique) blocks Save and shows an error toast naming the existing product; the service also rejects it on add and on edit. Opening the existing product to add variants or stock waits for [[inventory]] and the stock receiving work.
- Differences from the mockup: no Draft or Active switch (products are active or archived, archived in [[inventory]]); labels print from the confirmation and from [[inventory]], not from a row button ([[label-printing]]); no row select boxes; the icons for General, Image and delete reuse glyphs already in the icon font.
- Saving appends to the sample data: one row per variant in `data/dummy_article.csv` (new `ART-<n>` identifier, `is_active` True) and one `add` row per variant in `data/dummy_stock_movements.csv` (new `MOV-<n>` identifier, `dd-MM-yy HH:mm` timestamp, sample location `STORE-GHENT-CENTER`). Stock on hand is the sum of an article's movements, so there is no separate inventory table. `model_label` sits after `product_type`; the existing articles and SKUs feed the duplicate check on open. The article table has no internal-barcode column: only the supplier barcode is stored.
- Confirm new product (CPT25): "Add product" does not save. It covers the form with a summary modelled on the point of sale's sale confirmation (same "Confirm button morph" in [[ui-implementation]]). Variants with 0 opening stock are not created (no article or movement row) and Add product needs stock on at least one variant. The summary lists every article that will be created: name with size, colour and SKU, selling price, quantity and total price, then Articles added (the units received) and Total price (selling price times units, in the store currency). The form behind it keeps everything the user typed.
  - **Cancel** or **Esc** returns to the form with nothing lost and nothing saved.
  - **Confirm** saves the product and its variants to the catalog (sample data layer today), the button shows a check mark for about 0.7 s, then it morphs into **Add another product** and Cancel becomes **Close**.
  - **Add another product** keeps the pop-up open and clears the whole form (images, sizes, colours, prices) for the next product. **Close** (or Esc after saving) closes the pop-up.
  - The footer "Add product" button stays disabled while the summary shows.
- Size and colour dropdowns: "Add size" and "Add colour" open the same dropdown (dropdown flyout presenter, search field, 34 px checkbox rows with 10 px start padding, 264 px scrolling list, 1 px divider, a custom value field with an Add button). Same row metrics as the multi-select filters (`Controls/MultiSelectList`). Colour rows add a small swatch before the name.
- Pricing: the Estimated margin box has the same 2 px border as a selected field (green for a gain, red for a loss, neutral for none).
## Product images

- Up to 30 pictures per product; picker and drag-and-drop accept png, jpg, jpeg and webp.
- Files, not database blobs. On Save each picked file is decoded, resized and written as two WebP files in `%ProgramData%\estoq\ProductImages\<product_id>\`: a master (long edge at most 1200 px, quality 82) and a thumbnail (long edge at most 300 px, quality 75). Smaller pictures are never enlarged. The original file is not kept and is not needed afterwards.
- `product_images` holds one row per picture: relative master path, relative thumbnail path, `sort_order`, `is_main` ([[data-model]]). Paths are relative with forward slashes, so a restore or a moved data folder keeps working.
- Gallery (Product image card): the picture clicked in the thumbnail strip shows large; "+" on it (or dropping files anywhere on the gallery) adds more, several at once. Drag a thumbnail up or down to reorder; the cross on a thumbnail removes it. **The first picture is the main one**: it gets the "Main" badge and is the one lists, the cart and the detail panel show. "Set as main image" (star, top-left of the large picture, shown when it is not the first) moves the shown picture to the first place. Arrow keys step through the pictures. An info icon next to the card title shows this hint in a tooltip on hover.
- Picture names: every picture has a descriptive name in `product_images.image_name`: the product name, the picture's number (its position, the main one is 1) and, when linked to a variant, that variant's colour, never the size (same product, only smaller). Example: "Zara Shoes, Chelsea boots 2 Black". Characters a file name cannot hold are dropped. It is rebuilt on every save, so renaming the product, reordering or relinking updates it (`ProductImageRules.ImageName`, `ProductImageNamer`). The files on disk keep random names so a replaced picture never hits a cached one; the name is what a web export uses (add ".webp").
- Variant link: the circle above the "+" on the large picture opens a list of the product's variants (colour swatch and label, selected one in the selector look) plus "Whole product (no variant)"; the choice links the shown picture to that variant (`product_images.variant_id`, [[data-model]]). The circle shows the linked variant's colour (a link icon when none), and a thumbnail with a link carries a small colour dot. A variant that is removed from the table loses the link on save. Links are saved with the rest, audited as `image_variant` (old and new SKU) and listed in "Confirm changes" ("Image variants: N changed"). Pictures saved before this change stay on the whole product until linked. A variant's own picture (the first one linked to it) is the thumbnail the sale cart shows for it; every other list shows the main picture.
- Image changes count as edits: adding, removing or choosing another main picture appears in the "Confirm changes" list ("Images: 1 removed, 2 added", "Main image (position)", "Image order: Changed" for a reorder that keeps the main one) and an edit that only changes pictures can be confirmed and saved. The audit log gets one line per removed picture (`image_removed`, its identifier), per added picture (`image_added`, the file name only, never the full path) and for a reorder (`image_order`, the new order of the stored identifiers) and for a main picture change (`image_main`, old and new position). Until the stored pictures have loaded the pop-up leaves them untouched, and a stored picture whose file cannot be shown is kept, not deleted.
- Edit mode ([[inventory]]) loads the stored pictures in the background (the pop-up opens at once). Removing one deletes its row on Save and its files after the save commits; picked files are imported; the main picture can be changed. Pictures keep the order of the strip; `sort_order` is the position and `is_main` is true only for position 0 (an older product whose main picture was not first shows it first and is normalised when saved).
- A file that cannot be decoded is skipped; the rest still save. A failed save deletes the files it had written.
- Image work runs off the UI thread (`IProductImageStore`, `SkiaProductImageStore`, SkiaSharp, MIT).
- Lists and the sale cart use the thumbnail decoded at display size through `Controls/ProductPicture` (it reads the file as a stream, like the pop-up, never from a bare path; tile when there is no picture or the file is missing: every placeholder shows the brand and model label initials, e.g. "AE": Inventory table and detail, sale cart and receipt lines). The pop-up and the detail panel use the master.
- Not encrypted at rest for now: see Q22 in [[open-questions]].
- Products saved before this change had no stored paths (nothing was persisted), so they simply show the first-letter tile.

