# Roles and permissions

Three roles: Owner, Manager, Cashier. Account status: Active or Inactive. There is exactly one owner, who is the administrator and must have an email. Permissions are enforced in application services, never only by hiding controls.

Implemented in `estoq.Core` as `RolePermissions` with unit tests that mirror this table; change both together.

Legend: Yes, No, Own (own records only), Approve (a manager or owner signs in on the same screen; the approver is recorded).

| Capability | Cashier | Manager | Owner |
|---|---|---|---|
| Make a sale (F1) | Yes | Yes | Yes |
| Discount up to the role's limit (set in Settings > Discounts; default 10 % cashier, 100 % manager and owner) | Yes | Yes | Yes |
| Discount above the cap (default setup: a manager's and owner's limit is 100 %, so only cashiers need approval) | Approve | Yes | Yes |
| Sell an out-of-stock item (warning and notification) | Yes | Yes | Yes |
| Add product, receive stock (F2) | Yes | Yes | Yes |
| Browse inventory, open product read-only | Yes | Yes | Yes |
| See cost prices, margins and stock value | No | Yes | Yes |
| Edit product details and prices | No | Yes | Yes |
| Add variants, reprint labels | Yes | Yes | Yes |
| Archive or restore products | No | Yes | Yes |
| Stock adjustments (F3) | No | Yes | Yes |
| Return or exchange (F4) | Yes | Yes | Yes |
| Void a sale (same day) | Approve | Yes | Yes |
| View sales history | Own | Whole shop | Whole shop |
| Export CSV | No | Yes | Yes |
| Update exchange rates | Yes | Yes | Yes |
| Master data page: edit, deactivate, delete, reorder ([[master-data]]) | No | Yes | Yes |
| Settings: Account | Yes | Yes | Yes |
| Settings: Store, Staff | No | Yes | Yes |
| Settings: Defaults and rules | No | View | Yes |
| Settings: Data (backup, restore) | No | No | Yes |
| Change the owner's account or role | No | No | Yes |
| Dashboard figures ([[dashboard]]) | Own sales, low stock | Whole shop | Whole shop |

Rules:
- The discount list (which percentages each role can give) is kept by managers and owners in [[settings]] Discounts; the matrix rows above describe the default setup.
- Voids, refunds, adjustments, approvals and exports write an audit log entry.
- Every settings change (discount cap, tax rate, timeout, store details and so on) and every staff change (added, deactivated, activated, role changed, code regenerated) writes an audit log entry with the old value, the new value, who and when. Settings are never changed silently.
- A manager cannot deactivate the owner or change the owner's role.
- Only the owner can give or change a role. A manager can add cashiers and edit their name and email, but cannot make anyone a manager (`StaffError.RoleChangeOwnerOnly`).
- An inactive account cannot sign in.

## Enforcement (CPT44)

`estoq.Application` (namespace `Estoq.UseCases`) holds the checks; the `Db*` services call it before touching data, so a hidden or bypassed control still cannot act. A refusal throws `PermissionDeniedException` (or returns a typed error such as `VoidError`); screens show a plain message.

- **`ActionGuard.Authorize(actor, permission, approvalCode)`** applies the matrix: Yes allows; Approve needs the code of an active manager or owner (`IApprovalVerifier`, six digits, trimmed); No, Own and View never allow an action. Nobody signed in is refused everything.
- **Approval** covers one action only and nothing stays signed in. The approver is stored on the sale (`sales.approver_user_id`) and in `audit_logs.approver_user_id`. A cashier's code never approves. A manager or owner acting alone is their own approver.
- **Voids**: `ISaleVoidService` / `SaleVoider`. Cashiers need an approval code; same calendar day only; reason required; completed sales only. Screen: "Void sale" in the [[sales]] detail card and row menu ([[returns-and-voids]]).
- **Lockout** (`ActionGuard`): 5 wrong approval codes in a row by the same signed-in person lock code entry for them for 5 minutes, even for a right code. A right code resets the count. State is in memory, per person, and clears when estoq restarts.
- **Discounts**: list-only. A percentage that is not on for the role is refused; there is no approval path ([[settings]]).
- **Returns and exchanges**: all roles, no approval; audited. **Stock adjustments**: `AdjustStock` (manager, owner). **Add product** and **edit product** go through `AddProductOrReceiveStock` and `EditProductDetailsAndPrices`. **CSV export** (`ExportCsv`) is checked where the file is written.
- **Reads**: `ActionGuard.ReadScope` and `CanSeeCosts`. Cashiers see only their own sales and dashboard figures, and receive cost prices, margins and gross-profit inputs as 0 from inventory, sales, movements and dashboard.

### Audit events

Append-only rows in `audit_logs` (event type, entity, key, field, old value, new value, user, approver, time). Written inside the transaction of the action where there is one. History is kept, not shown.

| Event type | Written by | Rows |
|---|---|---|
| `setting_changed` | Settings and staff changes (`DbAuditLog`) | one per changed field |
| `exchange_rate_set` | exchange rate update (also in `exchange_rates`) | one per rate |
| `product_added` | add product | one |
| `product_updated` | product edit | one per changed field: name, model, description, brand, type, category, prices, supplier barcode, variant removed |
| `sale_voided` | `SaleWriter.Void` | one, with approver |
| `sale_returned`, `sale_exchanged` | `SaleWriter.Return` | sale and refund amount |
| `stock_adjusted` | `AdjustmentWriter.Record` | one per adjustment: type, variants, net quantity, reason |
| `master_data_added`, `master_data_updated`, `master_data_deleted`, `master_data_reordered` | `MasterDataStore` ([[master-data]]) | one per field changed (updated) or one per record (added, deleted); reordered logs the size and direction |
| `data_exported` | CSV export, dashboard report export | file name and row count |
| `approval_denied` | `ActionGuard` | a wrong approval code: person, permission, reason `invalid_code`. The code is never stored |
| `approval_locked` | `ActionGuard` | the fifth wrong code: person, permission, lock end time (UTC) |
| `permission_denied` | `ActionGuard` | a role refused an action it has no access to: person, permission, reason `role_not_allowed` |
| `database_key_rotated` | Settings > Security | who rotated the key (the key is never logged) |

Denied attempts are written best effort: a failing audit write never changes the refusal. A missing code (the screen asking for one) is not logged. The dashboard report export is guarded and audited like the CSV export (`ExportCsv`).
