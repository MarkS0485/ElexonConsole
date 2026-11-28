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

## Refreshing

    curl -o spec/elexon_spec.json https://data.elexon.co.uk/swagger/v1/swagger.json
    dotnet run --project ElexonConsole.CatalogGen -- --retrieved <yyyy-MM-dd>
    dotnet test ElexonConsole.Core.Tests

Then update the table above and review the diff of `ApiCatalog.json`. `ElexonConsole.CatalogGen -- --check` reports
whether the catalog is up to date without writing it. The tests `Catalog_has_exactly_one_entry_per_spec_operation`
and `Checked_in_catalog_is_what_the_generator_makes_from_the_spec` run when this file is present and are reported
as skipped when it is not (as in CI).
