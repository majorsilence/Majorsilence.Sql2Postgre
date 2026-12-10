# Majorsilence.Sql2Postgre

A .NET library and `dotnet tool` for migrating Microsoft SQL Server databases to PostgreSQL:
schema, data, T-SQL code (views, functions, stored procedures, triggers and ad-hoc SQL) and the
C# and VB.NET application code that talks to them. The T-SQL is converted to PostgreSQL SQL and
PL/pgSQL, the data is copied with binary `COPY`, and the result is verified against a real
PostgreSQL.

Website: <https://majorsilence.github.io/Majorsilence.Sql2Postgre/>

- **Targets PostgreSQL 15 to 19**, with 18 the default (`--target-version`). Output written for
  one version runs on it; newer syntax has a fallback for older versions or a diagnostic.
- **Output is stock PostgreSQL.** Core features, plus a short list of permitted extensions that
  are used only when a converted object needs them: PostGIS, pgvector, pgcrypto, pg_trgm,
  pg_cron, pgaudit, hstore, uuid-ossp and pg_stat_statements. Restrict them with `extensions`
  in the options file; pg_cron is used only with `--agent-jobs`, and a pg_trgm index only where
  a leading-wildcard `LIKE` needs one or `--trigram-index` asks for it. pgaudit (SQL Server
  Audit) and pg_cron must be in `shared_preload_libraries` on the target server. Any other
  extension needs the maintainer's approval before it is used.
- **Nothing is dropped silently.** What cannot be translated stays in the output as a comment
  with a stable diagnostic code (`S2P1234`), and the object is reported as needing a person.
  [docs/diagnostics.md](docs/diagnostics.md) lists every code, what it means and what to do.
  `.dacpac` input is not supported yet.
- **Clean room.** This tool was written from the T-SQL reference, the PostgreSQL manual and by
  running both engines in tests. The source, tests, mapping tables and docs of other SQL Server
  to PostgreSQL converters were not read or copied (see [ROADMAP.md](ROADMAP.md)).

## Install

```
dotnet tool install --global Majorsilence.Sql2Postgre.Cli
sql2pg --help
```

The tool needs the .NET 10 runtime. The libraries are on NuGet as `Majorsilence.Sql2Postgre.Model`,
`.SqlServer`, `.Translation`, `.Postgres`, `.Data`, `.Compat` and `.CodeConversion`.

## Commands

| Command | What it does |
|---|---|
| `sql2pg assess` | Converts without writing anything, and reports what converts cleanly, with warnings, or needs a person (`--json`, `--html` for the full report). |
| `sql2pg schema` | Writes the PostgreSQL schema as one script per phase (schemas, types, sequences, tables, code, indexes, constraints, foreign keys, triggers), plus `report.json`. |
| `sql2pg apply` | Runs those scripts against a PostgreSQL database. |
| `sql2pg data` | Copies table data with binary `COPY`, in parallel, resumable (`--state`), incremental (`--since`), verified by count or checksum (`--verify`). |
| `sql2pg migrate` | Schema, data, then constraints, indexes and code, then verification. |
| `sql2pg translate <path>` | Translates T-SQL scripts (queries and DML) to PostgreSQL, one `.pgsql` per `.sql`. |
| `sql2pg code <path>` | Converts C# and VB.NET code (ADO.NET, Dapper, Dapper.Contrib, Entity Framework Core) to PostgreSQL through Npgsql. See [docs/code-conversion.md](docs/code-conversion.md). |

`--source` is a SQL Server connection string (anything containing `=`), or a folder or file of
`CREATE` scripts; `--target` is a PostgreSQL connection string; `--config` is a JSON options
file (name style, schema map, type overrides, excluded objects, extensions, target version).
`SQL2PG_SOURCE` and `SQL2PG_TARGET` supply the connections by environment variable.

```
sql2pg assess --source "Server=...;Database=Shop;..." --html report.html
sql2pg schema --source "Server=...;Database=Shop;..." --out out
sql2pg migrate --source "Server=...;Database=Shop;..." --target "Host=localhost;Database=shop;..." --verify checksum
sql2pg translate queries/ --out converted/
sql2pg code MyApp.slnx --out converted-code/ --source scripts/
```

Helper functions that T-SQL built-ins need (date and time, strings, time zones, hashing and so
on) are PL/pgSQL and SQL in a `mssql_compat` schema (`03-compat.sql`), which `schema` writes and
`apply` creates.

Run `assess` first: it shows how much of a database converts as is. The converted code is
checked against both engines in this repository's tests, but a migration of your own database
needs its own review and testing.

## Building

```
dotnet build
dotnet test tests/Majorsilence.Sql2Postgre.Tests
```

The integration tests start SQL Server and PostgreSQL in Docker
(`SQL2PG_PG_VERSION=18 dotnet test tests/Majorsilence.Sql2Postgre.Integration.Tests`).
[docs/IMPLEMENTATION_PLAN.md](docs/IMPLEMENTATION_PLAN.md) is the build plan that was followed,
[BACKLOG.md](BACKLOG.md) records what each step did, and [CHANGELOG.md](CHANGELOG.md) lists the
changes.

## License

Tri-licensed under your choice of MIT, Apache 2.0, or BSD 3-Clause.
See [LICENSE](LICENSE) for the full text of all three licenses.
