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

GitHub Actions builds and smoke-tests the CLI on Windows and Linux for pull requests and pushes to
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
    dotnet run --project ElexonConsole -- --screen 2 --unit T_MOWEO-1 # a screen; --unit on 2, --date/--period on 4
    dotnet run --project ElexonConsole -- --screen 4 --date 2026-11-25 --period 20 --size 240x65

## Screens

Number keys 1-8 switch screens and `?` opens the glossary (plain English to Elexon dataset names); arrows, PgUp/PgDn, Home/End move; Enter drills in; Esc goes back. `q` quit, `r` refresh
now, `t` tag now. Every screen shows its as-of time and source. Text is truncated with an ellipsis, never wrapped.

| Screen | Contents | Endpoints (under https://data.elexon.co.uk/bmrs/api/v1) |
|---|---|---|
| 1 Dashboard | frequency, generation mix, balancing, wind curtailment, demand and price, live acceptance ticker, margin and notices | `system/frequency` (15 s), `datasets/BOALF/stream` (15 s), `balancing/settlement/acceptance/volumes/all/{offer\|bid}/{date}/{period}` (60 s), `datasets/FUELINST`, `demand/outturn`, `balancing/settlement/system-prices/{date}[/{period}]`, `datasets/SYSWARN` (30 s), `forecast/system/loss-of-load`, `forecast/margin/daily`, `reference/bmunits/all` |
| 2 Assets | generation BM units from the reference list; `f` cycles fuel, `/` searches, `c` clears; PN, MEL, MIL now and acceptances today. Enter opens a unit: PN trace, BOALF acceptances with direction, settled BOAV volumes, BOD prices for the current period, MEL/MIL | `reference/bmunits/all`, `balancing/physical/all?dataset=PN` (60 s), `datasets/MELS/stream` and `datasets/MILS/stream` (5 min), per unit on demand and cached 60 s: `balancing/physical`, `balancing/bid-offer`, `datasets/MELS`, `datasets/MILS` |
| 3 Markets | MID price and volume per provider, system sell/buy price and NIV per period, three bar charts | `balancing/pricing/market-index`, `balancing/settlement/system-prices/{date}` |
| 4 Settlement | per-period table: SSP, SBP, NIV, offer/bid BOAV totals, DISBSAD count/cost/volume, NETBSAD volume adjustments, acceptance counts; Enter drills into a period's acceptances; `[` and `]` change day | `.../system-prices`, `.../acceptance/volumes/all/...`, `datasets/DISBSAD/stream`, `datasets/NETBSAD/stream`, `datasets/BOALF/stream` |
| 5 Grid | Elexon's reference structure only: fuel types (BMU counts, capacities), interconnectors and BM units carrying an interconnectorId, GSP groups, lead parties, BMU type codes and id prefixes. No maps, no topology. The spec gives no definitions for type codes, so none are shown | `reference/bmunits/all`, `reference/interconnectors/all` |
| 6 Notices | today's SYSWARN in full, REMIT unavailability messages (latest 40 of the last 24 h), LOLPDRM and daily margin in full | `datasets/SYSWARN`, `remit/list/by-publish`, `remit?messageId=..`, `forecast/system/loss-of-load`, `forecast/margin/daily` |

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

## Store layout

The data folder is `--data <dir>` (default: `ElexonConsole` under the local app-data folder).

    <data>/tags.jsonl                  one line per tag
    <data>/capture/yyyy-MM-dd.jsonl    raw capture, one file per UTC fetch day
    <data>/index/index.json            per settlement date and dataset: record count, periods seen, first/last fetch, full-day flag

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

Export re-downloads FREQ, BOALF, BOAV, FUELINST, INDO/ITSDO, DISEBSP, SYSWARN and LOLPDRM, writes raw JSON plus a flat
CSV per dataset, copies the capture lines fetched within the window plus 5 minutes, and writes `manifest.json` (tag,
note, window, datasets, endpoint URLs, record counts).

## Code layout

`Elexon/` client behind `IElexonApi` and hand-written DTOs; `Metrics/` pure calculations; `Data/` capture, index, tags,
export; `UI/` feeds, panels, host and `UI/Screens/`. See the [Elexon API developer portal](https://developer.data.elexon.co.uk/)
for the current OpenAPI definition.

## Licence and attribution

ElexonConsole is licensed under the GNU General Public License, version 3 or (at your option) any later version
(`GPL-3.0-or-later`). See [LICENSE](LICENSE). Contributions are accepted under the same licence.

The dashboard uses [Spectre.Console](https://github.com/spectreconsole/spectre.console), distributed under the MIT
licence. The transmission inertia calculation credits GridGlass as described above.

Data source: Elexon Insights (BMRS), © Elexon Limited. Elexon's data and API materials are subject to the
[BMRS Data Licence Terms and API Terms of Use](https://developer.data.elexon.co.uk/). ElexonConsole is independent of Elexon.
