# Backup and restore

Extra feature (CPT50), after the back end. Owner only, in [[settings]] > Data. Losing shop data is the worst failure, so backups run on their own once a recovery key exists. Build status: written, tested against real encrypted SQLite on Linux; the screen and the Google sign-in are still to be checked on Windows.

## Setup

1. **Recovery key.** The setup wizard's recovery key step creates the real key (existing installs create it in Settings > Data, shown once, with Copy and Print). It is never stored. A backup key is derived from it (PBKDF2-SHA256, 600,000 rounds, random salt) and kept on this computer under DPAPI (`backup.key`, `backup.salt`). Backups start now, to the local folder.
2. **Google Drive (optional).** Settings > Data > Connect Google Drive opens the browser; the owner signs in and approves. Only the hidden app data folder (`drive.appdata`) plus the email address (`openid email`, shown as "Connected as ...") are requested. The optional product catalog ([[catalog]], switched in Settings > Store, independent of backups) adds `drive.file` (only files estoq itself creates), asked when its switch is turned on. Disconnect forgets the sign-in on this computer.
3. **Schedule.** Daily (default), weekly or monthly, plus **Back up now**.

## How it works

- Scheduled runs: a first look 30 seconds after start-up, then every 10 minutes while estoq is open. A run happens when the last successful local backup is older than the schedule (`BackupRules.IsDue`). A closed POS cannot run it; the next start catches up.
- Uses SQLite's online backup API (WAL safe), never a copy of the live file. The copy is made with the database key, verified (`quick_check`, migration check), then rekeyed to the backup key. Rekeying the database key does not invalidate backups.
- A verified local copy is always kept in `%ProgramData%\estoq\Backups` (newest 7), with a small `.json` sidecar holding the salt.
- With Drive connected, the copy is uploaded to the app data folder (newest 30 kept). A failed upload (offline, signed out) leaves the local copy; it is retried on the next tick. Failures never block the app.
- Notifications ([[app-shell]]): "backup failed" and "backup is X days old" (more than twice the schedule interval since the last backup, once a day at most). Staleness counts Drive uploads when connected, otherwise local copies.
- Machine-local state lives in `backup-state.json` (schedule, last success times, uploaded list, last problem). Schedule, connect, disconnect, key creation and restores are audited ([[decisions]] 30).

## Product pictures

A backup with pictures is one `.estoqbak` file, so local copies, Drive uploads, pruning and the list need no change (CPT55). Two formats:
- **Format 1, database only.** The encrypted database as before. Written when `ProductImages` holds no pictures, and the only format of every older backup, which still restore.
- **Format 2, bundle.** A 28-byte header (magic `ESTOQBAK`, format number, two lengths), then the encrypted database exactly as in format 1, then a zip of `ProductImages` (`<product_id>/<file>.webp`, stored without recompression) encrypted with AES-256-GCM in 1 MiB chunks. The key is derived from the backup key (SHA-256 of a fixed label and the key), so the recovery key opens the pictures too. Each chunk is authenticated and the last one is marked, so a wrong key, a changed byte or a cut file fails. The pictures are encrypted even though the live folder is not (Q22 in [[open-questions]]), because a backup leaves the computer.
- A file with a format number higher than this estoq knows is rejected as "from a newer estoq", as before. An older estoq that opens a bundle sees an unreadable file.
- Verification checks the database part as a file of its own, then decrypts the whole pictures part. The safety copy before a restore holds the database only; the pictures in use are kept as a folder (below).

## On/off

The switch at the top right of Settings > Data turns automatic backups on or off (audited as `backup_enabled_changed`). Off: no scheduled backups, no upload retries and no "backup is old" notices, and the selectors (retention, schedule) are disabled. Back up now stays available for manual backups, which still upload to Google Drive when connected. Existing backups stay, and can still be restored or deleted. Default on.

## Configuration

Settings > Data, a row of three selectors under the heat map (Back up, Back up locally, Back up online; each with an info icon whose tooltip explains it): how many backups to keep on this computer (3, 5, 7, 14 or 30; default 7) and on Google Drive (7, 14, 30, 60, 90, 180 or 365; default 30, shown once Drive is connected). Applies at once and is audited (`backup_retention_changed`); backups beyond the new number are deleted after the next backup, never at the moment of the change, so lowering it by mistake loses nothing until the next run. Stored in `backup-state.json` (`LocalKeep`, `CloudKeep`).

**Backing up pop-up.** Back up now opens a small frosted pop-up over Settings (`BackupProgressDialog`, no toast): what is being saved and where, the current step (copying, checking, saving, uploading), a real bar with a percentage and Cancel (Esc too). Cancel before the copy is saved discards it; during the upload it keeps the verified local copy, which uploads later. The result still shows as a toast when it ends.

**Not active.** Back up locally and Back up online each have a first choice, Not active, which makes no backups for that destination: local only, online only or both. Online only: the copy is made, uploaded, then removed from this computer once it is on Drive (a failed or offline upload keeps it and retries). Not active online is also what the list shows (disabled) while Google Drive is not connected; the earlier choice returns when it connects. If both are Not active nothing runs, scheduled or manual (Back up now says so), and no failed or stale notices are raised.

## Backup history

A heat map in Settings > Data (like the GitHub contribution graph) shows the days a backup was made: the whole last year (365 days), at the top of the section. The squares are sized so every week fits the pop-up width, so it never scrolls. A square is empty (no backup), gold-outlined with a light fill (backed up on this computer only: offline, or not uploaded yet) or solid gold (at least one copy reached Google Drive); a legend sits under the map and hovering shows the date and count. A backup made offline turns solid once its upload is retried successfully. Drive uploads are recorded in `CloudHistory` of `backup-state.json`. It reads a history of backup times kept in `backup-state.json` for about a year, because the backups themselves are pruned to 7 on this computer and 30 on Drive. Weeks start on the first day of the week chosen in Preferences.

## Duration

The list of backups has a Duration column: how long the whole run took (copy, check and upload), measured by the app and kept in `backup-state.json` (`Durations`, by file name, for about a year). A retried upload adds its time to the backup it belongs to. Backups made before this column existed show a dash.

## Delete

The trash button beside a backup removes it everywhere it is kept (the file on this computer and its copy on Google Drive) after a confirmation pop-up. Owner only, audited as `backup_deleted`. If Google Drive cannot be reached nothing is removed, so a copy is never lost without the owner knowing.

## Restore

Settings > Data > Restore beside a dated backup (local, Drive or both):

1. Restore opens a confirmation pop-up over Settings (`BackupRestoreDialog`, same pattern as the delete dialog: scrim, glass card 460 px wide, Esc or a click outside cancels, errors show inside it). A wrong code is answered on this form. On "Restore now" the card shrinks (100 ms) into a 380 px progress pop-up: which backup, the current step (downloading, checking, securing, safety copy, restarting), a real progress bar with a percentage and Cancel. All work runs off the UI thread, so the window never freezes. Cancel stops at the next step, deletes the staged file and the safety copy, and shows a toast; the live data is never touched. Cancel is disabled once the restart begins. The owner types their 6-digit code there (and, only for a backup made on another computer, the recovery key). Five wrong codes lock code entry for a minute.
2. The file is downloaded when needed, opened with the key, checked for damage and for being made by a newer estoq.
3. A safety copy of the current data is saved in the Backups folder (`estoq-safety-*.estoqbak`, kept).
4. The verified file is rekeyed to this computer's database key and staged next to the database; estoq restarts and swaps it in before the database opens. The replaced database is kept as `estoq.db.before-restore`.
5. Pictures: staged first as `ProductImages.restore` (unpacked into a `.tmp` folder, then renamed, so a failure never leaves a partial folder), then the database. If the database cannot be staged the staged pictures are removed. At the next start, once the database swap succeeded, the folder in use becomes `ProductImages.before-restore` (replacing an older one) and the staged one takes its place. A swap cut short puts the folder back and retries at the next start. A database-only backup carries no pictures, so nothing is staged and the pictures in use stay (a backup made while the folder was empty must never wipe pictures the restored rows point to). A missing picture file never blocks anything: the screen shows the first-letter tile.
5. After restoring a backup from another computer, this computer adopts that recovery key, so one recovery key opens every backup.

New computer: install estoq, run the wizard, then Settings > Data, connect Drive, restore with the old recovery key. The wizard has no restore shortcut yet.

A wrong key and a damaged file look the same to SQLite, so the screen offers the recovery key as the likely fix. Rotating the database key discards a staged restore.

## Google client id

Never in git. Read from `ESTOQ_GOOGLE_CLIENT_ID` and `ESTOQ_GOOGLE_CLIENT_SECRET`, or from `google-oauth.json` beside the app or in `%ProgramData%\estoq` (git-ignored; template `google-oauth.template.json`). The desktop client secret is not confidential per Google, and PKCE protects the sign-in, but it stays out of source. Release builds get the file from a CI secret. Without a client id the Connect button is disabled and the screen says so; local backups still work. See `PRIVACY.md` in the repository root for what the app tells Google.

OneDrive and Dropbox are post-MVP. Research: [[open-questions]] R4 (Google consent screen must be "In production" with a privacy policy; a branding review may be requested), R5 (new computer restore, offline: works from a local copy with the recovery key).
