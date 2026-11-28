# Changelog

## [Unreleased]

### Added
- Desktop app: an "Insights API" group with one page for every operation of the Elexon Insights API (326), listed by spec tag with search by dataset code, path or summary. Each page shows the endpoint, the request URL, the spec's description and provenance, a parameter bar built from the spec (date and time pickers, settlement period 1-50, enumerations, BM unit search, lists), the rows with the API's own column names in schema order, and export of the response as published (JSON) or the API's own CSV. Pages fetch when opened and on refresh only.
- A catalog of every API operation (`Insights/ApiCatalog.json` in the core library) generated from the OpenAPI document by the new `ElexonConsole.CatalogGen` tool, and a data-source interface for the generated pages that keeps each raw response with its URL, fetch time and status.
- Tests: `ElexonConsole.Core.Tests` checks that the catalog covers every operation of the spec and builds a valid request from the defaults of every operation, including clock-change days; CI runs it.
- Desktop app: automatic charts on the generated Insights API pages. A line over time (steps for settlement-period data), one series per category (fuel type, PSR type, interconnector, boundary, BM unit, ...) for the eight largest with the rest named, or bars for a single time or a snapshot by category; a PLOT selector picks the numeric column. Settlement day and period are placed on the UK settlement calendar (46 and 50 periods on clock-change days). Large responses are downsampled for drawing (peaks kept) while the table keeps every row; pages with nothing to chart say why in one line. On short windows the chart sits beside the table.
- Core: `ResponseShape` (column roles and time axis of any response) and `AutoChart` (chart data), toolkit-free, and a recorded-response source used by the tests and the desktop smoke test.
- Tests: shape classification of every catalog operation and charts of recorded real responses (`ElexonConsole.Core.Tests/Fixtures`), including both clock-change days; `--smoke` now also draws the pages that have a recorded response, offline.
- Desktop app: curated Insights API pages (`Insights/InsightsViews.json`). Every page opens on a window sized to the operation's volume and inside its documented limit (for example BOALF 2 hours, weekly availability evolution by total instead of 480,000 rows, settlement reports and settled data far enough back to have data). Parameters the live API requires although its spec does not say so are added or marked required, with an amber "Spec mismatch" note on the page.
- Desktop app: curated charts for the main datasets: stacked generation mix for FUELINST, FUELHH, AGPT, AGWS and DGWS (exports and pumping below zero), frequency reference lines, one dot per contract for SO-SO prices and per action for DISBSAD, one dataset at a time (SHOW picker) for the dynamic data endpoints whose datasets have different units, loss-of-load forecasts by horizon; bars are no longer drawn when several rows share a category.
- Tests: every curation entry names real operations, parameters and columns, every default window is inside the operation's documented limit, the spec corrections are applied, and the curated charts of recorded responses (three more recorded: SO-SO prices, dynamic data, loss-of-load evolution).
- Desktop app: favourites. A star on every Insights API page and every Mark's View page adds it to a FAVOURITES group at the top of the Insights API list; kept in `favourites.json` in the data folder and restored on start (an unreadable file is set aside as `favourites.json.bad`).
- Desktop app: an "API changes" page that compares the app's catalog with Elexon's current OpenAPI document, downloaded only when CHECK FOR API CHANGES is pressed (or a saved copy): operations added and removed, and parameters and response columns added, removed or changed. `ElexonConsole.CatalogGen -- --diff` prints the same report for a maintainer before regenerating the catalog.
- Desktop app: HELP on every generated page shows the spec's description of the operation, each parameter and each response column (name, type, description) and the page's notes (default window, spec mismatches), with the spec's HTML and markdown shown as plain text.
- Tests: the spec diff on two small test specs, plain-text rendering of spec descriptions, help for every operation, and loading and saving favourites including a missing or corrupt file; `--smoke` also checks the favourites list, the help panel open and the API changes page (no download).

### Changed
- Desktop app: empty Insights API results name the values that were asked for and why the data may be empty; HTTP errors add a line on what the status usually means; search opens the first match with Enter and clears with Esc; the BM unit box says when the unit list has not loaded yet.
- The spec-to-catalog generator moved into the core library (`SpecCatalogGenerator`) so the app can read a newer spec on request; the catalog it writes is unchanged.
- The desktop app's existing pages are grouped under "Mark's View", unchanged.
- The local API definition was refreshed (2026-11-28): 8 new SAA Market Reports operations, 28 changed; see `spec/README.md`.
- Desktop app design pass: one type scale and one spacing scale used by every page, every page fills the window (tables scroll inside their card), one table style with right-aligned monospace figures, thin ticked GridSim-style dials, charts without a second inner frame, Fluent controls restyled to the dark theme with a cyan accent, loading and error text inside the cards, and `--smoke --shots` renders all 22 pages and fails on text off the type scale.
- The console High price screen now uses the shared report code in the core library; its output is unchanged.
- The API client, feeds, history, alerts, beep queue and calculations now live in a shared `ElexonConsole.Core` library (BCL only); the console app keeps the rendering and input and behaves as before.

### Added
- Financials: a FINANCIALS tab in the desktop app and screen 20 (`gf`) in the console (glossary moves to 21): balancing spend today so far (indicative EBOCF offers + bids + DISBSAD) against yesterday, the 7-day average and the month, an end-of-day ESTIMATE with a range from a historical profile, cumulative and per-half-hour charts, hourly system-price candles with accepted volume, a watchlist of units, fuel aggregates, and the Per meter day totals (shared code). Earlier days are backfilled gently and cached in `fin/`.
- Batteries (BESS): a BESS tab in the desktop app and screen 19 (`ge`) in the console (glossary moves to 20) showing battery units charging and discharging now, the fleet's scheduled MW through the day, MWh in and out, and an estimated state of charge per unit and for the fleet with its feasible range. Units are found by a documented rule with include/exclude lists and assumptions in `bess.json`; MW are scheduled (PN with accepted BOALF levels), not metered; the day is written to `bess/` CSVs.
- Desktop smoke screenshots no longer exhaust native memory: each rendered bitmap is disposed straight away.
- Desktop app `ElexonConsole.Gui` (Avalonia) with a left page list, status footer and alert badge, with a page for every console screen (22 pages in five tab groups, Market landing page) plus tagging with the same snapshot CSVs and export, styled after the GridSim Avalonia app; charts and dials are drawn with Avalonia's own primitives and the beep settings are shared with the console app through alerts.json.
- High price screen: a shorter table, running totals for the day and the current half-hour (MWh, cost, volume-weighted average, highest, units, offers against bids, top units, share of generation), two dials and a headline sentence; unit names fall back to lead party and fuel when the reference name is just the unit id; `--test-volume` for the smoke test.
- High price screen (`gx`) and alert: acceptances priced at or above a threshold (default £500/MWh, `--high-price-threshold`) with a red badge, the station name and price, volume once settled, and a beep code of 2 beeps, a pause, then one beep per £500 (`--high-price-step`); each acceptance sounds once across restarts, beeps are queued off the display thread, and `--test-price <n>` shows the pattern as text.
- Flows screen: net import or export per interconnector with signed flow bars, and a carbon intensity estimate from FUELINST with fixed per-fuel factors (labelled an estimate, not validated; factors and source documented in the README).
- Forecasts screen: wind and solar actual (B1630) against the day-ahead forecast (B1440) and WINDFOR, with live error; national and transmission demand outturn against the first and latest NDF/TSDF forecast, with error.
- Price stack screen: the settlement stack (ISPSTACK) for any half-hour, the actions that set the price marked, each linked to its BOALF acceptance, with Enter to open the unit.
- Unit detail now shows indicative cashflows (EBOCF) alongside the planned output (PN), bid and offer prices (BOD), limits and acceptances, and any unit can be opened by id with `u`.
- Peak screen: Triad and peak watch from the day-ahead and 14-day demand forecasts, the indicative peaks so far this season and the margin forecasts.
- Services screen: QAS volumes, DISBSAD actions by service, unit dynamic parameters and ramp rates. Dynamic containment, regulation and response data are not in the Insights API and are not shown.
- Alerts for frequency outside the band, new system warnings, price spikes, negative net imbalance and low margin, with terminal bell, log lines, a footer badge, an Alerts screen and configurable thresholds.
- History and replay: one CSV snapshot a minute to `history/`, a Replay screen to scrub back through it, and `--offline` to browse it with no network.
- A tag now also saves the frequency, balancing, price and generation data around it, completing it with the full export once the window has passed (`--no-tag-export` to skip the download).
- Compare screen: today against yesterday or the same weekday last week for system price, national demand and wind.
- Health screen and footer indicator: Elexon health endpoint status, request and rate-limit counts, and the age of the last fetch per feed.
- Screens beyond the first ten are reached with `g` then a letter, and Tab and Shift+Tab cycle through all screens.

## [0.1.0] - 2026-11-27

### Added
- Live terminal dashboard for GB grid frequency, generation mix, balancing, prices and notices from Elexon Insights.
- Eight screens: dashboard, assets, markets, settlement, grid reference, notices, gauges and per-meter costs.
- Tagging, raw capture store and export of the data around a tagged moment.
- Windows installer (Inno Setup, per-user, self-contained), Authenticode-signed.
