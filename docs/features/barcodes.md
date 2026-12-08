# Barcodes

Every product has one **main barcode**; every variant's barcode is the main barcode plus a 3-digit variant number. SKUs are stored but not used for identification yet.

## Main barcode

- Supplier barcode of the product, when it has 8 to 14 digits (all digits).
- Otherwise a generated EAN-13: `295` + the product identifier padded to 9 digits + check digit. The 295 prefix makes store codes easy to tell apart, and the product identifier keeps them unique.
- If another product already uses the supplier barcode, the generated one is used instead.

## Variant barcode

`<main barcode><number>`, number 001 to 999 in 3 digits. Example: main `5032227011632` gives `5032227011632001`, `5032227011632002`, `5032227011632003`.

- A new variant takes the highest existing number + 1.
- Stored in `product_variants.internal_barcode` (unique). The main barcode is not stored: it is the variant barcode without its last 3 digits (`ProductBarcode.MainOf`).
- A generated main with a number is 16 digits, so labels print it as Code 128 ([[label-printing]]); EAN-13 applies only to 13-digit codes.

## Where the main barcode shows

Inventory table (under the product name) and the detail pane header ([[inventory]]). The page search also matches it.

## Assignment

- On save of a product or of new variants ([[add-product]]); the variants table shows "Assigned on save" until then.
- Sample data import and every app start run `BarcodeAssigner`: variants without a barcode, or with the old per-variant EAN-13 (prefix 2, built from the variant identifier), are rewritten. It does nothing once all are current. Labels printed with an old barcode no longer scan.

See [[data-layer]] for the columns.
