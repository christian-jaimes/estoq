# Receipts

The universal receipt: one layout any store can use, printed on a standard 58 mm or 80 mm thermal printer. It is modern and calm (centered store name, thin and heavy rules, a large total) but plain text underneath, so it works on any ESC/POS printer with no colour and no special fonts. Open question R2 ([[open-questions]]) covered layout and printer; this page is the layout and the Windows printing path.

Used by: [[point-of-sale]] (printed after Confirm sale, again on Reprint receipt) and [[sales]] (Print receipt).

## What is on it

From top to bottom:

1. **Logo** (optional, raster, centered). Black and white only; scaled down to the paper and dithered.
2. **Store name** in large double-size letters, uppercase. A name longer than half a line is shown bold, letter-spaced when that fits, and wrapped otherwise.
3. A dotted ornament, then **address, city and postal code, country, phone, email, tax ID**. Empty fields are left out.
4. A thin rule, then **Receipt** number, **Date** and time in the store's date format (default dd-MM-yyyy HH:mm:ss; 12-hour clock when chosen in Preferences), and **Cashier** (the signed-in staff member).
5. **Items**: name in bold (wraps), colour/size and SKU under it, then `qty x unit price` with the line total on the right.
6. **Totals**: item count, subtotal, discount (percentage and amount, only when there is one), tax (only when above zero), then the **total** in large letters between heavy rules. With prices that include tax the line reads "Tax (16%) included"; otherwise "Tax (16%)" is part of the total.
7. **Payment**: one row per payment in the currency handed over. A foreign-currency payment shows the rate of the sale under it. Then **Paid** and, when cash goes back, **Change** in bold.
8. **Total in other currencies** (only when the store accepts other currencies): the total converted at the rate, one row per currency, with the rate on the left.
9. **Returns & exchanges** policy text (the store's own text; empty leaves it out), the thank-you line, and a **Code 128 barcode** of the receipt number with the number under it. Returns can scan it ([[returns-and-voids]]).
10. A re-print is marked `* REPRINT *` under the first rule so it cannot pass as the original.

No customer details are printed (none are captured in the MVP).

## Paper and printer rules

| | 58 mm | 80 mm |
|---|---|---|
| Characters per line (Font A) | 32 | 48 |
| Printable dots (logo limit) | 384 | 576 |
| Large lines (double width) | 16 | 24 |

- Everything is monospace columns; every character counts as one column. Two-column rows (label left, amount right) that do not fit together wrap the label and put the amount right-aligned on the last line, so nothing is ever cut.
- Output is ESC/POS: initialise, code page 858 (Western European with the euro sign, so Spanish accents work), alignment, bold, double size, `GS v 0` raster logo (sent in 128-row strips), `GS k` Code 128 barcode, feed and partial cut. A character the code page lacks loses its accent, or prints as `?`.
- Rules use the box characters of code pages 437/858 (thin and heavy lines, middle dot). No colour, no grey.
- The paper width is a Store setting (default 80 mm). The layout is the same code for both.

## Where it lives

| What | Where |
|---|---|
| Layout, text helpers, logo raster, ESC/POS bytes | `estoq.Core/Receipts` (`ReceiptLayout`, `ReceiptText`, `ReceiptLogo`, `EscPosEncoder`) |
| Data the receipt prints | `ReceiptData`, `ReceiptStore`, `ReceiptItem`, `ReceiptPayment`, `ReceiptRateLine` |
| Words, in the store language | `ReceiptLabels`, filled from `Receipt_*` keys in `Strings.resx` and `Strings.es.resx`; no literal text in the layout |
| Number, date and currency format | `ReceiptOptions` (culture, `DisplayPreferences`, currency symbols) |
| Building the data from the store profile, cashier and sale | `Services/SaleReceiptRenderer.cs` (`ISaleReceiptRenderer`) |
| Print hook | `ISaleReceiptPrinter.PrintAsync(ReceiptData)`, implemented by `WindowsReceiptPrinter` in `Services/SaleReceiptPrinter.cs` |
| Tests | `ReceiptTests` in `estoq.Core.Tests` |

## Printing

Printing is automatic and shows no dialog: Confirm sale prints at once, Reprint receipt (POS) and Print receipt (Sales page, F8) print a copy marked `* REPRINT *`. `WindowsReceiptPrinter` sends the ESC/POS bytes as a raw job to the printer chosen in Settings > Store (owner and manager): the Windows default printer, or any installed printer picked from the list. This works with nearly any 58 mm or 80 mm thermal printer whatever its driver (Epson, Star, Xprinter, Bixolon, generic ESC/POS, USB, Bluetooth or network, as long as Windows has it installed). The paper width, 58 mm or 80 mm (default 80), is set in the same place (`ReceiptPrinterSettings`, `ISettingsService.GetReceiptPrinter` / `SaveReceiptPrinter`, audited). Virtual printers (PDF, XPS, OneNote, Fax) are skipped. If nothing prints, the Sales page shows a notice and the POS keeps the saved sale.

The point of sale builds the receipt right after the sale is saved (from the saved request, the signed-in cashier and the store profile) and prints it; Reprint receipt prints the same data marked as a re-print. A print failure never undoes the sale.

## Assumptions and open points

- The returns and exchange text is one default string per language (`Receipt_Policy`, "30 days"). The store has no setting for it yet; adding an editable policy to Store settings is a follow-up.
- Reading the logo file and turning it into grey pixels needs the Windows imaging API, so it belongs with the real printer in the back end. Core takes grey pixels (`ReceiptLogo.FromGrayscale`) and does the scaling and dithering; until then `ReceiptStore.Logo` stays empty.
- Colour/size shows on lines rebuilt from the Sales history; the point of sale cart does not carry it yet, so a fresh receipt shows the SKU only.
- Receipts from the Sales page are rebuilt from the saved sale, so they show the rates on its payments only (not every accepted currency).
- Text is Western European. Other scripts print as `?` until a printer-specific code page is added.

## Preview

Generated from the sample sale in `ReceiptTests` (`ReceiptSamples`). Large lines are shown with a space after every character, as wide as they print. The barcode is not shown in text.

### 80 mm, 48 columns, English

```text
             M A I S O N   V E R A
                     · · ·
               Av. Libertador 123
            1010 Caracas, Venezuela
                +58 212 555 0142
              hola@maisonvera.com
              Tax ID J-12345678-9
────────────────────────────────────────────────
Receipt                                  #000123
Date                         01-12-2026 22:12:41
Cashier                                Camila R.
════════════════════════════════════════════════
ITEM                                      AMOUNT
────────────────────────────────────────────────
Cashmere scarf
  Beige / M · CSH-0012-BG-M
  2 x $29.99                              $59.98
Leather card holder
  Black · LCH-0003-BK
  1 x $45.00                              $45.00
Silk tie
  SLK-0101
  1 x $18.50                              $18.50
────────────────────────────────────────────────
4 items
Subtotal                                 $123.48
Discount (10%)                           -$12.35
Tax (16%)                                 $17.78
════════════════════════════════════════════════
T O T A L                         $ 1 2 8 . 9 1
════════════════════════════════════════════════
PAYMENT
Cash                                      $60.00
Card                                      €63.40
  1 USD = 0.92 EUR
────────────────────────────────────────────────
Paid                                     $128.91

TOTAL IN OTHER CURRENCIES
────────────────────────────────────────────────
1 USD = 0.92 EUR                         €118.60

              RETURNS & EXCHANGES
 Returns and exchanges within 30 days with this
         receipt and the original tags.

            Thank you for your visit
                     · · ·
                     000123
```

### 58 mm, 32 columns, English

```text
     M A I S O N   V E R A
             · · ·
       Av. Libertador 123
    1010 Caracas, Venezuela
        +58 212 555 0142
      hola@maisonvera.com
      Tax ID J-12345678-9
────────────────────────────────
Receipt                  #000123
Date         01-12-2026 22:12:41
Cashier                Camila R.
════════════════════════════════
ITEM                      AMOUNT
────────────────────────────────
Cashmere scarf
  Beige / M · CSH-0012-BG-M
  2 x $29.99              $59.98
Leather card holder
  Black · LCH-0003-BK
  1 x $45.00              $45.00
Silk tie
  SLK-0101
  1 x $18.50              $18.50
────────────────────────────────
4 items
Subtotal                 $123.48
Discount (10%)           -$12.35
Tax (16%)                 $17.78
════════════════════════════════
T O T A L         $ 1 2 8 . 9 1
════════════════════════════════
PAYMENT
Cash                      $60.00
Card                      €63.40
  1 USD = 0.92 EUR
────────────────────────────────
Paid                     $128.91

TOTAL IN OTHER CURRENCIES
────────────────────────────────
1 USD = 0.92 EUR         €118.60

      RETURNS & EXCHANGES
Returns and exchanges within 30
 days with this receipt and the
         original tags.

    Thank you for your visit
             · · ·
             000123
```

### 58 mm, 32 columns, Spanish

```text
     M A I S O N   V E R A
             · · ·
       Av. Libertador 123
    1010 Caracas, Venezuela
        +58 212 555 0142
      hola@maisonvera.com
        RIF J-12345678-9
────────────────────────────────
Recibo                   #000123
Fecha        01-12-2026 22:12:41
Cajero                 Camila R.
════════════════════════════════
ARTÍCULO                 IMPORTE
────────────────────────────────
Cashmere scarf
  Beige / M · CSH-0012-BG-M
  2 x $29.99              $59.98
Leather card holder
  Black · LCH-0003-BK
  1 x $45.00              $45.00
Silk tie
  SLK-0101
  1 x $18.50              $18.50
────────────────────────────────
4 artículos
Subtotal                 $123.48
Descuento (10 %)         -$12.35
Impuesto (16 %) incluido  $15.33
════════════════════════════════
T O T A L         $ 1 1 1 . 1 3
════════════════════════════════
PAGO
Cash                      $60.00
Card                      €63.40
  1 USD = 0.92 EUR
────────────────────────────────
Pagado                   $128.91

TOTAL EN OTRAS MONEDAS
────────────────────────────────
1 USD = 0.92 EUR         €102.24

     CAMBIOS Y DEVOLUCIONES
Cambios y devoluciones dentro de
 30 días con este recibo y las
     etiquetas originales.

     Gracias por su visita
             · · ·
             000123
```

