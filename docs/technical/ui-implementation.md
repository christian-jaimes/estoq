# UI implementation

The visual spec is `Design system/` (brand book, `tokens.json`, `tokens.css`, component specs). This page maps it to the WinUI code. Product behaviour of the shell: [[app-shell]].

## Rules for every screen

- Page spacing belongs to the shell, not the pages: `ShellPage` `ContentFrame` pads 24 px top and bottom, and its column ends 24 px from the right edge, so every page ends level with the sidebar. Pages never add their own outer bottom or right margin.
- Components read tokens only; no hard-coded colours. The scrim and white-on-danger are the only fixed colours.
- Gold for one or two moments per screen; one gold primary button per view.
- Status is never colour alone: badges carry text.
- Sentence case for titles, buttons and labels. `estoq` always lowercase.
- No literal strings in XAML or view models once localisation is wired (English and Spanish).

## Implementation map

| Design system | Code (`src/estoq.App`) |
|---|---|
| Colour tokens, light and dark | `Themes/Tokens.xaml`, brushes `Eq<Token>Brush`; gold replaces `SystemAccentColor` |
| Radius, spacing, sizes | `EqRadius*`, `EqControlHeight`, `EqFont*` in `Tokens.xaml` |
| Typography | `EqBrandFont` (Poppins SemiBold), `EqUiFont` / `EqUiFontSemiBold` (Manrope); styles `EqPageTitleStyle`, `EqCardTitleStyle`, `EqLabelStyle`, `EqSecondaryStyle`, `EqCaptionStyle`, `EqKpiStyle` |
| Components | `Controls/EqField` (labelled input with required or optional mark, suffix, error text, gold focus and red error border), `Controls/SearchLookup` (the search field with its results dropdown), `EqCardStyle`, `EqBadgeStyle`, `EqInputContainerStyle`, `EqPrimaryButtonStyle`, `EqSecondaryButtonStyle`, `EqRoundIconButtonStyle`, `EqPlainIconButtonStyle`, `EqLinkButtonStyle`, `EqNavItemStyle`, `EqSidebarCollapseButtonStyle`, `EqIconStyle` in `Themes/Styles.xaml` |
| Icons | Material Symbols Rounded subset in `Assets/Fonts`, addressed by code point (`Assets/Fonts/codepoints.txt`) |
| Logos | `Assets/Logos/estoq-{wordmark,q-mark,lockup}-{charcoal,gold,ivory}.png`, the gold version is used in every theme (sidebar, splash, sign-in, wizard) |

Sizes in views (CPT60): `FontSize` uses the `EqFont*` scale (12 to 24 px) and badges, status words and method chips are rounded rectangles (`EqRadiusMd`, `EqBadgeStyle`), not ovals (`EqRadiusPill` is 999 and renders a short element as an ellipse, so keep it off anything that is not a long full-width capsule). Off-scale sizes (10, 11, 15, 25, 26, 29 px, large display numbers) stay literal until the scale grows.

Shared pieces added in CPT60: table rows put `<Border x:Name="HoverFill" Style="{StaticResource EqTableHoverFillStyle}">` with its own 100 ms `Border.OpacityTransition` (not a dependency property, so a style cannot set it) for the hover tint (the name is what `Controls/TableRowHover` looks for); dialogs over a pop-up use `EqDialogScrimStyle` (scrim `Grid`) and `EqDialogCardStyle` (card `Border`, set only `Width`/`MaxHeight`, `Tapped` and the Escape accelerator); the "Also accepted" currency search and chips are `Controls/CurrencyPicker` (`Picker` = a view model implementing `ICurrencyPicker`), used by Settings > Store and the setup wizard, with the host supplying the label.

## Barcode scanners

USB and Bluetooth scanners act as keyboards: they type the code in a burst (a few ms per character), usually followed by Enter or Tab, sometimes nothing. Every search that takes a scan must find the article without waiting for Enter.

- `Estoq.Core.Scanning.ScanDetector` (unit-tested) decides what is a scan: at least 4 characters, no spaces, each added one at a time at most 50 ms apart, and the whole text typed in that one burst. Typing, pasting and editing never qualify.
- `Controls/ScanWatcher` wraps it for a TextBox: a scan is submitted when the scanner's Enter or Tab arrives, or 80 ms after the last character for scanners with no suffix. An Enter/Tab right after a scan is swallowed, so a code is never submitted twice.
- `Controls/SearchLookup` has a ScanWatcher built in and raises `QuerySubmitted` with `IsScan = true`, so every lookup (top bar, POS, stock adjustments, returns) reacts with no per-page code. Hosts that fall back to "the best match" for typed text must accept only an exact internal barcode, supplier barcode or SKU when `IsScan` is true (POS, adjustments, returns do).
- Plain filter boxes (Inventory, Sales, Movements) already filter on every keystroke; Inventory, Sales, Movements and the top bar match SKU, internal barcode and supplier barcode, so a scan narrows the list to the article at once.
- **Responsiveness:** `SearchLookup` shows a small gold spinner at the right of the field (`ScanBusy`) from the first typed or scanned character until the results are in, so the person always sees that something is happening. The host is told about typing only after a 60 ms pause, never per character, and not at all when the burst turns out to be a scan (which is submitted as a whole), so a scanned code runs one lookup and the field shows the whole code at once. The spinner is painted before the lookup starts. A field with `ScanOpensDropdown` (the top bar search) has its scan looked up on a background thread (`SearchQuerySubmittedEventArgs.Defer`, `ShellViewModel.UpdateSearchResultsAsync`) and calls `EndLoading` with the results: one match opens its record, several are listed in the dropdown. The shell warms the top bar search in the background a few seconds after it opens (`ShellViewModel.WarmSearch`), so the first real search does not load the catalogue on the UI thread.
- A plain TextBox that needs scan-and-act (the Returns item box) creates a `ScanWatcher` in code-behind.

## Result dropdown standard

Every search with a results dropdown in the app is one component, `Controls/SearchLookup` (CJ, 2026-12-01; the POS scan panel, 1:1). It replaces the stock AutoSuggestBox everywhere. Hosts change only the content (`ItemsSource`, `ItemTemplate` = the row content, optional `ResultsHeader`) and the size (`Height`, `MaxSuggestionListHeight`, and `FontSize` / `CornerRadius` for a bigger field like the POS scan field).

- **Field:** `EqSearchTextBoxStyle` inside the control (see "Search fields"); never build a lookup from an AutoSuggestBox, a bare TextBox plus a popup, or a per-page panel.
- **Dropdown:** opaque dropdown surface (`EqDropdownBackgroundBrush`, 1 px `EqBorderBrush`, `EqRadiusLg`, 6 px padding), exactly as wide as the field, 4 px below it, drawn over the page; rows use `EqSearchRowButtonStyle` (hover or keyboard highlight = `EqHoverFillBrush`, 1 px divider), keyboard footer always at the bottom, header slot above the rows (top bar filter chips).
- **Open and close:** the control alone opens and closes it (typing with results opens, no results, Esc, a press outside, losing focus or choosing a row closes). Rows never take focus, so the field keeps the cursor.
- **Keyboard:** Up/Down move the highlight, Enter chooses the highlighted row or submits the typed text (`QuerySubmitted`, `ChosenSuggestion` null), Esc closes.
- **Updates in place:** feed `ItemsSource` an `ObservableCollection` updated with `SyncWith` (`Services/CollectionSync.cs`), never Clear + Add. Rows that still match stay, new ones are inserted, the rest are removed.
- **Motion (70 ms, ease out, never slower):** the dropdown expands from nothing to the height of its content, then grows or shrinks to the number of results (`AccordionMotion`, content keeps its full size and is clipped); a row that stays slides to its new place, a new row appears at once, a row that no longer matches just disappears. No fades.
- **Rules that keep it smooth (learned the hard way, do not undo):**
  - The list must stay open while results are swapped. A host may empty and refill its collection step by step, so "no results" is judged a moment later (`SearchLookup` checks on the next idle tick); closing and reopening on every keystroke is the bug to avoid.
  - Rows are a plain stack in a `ScrollViewer` (no virtualisation), so every row exists from the first frame.
  - The panel's content always has its final size; only the panel's border grows or shrinks around it. Never pin the content to the larger of the old and new height (the footer would vanish during a shrink).
  - The height tween runs per rendered frame (`AccordionMotion`, 70 ms, ease out), not as a Storyboard, so it behaves the same inside the popup and can be interrupted at its current height.
  - Never put an implicit opacity transition or a fade on rows or on the field's state border.
- **Events:** `TextChanged` (user typing or clearing only), `SuggestionChosen`, `QuerySubmitted` (also raised for a chosen row, so handle a pick in one of the two, not both).
- **Where:** top bar, POS scan field, Returns receipt and exchange lookups, Stock adjustments, Add product type/brand/category, currency lookups in Settings and the setup wizard.

## Search fields

Every search bar in the app is one component, `EqSearchTextBoxStyle` (`Themes/Styles.xaml`), based on the search mockup and adapted to the estoq design system. Never build a search box from a border + icon + borderless `TextBox` again.

- **The field is the TextBox.** The style's template draws the whole field: `EqBgBrush` fill (inputs use the theme background), 1 px `EqBorderBrush`, `EqRadiusMd`, 36 px high, magnifier (`EF7A`, `EqTextSecondaryBrush`) at the start, text and placeholder in `EqUiFont`, and a clear X (`E5CD`) at the end. The X is the stock `DeleteButton` part, so it appears while the box has focus and text and clears it on click (no code). Larger fields (the POS scan box) only override `Height`, `FontSize` and `CornerRadius` on the instance.
- **States:** hover and focus show the 2 px gold `StateBorder` overlay (`EqStateBorderThickness`, inside the bounds, switched instantly), as in "Button and selector states". No fill change, no layout shift. Disabled is 40 % opacity. The input `StateBorder` has no implicit `OpacityTransition` (it left the gold border stuck on after hover); it switches instantly, like the button state borders. Gold shows only while the pointer is over the field or the box has real focus: clicking away (onto the page background, a card, a label) releases focus through `Controls/FocusRelease` (attached once on the shell page), so the field returns to its 1 px rest border even when text remains. The same release covers every `TextBox`/`PasswordBox`, `EqField` inputs included; a press inside the box, its AutoSuggestBox or the results popup keeps focus, and a press on another focusable control lets that control take focus.
- **No results:** a lookup shows the compact empty state from "Empty states" (`NoResultsTitle`, `NoResultsHint`) instead of closing, except fields where free typing is valid.
- **Lookups with a results list** use `Controls/SearchLookup` (see "Result dropdown standard"), which wraps this field and adds the dropdown.
- **Shortcut hints:** a search with a shortcut sets `controls:ShortcutHint.Key` / `.Id` on the TextBox (the shell search: Ctrl+K). No key badge is ever drawn inside the field.
- **Where it is used:** top bar search, Inventory, Sales and Staff filters, the multi-select filter dropdown (`Controls/MultiSelectList`), Add product size and colour searches, Returns receipt lookup, POS scan field, plus the lookups: Stock adjustments and Returns exchange items, Settings > Exchange rates, Settings > Store and the wizard (accepted currencies).
- **Scope (CJ):** a page search looks only at its own list: the Inventory search filters the Inventory table, the Sales search the Sales table, the pop-up lookups their own items, and so on. Page searches never share text with the top bar. The top bar search is the one search that reaches every page: `IGlobalSearchService` (`Services/GlobalSearchService.cs`) finds receipts (by receipt number, with the Sales page's role visibility) and products (name, brand, code, SKU, barcode, as the Inventory search) and shows them in the results dropdown in sections ("Receipts (6)", "Products (12)", up to 5 each, header on the first hit of each section). Choosing a result, or pressing Enter, opens its page with the record selected and its detail panel open: a receipt opens Sales, a product opens Inventory. The target page clears its filters and search first so nothing hides the record, loads rows until it is listed, then selects it. When that page is already showing, it selects the record at once (`TargetRequested`). A new page that needs this reads `TakePending(kind)` when it opens.
- **Filter chips:** the top bar results start with chips "All results (n)", "Receipts (n)", "Products (n)" (counts always cover both kinds; the chosen chip has the gold selected look of `EqChoiceToggleStyle`). Choosing one limits the list to that type (up to 10 results instead of 5 per section). The chips are the popup header: `EqAutoSuggestBoxStyle` shows the box's `Description` above the results, and the chips set `AllowFocusOnInteraction="False"` so a click never closes the list. Any lookup can reuse the slot.
- **Not built yet:** "View all" per section (no page to open it on yet), and the Customers and Barcodes chips (no customers in MVP; barcodes are found as products).
- **Accordion motion:** see "Result dropdown standard". `Controls/AccordionMotion` runs on the dropdown panel inside `Controls/SearchLookup`: it measures the content's natural height (capped by the container's MaxHeight) and animates the panel to it in 70 ms, ease out, content clipped.
- **Update results in place (CJ, every search dropdown):** the results collection is never cleared and refilled on a keystroke (that empties the list for a frame and the dropdown collapses and re-expands, which looks choppy). Feed it with `SyncWith` (`Services/CollectionSync.cs`): rows that stay keep their place, gone rows are removed, new ones inserted, so the accordion resizes once. Same approach as the Add product type, brand and category lists. Result items are records, so they compare by value. Rows then move: a row that stays slides up into its new place (implicit `Offset` animation, 70 ms, attached after its first layout so opening does not slide), a new row appears at once (no fade, it felt slow), a row that no longer matches just disappears, while the popup grows or shrinks (`AccordionMotion`).
- **Row dividers (CJ, every search dropdown):** results are separated by a 1 px `EqBorderBrush` line at the bottom of each row (8 px inset on both sides), not by row banding (tried and dropped: it did not look good). `EqSearchSuggestionItemStyle` and `PosSuggestionRowStyle` draw it; the last row's line is the divider above the keyboard footer, so the footer has no line of its own. Hover and selected fills sit under the line. Any new results row template must include the divider.
- **Footer is always there:** every search results dropdown ends with the keyboard footer, pinned below the (scrolling) list. The POS scan field's suggestions are a custom panel that follows the same rules by hand: dropdown colours, rows with hover (`PosSuggestionRowStyle`), the footer, and the keys it advertises: Up/Down move a highlight, Enter adds the highlighted item (or scans the typed text), Esc closes the list.
- **Localisation:** placeholder, automation name and footer words all come from `Strings.resx` / `Strings.es.resx`; the field never clips in Spanish because the icon and X sit on fixed start and end edges.

## Dropdown and autocomplete fields

Use `Controls/SearchLookup` as the default app dropdown pattern. Do not introduce a native editable `ComboBox` or a separate visual treatment for form dropdowns without a product-specific reason. The product type, category and brand fields in `Views/AddProduct/AddProductView.xaml` are a reference use.

- The input is the search field above (`EqSearchTextBoxStyle`) inside `SearchLookup`; it sits directly on the page and draws the surface, icon, hover/focus border and clear X.
- The dropdown is the one described in "Result dropdown standard" (rounded, 4 px below the field, keyboard footer).
- Keep suggestions left-aligned, limit the dropdown to about five rows before scrolling (`MaxSuggestionListHeight`), and filter options as the user types. Update the results in place (`SyncWith`); with fewer results the dropdown shrinks to the result count.
- Close an open suggestion list when the user clicks elsewhere in the containing pop-up, even when its query is empty. A field that allows creation can submit unmatched text; a selection-only field should validate that the chosen value exists before accepting it.
- Use the app's theme tokens for all surfaces and borders so light and dark modes stay consistent. Do not hard-code colors.

The dropdown panel inside `SearchLookup` is a `Popup` child (`ShouldConstrainToRootBounds=false`), so it draws over the page and keeps its rounded corners; its Border sets the corner radius directly.

## Colour palette (CPT22)

Both themes are warm: ivory and soft stone in light, charcoal and deep brown in dark, with one muted gold (#B7985E). Every value lives in `Themes/Tokens.xaml`; components read the brush, never the hex.

| Role | Token | Light | Dark |
|---|---|---|---|
| App background | `EqBgBrush` | #F1EFE9 | #1F1C18 |
| Surface (small controls and cards inside pop-ups) | `EqSurfaceBrush` | #FAF9F6, about 85% opaque | #292620, about 82% opaque |
| Glass surface (page cards, sidebar, top bar) | `EqGlassBrush` (frosted, see below) | tint #FAF9F6 | tint #292620 |
| Glass edge | `EqGlassEdgeBrush` | white, about 70% | white, about 18% |
| Glass pop-up surface (pop-ups, dialogs, detail cards) | `EqGlassPopupBrush` | tint #FAF9F6 | tint #292620 |
| Opaque surface (dropdowns, fallback) | `EqSurfaceSolidBrush` | #FAF9F6 | #292620 |
| Elevated surface (dropdowns, modals) | `EqSurfaceElevatedBrush` | #F6F3ED | #332E26 |
| Border / emphasized / divider | `EqBorderBrush` / `EqBorderStrongBrush` / `EqDividerBrush` | #DED9CF / #C9C3B6 / #E8E4DB | #454036 / #5A5043 / #35302A |
| Text: primary | `EqTextBrush` | #242321 | #F3F0E9 |
| Text: secondary | `EqTextSecondaryBrush` | #77736C | #C0B9AD |
| Text: tertiary and disabled | `EqTextTertiaryBrush`, `EqTextDisabledBrush` | #A19C93 | #9F998F |
| Accent (buttons, active, highlights) | `EqGoldBrush` | #B7985E | #B7985E |
| Accent hover and pressed | `EqGoldHoverBrush`, `EqGoldPressedBrush` | #A28650 | #A28650 |
| Accent strong | `EqGoldStrongBrush` | #8F7044 | #8F7044 |
| Accent subtle (selected backgrounds) | `EqGoldTintBrush` | #E6D9C2 | #3A3226 |
| Hover fill (our addition) | `EqHoverFillBrush` | #F1ECE0 | #302B23 |
| Gold text and icons (our addition, for contrast) | `EqGoldInkBrush` | #7D6128 | #B7985E |
| Success / error / warning / info | `EqSuccessBrush`, `EqDangerBrush`, `EqWarningBrush`, `EqInfoBrush` | #2E7D32 / #C14A44 / #A87532 / #3B6FB6 | #81C784 / #E57373 / #E0B66C / #64A6E7 |

The shell shows the sign-in silk image behind the whole app (`signin-silk.jpg` in dark, `signin-silk-light.jpg` in light), and the translucent surface lets it through. `EqShellImageOpacity` (dark image) and `EqShellLightImageOpacity` (light image) switch them by theme. Elevated surfaces stay opaque. Pop-ups, completion overlays, dialogs and detail cards must not be transparent: they use `EqSurfaceSolidBrush` (opaque surface, #FAF9F6 light, #292620 dark), never `EqSurfaceBrush`. Red delete icons (`EqDeleteIconStyle`) use `EqDangerBrush`. Do not add another brand colour.

### Frosted glass (CPT31)

The surfaces that sit directly on the silk image (page cards on Dashboard, Inventory and Sales, KPI cards, the sidebar, the top bar) are frosted glass: the image behind them is blurred, lightly tinted, and the card has a light 1 px edge.

- **Brush:** `EqGlassBrush` is a `CommunityToolkit.WinUI.Media.AcrylicBrush` (in-app blur of whatever is drawn behind it in the window; the stock `Microsoft.UI.Xaml.Media.AcrylicBrush` does not blur in-app content in WinUI 3 desktop apps and just shows its fallback colour) with the theme surface as tint. The token values (`BlurAmount` 30, `TintOpacity` 0.5) are the defaults; the person's Preferences override them at runtime (below). High contrast uses a solid window colour.
- **Preferences sliders:** Settings > Preferences > Appearance has **Frosted** (default 100 %) and **Transparency** (default 50 %), 0 to 100 in steps of 5, saved per person with the other display preferences (`DisplayPreferences.GlassFrostPercent` / `GlassTransparencyPercent`, audited) and saved with Save changes; the glass follows the sliders while they move (preview) and goes back to the saved look if Settings closes unsaved. `GlassSettings` (estoq.Core) maps them: tint opacity = 0.9 - 0.8 x transparency (never below 0.1, so text stays readable), blur radius = 30 px x frost. `Services/GlassBrushes` writes both onto the `EqGlassBrush` and `EqGlassPopupBrush` instances of each theme at launch and on every preferences change, so all glass surfaces update at once.
- **Edge:** `EqGlassEdgeBrush`, a white at low alpha, replaces `EqBorderBrush` on glass surfaces. Corners and thickness are unchanged.
- **Where:** `EqGlassCardStyle` (based on `EqCardStyle`) for page cards; `EqKpiCardStyle` is based on it; the sidebar panel and top bar set `EqGlassBrush` and `EqGlassEdgeBrush` directly. Never set the glass brush on small controls, table rows or anything repeated.
- **Pop-ups are glass too:** the pop-up shell, confirmation overlays, the staff dialog and detail cards use `EqGlassPopupBrush`, the same glass with a tint 0.25 higher (at most 0.95) so forms stay readable; they blur the page and scrim behind them. Cards and small controls inside pop-ups keep `EqCardStyle` / `EqSurfaceBrush`, whose opacity follows Transparency in a narrow range (0.95 to 0.75). Dropdowns and menus stay opaque (`EqDropdownBackgroundBrush`, elevated tokens).
- **Performance:** one backdrop sample per glass surface (about ten on a page), no animation on the brush, nothing repeated in lists. While the window is inactive, acrylic switches to its fallback colour (the opaque surface); that is the platform behaviour and is intended.

## Info tips

Explanations of a control or section are not hint lines under it. Put `Controls/InfoTip` (the gold (i) icon) beside the title or label it explains and set `Text` from Strings.resx (EN + ES): the text shows as a tooltip on hover (wraps at 320 px). `EqField` has an `Info` property that does the same beside its label. Empty text hides the icon. Used across all [[settings]] sections. Not for results, status and error messages (those stay visible text: error tip, toasts, notices).

## Empty states

Every list, table, chart and panel with nothing to show uses `Controls/EmptyState`, the POS empty cart as a control: an icon in a gold-tinted circle (`EqGoldTintBrush`, icon `EqGoldInkBrush`), a bold title (`EqCardTitleStyle`) and a secondary hint, centred in the empty area.

- **Sizes:** default (80 px circle, 40 px icon, 18 px title) for page-sized areas (POS cart, Inventory, Sales, Add product variants, Returns items, Stock adjustment items). `IsInline="True"` (48 px circle beside left-aligned text) for areas only a row or two high, such as the Add product variants table body. `IsCompact="True"` (56 px circle, 28 px icon, 14 px title) for small areas: Dashboard charts, Settings tables, the exchange items list, notifications, the search no-results dropdown.
- **Content:** `Glyph` (a code point from `Assets/Fonts/codepoints.txt`), `Title` (what is empty, 2 to 4 words) and `Hint` (what to do next, one sentence). Both from `Strings.resx` and `Strings.es.resx`, never literal text. A filtered list says so in the hint; the "Clear filters" link goes inside the element as its action.
- **Table with header:** the header stays, the empty state replaces the rows. Show it with the same visibility flag as the rows, inverted.
- **Search no-results:** `SearchLookup.NoResultsTitle` and `NoResultsHint` opt a search into a dropdown with a compact empty state (keyboard footer hidden) when typed text finds nothing. Set it on every search except fields where typing a new value is fine (Add product type, category and brand).
- **Icons:** only glyphs in the font subset; current mapping: cart (POS), receipt (sales, returns without sale), inventory box (Inventory), layers or box (variants), scanner (items to scan), swap (exchange), chart line, tag and pie (Dashboard cards), person (staff), tag (discounts), bell (notifications), magnifier (no results).

## Menus and dropdown lists

Every open list, whatever the control (`MenuFlyout`, `ComboBox`, the `SearchLookup` dropdown, a custom flyout), uses the same colours so dropdowns look identical in light and dark themes. Never leave the stock grey WinUI list.

- Background `EqDropdownBackgroundBrush` (both themes the elevated surface, dark #332E26; used by the menu, combo and flyout presenters), border `EqBorderBrush` (1 px), item hover `EqHoverFillBrush`, selected item `EqGoldTintBrush` (`ComboBox` list in the dark theme: `EqDropdownSelectedBrush`, which points at `EqGoldTintBrush`, #3A3123, in every state, so no stock grey shows). Text uses the normal theme text brushes.
- The app-wide dictionary in `Themes/Styles.xaml` overrides the WinUI keys (`MenuFlyoutPresenter*`, `MenuFlyoutItem*`, `ToggleMenuFlyoutItem*`, `ComboBoxDropDown*`, `ComboBoxItem*`), so a plain `ComboBox` or `MenuFlyout` is already correct. Do not add per-page overrides.
- A `MenuFlyout` also gets `EqMenuFlyoutPresenterStyle` (rounded `EqRadiusLg`, 1 px border, 4 px padding). Set `MenuFlyoutPresenterStyle` to it, in XAML or in code: `menu.MenuFlyoutPresenterStyle = (Style)Application.Current.Resources["EqMenuFlyoutPresenterStyle"]`. The Inventory sort, category, product type and brand menus are the reference.
- **Closed field (the part you click):** a form `ComboBox` is drawn inside an input container, so the field itself must be the only thing painted. Put the `ComboBox` in a `Border` with `EqInputContainerStyle` (`Padding="4,0"`), and set `Background="Transparent" BorderThickness="0"` on the `ComboBox`. That alone is not enough: the stock template paints its own lighter box and border on hover, press, focus and disabled, which shows as a smaller box inset in the field. Those WinUI keys (`ComboBoxBackground*`, `ComboBoxBorderBrush*` for rest, pointer-over, pressed, focused, unfocused and disabled) are overridden once with a transparent brush at the top of `Themes/Styles.xaml` (CPT60), so a new view or pop-up adds nothing: just put the `ComboBox` in an `EqComboFieldStyle` container. A disabled combo should stay the same size as the field and only dim its text.
- **Dropdown field standard (hover and width):** every form dropdown puts its `ComboBox` in a `Border` with `EqComboFieldStyle` (the input container with no inner padding; no `Padding="4,0"`). `Controls/ComboField` (set by the style) stretches the combo over the whole field, border included, so the open list is exactly as wide as the field and lines up with its left and right edges, and draws a gold `StateBorder` overlay (`EqStateBorderThickness`, same radius as the field, inside the bounds) on pointer hover, keyboard focus and while the list is open. No fill change, no layout shift, no pop; a disabled combo shows nothing. Keep the `ComboBox` resource overrides above. Text starts 17 px from the field edge, as in other inputs.
- **Custom dropdowns (filters, sort):** the trigger is a button, so it already follows "Button and selector states". The open list must match the trigger: `FilterFlyouts.ShowMultiSelect` sizes its content to the trigger width minus the presenter chrome (padding 16 + border 2, never narrower than 220 px overall), and `FilterFlyouts.ShowOptions` sets the menu presenter `MinWidth` to the trigger width; both open `BottomEdgeAlignedLeft`. Reuse these helpers instead of building a flyout by hand.
- Tick the current choice with a `ToggleMenuFlyoutItem`. Open and close with the 100 ms motion budget; do not add custom animations.
- Multi-select filters follow the "Checkbox dropdown with search" component below.
- Check every new dropdown in both themes before calling it done.

**Dropdown standard (checklist for every new dropdown)**

| Part | Rule | Dark | Light |
|---|---|---|---|
| Closed field | `Border` with `EqComboFieldStyle` around the `ComboBox` (or a button style from "Button and selector states" for a custom flyout trigger) | input container fill | input container fill |
| Hover, focus, open | 2 px gold `StateBorder` overlay inside the bounds; no fill change, no layout shift | gold | gold |
| Open list width | exactly the field width, left and right edges aligned (`ComboField`; `FilterFlyouts` for custom lists) | same | same |
| Open list background | `EqDropdownBackgroundBrush` | `EqSurfaceElevatedBrush` (#332E26) | `EqSurfaceElevatedBrush` |
| Border and corners | `EqBorderBrush` 1 px, `EqRadiusLg` | same | same |
| Item hover | `EqHoverFillBrush` | token | token |
| Selected item | `EqDropdownSelectedBrush` in every state, never the stock grey | `EqGoldTintBrush` (#3A3226) | `EqGoldTintBrush` (#E6D9C2) |

All values live as theme resources in `Themes/Styles.xaml`; never set a dropdown colour on a page. The light column keeps the previous look, so a new light value is a one-line change there.

## Checkbox dropdown with search (multi-select filter)

Use this whenever a filter lets the user pick several values from a list (Inventory: product type, category, brand). Reference implementation: `Controls/MultiSelectList` and the three filter buttons in `Views/InventoryPage.xaml` with `ShowMultiSelect` in its code-behind. Do not build a second variant; extend the control if something is missing.

**Parts**

| Part | What it is |
|---|---|
| Trigger button | `InvFilterButtonStyle` (secondary button look) holding the label and a chevron-down glyph (`E313`). Fixed width (176 px in the toolbar) so a long label trims with an ellipsis instead of resizing the bar. |
| Flyout | A `Flyout` using `EqDropdownFlyoutPresenterStyle` (elevated surface, 1 px border, `EqRadiusLg` corners, 8 px padding). `Placement = BottomEdgeAlignedLeft`, so it opens directly below the button, left edges aligned. |
| Content | `Controls/MultiSelectList(values, selected, changed)`: a search field on top, then the checkbox list. |
| Search field | `EqSearchTextBoxStyle` (see "Search fields"). Placeholder "Search..." (`Inventory_FilterSearch`; reuse the key or add a page-neutral one). Filters the list as the user types, case-insensitive, contains-match. |
| List | One `CheckBox` per value, 34 px high, label centred vertically with the box (`VerticalContentAlignment = Center`, top padding 0, because the stock template pads the label 5 px from the top). Sorted alphabetically with the current culture. |
| Scrolling | The list sits in a `ScrollViewer` with `MaxHeight = 264` (about 7 rows) and an auto vertical scrollbar. The flyout never grows with the number of values. |
| Empty state | "No matches" (`Inventory_FilterNoMatches`) when the search hides every value or there are no values. |

**Behaviour**

- Width: the content is as wide as the trigger button, never narrower than 220 px (minus the flyout padding).
- Ticking or unticking applies at once and keeps the flyout open; the owner updates its view (the control calls the `changed` callback after each tick). There is no Apply button.
- The control edits the `ISet<string>` it is given in place. Keep the selection in the view model as a case-insensitive `HashSet<string>`; an empty set means "no restriction".
- Several values in one filter combine as "any of"; different filters combine as "and".
- Trigger label: nothing ticked shows the "All ..." text (`Inventory_AllTypes` style), exactly one value shows that value, several show "N selected" (`Inventory_FilterSelected`). A "Clear all" action next to the filters resets every set.
- Cascading lists (used on Inventory): each dropdown offers only values that still exist among the items the other filters, any stock filter and the search leave, plus values already ticked so they can always be unticked. Build the list when the dropdown opens (`ViewModel.TypeValues` and siblings call `Filter(...)` without their own filter).
- Light dismiss closes the flyout; Esc closes it too (standard flyout behaviour).

**Colours and motion**: only theme tokens (see "Menus and dropdown lists"): `EqSurfaceElevatedBrush`, `EqBorderBrush`, `EqBgBrush` for the search field, `EqHoverFillBrush` on hover, gold for checked boxes. No custom animation; the flyout uses the platform open and close, inside the 100 ms motion budget.

**Localisation**: every string comes from the resource files in English and Spanish (`Inventory_FilterSearch`, `Inventory_FilterNoMatches`, `Inventory_FilterSelected`, the "All ..." labels). Do not put literal text in the control. Check that long Spanish values trim cleanly in the 176 px trigger.

**Adding a new multi-select filter**

1. In the view model add a `HashSet<string>` (case-insensitive), an `ISet<string>` property for it, a values property that returns the distinct sorted values (cascading, if the screen has other filters), a label property built with the "All / one / N selected" rule, and make `Filter` and the "has active filters" check use the set.
2. In the page add the trigger button (same style, fixed width, chevron) with a `Click` handler that calls `ShowMultiSelect(anchor, values, selectedSet)`; on selection change call the view model so it re-applies the filters.
3. Add the English and Spanish strings, include the new set in "Clear all", and document the filter on the feature page.

## Tables

Every table uses the shared styles in `Themes/Styles.xaml`, so tables look and feel the same; only the cell content differs (colour chips, stock steppers, article pictures, delete buttons).

- Header: `EqTableHeaderStyle` on a `Grid` (44 px, rounded `EqRadiusMd`, elevated surface, 12 px start and 8 px end padding) with `EqTableHeaderTextStyle` titles (semibold 13 px). Numeric columns right-align, short count columns may centre.
- Rows: a `Grid` with `EqTableRowStyle` (1 px divider) holding an `EqTableBandStyle` border first, visible on every second row (`IsAlternateRow` on the row view model), then the cell grid with the same column widths and 12 px start and 8 px end padding as the header.
- Header and footer bars share the same height (44 px): `EqTableHeaderStyle` and `EqTableFooterStyle` in `Themes/Styles.xaml`. Footer content (the standard 36 px Export button included) is vertically centred inside it.
- Cell text: `EqTableCellStyle`, and `EqTableCellStrongStyle` for right-aligned values. No outer border around the table.
- **Row banding and hover apply to every table in the app**, whatever its size or where it sits (page, pop-up, Settings section, overlay). A table without them is unfinished. A row is a `Grid` with `Background="Transparent"` (so the pointer is caught over the whole row, empty space included) and `Style="{StaticResource EqTableRowStyle}"`, and its first children, in this order, are:
  1. the band: `<Border Style="{StaticResource EqTableBandStyle}" Visibility="{x:Bind IsAlternateRow}" />` (every second row);
  2. the hover fill: `<Border x:Name="HoverFill" Background="{ThemeResource EqHoverFillBrush}" IsHitTestVisible="False" Opacity="0">` with `<Border.OpacityTransition><ScalarTransition Duration="0:0:0.1" /></Border.OpacityTransition>`;
  3. (only where rows can be selected) the `EqGoldTintBrush` selection tint;
  4. the cell grid.

  `HoverFill` must be a direct child of the row `Grid`, and the row's `PointerEntered` and `PointerExited` call the shared helper: `TableRowHover.Set(sender, 1)` and `TableRowHover.Set(sender, 0)` (`using Estoq.App.Controls;`). Hover is a tint only: no movement, no resize, no extra border, and the buttons, fields and badges inside the row keep working. Rows that are not clickable still get the tint, because it shows the user which row they are on. Hover, banding and the divider all use theme tokens, so they work in light and dark. Keep the hover fade inside the 100 ms motion budget.
  Reference rows: `Views/Sales/SalesPage.xaml` (selectable rows) and `Views/Settings/StaffSection.xaml` and `RatesSection.xaml` (non-selectable rows with buttons or fields inside).
- **Double-click opens the editor.** In every table whose rows are edited in a pop-up or dialog (Inventory and Settings Staff today), double-clicking a row opens the same editor as the row's Edit button: `DoubleTapped` on the row `Grid`, running the same command, only for rows the person may edit (cashiers get no Edit button, so double-click does nothing for them). In a table that cannot be edited in a pop-up, double-click does nothing: the Exchange rates table edits its rate in the row itself (type, Enter to save), so it has no editor to open. How to wire it: `DoubleTapped="OnRowDoubleTapped"` on the row `Grid`, and read the row from `((FrameworkElement)sender).DataContext`. Rows built with `x:DataType` inside an `ItemsRepeater` do not get a `DataContext` by themselves, so put `DataContext="{x:Bind}"` on the row `Grid` (this was why double-click did nothing in the first Staff version). Ignore a double-click that starts on a button inside the row (`DetailPanelController.IsInsideButton`, as Inventory does) and set `e.Handled = true` once the editor opens. Reference: `Views/InventoryPage.xaml` and `Views/Settings/StaffSection.xaml`. A single click never opens an editor, except in detail-card tables (Inventory, Sales) where it opens the card.
- **Row delete icon is red.** A delete or remove button in a table row (trash can glyph `&#xE872;`) uses `<FontIcon Glyph="&#xE872;" Style="{StaticResource EqDeleteIconStyle}" />` (`Themes/Styles.xaml`, `EqDangerBrush`, same red in light and dark). Never use a grey icon, an X or a hard-coded colour for a row delete. A button that clears a whole form (POS clear sale) is not a row delete and keeps the normal icon colour.
- **Controls fit their column.** Size each fixed column to the full width of its content, with the standard 8 px column spacing around it, so nothing is clipped: a quantity stepper column is `-` button + gap + value + gap + `+` button (POS cart: 36 + 6 + 40 + 6 + 36 = 124, column 140; Returns and Stock adjustments use narrower 32 to 36 px buttons in 128 to 132 px columns); a delete column is the 36 px button. Text columns use `*` with a `MinWidth` and `TextTrimming`, so only text shrinks, never a button. Check the widest string in both languages (Spanish headers and values are longer) before shrinking a column.
- Used by: POS cart and payments, Add product variants, Product added, Stock adjustments, Returns (lines, exchange items, completed overlay), Settings Staff and Exchange rates.

### Full-bleed table in a card (standard for list pages)

A page table that sits in a card (Inventory is the reference, `Views/InventoryPage.xaml`, "Table card") runs edge to edge inside it. Use this layout for every list or table page from now on.

- Card: `EqCardStyle` with `Padding="0"`. The table is never inset from the card edge.
- Layout: one `Grid` with `RowDefinitions="Auto,*,Auto"` and `RowSpacing="0"`: header, scrolling rows, footer.
- Header: `EqTableHeaderStyle` with `Padding="20,0,20,0"` and `CornerRadius="12,12,0,0"` (top corners match the card, bottom square), so the band spans the full card width.
- Rows: `EqTableRowStyle` / `EqTableBandStyle` as above, but the cell grid uses `Padding="20,8,20,8"`, so text keeps a 20 px inset at both ends while banding, hover and selection tints reach both card edges. Use the same column widths as the header.
- Row hover: a `HoverFill` border (`EqHoverFillBrush`, `Opacity` 0, `OpacityTransition` 100 ms) placed after the band and before the selection tint; pointer enter and exit set its opacity to 1 and 0. The selected row uses `EqGoldTintBrush` on top.
- Footer: a `Grid` with `EqTableFooterStyle` (44 px high, the same as the header; 20 px side inset; 1 px top border), holding the row count on the left and page-level actions (Export) on the right. No pagination: rows load in batches when the user scrolls near the end, and the footer says "Showing X of Y".
- Shared code: `Controls/TableRowHover` (hover fill) and `Controls/TableLazyLoad` (load on scroll); tabs use `EqTabStyle`. Used by Inventory and Sales.
- Scrolling: only the rows scroll (`ScrollViewer` between header and footer); the header and footer stay put.
- Tables inside narrow pop-ups or side panels (the Inventory detail panel) keep the inset layout above, not full bleed.

## Form field sizing

Form fields must stay within their assigned layout width; the length of entered or selected text must never resize the field, sibling columns or containing card. In grid-based forms, constrain star columns and their field wrappers with `MinWidth="0"`, and let the control stretch to that allocated width. Keep single-line input text on one line so long values scroll or clip inside the field instead of expanding the layout. Use an explicit `Width` when the form calls for a fixed-size field; otherwise use a constrained grid column so the width remains stable and responsive to the available form width.

### Label and field spacing

- Keep the vertical gap between a field label and its input at 6 px, matching `Controls/EqField`'s `StackPanel Spacing="6"` and the Add Product General fields.
- Put the label and input in the same vertical `StackPanel` with `Spacing="6"` when building a custom field. For labels with optional or required marks, put the label text and mark in a horizontal stack, then place the input below it in the parent stack.
- Do not use a star-sized grid row between a label and a compact input; it can absorb extra height and make the label-to-input gap inconsistent. When an editing area is intentionally meant to fill remaining space before the next field, use a label row followed by a star-sized input row, keep the label-to-input row spacing at 6 px, and let the input stretch to the available height. Give that input a `MinHeight` rather than a fixed height.
- Keep spacing between separate fields controlled by the parent grid or stack; do not add that spacing to the label-to-input gap.

## Fonts and icons

Manrope (Regular, SemiBold) and Poppins (SemiBold, Medium) bundled as static fonts with their SIL OFL licences. Material Symbols Rounded (Apache 2.0) is subset to the glyphs in use, in outline and filled variants, weight 500, optical size 24, grade 0.

Adding an icon: instantiate the variable font with `fontTools.varLib.instancer` (FILL 0 or 1, GRAD 0, opsz 24, wght 500), subset to the needed code points, rename the family to `Material Symbols Rounded` / `Material Symbols Rounded Filled`, and add the code point to `codepoints.txt`.

## Motion and layout transitions

Use coordinated motion when a state change adds, removes or rearranges content. The sign-in mode transition in `Views/SignIn/SignInPage.xaml` and `.xaml.cs` is the reference pattern.

- Trigger motion only when the semantic state changes. Track the previous mode and compare it with the new mode; view models can raise property changes for every keystroke even when the mode stays the same.
- Use paired outgoing and incoming page motion for important navigation. Finish the outgoing page's fade and slide before navigating, then start the destination with a matching entrance. Suppress the frame's default transition when providing a custom pair, and enable destination entrance only for the navigation path that needs it.
- Put elements that move together in named containers. Give each moving container a `CompositeTransform` and animate `TranslateY`; keep independent regions in separate containers.
- Set each region's starting offset before starting the storyboard. Animate related regions together so the content above, the entering row, and the content below arrive in their new positions on one shared timeline.
- Use a shared duration and `CubicEase` with `EasingMode="EaseInOut"` for coordinated movement. Pair a new or removed row's slide with an opacity fade.
- Keep a disappearing row visible through its fade and slide. Collapse it only when the storyboard completes, then reset temporary transforms. This avoids removing its layout space before neighboring content has moved.
- Account for parent layout behavior. A vertically centered `ScrollViewer` recenters its content when a row is added or removed. Offset the upper group by half the row's total occupied space, including its margin, and move the lower group by the matching amount. For the sign-in password row, 56 units of height plus 16 units of top margin gives a 72-unit row; the centered content offset is 36 units.
- Keep controls interactive when their motion should not block input. Disable hit testing only on a row while it is hidden or leaving, and return focus to a useful control after a mode switch when needed.

Avoid animating a whole form's opacity when its primary action must remain immediately visible and usable. Avoid collapsing a row before the coordinated motion finishes; that causes a final layout jump. Check both directions of every transition and confirm that repeated property notifications do not restart the animation.

## Invalid-input feedback

`Controls/EqField` (every labelled input) follows the standard input states: gold 2 px border only on hover or real focus, back to the 1 px rest border when the pointer leaves or the user clicks away (see "Search fields"; no implicit opacity transition on the state border). 1 px `EqBorderBrush` at rest; hover and focus draw a 2 px gold overlay (`StateBorder`, inside the field, 100 ms fade, no layout shift); an error draws it in `EqDangerBrush`. Numeric fields use `IsNumeric` + `NumericErrorText`. A button next to a field is aligned with the 36 px input by stacking it under a hidden copy of the label (see the Discounts add row).

When a field contains invalid input, give immediate visual feedback before clearing or changing its value:

- Change the field container border to `EqDangerBrush` and run a short horizontal shake using `DoubleAnimationUsingKeyFrames` on a `CompositeTransform.TranslateX`.
- Keep the shake on the field container, not the inner text control, so the border and its contents move together. If the field already has a transform for another motion, reuse that `CompositeTransform` so animations do not overwrite each other.
- **Error text is a tip, not a row:** `EqField` shows its `ErrorText` in a popup under the field (solid `EqDangerBrush` fill with `EqOnDangerBrush` text) so nothing below it moves. It fades out (100 ms) after 3 seconds, or at once when the field is pressed or the tip is clicked; the red border stays while the error lasts. `ShowErrorText="False"` shows no tip (the numeric price fields explain the error elsewhere).
- Restore the field's normal border after the shake completes: gold while focused, the standard border when unfocused. Stop an earlier shake before starting another one on the same field.
- Trigger the feedback from the validation result before the view model clears invalid input. Keep explanatory text alongside the color and motion; color alone must not carry the error.
- If authentication intentionally returns one generic failure for several credentials, animate all relevant fields together instead of indicating which credential matched or failed.

The sign-in implementation in `Views/SignIn/SignInPage` and `ViewModels/SignInViewModel` demonstrates this pattern.

## Pop-up pattern

F1 to F4 and [[settings]] share one frame so staff learn one pattern.

- `Controls/PopupShell`: radius-xl surface; header (title above subtitle, close; no icon badge, same as the point of sale header), scrolling body, footer with secondary and one gold primary action. Properties `Title`, `Subtitle`, `PrimaryText`, `IsPrimaryEnabled`, `IsPrimarySaved`, `Body`; events `CloseRequested`, `PrimaryInvoked`. No flow logic.
- `Services/IPopupService` (singleton) owns which pop-up is open (`PopupKind`: PointOfSale, AddItems, StockAdjustments, Returns, Settings). One at a time.
- `ViewModels/PopupViewModel` maps the open kind to header text and icon.
- `Views/ShellPage` hosts the overlay: dimmed `EqScrimBrush` backdrop, shell inset 40 px sides and bottom, 56 px top. Opening moves focus inside so Esc works. Esc, close, and a backdrop click close it.
- F2 shows `Views/AddProduct/AddProductView` (state in the singleton `AddProductViewModel`, reset each time the pop-up opens); `PopupViewModel` enables the primary button from its `CanSave` and closes the pop-up when it saves.
- The point of sale (F1) is the exception: its mockup has its own header (wordmark, F1 badge, currency chips) and no footer, so `Views/PointOfSale/PointOfSaleView` is hosted beside the frame, chosen by `PopupViewModel.IsPointOfSale` and `IsFramed`. Esc and the close button behave the same.
- Adding a flow: put a user control in `Body` chosen by `PopupKind`, drive `IsPrimaryEnabled`, handle `PrimaryInvoked`. Never copy the frame.

### Save feedback

A save that leaves the pop-up open (Settings) must say so on the button; it never closes the pop-up by itself.

- `PopupShell.IsPrimarySaved` (bound from `PopupViewModel.IsPrimarySaved`): the primary button shows a check (`F0BE`) and "Saved" (`Popup_Saved`), stays gold at full strength and ignores the pointer. Any later edit clears it and the button returns to its label (disabled until there is something to save).
- The form view model owns the flag (`SettingsViewModel.IsSaved`): set after a successful save, cleared by the next edit and on every open. After a save each section takes what was saved as its new baseline, so `IsDirty` is false and the button disables.
- Flows that end with a completion card (sale, product added, return, stock adjustment) keep that card; dialogs that exist only to save (Staff add or edit) close on save. In-place saves inside a section (password) show their own inline notice.
- A new pop-up with an in-place save reuses `IsPrimarySaved`; never invent another button label or colour for "saved".
- The button has three states, owned by `Estoq.Core.Feedback.SaveStateMachine`: Idle (label), Saving, Saved. Saving shows a spinner and "Saving..." (`PopupShell.IsPrimaryBusy`, `Popup_Saving`) and ignores the pointer; it appears only after the loading delay (see Loading states), so a fast save goes straight from the label to Saved. A failed save returns to Idle.
- Every save also raises a toast (see Toasts): the button is the local signal, the toast the confirmation.
- Settings also scrolls its section area back to the top whenever the section changes or the pop-up opens (`SettingsViewModel.ScrollToTopRequested`), and highlights the selected section on open (Account).

### Unsaved changes

Closing a pop-up (X, Esc or the dimmed area) with unsaved work asks "Discard unsaved changes?" (`PopupViewModel.IsConfirmingDiscard`, `DiscardOverlay` in `ShellPage.xaml`). **Discard changes** closes; **Keep editing** (or Esc) returns to the form. Covered: Add / Edit product (edit: any change from the stored product; add: anything typed, chosen or pictured; not after a save), Settings (`CanSave`), the F1 sale (items in the cart), the F3 adjustment (items in the list) and the F4 return (lines or exchange items); not once the sale, adjustment or return is saved. Discard also empties the sale, adjustment or return. F1 to F4 toggle their pop-up: the key closes it through the same path as Esc and the X (so the question appears), and pressing another F key over a pop-up with unsaved work asks first. Related: [[add-product]].

## Loading states (CPT33)

Work that finishes quickly shows nothing. A spinner that flashes for 100 ms looks like a glitch.

- `Estoq.Core.Feedback.LoadingGate` decides: an indicator appears only when work is still running after 400 ms, and once shown it stays at least 500 ms so it never blinks. Overlapping work shares one indicator. Constants: `LoadingGate.DefaultShowAfter`, `DefaultMinimumVisible`; unit-tested with a fake scheduler.
- Two indicators, both fed by `IFeedbackService` (`Services/FeedbackService.cs`):
  - **Busy toast** (`Controls/FeedbackHost`, `BusyPill`): same card as a result toast in the top-right column (below the top bar), with the gold `ProgressRing` in the icon slot and a short text ("Saving..."). It never blocks input; the action guards itself against a second run. Use `UserFeedback.RunAsync("Busy_Saving", () => ...)` around genuinely long async work (catalog saves today).
  - **Button spinner** (`PopupShell.IsPrimaryBusy`): the pop-up's primary button, from its own gate (`IFeedbackService.CreateGate()`).
- **Progress bar**: work that knows how far along it is (the backup) uses `UserFeedback.RunWithProgressAsync` and reports a fraction from 0 to 1; the busy toast then shows a 6 px gold bar and a percentage in place of the spinner (`IFeedbackService.HasProgress`, `Progress`). Reports reach the UI thread; the 400 ms delay and 500 ms minimum still apply.
- Do not wrap a file picker or print dialog: the pill would run while the person decides. Wrap only the part that writes or reads.
- Texts live in `Strings.resx` (`Busy_*`), EN + ES. Fades are 100 ms; with system animations off the pill just appears.
- Sign-out clears the pill and every running gate (`IFeedbackService.Reset`).

## Skeleton screens (CPT39)

A screen that is still reading its data shows a placeholder shaped like the finished page instead of a blank area or a frozen window. It extends the loading standard above: nothing for quick work, a placeholder that never blinks for slow work.

- **When:** `Estoq.Core.Feedback.SkeletonPolicy` decides (unit-tested). The first open of a screen after sign-in has no measurement and counts as cold, so it shows the skeleton. Every later open shows it only if the last load took 400 ms or longer (`LoadingGate.DefaultShowAfter`); a quick screen shows nothing. Once shown, it stays at least 500 ms (`DefaultMinimumVisible`). Sign-out forgets the measurements (`SkeletonService` is an `IScreenReset`), so each screen is cold again for the next person.
- **One control:** `Controls/SkeletonLayer`, a Grid placed over the page content in the same cell, with `Kind` (`List`, `Dashboard`, `Shell`), `KpiCount` and `ColumnCount`. The page runs its data read through `Skeleton.Load("<screen>", () => ..., contentElements)`: the content is hidden, the skeleton fades in (100 ms) and shimmers (one soft gold band sweeps left to right in 1.6 s, then back right to left, looping, as a composition animation, so it keeps moving while a read blocks the UI thread; each skeleton block, pill and card draws only the slice of the band that falls over it, clipped to its own rounded shape, so the background between components is untouched; off when Windows animations are off), the read runs after two painted frames, then the content returns and the skeleton fades out (100 ms). The visuals are built when it is shown and dropped when it hides, so a hidden skeleton costs nothing.
- **Pieces:** `Controls/SkeletonParts` builds every layout from the same parts: blocks (`EqSkeletonBlockStyle`, `EqSkeletonPillStyle`, token `EqSkeletonBrush`, a translucent warm grey that reads on glass in both themes and high contrast), the real `EqGlassCardStyle` and `EqKpiCardStyle` cards, `KpiRow`, the real table header, footer and banding styles. Rows fill the height they are given. Text never appears in a skeleton except the accessible name "Loading" / "Cargando" (`Skeleton_Loading`).
- **Where:** Dashboard, Inventory, Sales and Movements (`List` and `Dashboard` kinds), and the shell. Sales and Movements read in `Load()` (called by the page behind the skeleton) rather than in the view model constructor.
- **Shell:** after sign-in the shell skeleton covers the sidebar, top bar and Dashboard layout until the Dashboard has its figures. The Dashboard loads under it without a skeleton of its own (`ISkeletonService.IsCovered`), so the wait is one placeholder, not two.
- **Sign-in:** the credentials are checked first, off the UI thread (`SignInViewModel`, warmed up while the form is shown). A wrong or incomplete code or password, or a lockout, only shakes the field with the red border; no skeleton. Only an accepted sign-in shows the shell skeleton (`BeforeSignIn`, `SkeletonLayer.ShowNowAsync`) before preferences load block the window, with the form hidden behind it; the shell then opens with the same skeleton. A check that outlasts the loading delay shows a spinner in the Sign in button (`IsChecking`).
- **Fast sign-in:** the pop-up forms (point of sale, Add product, Returns, Stock adjustments, Settings and their overlays) are inside `PopupOverlay`, which is `x:Load="False"` in `ShellPage.xaml`. They are built by `EnsurePopupHost` when the first pop-up opens, or in the background about 3 seconds after the shell opens, so they are not part of the sign-in wait. Skeleton cards use plain surfaces (`EqCardStyle`), not frosted glass, so the pulse is cheap. Timings print to Debug Output as `[signin]` and `[skeleton]` lines.
- **New screen that reads data:** put a `SkeletonLayer` over its content, name the screen, and load through `Skeleton.Load`. Pop-ups and detail cards open instantly from data already in memory and have no skeleton.
- The read is synchronous on the UI thread, so the skeleton is painted first and the shimmer keeps running while the read runs; a slow read still blocks the window until it ends. Moving reads off the UI thread is part of the back end phase.

## Toasts (CPT33)

A save that closes nothing (or closes its pop-up) confirms itself with a toast.

- `UserFeedback.Success("Toast_SettingsSaved")` (or `Error`, `Info`, `Show(kind, text)` for a built text). Keys come from `Strings.resx`, EN + ES; never literal text.
- `Controls/FeedbackHost` stacks them top right (below the top bar), above the pop-up scrim: opaque elevated surface, 1 px border, status icon in the semantic token (`EqSuccessBrush`, `EqInfoBrush`, `EqWarningBrush`, `EqDangerBrush`), message, close button. They fade in and drop 12 px in 100 ms.
- Every `UserFeedback` call also writes a notification to the log (`data/dummy_notifications.csv`, see [[app-shell]]). Pass a `NotificationTarget` (receipt number or article id) and a detail text for toasts about a record, so clicking the notification opens it.
- `Estoq.Core.Feedback.ToastQueue` keeps the list: at most 3 (the oldest goes first), the same message while still up renews instead of stacking, 4 s on screen (errors 7 s), closable with the X.
- Saves that end in a completion card (sale, product added, return, stock adjustment) keep the card and also raise a toast the moment the save succeeds. Result notices (export done, could not print, export failed) are toasts, never a banner or footer line. Field-level validation (scan "no match") and the new staff sign-in code notice (the code must stay until read) remain inline. Current toasts: sale completed, product added, return saved, adjustment applied, Settings saved, staff added/saved/status, discounts, exchange rate, product updated, export saved or failed.

## Sign-out reset (CPT33)

Log out (button, F12) and the inactivity timeout both leave the next person on a clean app.

- `SignOutResetService` (`Services/SignOutReset.cs`) listens to `ISessionService.SignedOut`, closes every pop-up and dialog, calls `IScreenReset.ResetForSignOut()` on each registered screen, then clears toasts and the busy pill. A screen that throws is logged and skipped; the rest still reset.
- Registered screens (App.xaml.cs, one `IScreenReset` each): shell (top bar search, results, type chip, pending search target), Inventory (stock card, menu filters, sort, search, open detail card and tab), Dashboard (filters, date range back to this month), pop-up forms (Add product, Returns, Stock adjustments, Settings Saved state, staff form and notice, sign-in code and password fields).
- Pages built per visit (Sales is transient) start clean on their own; the shell navigates to Dashboard after the next sign-in.
- **A new screen with filters, a search, a selection, a detail card or a half-filled form implements `IScreenReset` and is registered.** Sensitive values (codes, passwords, notices that show a code) must be cleared there, not only on the next open.

### Container sizing inside pop-ups

- Treat the popup shell as the available boundary. Its content area is the space between the fixed header and footer; sections must size and resize inside that area when the popup changes size.
- Keep the body and its columns constrained to the popup viewport. Do not use content-driven minimum heights or widths that push sections behind the footer or outside the popup.
- Within a column, use flexible rows for sections that should absorb available space and `Auto` rows for sections that should stay close to their content height. For example, Add Product's General section grows while Pricing remains compact.
- Each section fills only its assigned container. Use `VerticalAlignment="Stretch"` where it should occupy the row and constrained grid columns with `MinWidth="0"` to prevent child controls or long text from forcing overflow.
- Recalculate viewport-bound dimensions when the popup resizes. Put scrolling on the content that can grow (such as a long list), not on fixed headers, footers, or compact sections.
- Preserve the intended sizing of sibling sections when changing one section. A change to a card's content should not make another card overflow or acquire unnecessary blank space.

## KPI row

One KPI row standard for Dashboard, Inventory and Sales (and any future page).

- Lay the cards out in `controls:KpiRow` (`Controls/KpiRow.cs`), never a fixed-column `Grid` or `UniformGridLayout`. It gives every card the same width and always fills the row, so the cards stretch when the sidebar collapses or the window grows.
- Cards stay on one row while each is at least `MinItemWidth` (190 px) wide; below that the row wraps into balanced, still stretched rows (5 cards become 3 + 2). Spacing is 16 px.
- Card: `EqKpiCardStyle` (card, padding 16,14). Label: `EqKpiLabelStyle` (one line, ellipsis, no wrapping, also in Spanish; put the full text in a tooltip when the label can be cut). Value: `EqKpiValueStyle` (24 px) or `AnimatedText` with `TextFontSize="24"`.
- Same metric, same icon on every page: Transactions `EF6E` (receipt), Items sold `E53B` (layers), Sales `E8CC` (cart), Refunds `EF63` (money), Gross profit `E8E5`, Average sale `F05B` (tag). Reuse these glyphs for any new KPI of the same metric.
- Clickable cards (Inventory) lay a transparent `InvKpiButtonStyle` button and the selected overlay over the card, inside one child of the row.
- Data-driven rows use an `ItemsControl` whose `ItemsPanel` is `controls:KpiRow` (Dashboard).

## Filter bar

The toolbar card above a list table (Inventory is the reference; Sales follows it). One order on every list page: sort | date filter (if the data has dates) and filters | search | Clear all.

- Card: `EqCardStyle`, 12 x 10 padding, 8 px column spacing; thin 1 px dividers (24 px high) separate the groups.
- Sort: `EqFilterButtonStyle` button (172 px, icon, current option, chevron) that opens a single-choice menu, plus a 40 px direction toggle. `Controls/FilterFlyouts.ShowOptions`.
- Filters: `EqFilterButtonStyle` buttons (176 px) showing "All ...", the single ticked value, or "N selected". They open the checkbox dropdown with search (`Controls/FilterFlyouts.ShowMultiSelect`). Filters are sets: empty means no restriction, several ticks match any.
- Date filter: the button shows "All dates" or "Date: first – last"; while a range is active it gets a gold outline and gold text. It opens `Controls/DateRangePicker` in a flyout (`EqDateRangeFlyoutStyle`): a "Quick select" list on the left (Today, This week, This month, This year, Last 30 days; the one matching the draft range is tinted gold), then From and To fields (typed dates are validated, an invalid one restores the last valid value and shakes), one month calendar (first column is the first day of the week chosen in Preferences, Monday by default; both arrows on the title row, neighbouring-month days dimmed) with the days between tinted gold and start and end days in the selected state (gold border + tint), and a footer with Cancel and Apply. Clicking a day sets From, then To; a click before From restarts. A quick-select shortcut applies at once and closes the flyout; a range typed or picked on the calendars is applied only by Apply, and Cancel, Esc and a click outside discard it. The flyout uses `EqDateRangeFlyoutStyle` (radius-lg elevated surface, no padding, no width or height cap, scrolling disabled) and is the compact single-month picker (about 580 px wide) on every page; there is no two-month variant. **Picker colours (same as dropdowns, both themes):** the flyout surface is `EqDropdownBackgroundBrush`; quick-select items are transparent over it and the active one uses the selected look of every button and selector (2 px gold border + `EqGoldTintBrush`, normal text). Day cells, month arrows and quick-select items share `PickerCellStyle`: hover and press show the 2 px gold `StateBorder` overlay (`EqStateBorderThickness`) with no fill change and no layout shift, per "Button and selector states". Start and end days use the same selected look (gold border + tint, semibold); the days between them get the same fill without a border. Selected days use `EqPickerSelectedDayBrush` (light #F1EFE9, dark #2F2F2C, same as the gold tint), while the border stays the gold selected-state border, so the selection is visible at a glance. `PickerCellStyle` sets `BorderThickness="0"` and a transparent border: the stock Button border was what drew the faint grid lines around every day. Every day cell is rounded (`EqRadiusMd`) so the hover border is rounded too. The cells are built in code, so the picker rebuilds on `Loaded` and `ActualThemeChanged` (brushes are read with `ThemeBrushes` from the theme the control actually shows; reading them before the flyout is in the tree gave dark colours in the light theme). From and To show and accept the app date pattern (`DisplayPreferences.DatePattern`, default dd-MM-yyyy), falling back to the culture format when parsing. Every date picker in the app (Sales and Dashboard) uses this one control, so no page styles it separately. The range model and the shortcuts are `Estoq.Core.Sales.DateRange` / `QuickRange` (pure, tested); the control is reusable by any page with a date filter. There is no "all dates" shortcut: Sales and Movements open on the last 30 days (`QuickRange.Last30Days`) and Clear all returns to it; the clear icon on the date button shows all dates.
- Search: `EqSearchTextBoxStyle` (see "Search fields"), taking the remaining width.
- Clear all: `EqLinkButtonStyle`, visible only when something is filtered or searched; it keeps the sort.
- Sorting, filters and search run in the database query before rows load on scroll; the table reads one page of 25 at a time ([[data-layer]], "Paging").

## Detail pop-up pattern

The standard way to show the details of one table row. Used by [[inventory]] (product), [[sales]] (sale) and [[movements]] (stock movement). Not the F1 to F4 pop-ups: those are framed, dimmed and modal (see Pop-up pattern above).

- Use it when a list page needs a read-only look at one row without leaving the page. Use a framed pop-up when the user has to fill in or complete something.
- Card: `EqDetailPanelStyle` (a Border on `EqCardStyle`), 460 px wide, 20 px padding, right-aligned, above the page (`Canvas.ZIndex` 2), collapsed until used. It spans the full height of the page content area, from the title row to the bottom: place it in the page's root grid with `Grid.Row="0"` and `Grid.RowSpan` over every row. No scrim, no dimming; the table stays visible and usable beside it.
- Motion: slides in from the right and out to the right in 100 ms, cubic ease in and out, fading with it. Changing rows while it is open does not move it.
- Open and close: a single click on a row opens it. A click on another row switches it. A click on the open row, the close button (X, top right of the header) or anywhere outside the card closes it. Clicks on buttons never count as outside clicks. Row buttons (menu) never count as row clicks.
- The open row is highlighted with `EqGoldTintBrush` and the highlight clears on close.
- Tables inside a detail pop-up have no header row: this is the only exception to the table standard (Tables). Rows still use the shared row, band and cell styles with fixed column widths.
- Content is the page's own: header with title and close, then scrolling body, optional footer actions. Keep it read-only apart from action buttons.
- Scrolling body: the `ScrollViewer` gets `Padding="0,0,16,0"` so the scroll bar has its own gutter at the card's right edge and never covers text or table columns.
- Adding one to a new page:
  1. The row view model exposes `IsSelected`; the page view model exposes `HasDetail`, `ToggleRow(row)` and a `CloseDetailCommand` that clears the selection.
  2. In the page root grid (`Background="Transparent"`, `Tapped="OnPageTapped"`) add the card: `<Border x:Name="DetailPanel" Grid.Row="0" Grid.RowSpan="N" Style="{StaticResource EqDetailPanelStyle}">` with `<CompositeTransform x:Name="DetailTransform" />` as its `RenderTransform`.
  3. Rows: `Tapped="OnRowTapped"` on the row grid, a gold tint border bound to `IsSelected`.
  4. Code-behind: create `new DetailPanelController(DetailPanel, DetailTransform)` after `InitializeComponent`, call `Set(show, animate)` when `HasDetail` changes (`animate: false` on first show), and in `OnPageTapped` close when `IsClosingTap(source, this)` is true. `Controls/DetailPanelController` owns the slide and the tap rules; never copy them.

## Confirm button morph (CPT24)

Used by the F1 sale confirmation ([[point-of-sale]]), the F3 Stock adjustments confirmation ([[stock-adjustments]], `AdjustmentConfirmPhase`, same wiring in `ShellPage.xaml`) and the F2 Add product confirmation ([[add-product]], phases in `ProductConfirmPhase`, wired in `ShellPage.xaml`: Confirm, check, "Add another product"; Cancel becomes Close; Esc steps back via `PopupViewModel.Close`); the F4 Returns confirmation ([[returns-and-voids]], `ReturnConfirmPhase`, `Views/Returns/ReturnConfirmOverlay`: Confirm, check, "New return"; Cancel becomes Close; Esc steps back via `ReturnsViewModel.TryStepBack`); reuse it for any "confirm, then what next" overlay. One primary button holds stacked layers in a Grid, so its width never changes; each layer has an `OpacityTransition` of 100 ms and is shown with `PosBindings.Fade(phase)`: label ("Confirm sale"), check mark (shown while saved, about 0.7 s), next action ("New sale"). Cancel holds two layers the same way (Cancel, Close). A secondary button ("Reprint receipt") appears in the final phase and fades in one tick later (`ActionsReady`). The phases are a view-model enum (`SaleConfirmPhase`); the view handles the click by phase. Ordinary button states apply ([[#Button and selector states]]).

## Button and selector states

**This is the default way to build every button, chip, tile, toggle, card button and selector.** Copy it; do not invent a variant or rely on a stock template (stock hover and checked looks are grey or solid accent and break the standard).

### Behaviour

| State | Border | Fill | Text |
|---|---|---|---|
| Rest | 1 px `EqBorderBrush` | its normal surface | normal |
| Hover | 2 px `EqGoldBrush` | unchanged (border only) | normal |
| Pressed | 2 px `EqGoldBrush` | `EqGoldTintBrush` | normal |
| Selected | 2 px `EqGoldBrush` | `EqGoldTintBrush` (`EqSelectedOverlayBrush` when drawn over content) | normal, never a solid gold fill |
| Disabled | rest | rest, `Opacity` 0.4 | normal |

Hover is the border alone. Selected is hover plus the gold tint. Pressed looks like selected. Hover never moves, resizes, scales or changes the label or content of the control or anything around it: no pop, no growth, no neighbour shift.

### How to build it

1. **Thickness and brush:** the 2 px is always `{StaticResource EqStateBorderThickness}` (`Themes/Tokens.xaml`), gold is `EqGoldBrush`. Never a literal. A 1 px stroke on a rounded corner renders jagged; 2 px antialiases smoothly.
2. **Button or toggle with a resting border** (the usual case): keep `Root` with the 1 px `EqBorderBrush` border and never change its thickness. Add a `StateBorder` after the `ContentPresenter`, and let the states only switch its opacity:

```xml
<Grid x:Name="Root" Background="{ThemeResource EqSurfaceBrush}" BorderBrush="{ThemeResource EqBorderBrush}"
      BorderThickness="1" CornerRadius="{StaticResource EqRadiusMd}">
  <VisualStateManager.VisualStateGroups>
    <VisualStateGroup x:Name="CommonStates">
      <VisualState x:Name="Normal" />
      <VisualState x:Name="PointerOver">
        <VisualState.Setters>
          <Setter Target="StateBorder.Opacity" Value="1" />
        </VisualState.Setters>
      </VisualState>
      <VisualState x:Name="Pressed">
        <VisualState.Setters>
          <Setter Target="StateBorder.Opacity" Value="1" />
          <Setter Target="Root.Background" Value="{ThemeResource EqGoldTintBrush}" />
        </VisualState.Setters>
      </VisualState>
      <VisualState x:Name="Disabled">
        <VisualState.Setters>
          <Setter Target="Root.Opacity" Value="0.4" />
        </VisualState.Setters>
      </VisualState>
    </VisualStateGroup>
  </VisualStateManager.VisualStateGroups>
  <ContentPresenter HorizontalAlignment="Center" VerticalAlignment="Center" />
  <Border x:Name="StateBorder" BorderBrush="{ThemeResource EqGoldBrush}" BorderThickness="{StaticResource EqStateBorderThickness}"
          CornerRadius="{StaticResource EqRadiusMd}" Opacity="0" IsHitTestVisible="False" />
</Grid>
```

   It overlays the resting border inside the control's bounds, so the size and the content never change. Use the same `CornerRadius` as `Root`. Never set `Root.BorderThickness` in a state and never compensate with margins.
3. **Toggles (checked state):** also set `StateBorder.Opacity` 1 and `Root.Background` `EqGoldTintBrush` in `Checked`, `CheckedPointerOver` and `CheckedPressed`. Do not hand-write this: inherit `EqChoiceToggleStyle` (`Themes/Styles.xaml`) with `BasedOn` and set only size, radius and font (size chips, colour swatches, Return/Exchange, adjustment types).
4. **Border on a separate layer** (chips, tiles, KPI cards draw the border in an empty `Border` behind the content): set `BorderBrush` and `BorderThickness` of that element in the state. Nothing shifts because it holds no content.
5. **Persistent selected border** (selected currency chip, Settings section, KPI filter, active date filter): same brush and thickness, tint behind the content (`EqGoldTintBrush`) or, when the overlay sits above the content, the translucent `EqSelectedOverlayBrush` (an opaque tint above content hides it). Selected text stays `EqTextBrush`, never `EqOnGoldBrush`.
6. **Controls that rest without a border** (Settings section list, `SettingsNavButtonStyle`): rest at a transparent 2 px border so the state change shifts nothing.
7. **Corner radius** never changes between states. Pills: radius = height / 2 (36 px chips: 18). Cards and tiles `EqRadiusLg`; buttons and fields `EqRadiusMd`.
8. **Motion:** at most 100 ms, and no animation is needed for the border.

### Does not apply

- **Tables:** rows keep their own hover tint and selection tint (see "Tables").
- **Borderless controls** (toolbar and theme buttons, sidebar items): plain `EqHoverFillBrush` hover, no border.
- **Text inputs** (`EqField`) keep a 1 px gold focus border so typed text does not shift. Keyboard focus rectangles stay the platform default.
- **Primary gold button:** its own hover fill (`EqGoldHoverBrush`).

### Reference implementations

`Themes/Styles.xaml`: `EqSecondaryButtonStyle`, `EqRoundIconButtonStyle`, `EqChoiceToggleStyle`, `EqChipButtonStyle`, `EqStepButtonStyle`, `EqModeToggleStyle`. `Views/PointOfSale/PointOfSaleView.xaml`: `PosPaymentMethodButtonStyle`. `Views/InventoryPage.xaml`: KPI cards.

## Localisation

- Text lives in `Resources/Strings.resx` (English, neutral) and `Strings.es.resx` (Spanish); keys are `Area_Name`. Every key exists in both files.
- XAML: `{x:Bind services:Loc.Get('Key')}`, evaluated once when a page is built. View models: `ILocalizer` (`localizer["Key"]`, `Format`), refreshed on `LanguageChanged`.
- **One language for the whole app (CPT40):** there is no per-person language. The app starts in the store language (`Localizer` reads the remembered store language), sign-in does not change it, and only saving a new Store language in Settings switches it. Settings > Preferences has no Language group. The shell built ahead during sign-in therefore never has to be thrown away for a language mismatch. The `language` column of `dummy_user_preferences` is kept but ignored.
- A language change rebuilds the page that offers it (the wizard) instead of rebinding every label; screen state lives in singleton view models so nothing is lost.
- Validation codes from Core map to `Error_<Code>` keys.
- A missing key shows the key itself, so gaps are visible.

## Known gaps

- Tab focus is not trapped inside pop-ups yet.
- Strings of the shell, pop-ups and placeholder pages are still English literals; only the setup wizard is localised.
- Filled icon state for the active nav item not used yet.

## Shortcut hints

Approved standard (CJ, 2026-11-30) for every keyboard-shortcut hint and the pattern for any future helper card (F1 to F4, F8, F12, Ctrl+K, Ctrl+Enter). Code: `Controls/ShortcutHint.cs`, badge `Controls/ShortcutHintBadge.xaml`.

- Add `controls:ShortcutHint.Key="F2"` to the control the key triggers, an action button or the search box, plus `controls:ShortcutHint.Id="inventory-add-product"` (unique per control).
- Never draw a key badge inside a component (button content, pop-up header, table). The old hard-coded badges were removed.
- The badge is a `Popup` under the control, centred on it and kept inside the window; above it when there is no room below. It takes no layout space and no clicks.
- It shows for 3 seconds, fades in and out in 100 ms (`PopMotion.Fade`; instant when Windows animations are off), then closes.
- Once per login: each hint (key plus id) shows once, tracked against the signed-in session. Page navigation, refresh or reopening a pop-up never repeats it; signing in again (including after Log out or inactivity) resets it.
- A control inside a hidden pop-up (the point of sale) shows its hint when it first appears on screen, 300 ms after, so slide animations have settled.
- Look: chip colours (elevated fill, 1 px border, semibold, `EqFontXs`) with squared, rounded corners (`EqRadiusSm`), 85% opacity, touching the control edge (no gap).
- Windows also draws its own key tooltip on any control that owns a `KeyboardAccelerator` (the stray "F1" or "Esc" cards on hover or click). Set `KeyboardAcceleratorPlacementMode="Hidden"` on every such control (pages, close buttons, buttons, the search box) so the shared hint is the only one.
- Key names are not localised. Put the key in the tooltip text where it helps; button labels carry no key.
