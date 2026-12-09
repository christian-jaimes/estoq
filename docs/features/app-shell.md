# App shell

The frame around every page: sidebar, top bar, pop-ups, notifications panel and theme. Visible in mockups 1, 6, 7, 8. Implementation details: [[ui-implementation]].

## Window

Decided by the product owner on 2026-12-09 (CPT65). Code: `Program.cs`, `MainWindow`, `Services/TrayIcon`.

- **Always full screen.** The window opens maximized and stays that way: no maximize button, no restore (double-clicking the title strip does nothing) and it respects the taskbar: the window is sized to the screen's work area (`DisplayArea.WorkArea`) instead of using Windows' maximized state, which covers the taskbar once the maximize box is removed. The system minimize and maximize buttons are removed; a custom minimize button sits beside the system close button (`MinimizeButton` in `MainWindow.xaml`, passed through the drag strip with `InputNonClientPointerSource`). If anything restores the window it is maximized again.
- **One instance.** `Program.Main` registers the app instance key `estoq-main-instance` (Windows App SDK `AppInstance`). A second launch redirects its activation to the running copy and exits without showing anything; the running copy shows its window (from the tray or minimized) and brings it to the front.
- **Close to tray (default).** The window's close button hides the window and its taskbar button and puts the estoq icon (gold Q mark) in the system tray. Left click or "Open estoq" brings the window back; right click shows Open estoq and Exit (Exit really closes the app). The icon is only in the tray while the window is hidden.
- The owner turns this off in [[settings]] > Store > Window ("Close to the system tray"). Off: the close button exits the app. Saved with Save changes, audited as `CloseToTray`, store-wide.
- Closing always exits during the first-run [[setup-wizard]] (setup not complete) and when the setting cannot be read.
- While in the tray the app keeps running: the [[backup]] and catalog schedules continue, and automatic log out ([[sign-in]]) still counts idle time, so a window left in the tray is signed out after the timeout and shows sign-in when opened. F12 is unchanged. Windows sign-out or shutdown is not blocked by close to tray.

## Splash

At launch, before the wizard or the shell: always dark background, gold logo and wordmark (the gold lockup) centred, shown for 2 seconds (`Views/SplashPage`, `MainWindow.ShowSplash`). Then [[setup-wizard]] if no owner exists, otherwise the shell.

## Sidebar

Floating, collapsible (240 px, 64 px collapsed). Wordmark (Q mark when collapsed).

- Top: Dashboard, Inventory, Sales, Movements, Catalog setup ([[master-data]]; owners and managers only, hidden for cashiers). Active item has a gold fill.
- Bottom: divider, then Account settings (user avatar, name and role; opens [[settings]]). Expanded: gear icon on the right. Collapsed: only the avatar; the gear appears over it on hover.

Purchasing, Transactions and Analytics in the visual references are not part of the MVP.

## Top bar

- Global search with Ctrl+K and Ctrl+F: the one search that works on every page. It lists receipts and products in sections; choosing one (or Enter) opens that record: a receipt opens [[sales]] with the sale selected, a product opens [[inventory]] with the product selected. Page searches (Inventory, Sales, pop-ups) only filter their own list. See [[ui-implementation]] "Search fields".
- Four round gold-outline shortcut buttons with tooltips showing the key. At the first sign-in of a session each also shows its key (F1 to F4) as a hint for three seconds; the search box shows Ctrl+K.
- Date or date-range picker on pages that filter by date.
- Theme toggle and notifications bell.

## Shortcuts

| Key | Opens |
|---|---|
| F1 | [[point-of-sale]] |
| F2 | [[add-product]] |
| F3 | [[stock-adjustments]] |
| F4 | [[returns-and-voids]] |
| Ctrl+K, Ctrl+F | Focus search |
| F12 | Log out ([[sign-in]]) |
| Esc | Close the open pop-up |

Decided by the product owner on 2026-11-21. Only one pop-up is open at a time. The same F key again, the X and the Close button close it; another F key replaces it. All of these ask first (Discard / Keep editing) when the open pop-up holds unsaved work, and Discard then opens the pop-up of the key pressed.

Inside pop-ups, local keys (for example "Complete Sale F2" in the POS mockup) conflict with the global keys. Working default: Complete sale uses Ctrl+Enter ([[open-questions]] Q16). Print receipt is F8 on the Sales page.

## Notifications panel

Pop-up anchored below the bell, right-aligned, 380 px wide, list scrolls past 400 px (design system `NotificationPanel`). Closes on Esc, outside click.

Notification types:
- Low stock (variant at or below its threshold).
- Sold without stock (opens [[stock-adjustments]] on that item).
- Backup stale or failed ([[backup]]).

Each item: icon, text with the figure, detail, relative time, read state (gold dot and full-strength text while unread; dimmed once read).

- Bell shows a gold dot while anything is unread.
- Clicking an item marks it read. Navigating to the source comes with the target screens.
- "Mark all as read" marks every item read.
- Read items show a clear button; "Clear read" removes all read items. Unread items cannot be cleared.
- Empty state: "No notifications".

Toast log (CPT33): every toast is also written as an `Activity` notification, so the bell keeps what happened after the toast is gone (sale completed, product added or updated, adjustment applied, return saved, Settings, staff, discounts, rates, exports, errors). A toast about a record carries a target; clicking its notification marks it read, closes the panel and opens the record: a sale opens Sales with that receipt's detail card, a product add opens Inventory with the product's detail card, and an adjustment or a return opens [[movements]] with its first stock movement selected (target kind `Movement`; a return that wrote no movement falls back to its sale). Returns without a receipt and without movements have no target.

Front end first: `Services/INotificationService` is the source; `DbNotificationService` reads and writes the `notifications` table in the encrypted SQLite database ([[data-layer]]). View models: `NotificationsViewModel`, `NotificationItemViewModel`. Not built yet: All/Unread filter chips, "View all" and "Settings" footer, grouping by Today and Earlier.

## Theme

Light, dark, or system, per user. Toggle in the top bar (moon in light, sun in dark) and in [[settings]] Account. Tokens for both themes come from `Design system/tokens.json`.
