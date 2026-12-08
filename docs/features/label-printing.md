# Label printing

Product stickers for thermal label printers. Hooks in [[add-product]] and [[inventory]]; settings in [[settings]] (Store).

## What a label shows

One fixed generic layout, scaled to the sticker size, top to bottom: the product name in bold, centered; then one centered line with Size, Color and Price (values only, separated by spaces; empty values are left out); then the barcode with its digits centered underneath. 

- Barcodes: 13-digit EAN-13 barcodes print as EAN-13 (the standard retail symbol every scanner reads); variant barcodes of 14 or more digits ([[barcodes]]) and SKUs print as Code 128. Bar width is rounded to whole printer dots so the edges stay sharp at 203 and 300 dpi, with the quiet zone scanners need.
- Sizes: 50 x 25 mm (default), 40 x 30, 60 x 40 and 40 x 20 mm. The bars always keep at least 6 mm of height, so on a very small sticker the info line is left out. The name and barcode are centered, the info line stays inside the bars, and the block is centered vertically (the bars are capped at 14 mm). Text that does not fit shrinks, and a long name is trimmed with an ellipsis. Code 128 uses the compact digit mode for all-digit SKUs.

## How it prints

The label is drawn as a small page and printed through the Windows print driver, so any thermal label printer that has a Windows driver works (Zebra, TSC, Brother, Dymo, Xprinter, Munbyn, Rollo, generic) without knowing its own language (ZPL, TSPL, EPL). The page size is the sticker size; when the driver lists a matching paper size that one is used, otherwise a custom size is sent. No dialog is shown. Virtual printers (PDF, XPS, OneNote, Fax) are never used. Raw ZPL/TSPL is not built: it would add speed on some models but costs the generic-driver compatibility, so it stays out until a real need appears.

## When labels print

- **After a product is added** ([[add-product]]): one label per unit received, per variant (a variant with no quantity gets one), at most 200 per variant. Automatic only when "Print labels automatically" is on (default on) and a label printer has been chosen, so stickers never go to the Windows default printer by surprise. Adding variants to an existing product in edit mode prints the new variants the same way.
- **Product added confirmation:** a Print labels button at the bottom left prints the same labels again. There is no hint text; the toast already says when no label printer is set.
- **Inventory detail panel** ([[inventory]]): the print icon on a variant row (Variants tab) opens a flyout under the icon with a quantity stepper (1 to 200, default 1) and a Print button (Enter also prints); it prints that many labels of the variant. All roles can print; labels show no costs.
- Every result is a toast and is kept in the notification log.

## Settings (Settings > Store, owners and managers)

- **Label printer**: the installed printers, or "Windows default printer". See "Choosing a printer" below.
- **Label size** and **Print labels automatically**.
- **Label content**: a switch for each line: Product name, Size, Color, Price and Barcode number (the digits under the bars). All are on by default. The SKU is never printed as text (it can still be the barcode). Hidden lines are simply not printed, and an empty size or colour is skipped anyway.
- **Sticker mock-up**: beside the switches (the switches grouped on the left in two columns, with the barcode choice under them) a mock-up of the sticker is drawn to scale for the chosen size. It is built by the same `LabelLayout` the printer uses, from a sample variant, so it updates at once with every switch, the label size, the barcode choice and the language: it shows the centered layout, the name trimmed, and the barcode with its digits. The sticker is white paper with black ink in every theme (`EqLabelPaperBrush`, `EqLabelInkBrush`). Component: `Controls/LabelPreview`.
- **Barcode on the label**: Internal barcode (default, recommended), SKU, or Supplier barcode. The internal barcode is the EAN-13 estoq generates for every variant, so every label has one. SKU prints as Code 128 . Supplier barcode prints the product's supplier barcode when it has one and the internal barcode when it does not.

Saved with Save changes and audited as `LabelPrinter`, `LabelSize`, `LabelAutoPrint`, `LabelBarcode` and `LabelFields`. Stored in store settings as `label_printer`, `label_size` (`50x25`), `label_auto_print`, `label_barcode` (`Internal`, `Sku` or `Supplier`) and `label_fields` (for example `name,size,colour,sku,price,digits`; nothing stored means all lines except the SKU).

## Choosing a printer

What to buy: a **direct thermal label printer** (no ink or ribbon) with a **Windows driver**, 203 dpi or better (300 dpi prints small text more crisply), that takes rolls at least as wide as your label (50 mm covers every size here). Zebra, TSC, Rollo, Munbyn, Xprinter and similar 4-inch label printers all work. Brother QL and Dymo LabelWriter printers also work but only take their own label rolls, so pick the closest size. A 58 or 80 mm **receipt printer is not a label printer**: it has no gap sensor, so stickers drift. Keep it for receipts ([[receipts]]).

Setting it up:

1. Install the maker's **Windows driver** (the Windows "generic text" driver will not do), connect the printer and check that it appears in Windows Settings > Bluetooth & devices > Printers & scanners.
2. Load the label roll and **calibrate** it (the printer's feed or calibrate button, or the driver's calibrate option) so it finds the gap between stickers.
3. In the driver's printing preferences set the **paper or stock size to your sticker size** (for example 50 x 25 mm), media type "labels with gaps" (die-cut), portrait, no margins and scale 100 %. Set darkness and speed to taste (medium is a good start). estoq also sends the sticker size with every job and picks the driver's matching paper size when it has one.
4. In estoq open Settings > Store, choose the printer under **Label printer** and the matching **Label size**, then Save changes. Only printers Windows lists are offered; PDF, XPS, OneNote and Fax printers are hidden on purpose.
5. Test: open a product in Inventory and press the print icon on a variant row. One label should come out.

If it does not look right:

| Problem | Fix |
| --- | --- |
| Nothing prints, no error | Check the printer's Windows queue (paused or offline) and that the right printer is chosen in Settings > Store. |
| "Could not print labels" | Nothing is chosen, or only a virtual printer exists, or the driver refused the job: choose the label printer in Settings > Store. |
| Labels print but the gap is skipped or two stickers feed | Calibrate the roll; set the driver's media type to labels with gaps. |
| Content is cut off or too small | The driver paper size differs from the Label size in estoq: make them match. |
| Barcode will not scan | Raise darkness a little, lower speed, and use 60 x 40 or 50 x 25 (small labels give narrow bars). Try Print label on a variant and scan it with the same scanner the shop uses. |
| Printer is not in the list | Reinstall the driver; reopen Settings. |

## Not in the first version

Preview before printing, choosing copies per variant before printing, custom sizes, a logo or colour on the label, a layout editor beyond switching lines on and off, printing from the Movements or stock adjustment flows.
