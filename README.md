# ElexonConsole

[Documentation wiki](https://github.com/MarkS0485/ElexonConsole/wiki) · [Releases](https://github.com/MarkS0485/ElexonConsole/releases) · [Security](SECURITY.md) · [Contributing](CONTRIBUTING.md)

A live, auto-refreshing terminal dashboard for Great Britain's electricity grid, powered by the public Elexon
Insights (BMRS) API. Watch grid frequency, generation, balancing activity and market prices, or tag a moment
and export the surrounding data. The dashboard labels its calculated transmission inertia estimate.
An acceptance's offer/bid direction is shown once Elexon publishes its settled BOAV volume.

## Quick start

Install the [.NET 10 SDK](https://dotnet.microsoft.com/download/dotnet/10.0) and open a UTF-8 terminal with
at least 200 columns and 50 rows. The dashboard requires internet access to Elexon Insights. The API is public
and requires no key.

From the repository root:

```sh
dotnet build ElexonConsole.slnx -c Release
dotnet run -c Release --project ElexonConsole
```

## Windows installer

Run `ElexonConsole-<version>-win-x64-Setup.exe`, then open **ElexonConsole** from the Start menu.
Setup installs for the current user and includes the .NET runtime.

Releases are Authenticode-signed with a self-signed certificate (`CN=GridSim`, thumbprint
`86DD43B731D2B8A5133972F7B7C91C0FDA8EB721`). The signature proves the file is unchanged since signing; Windows
SmartScreen can still warn because no public certificate authority vouches for the certificate. To check a download:

    Get-AuthenticodeSignature .\ElexonConsole-0.1.0-win-x64-Setup.exe | Format-List Status, SignerCertificate

The signer thumbprint must match the one above (Status reads `UnknownError` unless you trust the certificate).

To build setup locally, install Inno Setup 6.3 or later and run `.\installer\build.ps1` from the
repository root in PowerShell. The executable is written to `artifacts/installer/`.
Pass `-Version 1.2.3` to set its version.

## Development

Open `ElexonConsole.slnx` in Visual Studio, or open the repository folder in VS Code and install
the recommended C# Dev Kit extension for IntelliSense. Builds emit `ElexonConsole.xml` with the
XML documentation used for IntelliSense.

`ElexonConsole.Core.Tests` (xUnit, no network) checks the Insights API catalog against the spec and builds a request
from the defaults of every operation: `dotnet test ElexonConsole.slnx -c Release`.

GitHub Actions builds, runs the tests and smoke-tests the CLI on Windows and Linux for pull requests and pushes to
`main`. The Windows installer workflow runs on version tags such as `v1.2.3` or on manual dispatch
and uploads setup and the corresponding source archive as a workflow artifact.

## Run

    run.cmd                                            # Windows: maximised Windows Terminal if present, else this console
    run.ps1 -Fullscreen                                # true full screen in Windows Terminal
    dotnet run -c Release --project ElexonConsole      # any terminal

The layouts are designed for 240x65 cells and use more room when there is more. Below 200x50 a message asks you to
enlarge the window (F11 or Alt+Enter for full screen). The size is re-measured on every frame and on resize. Under
conhost the app tries to maximise its own window; Windows Terminal is launched maximised by `run.ps1`.

Smoke tests (fetch once, print a static render, exit):

    dotnet run --project ElexonConsole -- --once                      # dashboard
    dotnet run --project ElexonConsole -- --screen 2 --unit T_MOWEO-1 # a screen; --unit on 2, --date/--period on 4 and 11
    dotnet run --project ElexonConsole -- --screen 4 --date 2026-11-25 --period 20 --size 240x65
    dotnet run --project ElexonConsole -- --screen 11 --date 2026-11-26 --period 36   # price stack for one half-hour
    dotnet run --project ElexonConsole -- --offline --once                          # replay screen from recorded history, no network

## Screens

Number keys 1-9 and 0 switch to the first ten screens, `g` then a letter reaches the rest (shown in the tab bar, for example `gs` for the price stack), Tab and Shift+Tab cycle,
and `?` opens the glossary (plain English to Elexon dataset names); arrows, PgUp/PgDn, Home/End move; Enter drills in; Esc goes back. `q` quit, `r` refresh
now, `t` tag now. Every screen shows its as-of time and source. Text is truncated with an ellipsis, never wrapped.

| Screen | Contents | Endpoints (under https://data.elexon.co.uk/bmrs/api/v1) |
|---|---|---|
| 1 Dashboard | frequency, generation mix, balancing, wind curtailment, demand and price, live acceptance ticker, margin and notices | `system/frequency` (15 s), `datasets/BOALF/stream` (15 s), `balancing/settlement/acceptance/volumes/all/{offer\|bid}/{date}/{period}` (60 s), `datasets/FUELINST`, `demand/outturn`, `balancing/settlement/system-prices/{date}[/{period}]`, `datasets/SYSWARN` (30 s), `forecast/system/loss-of-load`, `forecast/margin/daily`, `reference/bmunits/all` |
| 2 Assets | generation BM units from the reference list; `f` cycles fuel, `/` searches, `c` clears; PN, MEL, MIL now and acceptances today. Enter opens a unit: PN trace, BOALF acceptances with direction, settled BOAV volumes, BOD prices for the current period, MEL/MIL | `reference/bmunits/all`, `balancing/physical/all?dataset=PN` (60 s), `datasets/MELS/stream` and `datasets/MILS/stream` (5 min), per unit on demand and cached 60 s: `balancing/physical`, `balancing/bid-offer`, `datasets/MELS`, `datasets/MILS` |
| 3 Markets | MID price and volume per provider, system sell/buy price and NIV per period, three bar charts | `balancing/pricing/market-index`, `balancing/settlement/system-prices/{date}` |
| 4 Settlement | per-period table: SSP, SBP, NIV, offer/bid BOAV totals, DISBSAD count/cost/volume, NETBSAD volume adjustments, acceptance counts; Enter drills into a period's acceptances; `[` and `]` change day | `.../system-prices`, `.../acceptance/volumes/all/...`, `datasets/DISBSAD/stream`, `datasets/NETBSAD/stream`, `datasets/BOALF/stream` |
| 5 Grid | Elexon's reference structure only: fuel types (BMU counts, capacities), interconnectors and BM units carrying an interconnectorId, GSP groups, lead parties, BMU type codes and id prefixes. No maps, no topology. The spec gives no definitions for type codes, so none are shown | `reference/bmunits/all`, `reference/interconnectors/all` |
| 6 Notices | today's SYSWARN in full, REMIT unavailability messages (latest 40 of the last 24 h), LOLPDRM and daily margin in full | `datasets/SYSWARN`, `remit/list/by-publish`, `remit?messageId=..`, `forecast/system/loss-of-load`, `forecast/margin/daily` |
| 9 Flows | net import or export per interconnector with signed flow bars, today's energy per link and a net-flow chart; carbon intensity estimate (see below) | `datasets/FUELINST` (INT* fuel types, via the 60 s inertia poll, no extra request) |
| 0 Forecasts | wind and solar actual against the day-ahead forecast with live error; national and transmission demand outturn against the first and latest forecast with error | `generation/actual/per-type/wind-and-solar` (AGWS, B1630), `forecast/generation/wind-and-solar/day-ahead` (DGWS, B1440), `forecast/generation/wind` (WINDFOR), `forecast/demand/day-ahead/earliest` and `/latest` (NDF, TSDF), `demand/outturn` (INDO, ITSDO); 5 min while open |
| gs Stack | the settlement price stack for one half-hour: which accepted bids or offers set the marginal price, linked to their BOALF acceptance; left/right change half-hour, `[` `]` change day, `o` other side, `a` removed rows, Enter opens the unit | `balancing/settlement/stack/all/{bid\|offer}/{date}/{period}` (ISPSTACK), `balancing/settlement/system-prices`, `balancing/acceptances/{acceptanceNumber}`, today's BOALF feed |
| gp Peak | Triad and peak watch: the season's top three days so far, forecast half-hours flagged likely or close, 14-day outlook | `demand/peak/indicative`, `demand/peak/triad`, `forecast/demand/day-ahead`, `forecast/demand/daily` (NDFD, TSDFD), the margin feed (LOLPDRM, OCNMFD2) |
| gb Services | balancing services volume (QAS), non-BM service actions by service (DISBSAD), unit dynamic parameters and ramp rates | `balancing/nonbm/volumes`, `datasets/DISBSAD/stream`, `balancing/dynamic/all`, `balancing/dynamic/rates/all` (quota limited, polled every 5 min while open) |
| ga Alerts | thresholds in force, alerts active, log of everything raised; `m` mutes the bell, `x` clears the log | none (reads the live feeds) |
| gr Replay | scrub back through recorded snapshots with no network: left/right one snapshot, PgUp/PgDn ten, up/down an hour, `[` `]` day, `l` newest | local `history/*.csv` |
| gc Compare | today overlaid on yesterday or the same weekday last week for system price, national demand and wind; `d` yesterday, `w` last week, left/right a day further or closer | `balancing/settlement/system-prices`, `demand/outturn`, `generation/actual/per-type/wind-and-solar` |
| gh Health | Elexon health endpoint status and latency, requests made, 429 and 5xx counts, and per feed the age of the last success, last attempt and newest data | `health` (once a minute, never retried) |
| gx High price | a short newest-first table (local and UTC time, BM unit, station name, offer or bid, £/MWh, MWh, beeps triggered, a red HIGH OFFER or HIGH BID badge) of acceptances whose accepted price, by size, is at or above the threshold; below it running totals for the day and the current half-hour, a headline sentence and two dials. `+` `-` change the threshold by £100, `[` `]` the step, `m` mutes | `balancing/settlement/acceptances/all/{date}/{period}` (bid and offer prices of the acceptance's pairs; whole day on the first poll, then the latest two periods every 30 s), today's BOALF and BOAV feeds, FUELINST, `reference/bmunits/all` |
| ge Batteries (BESS) | battery units charging and discharging now, the day's scheduled MWh in and out and an estimated state of charge per unit and for the fleet (see Batteries below) | `datasets/PN/stream` for the battery units (about four calls every 5 minutes while the screen shows), today's BOALF feed, `reference/bmunits/all` |
| gf Financials | balancing spend today so far against yesterday, the 7-day average and the month, the end-of-day ESTIMATE with its range, the top units by spend, and the day totals of the Per meter screen (see Financials below) | `balancing/settlement/indicative/cashflows/all/{offer|bid}/{date}/{period}`, `datasets/DISBSAD/stream`, system prices, the Per meter day download |

Fetches are incremental from the newest record seen, with an overlap, de-duplicated on the exact published JSON text.
A failed refresh keeps the last good data (grey) and shows the error; 429/5xx are retried with exponential backoff.
Settlement time is UK local (Europe/London): period = 1 + minutes since local midnight / 30, so 46/50 periods on
clock-change days.

How numbers are computed: acceptances are distinct (BM unit, acceptanceNumber) with acceptanceTime since UK-local
midnight. Offer/bid direction and volumes come from BOAV (offer is +, bid is -). "Level change" is levelTo minus
levelFrom as published. Wind curtailment is the sum of BOAV bid volume for BM units whose Elexon reference fuel type is
WIND (volume only, no cost).

## More screens and gauges

* **[7] Gauges**: twelve dials, meters and lamps built from published values: frequency dial, rate of change of frequency
  (15 s data), generation donut, low-carbon share (wind, nuclear, hydro and biomass are counted, listed on screen), interconnector
  balance bar, balancing activity speedometer against today's average, system price and demand against today's range, margin lamp
  (rule printed on screen), time in the normal frequency band, inertia estimate, prices and imbalance. The best of them are also on the dashboard.
* **[8] Per meter**: published money values divided by an assumed number of household meters
  (`--meters`, default 27,000,000). Items: indicative cashflows for accepted offers and bids (from `balancing/settlement/indicative/cashflows/all/...`),
  wind farms' bids, other balancing adjustments (DISBSAD cost), NETBSAD price adjustments, and two plain arithmetic lines (net imbalance x system sell price;
  market index price x national demand x 0.5 h). Each shows total, per meter today, per half-hour, and simple projections (today's average x half-hours in a
  day, x 30, x 365; not forecasts). Charts: net cashflow per half-hour, running total per meter, balancing cost per MWh of demand; plus the largest net
  receivers and payers by unit and the largest single cashflows. Cashflow signs are as Elexon publishes them. Not published, so not shown:
  an imbalance cashflow and a constraint cost.
* **Transmission inertia (dashboard and gauges)**: the one calculated estimate in the app, labelled "Estimate (GridGlass method)". For each spinning fuel,
  H x MW / 0.9 / 1000, summed, in GVA·s, with H in seconds: nuclear 4.5, coal 4.0, gas CCGT 5.0, gas OCGT 3.0, biomass 4.0, hydro 3.0, pumped storage 3.0;
  wind, oil, other and interconnectors count as zero. Ported from GridGlass `Models/FuelMix.cs` lines 22-27, 59 and 73-74 and `Models/Fuels.cs` lines 22-48.
* Every chart has a labelled Y scale with units (max, mid, min) and an X axis of times; money is shown as £ (for example £84.20/MWh, -£12.50/MWh,
  £1.23m). CSV exports name money columns with units (for example `price_gbp_per_mwh`, `cost_gbp`) and keep the values numeric.

## Flows, carbon, forecasts and peaks

* **Interconnectors**: FUELINST publishes one signed MW reading per link every 5 minutes (positive is import into GB). The Flows screen draws a bar either side of a
  centre line scaled to each link's largest flow today, and adds each link's energy today (its readings times the time between them).
* **Carbon intensity (estimate, not validated)**: sum of generation (and imports above zero) times a fixed gCO2/kWh factor per fuel, divided by that total, from
  FUELINST. Factors are Table 1 of the *Carbon Intensity Forecast Methodology* (National Grid ESO with the University of Oxford, January 2021,
  github.com/carbon-intensity/methodology): biomass 120, coal 937, gas CCGT 394, gas OCGT 651, oil 935, other 300, hydro 0, nuclear 0, wind 0, solar 0, pumped storage 0;
  imports France about 53 (IFA, IFA2, ElecLink), Netherlands 474 (BritNed), Belgium 179 (Nemo), Ireland 458 (Moyle, East-West, Greenlink). Norway (NSL) and Denmark (Viking)
  are not in that table and use the "other" factor, 300, as an assumption. Exports are excluded. FUELINST is transmission-metered only, so embedded wind and solar are
  missing and the estimate reads higher than a figure that includes them. No transmission-loss correction. The same estimate is recorded in the history.
* **Forecast error**: actual minus forecast (positive = more than forecast). Wind and solar actuals (B1630) include estimated embedded generation and are published a few hours late;
  the live comparison is therefore also shown between metered wind (FUELINST) and the WINDFOR forecast, which cover the same wind farms. For demand, "first forecast" is the
  earliest NDF/TSDF published for that half-hour and "latest" the last one before it.
* **Price stack**: in the settlement stack a non-zero PAR-adjusted volume marks the actions whose prices are averaged into the system price. The offer stack sets it when net imbalance is
  positive, the bid stack when negative; offers are ranked most expensive first, bids cheapest first. The volume-weighted average of the PAR rows is shown as indicative next to the
  published system price. Rows link to BOALF by BM unit and acceptance number.
* **Triad and peak watch**: Triad is the three highest half-hourly transmission system demand peaks of the winter (November to February), on different days at least 10 clear days apart.
  The screen applies that rule to Elexon's indicative operational daily peaks, and flags a forecast half-hour as *likely* when it would enter the top three, or *close* when it is within 97% of the
  third; close becomes likely when the derated margin for that half-hour is at or below the low-margin threshold (default 3,000 MW). It is an indication from published forecasts, not the official determination.
* **Balancing services**: Elexon Insights has no dynamic containment, regulation or response product data. The Services screen uses the closest published sources: QAS volumes (published about two
  weeks after the day, so the newest day found is shown), DISBSAD actions by service, and the BM units' dynamic parameters (SEL, SIL, MZT, MNZT, MDV, MDP, NTB, NTO, NDZ) and ramp rates.

## Alerts

The live display checks the feeds about every two seconds. An alert is raised when its condition becomes true and cleared when it stops; a new alert is written to `ElexonConsole.log` and `alerts.log`
in the data folder, shown in the footer, and rings the terminal bell (at most once per kind per cooldown).

| Alert | Fires when | Default | Option |
|---|---|---|---|
| Frequency | any reading outside the band | 49.8 to 50.2 Hz | `--alert-freq-low`, `--alert-freq-high` |
| System warning | a new SYSWARN is published | any | none |
| Price spike | the higher of system sell and buy price is at or above | £300/MWh | `--alert-price` |
| Negative NIV | net imbalance volume is at or below | -500 MWh (0 flags any negative) | `--alert-niv` |
| Low margin | lowest derated margin in the next six half-hours is at or below | 3,000 MW | `--alert-margin` |

| High price acceptance | an acceptance's accepted price, by size, is at or above | £500/MWh | `--high-price-threshold`, `--high-price-step` |

Beep code for a high price acceptance: 2 beeps, a pause, then one beep for each step of price (default £500, `floor(price / step)`, at least one). So £499 is silent, £500 to £999 is 2 + 1, £1000 is 2 + 2, £1699 is 2 + 3 and £2500 is 2 + 5.
Each acceptance (by settlement date, BM unit and acceptance number) sounds once; the keys are kept in `high-price-seen.tsv` in the data folder so a restart never repeats them, and acceptances more than 30 minutes old found on a first load are listed with 0 beeps.
Beeps are about 150 ms with 100 ms gaps and a 600 ms pause, played one code after another on a background task (at most 12 wait; the oldest is dropped when more arrive), so the display and polling never wait.
`Console.Beep` is used on Windows and the BEL character elsewhere or if it fails. Nothing sounds with `--no-bell`, when muted (`m`), in replay (`--offline`) or in one-shot renders. The alert also goes to `alerts.log`, the footer badge and the Alerts screen.
The accepted price is the highest offer price (or largest-magnitude bid price) among the pairs listed for the acceptance, because BOALF does not say which pair was used. Direction comes from BOAV when settled, otherwise from the level change (marked `*`).
Check the pattern without a speaker: `--once --test-price 1699` shows the High price screen with a simulated acceptance, its pattern as text and a PASS/FAIL table for 499, 500, 999, 1000, 1699 and 2500.

### High price totals, dials and headline

Everything is for acceptances whose price, by size, is at or above the threshold, and is recomputed on every refresh. Volumes are the settled BOAV volume for that acceptance and half-hour where published; otherwise an estimate
from the acceptance's BOALF segments (the output level above the level it started from, level interpolated linearly, integrated over the half-hour), always marked `*`. BOALF gives output levels, not the difference from the unit's notified plan, so estimates are indicative.

* **Cost** = sum over acceptances and half-hours of |MWh| x |price|, offers and bids both counted by size. **Volume-weighted average** = cost / MWh. **Highest** = largest price by size. Count, distinct units, offers against bids and the top three units by cost are shown for the day (to the end of the current half-hour) and for the current half-hour.
* **Moved MW** = MWh / window hours (window hours = number of half-hours x 0.5). **Total generation** = mean over the same window of the FUELINST generation total, all fuel types except interconnectors; if no snapshot falls in the window the latest earlier one is used; if none exists the figure is `n/a`. **Percent** = moved MW / total generation MW x 100, which equals MWh moved / generation MWh.
* **Headline sentence**: "NESO paid £<avg> per MWh to move just <MW> MW of power, representing an imbalance of <pct>% against the <total generation MW> MW total generation value." It uses the latest half-hour (up to the current one) that has an offer at or above the threshold, offers only (offers are what the system operator pays for): avg = volume-weighted accepted price in that half-hour, MW = MWh in that half-hour / 0.5, total generation = mean FUELINST generation in that half-hour, pct = MW / generation x 100. The window is stated under the sentence. Any missing input shows `n/a`. It states published data, not a cause.
* **Dial A**: the day's pct (high-price MWh as a share of total generation), scaled automatically. **Dial B**: the day's volume-weighted average accepted price, with the threshold marked and green up to the day's mean system sell price.
* **Price caveat**: BOALF carries no price, so the price shown is the highest offer price (largest bid price for bids) among the pairs Elexon lists for the acceptance. If an acceptance reached only a cheaper pair this overstates it, so cost and average are upper-side figures until the settlement stack publishes. Direction is from BOAV when settled, otherwise from the level change (`*`); an acceptance whose direction cannot be told yet is not flagged.
* **Station names**: the reference unit name when it is a real name, otherwise the lead party and fuel type (for example "Uniper UK Limited CCGT"), otherwise the unit id.
* `--once --test-price 1699 --test-volume 40` adds a simulated offer (default 50 MWh) that is included in every total, so the formulas can be checked without the live display; nothing sounds or is saved.

Also `--alert-cooldown <minutes>` (default 5) and `--no-bell`. The same names (`freqLowHz`, `freqHighHz`, `priceSpikeGbpPerMwh`, `nivAtOrBelowMwh`, `lowMarginMw`, `bell`, `cooldownMinutes`, `highPriceThresholdGbpPerMwh`, `highPriceStepGbpPerMwh`)
can be set in an `alerts.json` file in the data folder; command-line options win.

## Financials

All money is indicative and in Elexon's signs, checked against the published volumes: an EBOCF BM unit cashflow is volume x price paid to the unit, so
accepted **offers** are positive (the system pays for more output) and accepted **bids** are mostly negative (the unit pays to cut output; a bid at a negative
price, usually wind, comes out positive). **Spend** = offers + bids + the DISBSAD cost of non-BM balancing actions. It is not BSUoS and leaves out the
imbalance cashflow, NETBSAD adjustments and anything outside these datasets. Today comes from the per-half-hour cashflow endpoints (the newest few half-hours
are re-read on every refresh for revisions); a half-hour with nothing published yet is **pending** and is not counted as zero. Earlier days are cached in `fin/`
once fetched and are not re-read for later settlement runs; on first use the last 7 days (yesterday and the same weekday last week first) and then the rest of
the month are backfilled in the background, one day at a time with a pause between days.

**End-of-day estimate.** Not a forecast of record. Once at least 6 half-hours are published and at least 3 earlier days are cached, a per-half-hour profile is
built (half the same weekday last week, half the 7-day mean), today's spend so far is divided by the profile so far, and the rest of the day is the profile
scaled by that ratio. The range is how far this method was out for the rest of the day on each of the last 7 days (in sample, so it is a guide, not a
confidence interval). A day unlike the last week, or one big event late in the day, will be outside it.

The **Day totals** panel is the Per meter page's totals (same code, `DayMoney.Items`, same cached download) without the per-meter columns. It can differ
from the headline spend by the half-hours one has and the other has not yet fetched.
## Batteries (BESS)

Elexon publishes no battery fuel type and no state of charge, so both are worked out and labelled as such.

* **Which units.** From `reference/bmunits/all`: a transmission (T_) or embedded (E_) unit with fuel type OTHER or blank (so pumped storage `PS`, gas and nuclear are out), export and import capacity both published and within a factor of two of each other, and either battery, BESS or storage in the unit or lead-party name, or a station code ending in B (`T_THURB-1`, `E_ARBRB-1`). In November 2026 this finds about 130 units, 7.3 GW. `bess.json` in the data folder has `include` and `exclude` lists to correct it.
* **MW now and through the day: scheduled, not metered.** Each unit's physical notification (`datasets/PN/stream`, one call per 40 units for the whole day), with accepted BOALF levels replacing it while an acceptance covers the time (the latest acceptance wins). Positive = discharging (export), negative = charging (import). After now the chart shows the notified plan where one has been submitted. Metered output per unit (B1610) is only published about five days later and is not used; FUELINST does not separate batteries.
* **State of charge: an estimate.** Per unit, the day's net energy is integrated minute by minute from the start of the settlement day: charging stores MW x sqrt(RTE), discharging draws MW / sqrt(RTE), so a full cycle loses the round-trip efficiency (default 85%). Energy capacity = rated export MW x duration (default 2 h; `durationHours` and per-unit `unitDurationHours` in `bess.json`). The starting level is unknown, so the estimate starts from the lowest level that never goes below empty, and the range is every start that keeps the path between empty and full. A unit whose swing today is larger than its assumed capacity is flagged and shown as 0-100%. The fleet figure is the sum over units. It ignores auxiliary load, losses inside the half-hour, any activity outside the BM and the previous day; early in the day the range is wide.
* Units with no PN for most of the day so far are counted as 0 MW and named in a note.
## History and replay

While the dashboard runs it appends one snapshot a minute (`--history-interval <s>`, `--no-history` to stop) to `history/yyyy-MM-dd.csv`: plain CSV, one row per snapshot, column names carry units
(`frequency_hz`, `system_sell_price_gbp_per_mwh`, `gen_WIND_mw`, ...). Values are what the feeds already hold, so recording makes no requests. The Replay screen reads the files back; run
`ElexonConsole --offline` to browse them with no network at all (nothing is polled), or `--offline --once --at 2026-11-26T17:30:00Z` for a static render at a time. The raw data stays in `capture/`.

## Store layout

The data folder is `--data <dir>` (default: `ElexonConsole` under the local app-data folder).

    <data>/tags.jsonl                  one line per tag
    <data>/capture/yyyy-MM-dd.jsonl    raw capture, one file per UTC fetch day
    <data>/index/index.json            per settlement date and dataset: record count, periods seen, first/last fetch, full-day flag
    <data>/history/yyyy-MM-dd.csv      one snapshot row per minute (replay screen)
    <data>/tag-data/tag-<n>/           data saved around each tag (see Tagging and export)
    <data>/bess.json                   battery settings: assumed duration and round-trip efficiency, include and exclude lists (written with defaults on first use)
    <data>/bess/bess-yyyy-MM-dd.csv    battery fleet MWh out and in per half-hour so far (scheduled, not metered); bess-units-yyyy-MM-dd.csv per unit with the SoC estimate
    <data>/fin/fin-yyyy-MM-dd.csv      balancing money per half-hour for an earlier day (offers, bids, DISBSAD, spend, SSP, NIV, published flag); fin-units-yyyy-MM-dd.csv per unit and half-hour
    <data>/alerts.log                  raised alerts, tab separated; optional <data>/alerts.json holds thresholds

A capture line is `{"dataset":..,"fetchedUtc":..,"raw":<exactly the JSON Elexon published>}`. Live capture covers
FREQ, BOALF, BOAV, FUELINST, INDO_ITSDO, DISEBSP, SYSWARN, LOLPDRM, OCNMFD2, MID and REMIT (about 25 MB a day, mostly
BOALF); unit drill-downs add PN, BOD, MELS and MILS; the bulk PN/MEL/MIL table is not captured. The Settlement screen
reads a past day from the capture when the index says that dataset is complete for the day (all periods present, or a
full-day fetch that ended after the day did), otherwise it fetches from Elexon and captures the result, which adds
about 35 MB for a past day viewed for the first time. Capture files can be deleted at any time: an index entry whose
capture is gone falls back to Elexon.

## Tagging and export

`t` opens a one-line note (Enter saves, Esc cancels; the display keeps refreshing). Each tag records local and UTC
time, settlement date and period, the note and a window (default 30 minutes before and after; `--before`, `--after`).

    ElexonConsole tags
    ElexonConsole export --tag <n|all> --out <dir> [--data <dir>]
    ElexonConsole export --from 2026-11-26T18:00:00Z --to 2026-11-26T19:00:00Z --out <dir>

A tag also saves the data around it without any further command. At the moment of tagging the app writes what the dashboard already holds for the window so far to
`tag-data/tag-<n>/`: `snapshot-frequency.csv`, `snapshot-acceptances.csv` (BOALF), `snapshot-system-prices.csv` (with net imbalance), `snapshot-generation.csv`, `snapshot-history.csv`, `tag.json`.
Three minutes after the "after" part of the window ends it runs the export below into the same folder, so the folder ends up with the full balancing and frequency data on both sides of the moment. A tag
whose download was still waiting when the app closed is finished the next time it runs. The download is the only extra network use and exists only because you tagged; `--no-tag-export` keeps the snapshot and skips it.
`--once --tag-now "note"` makes a tag after the fetch, for a smoke test.

Export re-downloads FREQ, BOALF, BOAV, FUELINST, INDO/ITSDO, DISEBSP, SYSWARN and LOLPDRM, writes raw JSON plus a flat
CSV per dataset, copies the capture lines fetched within the window plus 5 minutes, and writes `manifest.json` (tag,
note, window, datasets, endpoint URLs, record counts).

## Code layout

`ElexonConsole.Core/` is a class library with no third-party packages and no UI: `Elexon/` client behind `IElexonApi` and hand-written DTOs, `Metrics/` pure calculations (including carbon, Triad, high-price totals and the beep code), `Data/` capture, index, tags, history CSV and export, and `UI/` the polling feeds, the alert engine and the beep queue (which plays through an `IBeepSink`). `ElexonConsole/` is the terminal front end: screens, panels, host and key handling on Spectre.Console. See the [Elexon API developer portal](https://developer.data.elexon.co.uk/)
for the current OpenAPI definition.

## Desktop app (Avalonia)

`ElexonConsole.Gui` is a desktop window on the same shared core as the console app (same API client, polling, alerts, history and settings). Run it with:

    dotnet run -c Release --project ElexonConsole.Gui                # live
    dotnet run -c Release --project ElexonConsole.Gui -- --offline   # no network
    dotnet run -c Release --project ElexonConsole.Gui -- --smoke     # build the window and pages, poll once, lay out, exit 0 (no window shown)

It takes the same `--data`, `--alert-*`, `--high-price-*` and `--no-bell` options as the console app, and the same data folder, so history, alerts and `alerts.json` are shared. Tabs and the section pills in each title card switch pages; the footer shows the API
status, request counts and the current alert. Charts and dials are drawn with Avalonia's own drawing primitives; the only packages are Avalonia, Avalonia.Desktop and Avalonia.Themes.Fluent (11.3.22). The shell is laid out after screenshots of the GridSim Avalonia app (same Avalonia 11.3.22, same palette): a header band with a status dot, brand, small-caps fields (source, settlement period, find unit), a large monospace clock and a status pill over a cyan rule; one row of eight tabs
(Market, High price, Generation, Settlement, Outlook, Assets, Alerts, Tools) with a cyan underline on the active one; a full-width title card on every page (with pills for the in-page sections of a tab); a KPI band of equal-width tiles; a body of cards; a control strip and a thin footer.
Market is the landing page: KPI tiles, a large area chart of the system sell price with the interconnector list (IMPORT / EXPORT pills) beside it, then the headline sentence with its two dials and the live high-price feed.
The styled pieces (`TitleCard`, `KpiBand`, `Kit.Card`, `Kit.Pill`, `FuelRow`, `DataTable`, `LineChart` with an area mode, `Dial` with thin ticked arcs) live in `ElexonConsole.Gui/Controls`; one type scale (`Ty`: caption, body, header, title, lead, KPI value), one spacing and radius scale (`Sp`) and the palette (`Pal`) are in `Theme.cs`, and the Fluent controls are restyled to match in `AppStyles.cs`. Tables right-align figures in monospace; green means import or ok, amber export or warning, red an alert.
Sizing: every page is a star-sized grid that fills the window; tables and long text scroll inside their own card. The whole shell is scaled by a factor taken from the window size (1.0 at 1600x940, clamped to 0.85-2.6), so it fits 1100x700 and scales to 4K.
`--smoke --shots <dir>` also lays the shell out at 1100x700, 1920x1080 and 3840x2160, fails on any zero-sized card, chart, dial or table, any clipped card or any text whose size is not on the type scale, and writes a PNG of every page at each size.
Not copied from GridSim: its menu bar, its bundled Barlow font (used if installed, then Bahnschrift, Segoe UI or Arial) and its code. `--smoke` fails if any page's background load or any feed reports an error.

### Insights API pages

Two group pills sit left of the tabs. **Mark's View** holds the pages above, unchanged. **Insights API** has one page for
every operation of the Elexon Insights API (326 in the current spec), listed by the spec's tags with a search box over
dataset code, path and summary. Every page has the same layout, built from the operation's catalog entry:

- a header with a favourite star, the summary, the endpoint (`GET /datasets/FUELINST`), the full request URL (copyable),
  a HELP panel, the source, fetch time, HTTP status, row count and any error, with the URL;
- a parameter bar made from the operation's parameters: date pickers, date and UTC time, settlement period 1-50
  (46 or 50 on clock-change days), drop-downs for the spec's enumerations, BM unit search over the reference list,
  comma-separated lists for array parameters. Starting values: today and the current settlement period on the UK
  settlement calendar, the last 24 hours for time windows, the spec's example for other required values; optional
  parameters start empty, so the API applies its own default. Per-unit, per-period datasets (PN, BOD, MELS, B1610, ...)
  start with a one-hour or one-period window, and B1610 25 days back, where its metered data is;
- the rows in a table with the API's own column names in the spec's order, values as published (numbers are not
  re-rounded; fields the spec does not list are shown after its columns); the first 500 rows are drawn;
- a chart above the table (beside it on short windows) when the response has a time axis or categories and a numeric
  column: a line over time, or steps for settlement-period data (settlement day and period placed on the UK settlement
  calendar, 46 or 50 periods on clock-change days); one series per category (fuelType, psrType, interconnectorName,
  boundary, bmUnit, ...) for the eight largest, the rest named; bars for a single time or a snapshot by category. PLOT
  picks the numeric column (it starts on quantity, generation, demand, price or volume where there is one). Large
  responses are downsampled for drawing (the minimum and maximum of each bucket are kept); the table is not. A page
  with nothing to chart says why in one line;
- EXPORT JSON saves the last response exactly as published; EXPORT CSV fetches the API's own `format=csv`.

**Curation** (`ElexonConsole.Core/Insights/InsightsViews.json`, embedded). Per-operation entries change only the request a
page opens on and how its chart is drawn; rows are always shown as published. Each entry records the live evidence for
it (`why`).

- *Default windows.* Every page opens on the smallest window that still shows a picture, aiming at no more than about
  5,000 rows and 2 MB, and never wider than the operation's documented limit (the spec's `x-max-day-range` and the
  limits stated in its descriptions, plus limits the live API enforces without documenting them). Where one settlement
  day or period is the smallest unit an endpoint offers, it opens on that unit. Examples: BOALF 2 hours (24 hours was
  22,000 rows); weekly availability evolution `level=total` (no level was 480,000 rows, 80 MB); margin and surplus
  evolution `range=52W`; UOU2T3YW and UOU2T14D one fuel type; AGWS, DGWS and AGPT 3 days, yearly datasets a year,
  WATL 14 days, MATL 62 days of publications (24 hours was empty); settlement-period reports two hours back (the
  current period has no settlement data yet), TUDM 8 days, QAS 27 days, load shapes 4 days, settlement market reports
  8 days back (published after settlement). The page notes say so.
- *Spec mismatches.* Where the live API requires something its spec does not say, the page adds or marks the
  parameter and shows an amber "Spec mismatch" line: `/lolpdrm/forecast/evolution` and `/demand/total/actual` need
  `from` and `to` (the spec lists none), `/reference/bmunits` needs `partyIds` (optional in the spec), `/datasets/B1610`
  needs `settlementDate` or `publishDate`, `/remit/revisions` needs one of `mrid` and `messageId`, and
  `/datasets/LOLPDRM` refuses more than 12 hours.
- *Charts.* FUELINST, FUELHH, AGWS, DGWS and AGPT are stacked areas (a generation mix: largest band at the bottom,
  the smallest fuel types as one "other" band, negative values such as exports and pumping stacked below zero);
  FREQ has 50 Hz and 49.8 / 50.2 Hz reference lines; system prices, MID, NDF/TSDF, INDO/ITSDO and NETBSAD are steps;
  SOSO prices and DISBSAD actions are one dot per row (many share a time); the `/balancing/dynamic` endpoints draw one
  dataset at a time (a SHOW picker), since their datasets have different units; loss-of-load forecasts are one line per
  forecast horizon; REMIT is bars of unavailable capacity by asset; BOD and system warnings are not charted, with the
  reason shown. Bars are never drawn when several rows share a category without a publish time to pick the latest.

A page fetches when it is first opened and on REFRESH (or REFRESH NOW) only; generated pages never poll. With
`--offline` they make no requests. `--smoke` lays out one generated page per tag (offline) at the three sizes with the
same checks; `--smoke --insights-live` makes those pages fetch live (a manual check; CI does not use it). `--smoke` also
draws every page that has a recorded real response in `ElexonConsole.Core.Tests/Fixtures` (offline) and fails unless its
chart matches the one the core builds (`--fixtures <dir>` points elsewhere).
`--pages marks`, `--pages insights` or `--pages insights:<text>` (operation id or tag) limits a smoke run to Mark's View or to
the generated pages; the smoke window is never shown on the desktop (off screen, transparent, not activated).

The pages are driven by `ElexonConsole.Core/Insights/ApiCatalog.json`, generated from the OpenAPI document by
`ElexonConsole.CatalogGen` (see `spec/README.md`). Pages get data through `IInsightsSource` (live API now; an archive
can be added behind it), and every result keeps the raw response with its URL, fetch time and status.

### Favourites, help and API changes

- **Favourites.** The star (☆) beside a page's title adds it to the FAVOURITES group at the top of the Insights API
  list; Mark's View pages have the same star in their title card and open in Mark's View from that list. Favourites are
  kept in `favourites.json` in the data folder (next to `alerts.json`), in the order they were starred, and survive
  restarts. A file that cannot be read is copied to `favourites.json.bad` and the app starts with none; a favourite
  whose operation has left the API stays in the file but is not listed.
- **Help.** HELP on a generated page opens what the spec says about the operation, then every parameter (name, type,
  where it goes, required or optional, the spec's description, allowed values, default, example, documented limits)
  and every response column (name, type, the spec's description), then the page's notes: the default window, any
  "Spec mismatch" and other curation notes. The spec's text is shown as plain text: line breaks and list items are
  kept, links are shown as text with their URL, and any other HTML or markdown is removed, never interpreted.
- **API changes.** The first entry under API CHANGES compares this build's catalog with Elexon's current OpenAPI
  document: operations added and removed, and for the others the parameters and response columns added, removed or
  changed (type, format, required, allowed values, default, limits, description), plus changes to an operation's
  summary, description, tag, deprecation and response shape (example values are not compared: the spec moves its
  example dates forward between releases). CHECK FOR API CHANGES downloads
  `https://data.elexon.co.uk/swagger/v1/swagger.json` only when pressed (the app never downloads it on its own); OPEN
  SPEC FILE compares a saved copy; SAVE SPEC keeps the downloaded document; COPY REPORT copies the list as text. The
  pages keep using the catalog they were built with until a maintainer refreshes it (`spec/README.md`).
- Search: Enter opens the first match and Esc clears the box. Empty results say which values were asked for and why
  the data may be empty; HTTP errors add a line on what the status usually means (for example, a 5xx is on Elexon's
  side). The BM unit box says when the unit list has not loaded yet and how many ids it knows.

### Console screen to desktop page

| Console screen | Desktop page (group) | Notes |
|---|---|---|
| 1 Dashboard | Market (landing tab) and Generation | |
| 2 Generators | Assets tab: Generators, Unit | list shows the first 80 matches; click a row for the unit |
| 3 Markets | Settlement tab: Markets | |
| 4 Settlement | Settlement tab: Settlement | today in full; another day has prices, DISBSAD and NETBSAD only (no settled volumes or acceptance counts, no per-period drill-down, no capture read) |
| 5 Reference | Assets tab: Reference | |
| 6 Notices | Alerts tab: Notices | |
| 7 Gauges | Generation tab: Gauges | eight dials; no donut |
| 8 Per meter | Settlement tab: Per meter | same items; reads the whole-day cashflow endpoint instead of one request per half-hour |
| 9 Flows | Generation tab: Flows and carbon | |
| 10 Forecasts | Outlook tab: Forecasts | |
| 11 Stack | Settlement tab: Price stack | |
| 12 Peak | Outlook tab: Triad and peak | |
| 13 Services | Assets tab: Services | |
| 14 Alerts | Alerts tab: Alerts | thresholds editable and saved to `alerts.json` |
| 15 Replay | Outlook tab: Replay | slider over the recorded history |
| 16 Compare | Outlook tab: Compare days | |
| 17 Health | Alerts tab: Health | |
| 18 High price | High price tab | |
| 19 Batteries (BESS) | BESS tab | the same report from the core library; the desktop tab adds the fleet chart and SoC dials |
| 20 Financials | Financials tab | the same report; the desktop tab adds the charts, candles, dials and sparklines |
| 21 Glossary | Tools tab: Glossary | shares one term list with the console |
| `t` tag, `export`, `tags` | Tools tab: Tags, and TAG NOW in the control strip | tagging writes the same snapshot CSVs and queues the same export; the `export` and `tags` commands remain console-only |

The GUI is built with the rest of the solution (`dotnet build ElexonConsole.slnx -c Release`) but is not part of the Windows installer. A signed GUI installer would need `dotnet publish` of `ElexonConsole.Gui` (self-contained, win-x64), an Inno Setup script like `installer/ElexonConsole.iss` pointing at that output with its own app id and shortcut, the Avalonia licence notice added to the bundled notices, and Authenticode signing with the release certificate.
The beep code uses `Console.Beep` on Windows and the BEL character elsewhere, on a background queue, with the same threshold and step settings, which can be edited on the High price page and are saved to `alerts.json`.

## Licence and attribution

ElexonConsole is licensed under the GNU General Public License, version 3 or (at your option) any later version
(`GPL-3.0-or-later`). See [LICENSE](LICENSE). Contributions are accepted under the same licence.

The dashboard uses [Spectre.Console](https://github.com/spectreconsole/spectre.console), distributed under the MIT
licence. The transmission inertia calculation credits GridGlass as described above.

Data source: Elexon Insights (BMRS), © Elexon Limited. Elexon's data and API materials are subject to the
[BMRS Data Licence Terms and API Terms of Use](https://developer.data.elexon.co.uk/). ElexonConsole is independent of Elexon.
