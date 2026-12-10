# Ohio external data integration plan

## Purpose and boundaries

Add selected public data to the existing Ohio voter and election database so that
future analytics can explain turnout in geographic and election context. This
plan is for integration **before** model generation; it does not train a model,
create voter scores, or change historical election facts. The election data
already comes from the Ohio Secretary of State; the external sources below
supplement it rather than replace it.

The historical study period is January 1, 2016 through December 31, 2024.
Obtain earlier source vintages where needed to provide information that was
available before an election. Preserve each voter registration as its own
identity: a person who leaves the rolls and registers again is a new voter.
Do not modify historical election records or registration dates. For
generation-based analysis, exclude null birthdates and birthdates on or before
January 1, 1900; use the existing `dbo.Generations` date ranges, after checking
that they do not overlap.

**Acquisition:** the user will download data files manually. Do not implement
automatic downloads as part of these steps. Some sources also offer APIs; their
use, credentials, and operational approach will be decided when the relevant
step is implemented. An API is not required merely to import a manually saved
file. Keep source files and voter-level extracts out of source control.

Each numbered step below is intended to be a separate implementation prompt.
Review its decisions and acceptance criteria before requesting implementation.
Names of new tables and commands are illustrative, not required designs.

## Existing repository starting point

- `Data/ElectioneerDb` contains SQL Server schema scripts. `dbo.Elections` has
  election dates, types and levels; `dbo.VoterElectionHistory` has voter,
  election, party, `Voted`, and a `GeoId20` field.
- `dbo.Voter` contains the registration date, present residential ZIP, county
  and precinct keys. `dbo.Precinct` links to `dbo.StateCounty`, whose `FipsId`
  must be inspected and normalized to standard state-plus-county FIPS codes.
- `irs.ReturnData` already stores IRS ZIP and tax-year data by AGI range, and
  `irs.LoadReturnData` already exists. Audit these before creating parallel
  structures or loading duplicate records.
- `Data/PreprocessingData` demonstrates staged file processing and SQL Server
  loading. `TurnoutModel` is an existing baseline; its README documents limits
  on eligibility, labels, historical geography, and availability timestamps.
- The schema alone does not establish that a current ZIP, county, precinct, or
  `GeoId20` is the correct geography for a past election. Verify field meaning,
  population, vintage and provenance before using it as a historical join.

## Cross-cutting rules

1. Retain original downloaded files and source documentation in protected
   storage; record source URL, title, version/vintage, download date, file
   checksum, coverage, license/terms and any transformation or approximation.
   Record observation period and original public release date separately from
   download date. Mark unknown release dates as unknown, not as the download
   date.
2. Use staging and explicit validation before publishing curated records.
   Imports should be repeatable without duplicate published rows, identify
   their input batch, and produce inserted, rejected, unmatched and total
   counts. Quarantine invalid rows with actionable reasons. Do not silently
   replace missing or suppressed values with zero.
3. Use effective dates and geography vintages. Preserve many-to-many
   crosswalks, allocation method and weights where necessary; never duplicate
   voter-election observations when aggregating. Keep raw source measures and
   derived or allocated measures distinguishable.
4. Historical descriptions may use properly labeled information published
   after an election. A future forecasting dataset must use only data publicly
   available by its chosen prediction cutoff. If release date or historical
   geography is unknown, flag or exclude the affected feature rather than
   assuming it was available or correct.
5. Area-level demographics, income, results and weather describe places, not
   the corresponding characteristics or vote choices of individual voters.
   Correlation does not establish causation.

## Step 1 — Inventory source coverage and establish a pilot

**Inputs:** the existing database schema and the source catalogs linked below.

**Implementation prompt:** Inventory existing tables, loaders, keys and
populated data relevant to the four sources. Create an import manifest template
and a coverage matrix by source, geography, vintage, release date and election
year. Identify the historical voter-location and election-eligibility evidence
actually available; do not infer missing history from the current voter row.
Select one county and one election with usable data for an end-to-end pilot,
then plan expansion across Ohio and 2016–2024. Identify gaps requiring the
user's input before selecting substitute datasets or geographic assumptions.

**Acceptance criteria**

- Inventory explicitly assesses `irs.ReturnData`, `irs.LoadReturnData`,
  `dbo.StateCounty.FipsId`, `dbo.Precinct`, and
  `dbo.VoterElectionHistory.GeoId20` without assuming they are populated.
- The matrix distinguishes confirmed availability from unverified or missing
  coverage, including election years not represented by a source.
- The pilot selection and any unresolved historical geography or eligibility
  limitations are documented. No external files or existing records are
  changed.

## Step 2 — Shared ingestion and provenance

**Depends on:** Step 1.

**Implementation prompt:** Add the smallest reusable import-batch and
provenance mechanism consistent with the SQL scripts and loading conventions
in the repository. Accept user-supplied local paths and record the metadata in
the cross-cutting rules. Provide clear validation and rejection reports and
define a transaction/retry strategy for each file type. Keep ingestion separate
from the existing voter and election history tables.

**Acceptance criteria**

- An identical re-import cannot silently duplicate curated data; changed
  versions remain traceable and an interrupted run can be retried safely.
- Invalid files, duplicate natural keys, invalid dates and missing required
  metadata produce explicit errors or documented rejections.
- Test with small synthetic files; no real voter data or downloaded datasets
  are committed.

## Step 3 — Redistricting Data Hub: precinct geography and results

**Depends on:** Steps 1–2. Historical voter-level precinct attribution also
requires evidence of voter location for the election period.

**Source and acquisition:** [RDH Ohio catalog](https://redistrictingdatahub.org/state/ohio/)
and [download guidance](https://redistrictingdatahub.org/data/download-data/).
The user manually downloads available Ohio precinct boundaries, any matching
precinct-level results, and their metadata for relevant years. RDH says a free
account is needed for individual downloads; it also offers API access, whose
use is deferred. Check actual year and primary coverage in the catalog rather
than assuming a complete 2016–2024 series.

**Implementation prompt:** Inspect the downloaded formats and documentation,
then import versioned boundaries, source precinct identifiers, county
identifiers, and available aggregate results. Build an election-date-aware
mapping from source county/precinct identifiers to `dbo.StateCounty` and
`dbo.Precinct`, preserving unmatched and ambiguous cases. Store spatial
reference system and boundary validity/source year; document any transformations
and make the spatial import approach a decision when the actual files are
available. Store precinct splits, mergers, crosswalk weights and source
methodology explicitly where relevant. Keep reported results separate from
estimated or allocated results and from individual voting history.

Where verified historical location exists, support attribution to the
appropriate election geography. Otherwise label any use of current geography
as current-geography analysis and do not present it as historical residence.
Boundary files alone cannot reconstruct an individual's historical location,
whether a local ballot existed, or whether that person was eligible to vote.
Collect separate ballot/eligibility evidence if needed; mark unavailable
combinations unknown.

**Acceptance criteria**

- Pilot data loads with documented keys and vintage, geometry validity checks,
  county and precinct match rates, and a reviewable unmatched/ambiguous list.
- Sample known county/precinct mappings and source totals reconcile within
  documented limitations; allocated or estimated results are clearly labeled.
- Re-import is repeatable and historical election records are unchanged.

## Step 4 — Census ACS: area characteristics

**Depends on:** Steps 1–2. Tract/block-group assignment depends on a verified
geographic linkage and the relevant boundary vintage.

**Source and acquisition:** [ACS five-year data and API](https://www.census.gov/data/developers/data-sets/acs-5year.html)
and [API guidance](https://www.census.gov/programs-surveys/acs/data/data-via-api.html).
The Census Bureau provides an API and downloadable products; the user may
manually obtain and save a suitable extract. The Census API documentation
currently says queries require an API key. Decide whether and how to use the
API during implementation; do not put keys in source code or manifests.

**Implementation prompt:** Choose a small documented set of relevant ACS
five-year estimates, such as education, housing and income, with their
corresponding margins of error. Import Ohio county data first; add tracts or
block groups only when a reliable geography crosswalk is available. Preserve
table and variable IDs, estimate and margin of error, units, survey period,
release date, geographic identifier, and boundary vintage. Document missing,
suppressed and non-comparable values. Join counties using normalized FIPS;
join finer geographies only through verified vintage-compatible identifiers.
Do not equate ZIP codes with Census ZIP Code Tabulation Areas.

For precinct-level area summaries, use a documented, vintage-compatible
crosswalk and justified allocation weights; retain the method and uncertainty.
Do not imply precinct estimates are directly observed if allocated from a
different geography. Choose the most recent eligible ACS release available
before a forecasting cutoff, not simply the year matching the election.

**Acceptance criteria**

- At least one manually supplied pilot extract imports estimates and margins
  of error, with source totals and a sample of joins independently checked.
- Unknown geographic matches or public release dates remain visible and are
  not used as verified historical forecasting features.
- Documentation states the multi-year observation period and area-level
  interpretation; overlapping releases are not treated as independent annual
  measurements.

## Step 5 — IRS Statistics of Income: ZIP-level context

**Depends on:** Steps 1–2. Historic voter ZIP analysis additionally depends on
verified ZIP at the relevant time.

**Source and acquisition:** [IRS SOI ZIP Code data](https://www.irs.gov/statistics/soi-tax-stats-individual-income-tax-statistics-zip-code-data-soi)
and [geographic data overview](https://www.irs.gov/statistics/soi-tax-stats-data-by-geographic-area).
The user manually downloads applicable year files and their layouts and
documentation. IRS offers downloadable files; formats and availability vary
by year. No API integration is required for this step.

**Implementation prompt:** First compare source layouts, years, ZIPs, AGI
brackets, field meanings, units, suppression rules and existing rows with
`irs.ReturnData` and `irs.LoadReturnData`. Reuse or extend them only if they
can represent the source accurately; otherwise propose a documented
compatible extension, without deleting or overwriting existing data. Import
the minimum useful ZIP-level measures and source metadata, preserving ZIP as
a five-character string and treating special aggregate ZIP codes separately.
Distinguish tax year from publication date and use only releases available by
the relevant forecasting cutoff. Avoid double counting all-AGI totals and
individual AGI brackets.

Provide a ZIP-level join using verified historical residential ZIP when
available. A join to today's `Residential_Zip` describes today's geography,
not necessarily the geography at a prior election. Handle ZIP changes,
non-filers and suppressed values explicitly; do not infer an individual's
income from ZIP-level tax returns.

**Acceptance criteria**

- Pilot import reconciles source rows and selected totals, preserves leading
  zeroes, and reports duplicate, special, suppressed and unmatched ZIPs.
- Re-import does not duplicate preexisting data; differing versions or
  conflicting existing rows are identified for review.
- Data documentation explains AGI bracket versus total rows, units and
  publication lag.

## Step 6 — NOAA GHCN-Daily: observed weather

**Depends on:** Steps 1–2 and a documented geography assignment method.

**Source and acquisition:** [NOAA GHCN-Daily](https://www.ncei.noaa.gov/products/land-based-station/global-historical-climatology-network-daily)
and [dataset documentation](https://catalog.data.gov/dataset/global-historical-climatology-network-daily-ghcn-daily-version-3).
The user manually downloads station metadata and daily observations covering
Ohio and any necessary nearby stations for election dates. NOAA provides file
downloads and API-based access; decide the API approach separately. Include
the source's units, quality flags and observation-time information where
available.

**Implementation prompt:** Import station identity, coordinates, period of
record, date, observation element, raw value, units and flags. Start with
precipitation, snowfall and minimum/maximum temperature where available.
Design a reproducible county-to-station or area aggregation method, recording
station selection, distance, date coverage, quality exclusions and missing
values. County-level weather is a contextual approximation, not an observation
at every voter's address. Check local observation-time conventions, since a
daily total may not align with polling hours.

Use observed election-day weather for retrospective description only, labeled
as such; it may be recorded after voting and cannot be used for a forecast
made before the election. If future forecasting needs weather, a separate
source of archived forecasts issued by the prediction cutoff would be needed;
that is outside this import step.

**Acceptance criteria**

- Pilot election-day records and unit conversions match source examples;
  quality-flagged and absent observations are handled explicitly.
- Station assignment is reproducible and includes match rates and distances;
  no station or measurement is silently substituted when data are missing.
- Forecasting views exclude election-day observations unavailable at cutoff.

## Step 7 — Integrated, time-aware analysis views

**Depends on:** Step 2 and the relevant source steps. Start with whichever
sources are verified; missing sources must remain explicit.

**Implementation prompt:** Design read-only analysis views or materialized
datasets joining election context to external data at their actual geographic
grain and vintage. Keep voter-election observations unique and preserve
provenance and match-quality fields. Separate retrospective context from
forecast-ready features and apply the release-date/cutoff rule to the latter.
Resolve the interpretation of `GeoId20` before using it. Do not alter source
voting history, registration dates or the existing baseline's behavior.

Before calculating turnout, define the population and election opportunities
using evidence of registration and local ballot eligibility; distinguish
recorded nonvotes from missing observations. Do not assume that every
precinct had a contest or that a historical voter was in today's precinct.
Decide and document the county list defining Northeast Ohio. Define party
using prior observed affiliation, not the target primary ballot; unknown party
remains unknown. Use existing generation ranges and the birthdate cutoff.

**Acceptance criteria**

- Join tests show no multiplication of voter-election records, including
  split precincts and multiple IRS AGI rows. Aggregates reconcile to the
  underlying eligible population and identify excluded/unknown cases.
- A pilot report supports statewide/region, county, and, only where supported,
  precinct breakdowns with numerator, denominator, date range, coverage,
  geography vintage and data limitations. Small-cell suppression and
  complementary suppression protect against identifying individuals.
- Retrospective and forecast-ready outputs are labeled separately; tests
  verify that future releases and actual election-day weather do not enter
  forecast features.

## Step 8 — Readiness review before model generation

**Depends on:** Steps 1–7 for the sources selected for the initial release.

**Implementation prompt:** Produce a reproducible data-quality and coverage
report for 2016–2024, including counts by election, county, source and vintage;
missing releases; mapping uncertainty; duplicate checks; and any eligibility
or historical-residence gaps. Compare source totals and official election
aggregates only where their populations and definitions match. Document what
is suitable for descriptive reporting versus an as-of prediction dataset.
Identify what must be resolved before proceeding, and what can be deferred.

**Acceptance criteria**

- The report identifies the precise source versions and transformations
  needed to reproduce the pilot and wider imports.
- Known gaps, uncertainties and any decisions made with the user are
  documented; no unsupported claim of complete historical coverage is made.
- No model is trained or generated in this step.
