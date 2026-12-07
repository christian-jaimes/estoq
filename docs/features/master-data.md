# Master data (Catalog setup)

Page for the lists behind products: product types, brands, categories, colors, sizes. Sidebar entry after Movements, owners and managers only (`ManageMasterData`; cashiers never see it, see [[roles-and-permissions]]). Resource keys `Nav_MasterData`, `MasterData_Title`. Code: `Estoq.Core.MasterData` (rules), `Estoq.Infrastructure.MasterData.MasterDataStore` (SQLite), `DbMasterDataService`, `Views/MasterData`.

## Layout

- Top: five selector bands (same style as the KPI bands of [[inventory]]), each with its count of active records. The selected band has the gold border and tint.
- Filter row: search, status (all, active, inactive), sort (name, linked products, status; size order for sizes), and for sizes a product type filter.
- Table per kind, 25 rows per batch, loads on scroll.
- One click on a row opens the detail card (460 px, from the right, 100 ms). Double click opens the edit pop-up. Add opens the same pop-up empty.
- The edit pop-up lives in the shell, so its dimmed layer covers the whole app (sidebar and top bar included), not only the page. Active and Requires size are toggle switches, like the switches in Settings.
- Row buttons (arrows for sizes, delete) are the bordered 36 px buttons of the other tables; delete is the red trash icon ([[ui-implementation]], "Tables").

| Kind | Columns beyond name and code | Linked to |
|---|---|---|
| Product types | code, default category, description, requires size | products, sizes |
| Brands | code, country, price tier, default supplier, website | products |
| Categories | description (no code) | products, product types |
| Colors | code, hex swatch, family (automatic) | variants |
| Sizes | code, product type, order, description | variants |

## Rules

- Name required, up to 60 characters, unique within its kind (case and accent insensitive, `ProductNaming.Key`).
- Codes are generated, never typed: the field is read-only ("Generated when saved" while new). Built from the name by `MasterDataRules.GenerateCode`: several words give their initials (up to 5), one word its first 3 letters. When taken, the code grows with more letters of the name ("NIK", then "NIKE"), and when the letters run out a number is added ("NIK2"). Always 1 to 5 letters and digits, unique within the kind. A code is set when the record is created and stays when the record is renamed, so SKUs and labels that use it stay valid. Categories have no code.
- A brand's price tier is a list (`MasterDataRules.PriceTiers`: Luxury, Accessible Luxury, Premium, Contemporary, Mid-Market, High Street, Fast Fashion, Budget), stored as these English values and shown translated (`MasterData_Tier_*`). A value an older save stored that is not a tier stays selectable until changed.
- A colour's family is worked out from its hex value (`ColorFamilies.FromHex`: Black, White, Grey, Neutral, Brown, Red, Orange, Yellow, Green, Blue, Purple, Pink), shown read-only in the pop-up and the table, and saved with the colour.
- Removed from the pop-up: department (product types use the default category), alias / slug (categories; the slug is still set from the name for future use), finish (colors). Their database columns are no longer edited.
- Colors need a valid hex (`#RRGGBB`, normalised). The pop-up has a colour picker beside the hex field.
- Sizes need a product type. Their order is generated (appended last) and re-arranged with the up and down arrows; orders stay `1..n` per product type.
- A record in use cannot be deleted: the delete button is dimmed and explains why. The person deactivates it instead. Deactivated records stay on existing products and in history, and disappear from the pickers of [[add-product]].
- Deleting an unused record asks for confirmation first. Nothing else is deleted.
- Cashiers add brands, categories and product types from [[add-product]]; typing the name of a deactivated one reactivates it.
- Renaming changes the display everywhere: stored product names are not rewritten, but [[inventory]] and [[movements]] build names from the lists, so they show the new name (names stay live, never frozen).
- Saving a changed name (extra spaces do not count; a capital letter change does) first shows a confirmation over the edit pop-up: the old and new name, how many products and how many articles (variants) show the name, counted from the database when Save is pressed (`IMasterDataService.RenameImpact`). **Rename** saves; **Back** (or Esc, or a click outside) returns to the form with nothing saved. A record nothing uses skips the confirmation. The rename is audited as before (one row per changed field, old and new value).

## Back end

- Every service call checks `ManageMasterData` through `ActionGuard`; a refusal throws `PermissionDeniedException`.
- Each save or delete is one transaction with its audit rows (events in [[roles-and-permissions]]); the in-use check runs inside the delete transaction.
- After a write the catalog cache refreshes and `IMasterDataService.Changed` fires.
- The page and the pop-up implement `IScreenReset`: sign-out clears filters, selection and form.
- Schema: `is_active` added to `product_types` and `sizes` ([[data-model]]).
