# Label printing

Product stickers for thermal label printers. Hooks in [[add-product]] and [[inventory]]; settings in [[settings]] (Store).

## What a label shows

One fixed generic layout, scaled to the sticker size: product name (two lines on 30 mm tall labels), variant (colour and size, in the store language), the internal barcode as bars with its digits underneath, and the selling price in the default currency. The supplier barcode is never printed. A variant without an internal barcode prints its SKU as a Code 128 barcode.

- Barcodes: internal barcodes are EAN-13 (the standard retail symbol every scanner reads); SKUs are Code 128. Bar width is rounded to whole printer dots so the edges stay sharp at 203 and 300 dpi, with the quiet zone scanners need.
- Sizes: 50 x 25 mm (default), 40 x 30, 60 x 40 and 40 x 20 mm. Text that does not fit shrinks, and a long name is trimmed with an ellipsis.

## How it prints

The label is drawn as a small page and printed through the Windows print driver, so any thermal label printer that has a Windows driver works (Zebra, TSC, Brother, Dymo, Xprinter, Munbyn, Rollo, generic) without knowing its own language (ZPL, TSPL, EPL). The page size is the sticker size; when the driver lists a matching paper size that one is used, otherwise a custom size is sent. No dialog is shown. Virtual printers (PDF, XPS, OneNote, Fax) are never used. Raw ZPL/TSPL is not built: it would add speed on some models but costs the generic-driver compatibility, so it stays out until a real need appears.

## When labels print

- **After a product is added** ([[add-product]]): one label per unit received, per variant (a variant with no quantity gets one), at most 200 per variant. Automatic only when "Print labels automatically" is on (default on) and a label printer has been chosen, so stickers never go to the Windows default printer by surprise. Adding variants to an existing product in edit mode prints the new variants the same way.
- **Product added confirmation:** a Print labels button prints the same labels again. When nothing is set up the confirmation says to choose a label printer in Settings > Store.
- **Inventory detail panel** ([[inventory]]): a print icon in the header prints one label per unit in stock for every variant; the print icon on a variant row (Variants tab) prints one label of that variant. All roles can print; labels show no costs.
- Every result is a toast and is kept in the notification log.

## Settings (Settings > Store, owners and managers)

Label printer (installed printers, or "Windows default printer"), Label size, Print labels automatically. Saved with Save changes and audited as `LabelPrinter`, `LabelSize` and `LabelAutoPrint`. Stored in store settings as `label_printer`, `label_size` (`50x25`) and `label_auto_print`.

## Not in the first version

Preview before printing, choosing copies per variant before printing, custom sizes, logo or colour on the label, printing from the Movements or stock adjustment flows.
