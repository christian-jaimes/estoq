# Windows verification checklist (before the first release)

Things only a real Windows machine and a real Google account can prove. Tick each when checked; note anything odd under it. Rules and background: [[backup]], [[catalog]], [[encryption]], [[open-questions]] (R4, R8).

Set up first: `google-oauth.json` next to the app (git-ignored) or `ESTOQ_GOOGLE_CLIENT_ID` and `ESTOQ_GOOGLE_CLIENT_SECRET`. Use a Google account that is not the Cloud project owner, to test the consent screen as an outside user.

## Fresh install

- [ ] Run `scripts/run-local.ps1`. Icons, fonts and logos all show.
- [ ] Setup wizard to the end, English. Recovery key step shows a key; keep it.
- [ ] Owner is signed in automatically. Log out with F12 and sign in again with the 6-digit code.
- [ ] Repeat the wizard on a clean profile in Spanish. No clipped or shifted text on any wizard step.

## Google Drive backup (Settings > Data, owner)

- [ ] Connect a Google account. The consent screen lists only Drive app data and email. (Yellow "requires verification" banner is expected until the branding review, R4.)
- [ ] "Back up now" shows progress and finishes. A local copy appears in the Backups folder.
- [ ] Turn the network off, back up again. The local copy is kept and the retry message shows.
- [ ] Change the schedule (Daily, Weekly, Monthly). The change survives a restart.
- [ ] Restore from the local copy: asks for the owner's code, then restarts into the restored data.
- [ ] Restore from Drive on the same machine. Wrong code is refused.
- [ ] Disconnect and reconnect the account.

## Google Drive catalog (Settings > Store)

- [ ] Authenticate (asks for the extra file permission only now).
- [ ] "Update now": folders Store > type > product, JPG pictures and one PDF per product; only products with pictures.
- [ ] PDF shows prices in base and accepted currencies and no cost, margin or stock.
- [ ] "In stock only" on and off changes what is listed.
- [ ] Change a price and update again: same folders, files updated, nothing duplicated.
- [ ] Reorder the folder structure, update, and check the layout follows.
- [ ] Share the folder from Drive and open the link in a private window.

## Day-to-day, both languages

- [ ] A sale with a discount above the cap: manager code approves once, a wrong code is refused.
- [ ] A cashier sees no costs, margin, stock value or gross profit anywhere.
- [ ] Return and exchange without approval as a cashier.
- [ ] Switch language to Spanish: walk every sidebar page and every F1 to F4 pop-up and Settings section. No text clipped, no layout shift, no English left.
- [ ] Light and dark theme on the same screens.
- [ ] Print a receipt and a label on a real printer.

## Window (CPT65)

- [ ] The window opens full screen; the maximize button is disabled and the window cannot be resized or restored. Minimize works and restores to full screen.
- [ ] Launch estoq a second time (Start menu, shortcut): no second window; the running one comes to the front, also when minimized and when in the tray.
- [ ] Close with the X: the window and taskbar button disappear and the tray icon shows. Left click opens it; right click shows Open and Exit; Exit closes the app.
- [ ] Settings > Store > Window as owner: turn "Close to the system tray" off, Save, close with the X: the app exits. Manager and cashier do not see the switch.
- [ ] In the tray past the automatic log out time: opening shows sign-in. A scheduled backup still runs while in the tray.
- [ ] Windows sign-out or restart is not blocked while the app is in the tray. Spanish: tray menu and the Window card read correctly.

## Installer (CPT67)

- [ ] Dry run: push a throwaway tag (`v0.0.1-test`), check the `release` workflow attaches `estoq-setup-0.0.1.exe` to a pre-release.
- [ ] On a clean Windows 10/11 PC without Visual Studio or .NET: double-click the installer, accept the SmartScreen prompt (More info > Run anyway), finish setup, the app opens to the setup wizard with fonts, icons and logos.
- [ ] Start menu entry and desktop shortcut work; the app runs once (second launch focuses it); close-to-tray works.
- [ ] Language choice (EN/ES) is kept after restart (unpackaged language file).
- [ ] Google sign-in (loopback) and backup/restore, including the restart after a restore, work unpackaged.
- [ ] Label printing and file save/open dialogs (CSV, reports, pictures) work.
- [ ] Installing a newer version over the old one keeps the data; uninstall removes the program but keeps `%ProgramData%\estoq`.
- [ ] Code signing (later): Azure Trusted Signing or a certificate, to remove the SmartScreen prompt.
- [ ] Version number and release notes.
