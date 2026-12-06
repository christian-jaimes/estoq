# Encryption at rest

Decision 12 in [[decisions]]. Implemented in the back-end phase ([[roadmap]]), before any real data is written: encrypting an existing database later needs a migration.

## What is encrypted

- The SQLite database.
- Local backups and Google Drive backups ([[backup]]).
- The product images folder (not yet: images are plain WebP files for now, see Q22 in [[open-questions]]).

## Library

**SQLite3 Multiple Ciphers**, loaded through the NuGet package `SQLitePCLRaw.bundle_e_sqlite3mc`.

| Part | Licence |
|---|---|
| SQLite | Public domain |
| SQLite3 Multiple Ciphers | MIT |
| SQLitePCLRaw | Apache 2.0 |

All are compatible with estoq being open source; no fees or licence keys. SQLCipher was dropped because its maintained .NET packages are commercial.

Why this package: same maintainer and version line as the SQLitePCLRaw packages EF Core already uses, so the fewest version conflicts. Fallback with the same API: `SQLite3MC.PCLRaw.bundle` (by the cipher's author, newer cipher releases sooner).

Default cipher: the library default (ChaCha20-Poly1305). SQLCipher-format files can also be read and written if ever needed.

## Setup

1. Infrastructure references `Microsoft.EntityFrameworkCore.Sqlite.Core` (not `Microsoft.EntityFrameworkCore.Sqlite`, which brings unencrypted SQLite) and `SQLitePCLRaw.bundle_e_sqlite3mc`. Versions pinned in `Directory.Packages.props`.
2. Call `SQLitePCL.Batteries_V2.Init()` once at startup, before the first connection.
3. Open connections with `Data Source=<path>;Password=<key>` (built with `SqliteConnectionStringBuilder`, never string concatenation). The existing connection pragmas (foreign keys, WAL, busy timeout) still apply.
4. Migrations, queries and the online backup API work unchanged on the encrypted file.

## Keys

- A random 256-bit database key is generated during the [[setup-wizard]].
- Stored on disk only protected by Windows DPAPI at machine scope (`DataProtectionScope.LocalMachine`), so every Windows account on the PC opens the same database ([[decisions]] 4). The key file lives in `%ProgramData%\estoq` with restricted file permissions.
- The key file `database.key` is writable only by SYSTEM, Administrators and the account that created it; every other account can read it (decision 4). Inherited permissions are removed, and an existing file is tightened on the next start.
- The recovery key (shown once at setup) can also unlock the database; it is the master backup of the key.
- Backups (local and Google Drive) use a separate backup key derived from the recovery key (PBKDF2-SHA256, 600,000 rounds, random salt). Only the derived key is kept on the computer (DPAPI, `backup.key`), with the salt beside it (`backup.salt`); the recovery key is never stored. A backup therefore opens on a new computer when the owner types the recovery key, and rotating the database key does not affect backups ([[backup]]).
- Losing both the recovery key and the Windows installation makes data unrecoverable. The wizard says so plainly.

## Key rotation

Owner only: Settings > Security > Rotate database key, with a confirmation first (`IKeyRotationService`, `EstoqDatabase.RotateKey`). Steps:

1. Release pooled connections and stage the new random key in `database.key.next` (DPAPI protected).
2. On one unpooled connection: `wal_checkpoint(TRUNCATE)`, `journal_mode=DELETE` (refused when another connection is open), `PRAGMA rekey`.
3. Open the file with the new key. Only then `database.key.next` replaces `database.key`; the running app switches to the new key and WAL returns on the next connection.

A failure before the rekey keeps the old key (the staged file is dropped). If estoq stops between the rekey and the key file swap, `DatabaseKeyStore.Recover` runs at the next start: the staged key is promoted only when the database opens with it and not with the current one. A restore staged before the rotation is dropped. Backups are not affected (they use the backup key). Other Windows accounts with estoq open block the rotation (`KeyRotationException`). The recovery key is separate and unchanged.

## Open source rules

- Security comes from the key, not from hiding the method; the code is public by design.
- Never commit a real key, a sample key, a test database or a recovery key. Tests generate throwaway keys at run time.
- Never log keys, passwords or connection strings with a password.

## Spike results (R3)

Project: `spike/estoq.EncryptionSpike` (console app, not in `estoq.sln`, not wired into the app). Run: `dotnet run -c Release --project spike/estoq.EncryptionSpike -- 1000000`. It creates its databases in `%TEMP%` and deletes them at the end.

Test PC: Core i7-1255U, 16 GB RAM, SSD. Windows 11, .NET 10. 10,000 variants, 1,000,000 `stock_movements` rows, indexes on `(variant_id, movement_date)` and `movement_date`.

### Checks

- [x] Packages resolve with EF Core 10 without conflicts: `Microsoft.EntityFrameworkCore.Sqlite.Core` 10.0.15 + `SQLitePCLRaw.bundle_e_sqlite3mc` 2.1.11. `SQLitePCLRaw.core` resolves to 2.1.13 (EF's floor) while the mc provider and native lib stay on 2.1.11; works at run time.
- [x] Migrations create an encrypted database (`Database.Migrate()`); EF Core insert and query work.
- [x] Without the key, with a wrong key, and plain file opened with a key: all fail with `SqliteException`, code 26 `file is not a database`. Clean and catchable; no crash.
- [x] Encrypted file has no `SQLite format 3` header. Active cipher: `chacha20`.
- [x] Key from DPAPI `LocalMachine` round trips (blob 262 bytes).
- [x] Online backup (`SqliteConnection.BackupDatabase`) into an encrypted destination opens with the key, not without (1.01M rows, 3 s).
- [x] `PRAGMA rekey` works; the old key then fails.

### Findings

- `PRAGMA rekey` fails in WAL mode (`Rekeying is not supported in WAL journal mode`) and with any other open connection (`database is locked`). Rotating the key must switch to `journal_mode=DELETE`, rekey, then back to WAL, with the app holding the only connection.
- Wrong key and missing key are indistinguishable (same error 26). The app cannot tell "wrong key" from "corrupt file"; show one message and offer recovery-key entry.
- Use `Pooling=False` (or clear pools) when testing keys; a pooled connection keeps the first key's state.
- The encrypted file is the same size as the plain one (+0.6%).

### Performance (1,000,000 rows)

| Metric | Plain | Encrypted | Ratio |
|---|---|---|---|
| Bulk insert, 1 transaction, 2 indexes | 76.6 s | 194.1 s | 2.5x |
| Open + first query | 8 ms | 44 ms | 5.8x |
| 1,000 lookups by variant + date range | 154 ms | 236 ms | 1.5x |
| Stock on hand, 1,000 variants (sum by variant) | 858 ms | 2,177 ms | 2.5x |
| 1 month of rows listed | 0.31 s | 0.55 s | 1.8x |
| Sum by variant, full table | 5.6 s | 26.8 s | 4.8x |
| Sum by month and type, full table | 1.4 s | 2.1 s | 1.6x |
| 500 single-row inserts (autocommit, WAL) | 64 ms | 187 ms | 2.9x |
| EF Core `SaveChanges`, 10,000 rows | 1.6 s | 1.2 s | 0.7x (noise) |

Single run per cell on one machine (best of 3 for queries); read the ratios, not the absolute numbers. Plain here is the same library without a key. Full-table aggregates over a million rows are the worst case (about 5x, cold pages decrypted); interactive queries stay at 1.5x to 2.5x and well under a frame budget per lookup (0.24 ms by variant and date range, 2.2 ms for a stock sum).

### Recommendation

Adopt as specified. The cost is acceptable: real queries are index-driven and touch hundreds of rows, so they add well under a millisecond; one sale (a handful of single-row writes) costs about 0.4 ms extra. The multi-second cases are one-off full-table scans (reports over all history); run those off the UI thread behind a loading state, and for dashboards read pre-aggregated or date-bounded data rather than all history.

Notes for the real data layer:

- Keep `bundle_e_sqlite3mc` pinned to 2.1.11 until a newer stable exists; `SQLite3MC.PCLRaw.bundle` 2.7.1 is the fallback.
- Call `Batteries_V2.Init()` once before the first connection; set WAL, `synchronous=NORMAL`, `foreign_keys=ON` on open.
- Wrap bulk writes (imports, restores) in one transaction.
- One connection-string helper builds `Password` from the DPAPI key; never log it.
- Add a rekey routine (see findings) when the recovery-key flow is built.
