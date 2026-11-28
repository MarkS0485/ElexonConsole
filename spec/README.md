# Elexon Insights API definition

`elexon_spec.json` is a local copy of the OpenAPI document of the Elexon Insights (BMRS) API. It is not committed
(see `.gitignore`); the app does not read it. What the app uses is the catalog generated from it,
`ElexonConsole.Core/Insights/ApiCatalog.json`, which is committed so that a spec refresh shows up as a reviewed diff.

## Source

| | |
|---|---|
| Document | `https://data.elexon.co.uk/swagger/v1/swagger.json` (OpenAPI 3.0.4, "Insights.Api" 1.0) |
| Docs page | `https://data.elexon.co.uk/swagger/index.html` (Swagger UI over the same document) |
| Retrieved | 2026-11-28 |
| SHA-256 | `D6F7455BD22B7707A6711E895DE7416D3592640EA8776716F4CB85050F7504BF` |
| Operations | 326 (all GET) in 32 tags |

Changes against the previous copy (318 operations): 8 operations added under a new tag "SAA Market Reports"
(`/market-reports/best-view-prices`, `party-imbalanced-position-daily`, `party-imbalanced-position-period` and
`residual-cashflow-reallocation`, each with its `/stream` form); none removed; 28 changed (parameters of the
`/data-status/*` endpoints, B1610, DCI, MDB, MDO, dynamic parameters and demand control instructions; some
descriptions). B1610 rows gained `publishTime`.

## Checking for changes

The desktop app's Insights API list has an **API changes** page. CHECK FOR API CHANGES downloads the live document
(only when pressed) and lists what differs from the catalog the build was made from: operations added and removed, and
parameters and response columns added, removed or changed. SAVE SPEC saves the downloaded document, which is the
first step below. The same report is printed, without writing anything, by

    dotnet run --project ElexonConsole.CatalogGen -- --diff

which compares `spec/elexon_spec.json` with the checked-in catalog.

## Refreshing the catalog (maintainer procedure)

1. Download the document (or use SAVE SPEC on the API changes page) into `spec/elexon_spec.json`:

       curl -o spec/elexon_spec.json https://data.elexon.co.uk/swagger/v1/swagger.json

2. See what will change, and read it: `dotnet run --project ElexonConsole.CatalogGen -- --diff`. Removed or changed
   operations may break entries in `ElexonConsole.Core/Insights/InsightsViews.json` (the curation) or the recorded
   responses in `ElexonConsole.Core.Tests/Fixtures`; new operations get a generic page automatically.
3. Regenerate the catalog: `dotnet run --project ElexonConsole.CatalogGen -- --retrieved <yyyy-MM-dd>` (today's date).
4. Run the tests: `dotnet test ElexonConsole.slnx -c Release`. The curation tests fail if an entry names an operation,
   parameter or column that no longer exists; fix the entry (or remove it) rather than the test.
5. Update the Source table above (date, SHA-256 printed by step 3, operation count) and the summary of changes, add a
   CHANGELOG line, and review the diff of `ApiCatalog.json` before committing.

`ElexonConsole.CatalogGen -- --check` reports whether the catalog is up to date without writing it. The tests
`Catalog_has_exactly_one_entry_per_spec_operation`, `Checked_in_catalog_is_what_the_generator_makes_from_the_spec`
and `Local_spec_has_no_changes_against_the_catalog` run when this file is present and are reported as skipped when it
is not (as in CI).
