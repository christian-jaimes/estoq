<div align="center">

[![Contributors][contributors-shield]][contributors-url]
[![Forks][forks-shield]][forks-url]
[![Stargazers][stars-shield]][stars-url]
[![Issues][issues-shield]][issues-url]
[![MIT License][license-shield]][license-url]
[![LinkedIn][linkedin-shield]][linkedin-url]

</div>

# estoq

Precision in every move.

estoq is an offline point of sale and inventory app for clothing stores, built for Windows. It runs on your own computer with no internet connection and no estoq server, and it keeps your store data encrypted and backed up.

Selling, stock, variants, labels, staff, reports, backups and encryption are all in one app. It has **45 features in 9 areas**, listed below.

> **Status: v0.1.0 preview.** The MVP features are built. Checks on a real Windows machine and with a real Google account are still in progress. See the [changelog](CHANGELOG.md) for what is included and what is still open.

## Features

### Selling

- Scan or search products at the till (F1).
- Split payments across cash, card, transfer, Zelle, USDT, mobile payment, PayPal and other methods.
- Totals and change in several currencies, using the exchange rates you enter.
- Discounts that each role can use, within a cap, with a manager's or owner's code above the limit.
- Returns and exchanges from the original receipt (F4), and printed receipts.

### Products and variants

- Products with sizes and colours. Each combination is a variant with its own barcode, SKU and stock.
- One price per product, which you can override for any single variant.
- Add new sizes or colours to an existing product later, without entering it again.
- Pictures for each product, with a main picture. Variants can link to a picture.
- Catalog setup: product types, brands, categories, colours and sizes.

### Stock

- Stock status for every product: In stock, Low stock and No stock, with a threshold you set.
- Batch stock adjustments by scanning: recount, damaged, lost, or sold without stock (F3).
- Receive stock into existing products, with the units added recorded.
- A movements history that is never edited. Every change is a new line.
- Inventory table with KPIs, filters, sorting and CSV export.

### Sales and reports

- Sales list with filters, a receipt detail card and CSV export.
- Movements page with filters, search and CSV export.
- Dashboard with sales, refunds, gross profit and stock figures.
- Sales over time, top brands and sales per product type.
- Dashboard CSV report.

### Labels and printing

- Product labels with barcode, name, colour, size and price.
- Automatic printing when stock is received, which you can turn off.
- Choose the printer and sticker size: 50 × 25, 40 × 30, 60 × 40 or 40 × 20 mm.
- Choose which lines appear on the label.
- Works with any thermal printer that has a Windows driver.

### Staff and access

- Owner, Manager and Cashier roles, each with its own rights.
- Six-digit personal codes for sign-in.
- Manager or owner codes approve sensitive actions, one action at a time.
- Cashiers never see costs, margins, stock value or gross profit.
- Automatic log out after inactivity, with the timeout set by the owner.

### Encryption and security

- The whole database is encrypted with SQLite3 Multiple Ciphers.
- The database key is random and protected by Windows (DPAPI), so it never sits on disk in plain text.
- A recovery key is shown during setup. It is what opens your backups on a new computer.
- Database key rotation from Settings, with a confirmation first.
- An audit log of settings, staff, role and backup changes.

Product picture files on your computer are not encrypted yet. They are encrypted inside every backup.

### Backups and restore

- Automatic backups, daily, weekly or monthly, plus Back up now.
- Local copies, each one checked before it is kept. You choose how many to keep (3 to 30).
- Optional Google Drive backups, encrypted on your computer before upload. You choose how many to keep (up to 365).
- Backups include product pictures, encrypted with the backup key.
- Restore from a local or Drive copy with the owner's code. A safety copy of your current data is saved first.

### Google Drive catalog, languages and look

- A shareable Drive catalog: folders by brand or product type, a JPG for each picture and a PDF sheet for each product.
- Catalog prices in your base and accepted currencies. Never costs, margins or stock.
- Catalog updates on a schedule (daily, weekly or monthly), or on demand.
- English and Spanish, following the store language you chose in setup.
- Light and dark themes, with a frosted-glass look you can tune in Settings.

## Screenshots

### Setup

![Setup wizard, welcome step](docs/images/setup-wizard.png)
*Setup wizard: language, owner, store, preferences and recovery key.*

### Sign-in and dashboard

![Sign-in with a user code or email](docs/images/sign-in.png)
*Sign-in with a user code or email.*

![Dashboard overview](docs/images/dashboard.png)
*Dashboard: KPIs, sales over time, top brands and sales per product type.*

### Selling

![Point of sale](docs/images/point-of-sale.png)
*Point of sale (F1): cart, discount, payment methods and the currencies you accept.*

![Returns](docs/images/return.png)
*Returns (F4): refund selected items, with details and a summary.*

![Exchange](docs/images/exchanges.png)
*Exchange (F4): return items and take new ones, with the balance for the customer.*

### Stock and variants

![Inventory](docs/images/inventory.png)
*Inventory: stock KPIs, filters, status badges and the product table.*

![Add product](docs/images/add-product.png)
*Add product (F2): details, pictures, sizes and colours, and variants with prices and stock.*

![Stock adjustment](docs/images/stock-adjustment.png)
*Stock adjustment (F3): a batch of scanned items with the adjustment type and summary.*

![Catalog setup](docs/images/catalog.png)
*Catalog setup: product types, brands, categories, colours and sizes.*

### Settings

![Discounts](docs/images/discounts.png)
*Settings > Discounts: the discount percentages, and which role can give each one.*

![Exchange rates](docs/images/exchange-rate-configuration.png)
*Settings > Exchange rates: rates against the base currency.*

![Staff](docs/images/staff-management-config.png)
*Settings > Staff: accounts, roles and status.*

![Light theme](docs/images/light-theme.png)
*Light theme.*

### Labels and Google Drive

![Label settings](docs/images/label-configuration.png)
*Settings > Store, labels: printer, sticker size, what is printed, and a live preview.*

![Google Drive catalog settings](docs/images/google-drive-catalog-configuration.png)
*Settings > Store, Google Drive catalog: the folder structure and the update schedule.*

## Install (preview testers)

Download **estoq-setup-<version>.exe** from the [Releases page](https://github.com/christian-jaimes/estoq/releases) and double-click it. Windows 10 (version 1809 or later) or Windows 11, 64-bit, is required. Nothing else needs to be installed.

The installer is not code-signed yet, so Windows SmartScreen may say "Windows protected your PC": click **More info**, then **Run anyway**. It installs for the current user (no administrator prompt), adds a Start menu entry and an optional desktop shortcut, and can be removed from Settings > Apps. Uninstalling keeps your store data (`%ProgramData%\estoq`). Read the [changelog](CHANGELOG.md) before you test: it lists the known gaps and how to report bugs.

To build the installer yourself, see [Build the installer](docs/technical/development.md#build-the-installer).

## Build from source

### Requirements

- Windows 10 1809 or later (Windows 11 recommended).
- Visual Studio 2022 17.14 or later, with the **.NET desktop development** and **WinUI application development** workloads and the latest Windows 11 SDK.
- .NET SDK 10, pinned in `global.json`.
- Developer Mode on (Settings > System > For developers).

### Google settings (optional)

Google Drive backup and the catalog need an OAuth client. The client file is never committed.

1. Copy `google-oauth.template.json` to `google-oauth.json` in the repository root and fill in `clientId` and `clientSecret`. Or set the environment variables `ESTOQ_GOOGLE_CLIENT_ID` and `ESTOQ_GOOGLE_CLIENT_SECRET`.
2. Without them the app still runs. Only the Google Drive features stay off.

### Build and run

```powershell
dotnet build estoq.sln -p:Platform=x64
```

Or build, register and launch in one step:

```powershell
.\scripts\run-local.ps1
```

The script builds Release x64, copies the output into the packaged `AppX` layout and launches the app. The first time, run the package once from Visual Studio (F5 with the **estoq (Package)** profile) so the layout exists.

### Tests

```powershell
dotnet test estoq.Portable.slnf
```

This builds and tests the portable projects (today the business rules in `estoq.Core`) on any OS.

Setup, troubleshooting and CI: [docs/technical/development.md](docs/technical/development.md).

## Documentation

- [Roadmap and status](docs/roadmap.md)
- [Documentation index](docs/README.md)
- Features: [setup wizard](docs/features/setup-wizard.md), [sign-in](docs/features/sign-in.md), [point of sale](docs/features/point-of-sale.md), [add product](docs/features/add-product.md), [barcodes](docs/features/barcodes.md), [stock adjustments](docs/features/stock-adjustments.md), [returns and voids](docs/features/returns-and-voids.md), [inventory](docs/features/inventory.md), [sales](docs/features/sales.md), [movements](docs/features/movements.md), [dashboard](docs/features/dashboard.md), [settings](docs/features/settings.md), [backup](docs/features/backup.md), [catalog](docs/features/catalog.md), [label printing](docs/features/label-printing.md)
- Product: [overview](docs/product/product-overview.md), [roles and permissions](docs/product/roles-and-permissions.md), [glossary](docs/product/glossary.md)
- Technical: [architecture](docs/technical/architecture.md), [data model](docs/technical/data-model.md), [encryption](docs/technical/encryption.md), [decisions](docs/technical/decisions.md), [UI implementation](docs/technical/ui-implementation.md)
- [Open questions](docs/open-questions.md) and the [Windows release checklist](docs/release-checklist.md)

## Privacy

estoq keeps your store data on your computer and sends nothing to an estoq server. [PRIVACY.md](PRIVACY.md) explains exactly what the optional Google Drive features send, and what they never touch.

## Contributing

Contributions are welcome once the v0.1.0 preview is out.

- Open an issue first for larger changes, so we can agree on the approach.
- Name branches `type/short-description`, for example `fix/discount-cap-message`.
- Write commit messages and pull request titles in [Conventional Commits](https://www.conventionalcommits.org/) style, for example `fix(pos): keep the total after a discount`.
- Update the matching document in `docs/` in the same change as the code it describes.
- Never commit keys, OAuth secrets, databases or personal data. Check your diff before you push.

## License

MIT. See [LICENSE](LICENSE).

<!-- Badge links -->
[contributors-shield]: https://img.shields.io/github/contributors/christian-jaimes/estoq.svg?style=for-the-badge
[contributors-url]: https://github.com/christian-jaimes/estoq/graphs/contributors
[forks-shield]: https://img.shields.io/github/forks/christian-jaimes/estoq.svg?style=for-the-badge
[forks-url]: https://github.com/christian-jaimes/estoq/network/members
[stars-shield]: https://img.shields.io/github/stars/christian-jaimes/estoq.svg?style=for-the-badge
[stars-url]: https://github.com/christian-jaimes/estoq/stargazers
[issues-shield]: https://img.shields.io/github/issues/christian-jaimes/estoq.svg?style=for-the-badge
[issues-url]: https://github.com/christian-jaimes/estoq/issues
[license-shield]: https://img.shields.io/github/license/christian-jaimes/estoq.svg?style=for-the-badge
[license-url]: https://github.com/christian-jaimes/estoq/blob/main/LICENSE
[linkedin-shield]: https://img.shields.io/badge/-LinkedIn-black.svg?style=for-the-badge&logo=linkedin&colorB=555
[linkedin-url]: https://linkedin.com/in/christianjaimes
