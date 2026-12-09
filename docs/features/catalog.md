# Product catalog on Google Drive

Extra feature (CPT61). Owner only, in [[settings]] > Store, in its own card at the bottom ("Create a Google Drive catalog"). It keeps a folder on the owner's own Drive that a store can share with clients. It uses the Google Drive connection made in Settings > Data, but it is a separate function from [[backup]]: a store can have backups without a catalog, or a catalog without backups (connect Drive, then set Back up online to Not active). Build status: written and unit-tested on Linux (plan, naming, prices, sync with a fake Drive, a real JPG and PDF render); the Store settings card and the real Google calls are still to be checked on Windows.

## What it creates

```
<Store name>/
  <level 1>/                      by default Product type
    <level 2>/                    optional, e.g. Brand
      <Product name>/
        <Product name>.pdf        one sheet: first picture, name, brand, type, description, variants with prices
        <Picture name>.jpg        every picture of the product, as JPG
```

## Settings (Store > Google Drive catalog)

- **Top row:** the title, the on/off switch and, while the catalog is on and Google is authenticated, an **In stock only** check box beside it (leaves out variants with no stock and products left with none; stock is read only as a yes/no, quantities never appear). At the right: the **schedule** dropdown (Daily default, Weekly, Monthly, Manual only; its own setting, not the backup schedule) and **Update now**, shown in that order only while the switch is on and Google is authenticated. When Google is not authenticated, **Authenticate** shows there instead: it signs in with Google in the browser and asks for the extra Drive permission (below). If Google was not connected for backups yet, this connects it (backups then also go to Drive according to Settings > Data; set Back up online to Not active for a catalog without cloud backups). The switch itself needs no permission: on without authentication just shows Authenticate and nothing runs.
- **Status line** under it: updated time and product count, or what is wrong (not authenticated, offline, failed).
- **Folder structure**: a table. The store folder is always first and the product folders always last (they hold the pictures and the sheet). Between them, **Product type** and **Brand** each have a Use switch and Move up/down buttons, so a store can choose type > brand > product, brand > type > product, only one of them, or none. A line above the table previews it ("Store name › Product type › Brand › Product"). Defaults: product type on, brand off. A brand-less product goes in a "No brand" folder. Changing the order rebuilds the level folders (products are moved, not re-uploaded); a link shared to the store folder keeps working, a link to an inner level folder does not.
- Everything applies at once, is audited (`catalog_enabled_changed`, `catalog_options_changed`, `catalog_schedule_changed`) and is not part of Save changes.

- **Only products with at least one picture** (a picture file that exists on disk). Inactive products and inactive variants are left out. A type with no such product has no folder.
- **Public information only.** The sheet shows name, brand, type, description, and per variant the colour, size and sale price. Never cost, margin, stock or barcodes: those columns are never read.
- **Prices** are shown in the base currency plus every accepted currency of Store settings that has a current exchange rate, for example `USD 50.00 · VES 2,000.00` (decision 13: prices are stored in the base currency and converted at the current rate). A currency without a rate is left out, never guessed. A new rate rewrites the sheets.
- **JPG copies.** Pictures are stored as WebP, which some phones and chat apps handle poorly, so the catalog holds a JPG made from the full-size copy (transparent areas become white). File names are the descriptive picture names ([[add-product]], "Product images").
- **Sheet words** (Brand, Type, Colour, Size, Price, Variants, Description) follow the store language. The sheet is A4, one page unless the variants need more.
- Names drop characters files cannot hold, are capped at 100 characters, and a duplicate among siblings becomes "Boots (2)".

## When it runs

- Its own schedule, separate from backups: daily, weekly or monthly as chosen (default daily; Manual only never runs by itself), while estoq is open (checked every 10 minutes, like backups; a catalog problem is retried at those checks), and at once when it is turned on, when "In stock only" or the folder structure changes, or on **Update now**. It does not wait for a backup and a backup does not wait for it.
- A problem (offline, permission, failure) is shown in the card and retried. It never touches backups.
- Turning the switch off stops updates and leaves the folder on Drive as it is. Disconnecting Google Drive also turns it off.

## Update, not rebuild

Every folder and file estoq creates carries two private properties on Drive: a stable key (`root`, a level folder from the ids on its path such as `f:t5/b3`, `p<product id>`, `p<product id>.pdf`, `i<picture id>`) and, for files, a fingerprint. Each run lists the catalog items by those properties, compares them with what the catalog should hold (`CatalogPlanner`, pure and tested) and only does the difference:

- **New** product, type or picture: created.
- **Changed** product details, prices, language or first picture: only that sheet is replaced. A replaced picture gets a new file name on disk, so its fingerprint changes and only it is uploaded again.
- **Renamed** product, type or brand, or a product moved to another folder (also when the structure order changes): the folder is renamed or moved, keeping its id, so a link the owner shared keeps working.
- **Gone**: a deleted product, a product that lost all its pictures, or a removed picture is deleted from Drive (a removed folder takes its contents with it). Items left twice by an interrupted run are cleaned up.
- No local database is needed: Drive itself is the record, so a restored or reinstalled estoq finds its folders again instead of duplicating them.

## Permission and sharing

Backups only use the hidden app data folder (`drive.appdata`), which the owner cannot see. A visible folder needs one more permission, `drive.file`: estoq can then see and manage only the files and folders it created itself, never anything else on the Drive. It is asked only when the owner turns the catalog switch on (the browser opens, and Google shows the extra permission). If the owner signs in but does not tick it, the switch stays off and says why. `drive.file` is a non-sensitive Google scope, so it needs no extra verification of the app.

estoq never shares anything. The owner opens the folder in Google Drive and shares it (a link, or people) as they wish; clients only get what the owner shares. Anyone who has the link sees all sheets and pictures, so the owner decides who gets it.

## Where it lives

- `estoq.Core/Catalog`: `CatalogLayout` (what the catalog holds, with the levels and the in-stock filter), `CatalogPlanner` (the difference), `CatalogNaming`, `CatalogPrices`. Tests: `CatalogTests`.
- `estoq.Infrastructure/Catalog`: `CatalogSync` (runs the plan), `DbCatalogSource` (reads products), `SkiaCatalogRenderer` (JPG and PDF through SkiaSharp, no new package), `ICatalogDriveStorage` (implemented by `GoogleDriveStorage`). Tests: `CatalogSyncTests`.
- App: `CatalogSettingsViewModel`, `Views/Settings/CatalogCard` (inside the Store section).
- State in `backup-state.json` (machine-local, like the Drive sign-in): `CatalogEnabled`, `CatalogSchedule`, `CatalogInStockOnly`, `CatalogOrder`, `CatalogLevelsOff`, `LastCatalogUtc`, `CatalogProducts`, `CatalogError`.

## Not built

Drag to reorder the table (up and down buttons for now), more folder levels (category, colour), a table of contents file for the whole store, sharing from inside estoq, other storage than Google Drive.
