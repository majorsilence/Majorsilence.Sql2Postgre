# Handoff: start here

Instructions for a new session. Point it at this file ("read NEXT_SESSION.md and carry on") or
paste it. Written 2026-12-11, during WP 4.37 (SQL Server 2025 as a source).

## State

- A SQL Server → PostgreSQL converter (.NET 10, ScriptDom for T-SQL, Roslyn for C#/VB application
  code), with helper functions in an `mssql_compat` schema.
- **0.1.0 is released** (2026-12-09): tag `v0.1.0`, a published GitHub release, and all eight
  packages with symbols on nuget.org (`dotnet tool install -g Majorsilence.Sql2Postgre.Cli`).
  `main` is now 0.1.1 (`Directory.Build.props`); see "Making a release".
- **Nothing in the plan is open.** WPs 4.1–4.37 and A.1–A.19 are done.
- **The `Pgvector` NuGet package is approved** (maintainer, 2026-12-11) for converted projects:
  the Pgvector packages only (pgvector-dotnet, MIT), as a dependency, never read or copied into
  this repository. Any other new package still needs approval. WP A.18 uses it to serve
  `GetSqlVector` and to send vector parameters that compare without a cast. WP 4.37 (SQL Server 2025 as a source, chosen by the maintainer 2026-12-10) left
  `JSON_CONTAINS` reported: the probes did not show its rules.

## Read first

1. `AGENTS.md`: the rules. In short:
   - Clean room: never read other converters.
   - Output is stock PostgreSQL plus the permitted extensions.
   - Nothing is dropped silently; an untranslated statement keeps a diagnostic code and stays as
     a comment.
   - A CHANGELOG entry under `## Unreleased` for every change.
2. `docs/IMPLEMENTATION_PLAN.md`: write a new WP in there before starting it.
3. `BACKLOG.md`: what each finished WP did, where it departs from the plan, and the engine
   behaviour it established. Search it before probing an engine again.
4. `docs/diagnostics.md`: every diagnostic code. A unit test fails when a code has no section.
5. `docs/code-conversion.md`: what `sql2pg code` converts.

## How to work (the maintainer's standing instructions)

- **Order.** Finish a WP, commit and push straight to `main`, then start the next one. Don't stop to
  ask "continue with WP x?".
- **Commits.** Every commit message ends with the `Co-Authored-By` line the session's attribution
  guidance gives (it names the model that did the work).
- **Target versions.** PostgreSQL 15–19, with 18 the default (WPs 4.17 and 4.20). After WP 4.20
  the maintainer chose to keep 18 the default (2026-11-20). New output must run on all five:
  - Write the 18 form first.
  - Give anything newer than 15 a fallback gated on `ConversionOptions.TargetVersion`, or report
    it under a diagnostic code. A 19-only form needs the 18 form (or a diagnostic) for 15–18.
  - Add a golden case at the older version (`-- options: {"targetVersion": 15}`).
- **`.dacpac`** stays on hold until the maintainer asks.
- **Extensions.** Permitted: PostGIS, pgvector, pg_stat_statements, pgcrypto, pg_trgm, pg_cron,
  pgaudit (approved 2026-12-03), hstore, uuid-ossp. Anything else needs approval first.
- **Docker.** Clean up what you start: stop scratch containers, and when the WP is done remove the
  images the session pulled or built. Keep the images that were there before, and never touch
  other projects' images or volumes.
- **Definition of done for a WP:**
  - golden files for the translation rules;
  - a both-engines test (SQL Server and PostgreSQL in containers) for the behaviour;
  - the codes documented;
  - the corpus scan with 0 apply / copy / verify failures and no S2P9001, on 15–19;
  - BACKLOG (a Done line with the numbers, plus departures and findings), CHANGELOG, and the docs.

## Making a release

1. Set `<Version>` in `Directory.Build.props` to the release version.
2. Move the entries under `## Unreleased` into a `## <version> - <date>` section of `CHANGELOG.md`
   and leave `## Unreleased` empty above it.
3. Commit and push to `main`, and wait for CI on that commit to be green.
4. Push the tag: `git tag v<version>` and `git push origin v<version>`. `build.yml` builds and tests
   the tag again, packs with the tag's version, and its `release` job drafts a GitHub release with
   the packages attached. The body is the version's CHANGELOG section, a link to the whole file,
   then GitHub's generated notes.
5. **The maintainer publishes the draft.** Publishing runs `publish-nuget.yml`, which pushes to
   nuget.org with Trusted Publishing (OIDC; `NUGET_USER` is a repository variable or secret).
   Never publish the draft or push to NuGet yourself.
6. Afterwards set `<Version>` to the next version (a patch while `## Unreleased` holds only fixes;
   the next minor version once a WP adds a feature) and update this file.

## Done so far

| WP | Topic | Commit |
|---|---|---|
| 4.1 | DDL inside routines | 7eefffd |
| 4.2 | System-versioned temporal tables | acc289a |
| 4.3 | xml methods | 706a1d8 |
| 4.4 | hierarchyid | 05cbecf |
| 4.5 | Table-valued parameters | 71eed14 |
| 4.6 | JSON | e15075b |
| 4.7 | Full-text search | 2aadae5 |
| 4.8 | Spatial methods with PostGIS | 5890b02 |
| 4.9 | char semantics | bfa7124 |
| 4.10 | Catalog queries in code | 6044840 |
| 4.11 | Connection strings in configuration files | 43acd95 |
| 4.12 | Error context through calls | f863ea2 |
| 4.13 | Remaining DML forms | 359013a |
| 4.14 | Trigram indexes | 97ddc69 |
| 4.15 | SQL Server Agent jobs (pg_cron) | acc1119 |
| 4.16 | Incremental data sync | de97f62 |
| 4.17 | PostgreSQL 15, 16 and 17 | d6af841 |
| 4.18 | DDL in dynamic SQL | a16068a |
| 4.19 | Roles, catalog views and server feature checks | 2811941 |
| 4.20 | PostgreSQL 19 | da2c2cc |
| 4.21 | Syntax the translator reads past | ee0fec6 |
| 4.22 | The remaining small gaps | 09f1d8e |
| 4.23 | AdventureWorks' last Manual objects | 4d2db6f |
| 4.24 | xml.modify() | 639e673 |
| 4.25 | WideWorldImporters' full-text configuration | c0de98b |
| 4.26 | COMPRESS and DECOMPRESS | 4285e74 |
| 4.27 | HASHBYTES over SQL Server's bytes | 2b9cb19 |
| 4.28 | WideWorldImporters' data-load simulation | 07d27a8 |
| 4.29 | SQL Server Audit over pgaudit | 405bfde |
| 4.30 | The data-load simulation on SQL Server too | cd32e51 |
| 4.31 | Graph tables, and PREDICT reported | 503acc8 |
| 4.32 | More of XML DML | 503acc8 |
| A.7 | SqlBulkCopy over binary COPY | 0105f2d |
| A.8 | Table-valued parameters from application code | b8de3f2 |
| A.9 | SqlTypes from application code | 74853fa |
| A.10 | Dapper table-valued parameters | 9ee8066 |
| A.11 | EF Core's SQL Server functions, and the helpers code needs | 8727261 |
| A.12 | More of EF Core's SQL Server functions | 4ff1f5c |
| A.13 | SqlDataRecord table-valued parameters | 8e69c2a |
| A.14 | Dapper's static AsTableValuedParameter, and reading SqlValue | 83b4ab7 |
| 4.33 | Time zones (AT TIME ZONE and the offset functions) | a52fc76 |
| A.15 | EF Core's time zone functions | a52fc76 |
| 4.34 | sys.time_zone_info and the tzoffset date part | 6aab8f6 |
| 4.35 | Characters code page 1252 lacks | fd6f8bf |
| A.16 | EF Core's full-text Contains and FreeText | 3b1c8e6 |
| 4.36 | Graph paths (SHORTEST_PATH) | fc18309 |
| 4.37 | SQL Server 2025 as a source | b025d24 |
| A.17 | SqlClient's json and vector types in application code | 2bfdd6a |
| A.18 | Vectors in application code through the Pgvector package | 1f475db |
| A.19 | Vectors in EF Core and Dapper, GetFieldValue of vectors and json | (this commit) |

Stages 0–3 and Stage A's WPs A.1–A.6 (the C#/VB code converter) were already done.

## Where the tests stand

CI on `main` at 1f475db (WP A.18, 2026-12-11), on net10.0 and net11.0:

- unit: 731 (Ubuntu and Windows);
- integration: 1041 on each of 15–19 (on 15 and 16 `merge_prices` is skipped: it needs 17);
- corpus: 234 on each of 15–19, no S2P9001.

**CI flakes**, all in the `containers` jobs:

- *"No such image: sql2pg-mssql-fts:2022"* (2 of the last 30 failed jobs). `dotnet test` runs the
  net10.0 and net11.0 tests at once, and one process deleted the image the other had just built
  (Testcontainers' `WithDeleteIfExists`). Fixed 2026-12-10: `Engines.BuildAsync` holds a lock
  file in the temporary folder while it builds.
- *"Restore operation failed … internal error code '0x82000007'"* (SQL Server error 41316; 16 of
  the 30), when restoring WideWorldImportersDW or the data-load copy of WideWorldImporters
  (each with memory-optimized tables) after WideWorldImporters is already in the same 3 GB
  container. Since 2026-12-10 `CorpusSource.RestoreAsync` writes SQL Server's error log to the
  test output, frees SQL Server's caches and restores once more. If it still fails, read that
  log in the job output: the next step is a separate container for each backup or a larger
  `MSSQL_MEMORY_LIMIT_MB`.
- `MigratesWithPgAudit` read timeouts under load (below).
- *"[ValidFrom] must be updated when simulating data loads"* (once, on 17, a job that started at
  23:59:53 UTC): every DataLoadSimulation test failed in setup. See BACKLOG's notes for the
  suspected cause (the translated `UPDATE(ValidFrom)` compares values).

**SQL Server 2025 tests.** `SqlServer2025BothEnginesTests` runs against a second SQL Server
container on `mssql/server:2025-latest` (`Engines.SqlServer2025Async`, 2 GB) and a PostgreSQL
with pgvector built from `Infrastructure/postgres-pgvector` (`Engines.PgVectorAsync`); 2022
stays the default source everywhere else.

## What could come next

None of these is in the plan, and none stands out: say so to the maintainer rather than inventing
work.

- **Application code still reported:**
  - the corners of vectors WP A.19 left (BACKLOG, Notes for later);
  - `EF.Functions` full-text `Contains` and `FreeText` where no configuration can be known
    (S2P8042): without `--source` and a language, or columns that disagree;
  - EF migrations made for SQL Server (S2P8043): regenerate them rather than convert them;
  - SQL built at run time from strings (S2P8010), which the converter cannot read.
- **T-SQL, time zones:** a stored `datetimeoffset` keeps no offset, so its `tzoffset` stays
  reported; dates before standard time differ under `AT TIME ZONE` (BACKLOG, WP 4.34 findings).
- **The corpus** has no Manual object when `pgaudit` is enabled. With the default options (no
  extensions) WideWorldImporters keeps `Configuration_ApplyAuditing` and
  `Configuration_RemoveAuditing` Manual (S2P3009). `CompileScanTests.MigratesWithPgAudit` scans it
  with pgaudit.
- **`.dacpac` input** stays on hold until the maintainer asks.

## Smaller alternatives

- **Other code pages.** WP 4.35 writes what code page 1252 lacks as SQL Server does, in explicit
  conversions; other single-byte code pages are not known, and implicit writes keep the characters.
- **Faster or smaller gzip.** `mssql_compat.decompress` takes about 1.5 ms for 400 bytes, and
  `compress` writes stored blocks only (fixed Huffman codes with matching would make it smaller).
- **postgis/postgis 19.** When it publishes a 19 image, `Engines.PostGisImage` can use it instead
  of building `sql2pg-postgis:19`.
- **`.dacpac` input** through the `Microsoft.SqlServer.DacFx` package: a dependency only, in its
  own optional project, with its license reviewed first. Never copy its source.
- **Graph paths** (WP 4.36) are translated in a `SELECT`; S2P3052 is left for them in `UPDATE`,
  `DELETE`, `MERGE`, `FOR XML` / `FOR JSON` and `SELECT *`. `PREDICT` (S2P3053) has no PostgreSQL
  counterpart.
- **XML DML still reported** (S2P3040): namespace prefixes in inserted XML, and decimal `div`.

## Commands

Run the test projects separately; the corpus needs the backups in `tests/corpus/`.

```bash
dotnet test tests/Majorsilence.Sql2Postgre.Tests
```

```bash
SQL2PG_PG_VERSION=18 dotnet test tests/Majorsilence.Sql2Postgre.Integration.Tests
```

```bash
SQL2PG_PG_VERSION=18 dotnet test tests/Majorsilence.Sql2Postgre.Corpus.Tests
```

- **Versions.** `SQL2PG_PG_VERSION` (15–19, default 18) picks the container and the converter's
  `TargetVersion`. Run them one version at a time: the Docker VM has 2 CPUs and 8 GB.
- **Run the converted routines.** The corpus scans create routines but never run them, and
  `check_function_bodies = off` hides body errors. Apply the converted database and call the
  routines the WP changes (WP 4.25 found a bug only this way).
- **Rebuild first.** Build the test projects after changing `src/`. `dotnet test --no-build` on
  stale binaries silently tests the old code.
- **Rewriting expected files:**
  - `SQL2PG_UPDATE_GOLDEN=1` rewrites golden expected files. Review the diff.
  - `SQL2PG_UPDATE_BASELINES=1` records result-agreement baselines. Check that only the new
    queries changed.
- **Filtering:** test names contain parentheses, so filter like
  `--filter "FullyQualifiedName~CompileScanTests&Name~WideWorld"`.
- **`MigratesWithPgAudit`** (corpus, 18) has read-timed out under load on three runs in a row, and
  passed on rerun each time: start there if a corpus scan fails.
- **Corpus backups** are git-ignored: a new worktree copies them from an earlier one under
  `.claude/worktrees/*/tests/corpus/`, or downloads them with `scripts/download-corpus.sh`.
- **Corpus results** go to `tests/corpus/results/*-pg<N>.json`, which git does not track.
- **Run times:** the corpus takes about 6–7 minutes per version and integration about 3. Run
  them in the background.
- **Timeouts.** A corpus scan can fail with an Npgsql read timeout when the PostgreSQL container
  stalls under load. If it is the only failure, rerun that scan before suspecting the code.

## Working practice that paid off

- **Application-code WPs** (Stage A): the converter edits source by syntax only (Roslyn, no semantic
  model); edits must not overlap, or the file is left unchanged (S2P9001). Each WP has golden files
  (`tests/*.Tests/CodeConversion/Golden`), and a both-engines test that compiles a C#/VB program
  with `SampleProgram`, runs it on SQL Server, converts database and code, runs it on PostgreSQL and
  compares the output. Compile the VB helper classes in such a test too: nothing else does.
- **Compat helpers that code needs** are listed per file (`CodeFileResult.CompatFunctions`), and
  `sql2pg code` writes them to `sql2pg-compat.sql`.
- **EF Core `HasDbFunction`** gives a `DateTime` result `timestamptz` by default: set
  `HasStoreType` on the function and its parameters (see `PostgresEfFunctions`).
- **"Execution Timeout Expired" from SqlClient** in many tests at once means the Docker VM is
  loaded, often by another project's containers (`pgprof-*`, `p2p*`). Leave those alone, and rerun.
- **Line endings:** most files are LF, a few are CRLF (`ExpressionTranslator.Convert.cs`); a
  scripted replace has to allow for both.
- **`NEXT_SESSION.md`** is this handoff: update it after each WP.
- **A quick corpus loop.** A throwaway test in the corpus project (deleted before committing)
  restored WideWorldImporters, ran `SqlServerCatalogReader` and `SchemaConverter.Convert` with
  `CorpusMigration.DefaultOptions`, and wrote every Manual object with its Error messages, and
  the converted code, to the scratchpad. Optionally it dumped `sys.sql_modules` too. About a
  minute per run, so each change could be checked against the real procedures.
- **Dynamic SQL folding** (WP 4.18) lives in `DynamicSqlText.cs`: `Text`, `LastAssignment`,
  `TryFold`, `DynamicExecutes`, `CreatedModules`. The semantic model uses it to register the
  routines, triggers and security policies that procedures create.
- **PostgreSQL 19 images.** The tests build `sql2pg-postgis:19`, `sql2pg-postgres-cron:19` and `sql2pg-postgres-pgaudit:19`
  from the Dockerfiles in `Infrastructure/` (PGDG packages on `postgres:19`), the first time a
  test needs them.
- **The ScriptDom guard** (WP 4.21): `ScriptDomCoverageTests` fails when a node type the source
  names has a property never used by name and not in `tests/…/Translation/
  ScriptDomUnreadProperties.txt`. When it fails after a change, read the property (translate or
  report it), or add a line with the reason it cannot change results. It checks by name, so a
  property sharing a name with one read elsewhere slips through: probe new syntax anyway.
- **Probing syntax quickly:** a throwaway `zz-*.tsql` in `tests/…/Golden/queries` (or `ddl` for
  routines), then `SQL2PG_UPDATE_GOLDEN=1 dotnet test … --filter "Name~zz-"`, read the `.pgsql`
  and `.diag`, and delete the files. One parse error stops the whole file, so one statement per
  file when probing what parses.
- **Server feature checks** (WP 4.19): `ExpressionTranslator.ConstantServerProperty` and
  `ConstantCondition` decide IFs on `SERVERPROPERTY`; `ProceduralTranslator.If` keeps the branch
  that never runs as a comment (S2P3046).
- **Docker cleanup can be refused** by the session's permission check (removing untagged images
  was, on 2026-11-20 and 21). Then list what is left for the maintainer instead of working
  around it. Since 2026-11-21 the tests reuse their built images (`Engines.BuildAsync`, a hash in
  the `sql2pg.built-from` label), so runs no longer leave untagged images behind; the first run
  after a Dockerfile change rebuilds once and replaces the old image.

- **SQL Server's memory.** The test containers cap SQL Server at 3 GB (`MSSQL_MEMORY_LIMIT_MB`,
  `Engines.SqlServerBuilder`). Uncapped, a heavy workload filled Docker Desktop's VM, which then
  stopped with every container in it. Memory-optimized durable tables need
  `DELAYED_DURABILITY = FORCED` there to run at a usable speed.
- **Npgsql type plugins in tests** (WP A.18): a converted program registers pgvector on Npgsql's
  global type mapper, which is process-wide and applies only to data sources made afterwards (a
  connection binds one when it gets its connection string). `JsonVectorCodeBothEnginesTests` runs
  the converted program on its own connection string (`ApplicationName`) and calls
  `GlobalTypeMapper.Reset()` afterwards, so each language's program must register it itself.
  `VectorOrmBothEnginesTests` does the same with EF Core and Dapper.
- **A failing converted program** (WP A.19): `SampleProgram.Run` returns only the exception's
  message and the assert truncates it; write `ex.InnerException.ToString()` to a file in the
  catch while debugging.
- **Helper classes for converted code** (WP A.7) are embedded resources in
  `CodeConversion/Helpers/*.cs.txt` / `*.vb.txt`, read through `CodeHelpers`. The item needs
  `WithCulture="false"`: otherwise MSBuild reads `.cs` as the Czech culture and leaves the C# one out.
- **Probe SQL Server before encoding a rule.** Write a throwaway NUnit test in the integration
  project that runs a matrix of statements against `Engines.SqlServerAsync()` and writes the
  results to the scratchpad. Delete it before committing. Write what it establishes into BACKLOG.
- **Probe PostgreSQL behaviour** in scratch containers, one per version when it matters:
  - `docker run -d --rm --name sql2pg-probe17 -e POSTGRES_PASSWORD=probe postgres:17`
  - `docker cp` a script in, then run it with
    `MSYS_NO_PATHCONV=1 docker exec sql2pg-probe17 psql -U postgres -f /tmp/x.sql`
    (Git Bash rewrites `/tmp` paths otherwise).
  - Stop the containers afterwards.
- **To read corpus module text**, use a throwaway test that dumps `sys.sql_modules` from the
  restored backups (`CorpusSource.ConnectionStringAsync`) to the scratchpad.
- **Editing files with backslash escapes** (`\n`, `\u001f`): do it with the Edit tool. Heredocs and
  inline `python -` through the Bash tool mangle backslashes and quotes. Longer scripted edits are
  safer as a `.py` file in the scratchpad, run with `python -I file.py`.
- **The compile scan fails on S2P9001** (internal errors). A null dereference in a new translation
  path shows up as S2P9001 and makes the whole routine Manual, so look there when a count moves
  unexpectedly.
- **mssql_compat helpers** are one `.sql` file each in `src/Majorsilence.Sql2Postgre.Compat/Sql/`,
  with `{schema}` as the placeholder. A computed column that calls one must be STORED, because
  PostgreSQL 18 allows no user-defined function in a VIRTUAL column; `SchemaTranslator` handles
  that. Name a new helper rather than changing an existing helper's signature, so you don't create
  overloads.
- **Test images built from a Dockerfile** go through Testcontainers' classic builder, not BuildKit.
  Test a change with `DOCKER_BUILDKIT=0 docker build`. The postgres images set
  `ENV PG_VERSION`, which overrides a build argument of the same name.
