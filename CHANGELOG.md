# Changelog

All notable changes to estoq are listed here. The format follows [Keep a Changelog](https://keepachangelog.com/en/1.1.0/), and versions follow [Semantic Versioning](https://semver.org/).

## [0.1.0] - Preview (not yet released)

First preview for testers, on Windows (x64). The app package version is 0.1.0.0.

### What is in this preview

- **Setup wizard:** welcome, owner, store (including the store language), preferences and recovery key. The owner is signed in at the end.
- **Sign-in:** six-digit personal code or email, log out (F12), and auto log out after inactivity (3 minutes by default, set in Settings).
- **Point of sale (F1):** product search and barcode scan, discounts within the limits for each role, split payments, change, tax (included or added), receipts.
- **Currencies:** base currency and accepted currencies, with exchange rates you enter in Settings.
- **Add product (F2):** products with variants, barcodes, pictures and automatic names.
- **Stock adjustments (F3):** batch adjustments by scanning, one adjustment type per batch.
- **Returns and exchanges (F4):** refunds and exchanges from the original receipt.
- **Inventory:** searchable, sortable table with stock status (In stock, Low stock, No stock), detail card and CSV export.
- **Sales:** receipt list with filters, detail card and CSV export.
- **Movements:** full stock history with filters, search and CSV export.
- **Dashboard:** overview KPIs, sales over time, top brands, sales per product type and CSV report.
- **Catalog setup:** product types, brands, categories, colours and sizes, with active and inactive status.
- **Settings:**
  - Account, Preferences (language, theme, frosted glass and transparency).
  - Store: store details, base and accepted currencies, tax, low-stock threshold, labels (printer, sticker size and content), Google Drive catalog.
  - Staff: Owner, Manager and Cashier accounts.
  - Discounts: percentages, active or inactive, and which role can use each one.
  - Exchange rates against the base currency.
  - Security: database key.
  - Data: Google Drive backup schedule, local and online backups, and restore.
- **Roles:** Owner, Manager and Cashier, with manager and owner codes for approvals. Cashiers never see costs, margins, stock value or gross profit.
- **Encrypted local database:** SQLite3 Multiple Ciphers, with the key protected by Windows.
- **Google Drive backup (optional):** encrypted backups to your own Drive, on a schedule, and restore from a local or Drive copy.
- **Google Drive catalog (optional):** a shareable folder of products with JPG pictures and a PDF sheet per product. It holds public information only.
- **Labels:** product label printing through the Windows print driver.
- **Languages:** English and Spanish.
- **Themes:** light and dark.

### Known gaps

These are not in this preview, or still need checking:

- **Not yet verified on a clean Windows install.** The release checklist (fresh install, wizard, backup and restore, catalog, approvals, both languages, printing) is still being run.
- **Google Drive** needs checking with a Google account outside the project. Google may show a "requires verification" warning on the consent screen until the app's branding review is done.
- **Spanish** is not finished on every screen yet. Some text may still be in English.
- **Code signing:** the package is not signed yet, so Windows SmartScreen may warn on install, and the package cannot be installed until it is signed.
- **Label printing** needs a check on a real label printer.
- **Not in this preview:** inventory CSV import, bulk select in Inventory, voids (still being finished, see [returns and voids](docs/features/returns-and-voids.md)), email receipts, customer records, purchasing and supplier orders, dashboard tabs beyond the overview, OneDrive and Dropbox backup, sign-in with a PIN, and business types other than clothing.

### How to report a bug

1. Open an issue on the repository's **Issues** page.
2. Say what you did, what you expected and what happened. Add a screenshot if you can.
3. Note the screen, the language (English or Spanish) and whether Google Drive was involved.
4. Do **not** send your database, backup files, recovery key, sign-in codes, Google account details or customer data. Blur them out of any screenshot.

[0.1.0]: https://github.com/christian-jaimes/estoq/releases/tag/v0.1.0
