# Master data (Catalog setup)

Page for the lists behind products: product types, brands, categories, colors, sizes. Sidebar entry after Movements, owners and managers only (`ManageMasterData`; cashiers never see it, see [[roles-and-permissions]]). Resource keys `Nav_MasterData`, `MasterData_Title`. Code: `Estoq.Core.MasterData` (rules), `Estoq.Infrastructure.MasterData.MasterDataStore` (SQLite), `DbMasterDataService`, `Views/MasterData`.

## Layout

- Top: five selector bands (same style as the KPI bands of [[inventory]]), each with its count of active records. The selected band has the gold border and tint.
- Filter row: search, status (all, active, inactive), sort (name, linked products, status; size order for sizes), and for sizes a product type filter.
- Table per kind, 25 rows per batch, loads on scroll.
- One click on a row opens the detail card (460 px, from the right, 100 ms). Double click opens the edit pop-up. Add opens the same pop-up empty.

| Kind | Columns beyond name and code | Linked to |
|---|---|---|
| Product types | department, requires size | products, sizes |
| Brands | country, price tier, default supplier, website | products |
| Categories | slug, description | products, product types |
| Colors | hex swatch, family, finish | variants |
| Sizes | product type, order, description | variants |

## Rules

- Name required, up to 60 characters, unique within its kind (case and accent insensitive, `ProductNaming.Key`). Code up to 12 characters, unique; left empty it is generated from the name (`MasterDataRules.GenerateCode`).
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
