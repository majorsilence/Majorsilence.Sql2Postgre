# Changelog

## Unreleased

- **Vectors in EF Core and Dapper** (WP A.19):
  - EF Core: `SqlVector<float>` properties are mapped to pgvector's `Vector` by a converter added
    to the project, `UseNpgsql` gets `UseVector()`, `EF.Functions.VectorDistance` becomes
    `CosineDistance`, `L2Distance` or `MaxInnerProduct`, and the project file gets
    `Pgvector.EntityFrameworkCore`, across the projects that refer to the model's.
  - Dapper: a type handler reads and writes `PostgresSqlVector<float>`.
  - `GetFieldValue<SqlVector<float>>` and `GetFieldValue<SqlJson>` become `GetSqlVector<float>`
    and `GetSqlJson`.
  - Fixed: `PostgresSqlVector<T>` is a struct, as SqlClient's `SqlVector<T>` is, so
    `SqlVector<float>?` with `.Value` and `.HasValue` compiles once converted.
- **SQL Server 2025's built-in functions** (WP 4.37):
  - `||` and `||=` (for variables and `UPDATE … SET`): NULL on either side gives NULL, a value
    of another type is converted as `CAST(x AS varchar(max))` converts it, and two binary values
    give their bytes. `SUBSTRING(x, start)` without a length reads to the end.
  - `UNISTR` becomes `unistr` (a custom escape character is rewritten in a literal string),
    `BASE64_ENCODE` is `encode(…, 'base64')` without PostgreSQL's line breaks (the URL-safe form
    too), `BASE64_DECODE` a helper that takes the URL-safe alphabet and missing padding.
  - `PRODUCT` is an mssql_compat aggregate (int, bigint, decimal(38, 6) or float, as in SQL
    Server; `DISTINCT` and `OVER` too).
  - `REGEXP_LIKE`, `REGEXP_COUNT`, `REGEXP_INSTR`, `REGEXP_SUBSTR` and `REGEXP_REPLACE` become
    PostgreSQL's functions of the same names, a literal pattern rewritten from RE2 to ARE; a
    pattern that is not a literal is passed as it is (S2P3057, Warning). `REGEXP_REPLACE` with a
    start or an occurrence needs PostgreSQL 16.
  - `JSON_OBJECT`, `JSON_ARRAY`, `JSON_OBJECTAGG` and `JSON_ARRAYAGG`, with SQL Server's NULL
    defaults, and `JSON_QUERY … WITH ARRAY WRAPPER` (`jsonb_path_query_array`).
  - `VECTOR_NORM`, `VECTOR_NORMALIZE` (all three norms) and `VECTORPROPERTY` with pgvector.
  - `EDIT_DISTANCE`, `EDIT_DISTANCE_SIMILARITY`, `JARO_WINKLER_DISTANCE` and
    `JARO_WINKLER_SIMILARITY` as mssql_compat helpers; case-insensitive under a `_CI` collation,
    accent-insensitivity reported (S2P3058, Warning).
  - `REGEXP_SPLIT_TO_TABLE` is `regexp_split_to_table … WITH ORDINALITY`; `REGEXP_MATCHES` an
    mssql_compat function with the same five columns.
  - `JSON_VALUE` and `JSON_QUERY` on a json column read the jsonb directly (no cast to json).
  - Reported: the AI functions and `CREATE EXTERNAL MODEL` (S2P3059, Error), `VECTOR_SEARCH`
    (S2P3060, Error), and `JSON_CONTAINS` (S2P3001) whose matching rules the probes did not pin
    down.
- **SqlClient's json and vector types in application code** (WP A.17): `SqlJson` and
  `SqlVector<T>` become `PostgresSqlJson` and `PostgresSqlVector<T>`, classes of the same shape
  that `sql2pg code` adds with `PostgresSqlTypes`; `GetSqlJson` is served like the other `GetSql…`
  getters; `SqlDbType.Json`, `SqlDbType.Vector` and `SqlDbTypeExtensions` map to Npgsql types (a
  vector is sent as `real[]`); the `Microsoft.Data` and `Microsoft.Data.SqlTypes` imports are
  removed. `GetSqlVector` stays reported (S2P8007): Npgsql reads a pgvector column only through a
  type plugin. Generic calls such as `GetSqlVector<float>(i)` were not seen by the converter before.
- **Vectors in application code through the Pgvector package** (WP A.18): `GetSqlVector<T>` is
  served, and `GetSqlValue` gives a `PostgresSqlVector<float>` for a vector column, read through
  pgvector's Npgsql plugin (the `Pgvector` NuGet package, MIT, approved by the maintainer on
  2026-12-11). A vector parameter is sent as pgvector's `Vector`, so it compares with a vector
  column without a cast; `SqlDbType.Vector` becomes `DbType.Object`. `sql2pg code` adds `Pgvector`
  0.3.2 to the project file (and `Directory.Packages.props`) of code that uses vectors, and the
  part of `PostgresSqlTypes` that uses it (`PostgresSqlVector.cs` / `.vb`), which registers the
  plugin before the first connection is made: a module initializer in C#, a
  `PostgresSqlTypes.UseVector()` call before each `New SqlConnection(…)` in VB (S2P8007,
  Warning). Before,
  `GetSqlVector` was reported (S2P8007, Error) and a vector parameter was sent as `real[]`, which
  needed a cast to compare with a vector. A fully qualified `System.Data.SqlDbType.X` now becomes
  `NpgsqlDbType.Y`; before it became `System.Data.NpgsqlDbType.Y`, which does not compile.
- **SQL Server 2025's indexes** (WP 4.37): a JSON index becomes a GIN index on the jsonb column
  (S2P2029, Info); a vector index is not created and the message gives the pgvector hnsw index to
  create instead (S2P2003). The catalog reader read both as ordinary indexes (JSON's column has
  no key ordinal), and the script reader skipped them and external models without a word.
- **SQL Server 2025's json and vector types** (WP 4.37): a `json` column, variable, parameter or
  result becomes `jsonb` (S2P1109, Info: key order, duplicate keys and spacing of the text form
  differ). `vector(n)` keeps its dimension count with pgvector (`vector(n, float16)` becomes the
  float32 `vector(n)`); without pgvector it stays `real[]` (S2P1107). The catalog reader reads a
  vector column's dimensions and base type from `sys.columns` on 2025 (`TYPE_NAME` says
  `varbinary`); the data copy writes json as jsonb, and data verification compares json as the
  document and vectors as their elements. `VECTOR_DISTANCE('dot', …)` had the wrong sign: SQL
  Server's dot distance is the negative inner product, as pgvector's `<#>` is.
- **Tests:** SQL Server 2025 (`Engines.SqlServer2025Async`) and a PostgreSQL with pgvector
  (`Engines.PgVectorAsync`, built from `Infrastructure/postgres-pgvector`) for the both-engines
  tests of 2025's types; 2022 stays the default source.
- **Project website**: a GitHub Pages site in `site/` (overview, real before/after conversions,
  commands, getting started, links to the docs), published by `.github/workflows/pages.yml` on
  every push to `main` that changes it. Set the repository's Pages source to GitHub Actions.
- **SQL Server 2025's grammar** (WP 4.37, first part): T-SQL is parsed with the SQL Server 2025
  parser (`TSql170Parser`; it was 2022's), so 2025 syntax no longer stops a module at a parse
  error. Every 2022 golden file translates as before. `CURRENT_DATE` translates to `current_date`;
  a parameterless call the translator does not know is reported instead of becoming
  `current_user`. `TOP … WITH APPROXIMATE` becomes the exact `LIMIT`.
- **Publishing:** `publish-nuget.yml` takes `NUGET_USER` from a repository variable or secret; it
  read only the variable, and with the secret set the 0.1.0 publish run failed at the NuGet login.
- **Release notes:** the draft release `build.yml` makes for a `v*` tag starts with that version's
  CHANGELOG section and a link to the whole file (it had only GitHub's generated notes).
- **Version:** `Directory.Build.props` says 0.1.1, the next version after the 0.1.0 release
  (packages built from `main` without a tag said 0.1.0).
- **Tests:** test processes build the Docker test images one at a time, through a lock file.
  `dotnet test` runs the net10.0 and net11.0 tests at once, and one process could delete the
  image the other had just built ("No such image: sql2pg-mssql-fts:2022", seen in CI on 15).
- **Tests:** when a corpus backup's restore fails in SQL Server recovery (error 41316, internal
  error code 0x82000007, most of the red CI runs), the corpus tests write SQL Server's error log
  to the output, free its caches and restore once more.

## 0.1.0 - 2026-12-09

The first release. It converts a SQL Server database to PostgreSQL 15 to 19 (18 is the default)
and checks the result against both engines:

- **Schema:** tables, types, keys, indexes, sequences, defaults, computed columns, temporal
  tables, graph tables, full-text indexes and more, written as ordered PostgreSQL scripts
  (`sql2pg schema`, `apply`, `assess`).
- **Data:** copied with binary `COPY`, in parallel, resumable and incremental, verified by count
  or checksum (`sql2pg data`, `migrate`).
- **T-SQL code:** views, functions, stored procedures, triggers and ad-hoc queries become SQL
  and PL/pgSQL, with helper functions in an `mssql_compat` schema for built-ins PostgreSQL
  lacks (`sql2pg translate`).
- **Application code:** C# and VB.NET using ADO.NET, Dapper, Dapper.Contrib or Entity Framework
  Core is converted to use Npgsql (`sql2pg code`).
- **Output is stock PostgreSQL** plus the permitted extensions (PostGIS, pgvector, pgcrypto,
  pg_trgm, pg_cron, pgaudit, hstore, uuid-ossp, pg_stat_statements), each used only when a
  converted object needs it.
- **Reported, not converted:** nothing is dropped silently. What cannot be translated stays in
  the output as a comment with a stable diagnostic code and the object is reported as needing a
  person (encrypted modules, CLR objects, and the other cases `docs/diagnostics.md` lists under
  Error). `.dacpac` input is not supported yet.

The entries below are every change made while the tool was built, newest first.

- **Time zones newer SQL Server images list:** `mssql_compat.time_zone` maps Alberta, British
  Columbia and Manitoba Standard Time (`America/Edmonton`, `America/Vancouver`,
  `America/Winnipeg`), which later `mcr.microsoft.com/mssql/server:2022` images added to
  `sys.time_zone_info` (144 zones, not 141). `AT TIME ZONE` with those names raised "cannot be
  found" on PostgreSQL. The offsets agree with SQL Server's; `is_currently_dst` can differ for
  them, and Morocco's offset differs in January 2026.
- **Packaging:** the packages declare the license as the SPDX expression
  `MIT OR Apache-2.0 OR BSD-3-Clause` (they named the `LICENSE` file, which still ships in each
  package); the README is rewritten for a first release. `sql2pg assess`'s effort line says the
  points are per diagnostic ("each diagnostic counts Info 0, Warning 1, Error 5").

- **Graph paths** (WP 4.36): `SHORTEST_PATH`, `LAST_NODE` and the `WITHIN GROUP (GRAPH PATH)`
  aggregates translate in a `SELECT` (they were S2P3052), each search a `LATERAL` recursive query:
  core PostgreSQL, no helper. Where several paths are equally short, which one is followed can
  differ (S2P3056, Info).
- **EF Core's full-text search** (WP A.16): `EF.Functions.Contains` and `FreeText` become
  `EF.Functions.ToTsVector(config, column).Matches(PostgresEfFunctions.ContainsQuery(config, ...))`
  (S2P8042 a Warning; they were Errors), which uses the converted full-text index. The
  configuration is the index's, read from `--source`, or the language argument.
- **Characters code page 1252 lacks** (WP 4.35): converting an `nvarchar` value to `varchar` or
  `char` writes them as SQL Server does, a best fit (`Łódź` → `Lódz`) or `?`, through the
  new `mssql_compat.best_fit_1252`. It kept the characters, and converting or hashing the result
  failed (SQLSTATE 22P05).
  - Explicit `CAST`, `CONVERT`, `TRY_CAST` and `TRY_CONVERT` of Unicode values now call the helper;
    a computed column that has one becomes STORED. Implicit writes still keep the characters.
  - Without the compat schema the cast stays plain, with the new S2P3055 (Info).
  - A function that uses only the string and byte helpers is IMMUTABLE again (it was STABLE).
- **`sys.time_zone_info` and the `tzoffset` date part** (WP 4.34):
  - queries of `sys.time_zone_info` translate (they were S2P3043), to a view the `time_zone` helper
    now creates: SQL Server's 141 zone names, with the current offset and summer time PostgreSQL's
    time zone data gives;
  - `DATEPART(tzoffset, …)` and `DATENAME(tzoffset, …)` translate for `AT TIME ZONE`, the offset
    functions, `SYSDATETIMEOFFSET()` and `datetime2` (they were S2P3001). A stored `datetimeoffset`
    has no offset left and is still reported;
  - **fix:** `DATEPART` and `DATENAME` of `SYSDATETIMEOFFSET()` gave UTC's parts; they now give the
    session's local time, as `CAST` of it does.
- **Time zones** (WP 4.33): `AT TIME ZONE`, `SWITCHOFFSET`, `TODATETIMEOFFSET` and
  `DATETIMEOFFSETFROMPARTS` translate (they were S2P3001).
  - SQL Server's Windows zone names (all 141 of SQL Server 2022) map to IANA names through the new
    `mssql_compat.time_zone` helper; a local time that happens twice takes the earlier offset, as in
    SQL Server.
  - They give the instant (`timestamptz`); `CAST`/`CONVERT` to a date or time type, `DATEPART`,
    `DATENAME`, `YEAR`, `MONTH` and `DAY` give the local time in the zone or offset, as in SQL
    Server. Elsewhere the new S2P3054 says the offset is not kept.
- **EF Core's time zone functions** (WP A.15): `EF.Functions.AtTimeZone` and
  `DateTimeOffsetFromParts` become `PostgresEfFunctions` methods over the same helpers (S2P8042 a
  Warning; it was an Error). A `DateTimeOffset` read back has offset zero: the same instant.
- **Dapper's static `AsTableValuedParameter` and reading `SqlValue`** (WP A.14):
  `SqlMapper.AsTableValuedParameter(rows[, typeName])` becomes `PostgresDapperTableValue.From(rows)`
  like the extension form; and reading `parameter.SqlValue` becomes
  `PostgresSqlTypes.SqlValue(parameter)`, the SqlTypes value for the parameter's value (S2P8007 is a
  Warning there). Still reported: `GetSqlJson` / `GetSqlVector`, `EF.Functions.AtTimeZone` and
  `DateTimeOffsetFromParts`, full-text `Contains` / `FreeText`, and SQL built at run time.
- **SqlDataRecord table-valued parameters** (WP A.13): `sql2pg code` renames `SqlDataRecord` and
  `SqlMetaData` to `PostgresDataRecord` and `PostgresMetaData`, classes it adds to the project (C# or
  VB) with the same constructors and `Set…` methods, and removes the
  `Microsoft.Data.SqlClient.Server` and `Microsoft.SqlServer.Server` imports. The rows of an
  `IEnumerable<SqlDataRecord>` go to the routine as text like a `DataTable`'s, also through Dapper's
  `AsTableValuedParameter`. S2P8003 is a Warning there (it was an Error).
- **More of EF Core's SQL Server functions** (WP A.12): `EF.Functions.DateTimeFromParts`,
  `DateTime2FromParts`, `SmallDateTimeFromParts`, `TimeFromParts`, `DataLength` (a string counts
  UTF-16 bytes, as SQL Server does for `nvarchar`; a `byte[]` `octet_length`) and `DateDiffNanosecond`
  join the methods `PostgresEfFunctions` maps, through five new `mssql_compat` helpers
  (`datetimefromparts`, `datetime2fromparts`, `smalldatetimefromparts`, `timefromparts`,
  `datalength_nvarchar`). Still reported: `DateTimeOffsetFromParts`, full-text `Contains` and
  `FreeText`, `AtTimeZone`.
- **`DATEDIFF(nanosecond, …)`** (fixed in WP A.12): the `mssql_compat.datediff` helper had no branch
  for `nanosecond`, so the T-SQL call returned NULL; it now counts nanoseconds.
- **EF Core's SQL Server functions** (WP A.11): `sql2pg code` turns `EF.Functions.DateDiffYear` …
  `DateDiffMicrosecond`, `IsDate`, `IsNumeric` and `DateFromParts` into methods of
  `PostgresEfFunctions`, a class it adds to the project (C# or VB), which EF maps to
  `mssql_compat.datediff`, `isdate`, `isnumeric` and `make_date` with SQL Server's results, and adds
  `PostgresEfFunctions.Register(modelBuilder)` to the DbContext's `OnModelCreating`, in whichever
  file of the project it is. S2P8042 is a Warning for these (it was an Error).
- **The helpers converted code needs** (WP A.11): `sql2pg code` writes `sql2pg-compat.sql` with the
  `mssql_compat` functions the converted code calls (SQL in code, EF functions), to run once against
  the database. S2P8013 says so.
- **An expression-bodied `OnModelCreating`** (WP A.6, fixed in WP A.11) is given a block body to hold
  the naming loop; it was a Warning before.
- **Dapper table-valued parameters** (WP A.10): `sql2pg code` turns `rows.AsTableValuedParameter(…)`
  into `PostgresDapperTableValue.From(rows)`, from a class it adds to the project (C# or VB) next to
  `PostgresTableValue`: a Dapper parameter that adds itself as an `NpgsqlParameter` of
  `NpgsqlDbType.Unknown` holding the rows as text. A `DataTable` passed in a Dapper call's
  anonymous object, which Dapper sends as a table-valued parameter, is wrapped the same way.
  S2P8003 is a Warning there (it was an Error), and stays an Error for
  `SqlMapper.AsTableValuedParameter(rows, …)` and a `DataTable` under an implicit member name.
- **Stored procedure calls** (WP A.4, fixed in WP A.10): Dapper's `DynamicParameters` filled outside
  the block of the call (before a `using` or `if` block, say) are renamed to the converted
  procedure's parameters too.
- **SqlTypes from application code** (WP A.9): `sql2pg code` no longer reports `SqlString`,
  `SqlInt32` and the other `System.Data.SqlTypes`, which are .NET's own. SqlDataReader's
  `GetSql…` getters stay as they are, served by `PostgresSqlTypes`, a class it adds to the project
  (C# or VB) with the same getters for any data reader; parameter values in a file that uses
  SqlTypes are wrapped in `PostgresSqlTypes.Value(…)`, and `SqlValue = x` becomes `Value = …`.
  S2P8007 is a Warning for the getters and Info for the values; reading `SqlValue` and `GetSqlJson`
  stay Errors. `PostgresBulkCopy` and `PostgresTableValue` take SqlTypes values in a `DataTable`.
  `docs/code-conversion.md` now describes the classes added for WP A.7 and A.8 too.
- **Table-valued parameters from application code** (WP A.8): `sql2pg code` makes
  `SqlDbType.Structured` parameters `NpgsqlDbType.Unknown` and wraps their values in
  `PostgresTableValue.From(…)`, a class it adds to the project (C# or VB) that writes a
  `DataTable` or data reader as the text of the converted routine's composite array; `TypeName`
  is removed. S2P8003 is now a Warning where this is done, and stays an Error where the value
  cannot be found, for `SqlDataRecord` / `SqlMetaData`, and for Dapper's `AsTableValuedParameter`.
- **Stored procedure calls** (WP A.4, fixed in WP A.8): a command declared in a `using (…)`
  statement (`Using … End Using` in VB) no longer shares its parameters with a later command of the
  same name, which made the converter fail on the file; and a parameter built in a variable and
  added with `Parameters.Add(p)` is renamed to the converted routine's parameter too.
- **SqlBulkCopy converts** (WP A.7): `sql2pg code` renames `SqlBulkCopy` and its companion types to
  `PostgresBulkCopy`, a class of the same shape over Npgsql's binary COPY that it adds to the
  project (C# or VB). S2P8004 is now a Warning (it was an Error) that says what differs.
- **Graph tables** (WP 4.31): `CREATE TABLE … AS NODE | AS EDGE` convert, from SQL Server's
  catalog or a script, with SQL Server's ids kept (S2P1108).
  - `$node_id`, `$edge_id`, `$from_id` and `$to_id` are text columns of those names holding SQL
    Server's JSON ids; the data copy keeps them, and the `graph` helper's row trigger numbers new
    rows on, checks ids given by hand and writes edge ends in SQL Server's form.
  - `MATCH(a-(e)->b)` becomes joins on them; edge constraints (`CONNECTION … [ON DELETE CASCADE]`)
    become triggers that refuse and cascade as SQL Server does.
  - `OBJECT_ID_FROM_NODE_ID`, `GRAPH_ID_FROM_NODE_ID`, `NODE_ID_FROM_PARTS` and the edge forms
    translate; `sys.tables` has `is_node` and `is_edge`.
  - `SHORTEST_PATH` and `LAST_NODE` are reported (S2P3052), and `PREDICT` (S2P3053); both were
    S2P3001 before.
- **More of XML DML** (WP 4.32): `xml.modify()` now translates `delete`, `insert` of sequences,
  enclosed expressions (`{…}`) in constructors, `insert attribute … {…}` and `insert text {…}`,
  each checked against SQL Server's documents. A `delete` was S2P3040 before.
- **The data-load simulation on SQL Server too** (WP 4.30): a corpus test runs WideWorldImporters'
  data-load simulation on both engines from the same backup (three days, the same arguments) and
  compares what it adds: each count within half to twice SQL Server's (the simulation is random),
  and the same business rules on both.
  - Fixed: the test containers' SQL Server is capped at 3 GB (`MSSQL_MEMORY_LIMIT_MB`). Uncapped,
    the simulation filled Docker Desktop's VM, which stopped with every container in it; that was
    the test-host crash WP 4.28 could not explain.
- **SQL Server Audit over pgaudit** (WP 4.29, `pgaudit` approved as a permitted extension):
  `CREATE` / `ALTER` / `DROP SERVER AUDIT`, `SERVER AUDIT SPECIFICATION` and `DATABASE AUDIT
  SPECIFICATION` in a routine or its dynamic SQL convert, so WideWorldImporters'
  `Configuration_ApplyAuditing` and `Configuration_RemoveAuditing` do: Manual 0.
  - An audit and its specifications are rows of `mssql_compat.server_audits`,
    `audit_specifications` and `audit_actions`, read by `sys.server_audits`,
    `sys.server_audit_specifications` and `sys.database_audit_specifications` (S2P3043 before).
  - `mssql_compat.apply_audit()` sets `pgaudit.log` and `pgaudit.role` for the database from what
    is enabled (created disabled, as in SQL Server). Action groups map to pgaudit classes; what has
    none is reported (S2P5079). S2P5078 says how audits convert.
  - Needs `pgaudit` in `shared_preload_libraries`; with the extension off the DDL is reported as before.
- **WideWorldImporters' data-load simulation** (WP 4.28): `Configuration_ApplyDataLoadSimulationProcedures`
  and `PopulateDataToCurrentDate` now convert, with and without PostGIS.
  - `sys.syslanguages` is answered (`mssql_compat.sys_syslanguages`, in the `catalog` helper),
    with the 34 languages SQL Server 2022 lists.
  - Without PostGIS, a point's `Lat`, `Long`, `STX` and `STY` are read from the WKB the column
    holds (`mssql_compat.wkb_point_coord`, core PostgreSQL). They were reported (S2P3030) before.
  - `sys.tables` has `is_memory_optimized` (always 0).
  - Fixed: `DATEADD` of a string is typed `datetime`, so `CONVERT(nvarchar, DATEADD(…, '20130101'), 126)`
    translates.
  - Fixed: a `WITH` in front of an `INSERT` is known to the `INSERT`'s source (it was read as a table).
  - Fixed: `SET t.col += x` in a `MERGE` or `UPDATE … FROM` qualifies the target's column, which
    PostgreSQL reported as ambiguous when the source had a column of the same name.
- **`HASHBYTES` hashes SQL Server's bytes** (WP 4.27): a string is hashed as SQL Server stores it,
  UTF-16LE for `nvarchar` and the collation's code page for `varchar` and `char` (with its
  padding), so hashes match SQL Server's.
  - Fixed: a `varchar` value with a non-ASCII character hashed its UTF-8 bytes, giving a
    different hash with no diagnostic. An `nvarchar` value did too, with S2P3008, which is now
    reported only when the compat schema is disabled.
  - Fixed: a persisted computed column over `HASHBYTES` of a string failed to apply
    ("generation expression is not immutable"), because `convert_to` is only STABLE.
- **`COMPRESS` and `DECOMPRESS`** (WP 4.26): WideWorldImporters' `Website.VehicleTemperatures`
  and the routine its data-load simulation creates now convert.
  - `DECOMPRESS` is `mssql_compat.decompress`, an inflate in PL/pgSQL that reads any gzip, with
    SQL Server's results for cut-off and corrupt input.
  - `COMPRESS` is `mssql_compat.compress`, which writes valid gzip with stored blocks: not
    smaller, and not SQL Server's bytes (S2P3051).
  - Fixed: conversions between binary and string types keep the bytes (UTF-16LE for `nvarchar`,
    the code page for `varchar`). `CAST`, `CONVERT` and implicit conversions gave the bytes' hex
    text before, and read a string's backslashes as escapes.
  - Fixed: `SUBSTRING` of binary data returns bytes, not characters of their hex text, and `+`
    of two binary values concatenates them instead of failing.
- **WideWorldImporters' full-text configuration** (WP 4.25): `Configuration_ApplyFullTextIndexing`
  and `Configuration_ConfigureForEnterpriseEdition` now convert (WideWorldImporters: 7 Manual
  objects → 5).
  - `sys.fulltext_catalogs` and `sys.fulltext_indexes` are answered, from two new tables of the
    `catalog` helper that the converter fills with the source's catalogs and full-text indexes.
    The readers keep the catalogs, and each full-text index's KEY INDEX, catalog and change
    tracking.
  - In routines and their dynamic SQL, `CREATE`/`DROP FULLTEXT CATALOG` change the catalog table,
    and `CREATE`/`DROP FULLTEXT INDEX` create or drop the GIN index and its row (the index used
    to be skipped with S2P2003). They fail where SQL Server's do.
  - A full-text index a routine creates is known to the translation, so searches of the table
    translate.
  - A procedure that dynamic SQL creates again with another definition is translated from that
    definition when its callers see the same parameters and results (S2P5060 otherwise, as
    before). The helpers a routine created by dynamic SQL needs are now created too.
  - Fixed: a computed column that is not persisted and that a procedure indexes (`CREATE INDEX`
    or `CREATE FULLTEXT INDEX`) became VIRTUAL on PostgreSQL 18 and 19, so the procedure failed
    when it ran. It is now STORED (S2P2001).
- **xml `modify()`** (WP 4.24): `UPDATE … SET col.modify('…')` and `SET @x.modify('…')` now
  translate, through the new mssql_compat helper `xml_modify`, which rebuilds the document's text
  at the node the path finds (S2P3050):
  - `insert <element> as first into | as last into | into | before | after (path)[1]`;
  - `replace value of (path)[1] with expr` on a text node, an attribute or (typed xml) an
    element, `expr` from strings, numbers, `sql:column`, `sql:variable`, `data(path)` and
    `+ - * div`, typed and written as SQL Server types and writes them (xs:double for untyped
    nodes in arithmetic, the schema collection's type for typed ones).
  - `delete` and the other forms stay reported (S2P3040). AdventureWorks has no Manual objects
    left.
  - The readers keep each XML schema collection's schema documents
    (`SourceDatabase.XmlSchemaCollections`), from which the element types are read.
- **Fixed for every trigger:**
  - `UPDATE(col)` of an xml or json column failed when the trigger ran (PostgreSQL has no `=`
    for them); the text is compared now. AdventureWorks' `Person.iuPerson` failed on every
    UPDATE of `Person.Person`.
  - A computed column that is not persisted became a VIRTUAL generated column on PostgreSQL
    18 and 19, and those are NULL in a trigger's `inserted` / `deleted` rows. A computed column
    a trigger on its table names is now STORED (S2P2001).
- **AdventureWorks' last Manual objects** (WP 4.23):
  - A computed column or default may call a user-defined function that is IMMUTABLE: the
    function, and the ones it calls, are created with the tables, before the table.
    AdventureWorks' `Sales.Customer` (its `AccountNumber` calls `ufnLeadingZeros`) now converts.
  - INSTEAD OF triggers on tables become BEFORE … FOR EACH ROW triggers that run the body and
    return NULL; the body's own statements on the table pass through (S2P6004, now a Warning).
  - `ROLLBACK` in a trigger no longer raises at once (which ran a surrounding CATCH): the rest
    of the trigger runs and the trigger then fails the statement, as SQL Server does.
    `@@TRANCOUNT` in a trigger is 1, or 0 after its `ROLLBACK`.
  - An IF or WHILE condition that starts with a CASE is written in parentheses; it did not
    compile in PL/pgSQL (a procedure with `IF IS_ROLEMEMBER(N'db_owner') = 1`, for one, failed
    when it ran).
- **Test images are reused.** The container tests' own images (full-text SQL Server, pg_cron,
  PostGIS for 19) are built only when missing or when their Dockerfile folder or build
  arguments change (a hash in the `sql2pg.built-from` label), and a rebuild replaces the old
  image. Each run used to rebuild them and leave the previous build behind untagged (about
  5 GB per run for the full-text image).
- **The remaining small gaps** (WP 4.22):
  - `TRY_CONVERT` with a style: a date to text translates as `CONVERT` does; text to datetime2
    or date under styles 126 and 127 uses the new IMMUTABLE helper
    `mssql_compat.try_convert_iso8601`, which reads the ISO 8601 layouts SQL Server reads
    (S2P3049). WideWorldImporters' `Sales.Invoices` and its index now convert.
  - With `caseInsensitive: icuCollation`, `CHARINDEX`, `REPLACE` and `STRING_SPLIT` on a
    case-insensitive column match case-insensitively on every target (they failed before 18,
    and `CHARINDEX` was case-sensitive on 18); `ISNUMERIC` on such a column no longer fails.
  - A temporal table's `HISTORY_RETENTION_PERIOD` (S2P2028) and typed xml columns (S2P2027)
    are reported.
- **Syntax the translator read past** (WP 4.21). These were dropped without a diagnostic, and
  are now translated or reported:
  - Named windows: `WINDOW w AS (…)` with `OVER w` / `OVER (w ORDER BY …)` lost the window
    (`OVER ()`); now PostgreSQL's `WINDOW` clause.
  - `TRIM(LEADING | TRAILING chars FROM s)` trimmed both ends; now `ltrim` / `rtrim`.
  - `TABLESAMPLE (n PERCENT) [REPEATABLE (seed)]` read the whole table; now `TABLESAMPLE SYSTEM`
    (S2P4017; `n ROWS` is reported).
  - In a routine, `ALTER TABLE … ADD c … NULL DEFAULT x` without `WITH VALUES` filled the existing
    rows with the default; now they stay NULL, as in SQL Server.
  - `WITH XMLNAMESPACES` (S2P3048) and `EXEC (…) AS USER = …` (S2P5063) are reported.
  - HIDDEN, masked and Always Encrypted columns are read from the catalog and scripts and
    reported (S2P2027).
  - `SET` options that change results (`DATEFIRST`, `DATEFORMAT`, `LANGUAGE`, `ROWCOUNT` in a
    script, `ANSI_NULLS OFF`, …) are a Warning that says what changes, not an Info; in dynamic
    SQL they were not reported at all.
  - A unit test fails when a ScriptDom node type the converter handles has a property the source
    never reads and that is not on a reviewed list with its reason.
- **PostgreSQL 19** (WP 4.20):
  - `targetVersion` (and `--target-version`) accepts 19; 18 stays the default. CI runs the
    container tests on 15–19.
  - `FIRST_VALUE`, `LAST_VALUE`, `LAG` and `LEAD` with `IGNORE NULLS` translate for 19, which
    added them. `LAG`/`LEAD` with an offset other than 1 or a default follow SQL Server's rule,
    which is not the standard's that PostgreSQL uses. Before 19 they are reported (S2P3047)
    instead of losing `IGNORE NULLS`, which the converter used to drop without a word.
  - PostgreSQL 19 reserves no new keywords, so names are quoted as for 18.
  - An index's included columns that could make its rows longer than PostgreSQL's btree limit
    (2704 bytes) are left out of the index, widest first (S2P2026). SQL Server does not limit
    included columns, and a long value failed the INSERT on every version. PostgreSQL 19's lz4
    compression made it fail for AdventureWorks' `IX_ProductReview_ProductID_Name` at
    `CREATE INDEX`.
  - The container tests build a PostGIS image for 19 from the PGDG package, since postgis/postgis
    has no 19 image yet.
- **Roles, catalog views and server feature checks** (WP 4.19):
  - `sys.database_principals` and `sys.database_role_members` are answered from PostgreSQL's
    roles. `CREATE ROLE`, `ALTER ROLE … ADD MEMBER` / `DROP MEMBER` / `WITH NAME =` and
    `DROP ROLE` in routines and their dynamic SQL become PostgreSQL roles, `GRANT` and `REVOKE`,
    with role names kept as written (S2P5077).
  - `sys.indexes` lists each converted table's primary key, unique constraints and indexes under
    their SQL Server names, and heaps, from the new `mssql_compat.index_names` table.
  - An IF on a `SERVERPROPERTY` value that PostgreSQL answers with a constant
    (`SERVERPROPERTY(N'IsXTPSupported') = 0`) is decided at conversion: the branch that never
    runs stays as a comment (S2P3046). Procedures that set up In-Memory OLTP, columnstore indexes,
    partitioning or PolyBase behind such a check now convert.
  - Catalog views of SQL Server features PostgreSQL does not have (audits, partitioning,
    filegroups, full-text catalogs, logins, …) say which feature in their S2P3043 message.
- **DDL in dynamic SQL** (WP 4.18):
  - Dynamic SQL whose pieces are constants where the text is put together (variables last set to
    literals, `NCHAR(13)`, `QUOTENAME(N'x')`, `CASE` on constants) is folded into known text.
    An assignment anywhere in a `WHILE` around the EXEC makes a variable unknown, which also
    fixes following the SQL text back through a loop.
  - `CREATE PROCEDURE`/`FUNCTION`/`TRIGGER` in such dynamic SQL is translated as the database's
    own would be and created with `EXECUTE`. Procedures that call a procedure only dynamic SQL
    creates now resolve it (was S2P5027).
  - In routines and dynamic SQL: `DROP TRIGGER` (the trigger on its table and its function, per
    event; was S2P5070), `ALTER SEQUENCE … RESTART`, the DDL of WP 4.1, and
    `CREATE`/`DROP SECURITY POLICY` as row-level security: `ENABLE` and `FORCE ROW LEVEL
    SECURITY`, one policy per command (S2P5076).
  - A translated dynamic SQL string with several statements runs as one `EXECUTE` each; they
    were joined without semicolons. Dynamic SQL is written for the target version (was 18).
  - A number put in at run time where T-SQL takes only a number (`RESTART WITH ' + CAST(@n AS
    nvarchar(20))`) no longer fails to parse.
  - `SESSION_CONTEXT(N'key')` reads the setting `sql2pg.session_key` (S2P3045);
    `STRING_ESCAPE(x, 'json')` and `CONVERT` styles 6, 7, 106 and 107 are translated.
- **PostgreSQL 15, 16 and 17** (WP 4.17): the output runs on every version from 15 to 18; 18
  stays the default. Pick the version with `targetVersion` in the config or the new
  `--target-version` option (`assess`, `schema`, `migrate`, `translate`, `code`).
  - `OUTPUT` before 18, which has no `old`/`new` in `RETURNING` (S2P4015): `inserted` and
    `deleted` read the target row (`INSERT`, `DELETE`, an `UPDATE`'s new values); an `UPDATE`'s
    `deleted` reads the old row from a copy of the table joined by primary key (by ctid, with a
    Warning, when there is none); `MERGE … OUTPUT` on 17 NULLs the columns of the rows the
    pseudo-table does not see, and on 15 and 16 it is reported (`MERGE … RETURNING` is new in 17).
  - `MERGE … WHEN NOT MATCHED BY SOURCE` before 17: each by-source `UPDATE`/`DELETE` runs as a
    data-modifying CTE of the statement on the target rows no source row matches (S2P4016).
  - With `IcuCollation`, `LIKE` on a case-insensitive column becomes
    `lower(col COLLATE "default") LIKE lower(pattern)` before 18, which allows no `LIKE` on a
    nondeterministic collation. `SIMILAR TO` (T-SQL `[a-c]` patterns) on such a column does so on
    every version, 18 included, since no version allows regular expressions on it (S2P1302).
  - Container tests convert for the PostgreSQL they run on (`SQL2PG_PG_VERSION`), and CI runs
    them on 15, 16, 17 and 18.
  - The pg_cron test image names its package by the base image's `PG_MAJOR`: built by
    Testcontainers (the classic builder), the image's own `PG_VERSION` environment variable
    overrode the build argument, the build failed, and the Agent-job test was skipped.
- **Incremental data sync** (WP 4.16): `sql2pg data --since state.json` copies every table whole
  the first time, then only what changed: by rowversion (a rowversion column and a primary key),
  by change tracking (`CHANGETABLE(CHANGES …)`, deletes included), or the whole table again. The
  rows are upserted (`INSERT … ON CONFLICT (pk) DO UPDATE`) from a staging table, one transaction
  per table, and the state file records each table's high-water mark (S2P7010).
- **SQL Server Agent jobs** (WP 4.15): with `--agent-jobs` (`assess`, `schema`, `migrate`, live
  source), the jobs with T-SQL steps in the database are read from msdb. Each becomes a procedure
  in `sql2pg_agent` that runs its steps in order, with their quit/next-step actions. With
  `pg_cron` enabled, each schedule cron can express (daily, weekly, monthly; at a time, or every
  N minutes or hours) becomes `cron.schedule(…, 'CALL …')`, switched off when disabled (S2P2025).
  Other schedules (S2P2023) and non-T-SQL steps or jumps to steps (S2P2024) are reported.
  Container tests can use a PostgreSQL with pg_cron (`Infrastructure/postgres-cron/Dockerfile`).
- **Trigram indexes** (WP 4.14, with `pg_trgm` enabled): a varchar/nvarchar/text column that
  converted views and routines search with a leading-wildcard `LIKE` gets
  `CREATE INDEX … USING gin (col gin_trgm_ops)` (S2P2022, Info), and so does each column named by
  the new `trigramIndexes` option or `--trigram-index schema.table.column`. Index keys can carry an
  operator class.
- **Remaining DML forms** (WP 4.13):
  - `UPDATE TOP (n)` and `DELETE TOP (n)` pick the rows by ctid in a key query with `LIMIT n`
    (S2P4009 is Info).
  - `UPDATE`/`DELETE` whose target is inside an outer join pick the rows by ctid from the whole
    `FROM` clause (S2P4008 is Info; an Error when `SET` reads the joined tables). An unaliased
    target inside a join is now recognised as one.
  - `FOR XML RAW`, `AUTO` (one table) and `PATH` build XML with `xmlelement`, `xmlattributes`,
    `xmlforest` and `xmlagg`, with `ELEMENTS`, `ROOT` and `TYPE`. `FOR XML PATH` without a name
    is `PATH('row')`, not the `PATH('')` concatenation.
- **Error context through calls** (WP 4.12): a CATCH block that calls a procedure, dynamic SQL
  or a function publishes its error in `sql2pg.error_*` session settings (again after a COMMIT or
  ROLLBACK in it) and clears them when it is done; `ERROR_*()` outside a CATCH block reads them,
  so an error-logging procedure (AdventureWorks' `uspLogError`) logs the caller's error. S2P5043
  is now Info.
- **Connection strings in configuration files** (WP 4.11): `sql2pg code` converts every SQL
  Server connection string in `appsettings*.json` (comments allowed) and in `web.config`/
  `app.config` (`connectionStrings` and `appSettings`, with a SqlClient `providerName` becoming
  `Npgsql`), editing the files in place (S2P8052). Diagnostics name the setting, never its value.
  Database projects are left alone (S2P8051).
- **Catalog queries** (WP 4.10):
  - `sys.objects`, `sys.tables`, `sys.views`, `sys.procedures`, `sys.sequences`, `sys.schemas`,
    `sys.columns` and `INFORMATION_SCHEMA.TABLES`/`VIEWS`/`COLUMNS`/`ROUTINES`/`SCHEMATA` become
    views in `mssql_compat` that list the converted objects under their SQL Server names, so
    comparisons with SQL Server names keep working, variables included.
  - The new `catalog` helper holds those views, the table of SQL Server and PostgreSQL names
    (`mssql_compat.object_names`, filled by the converter) and the functions `OBJECT_ID`,
    `OBJECT_NAME`, `SCHEMA_NAME`, `SCHEMA_ID`, `COL_LENGTH`, `COLUMNPROPERTY` and
    `OBJECTPROPERTY`. Ids are PostgreSQL oids.
  - `DB_ID`, `DB_NAME(id)`, `IS_ROLEMEMBER` and more `SERVERPROPERTY` properties are translated.
  - S2P3043 reports a catalog view or property that is not answered; S2P3044 notes the emulation.
- **char semantics** (WP 4.9):
  - A char(n) value keeps its trailing spaces where SQL Server makes it a string: a varchar
    CASE/IIF/COALESCE/ISNULL branch, `+`, CAST/CONVERT to varchar or text, and the string
    functions (UPPER, LOWER, LEFT, RIGHT, SUBSTRING, REPLACE, LTRIM, REVERSE, REPLICATE, CHARINDEX,
    STRING_AGG). It becomes `rpad(x, n)`, which comparisons drop again, since both engines compare
    without trailing spaces.
  - CASE, COALESCE and IIF over strings are typed as SQL Server types them: Unicode if any branch
    is, varying if any branch is, and the longest length (`'ALL'` beside char(12) is varchar(12),
    not varchar(3)).
  - LIKE on char with a non-Unicode pattern leaves off the value's trailing spaces as SQL Server
    does: as text, as it is, or through the new `mssql_compat.char_like`, depending on how the
    pattern ends. A char pattern keeps its padding.
  - pubs' `reptq3` agreement query is at 100 (was 50).
- **Spatial methods with PostGIS** (WP 4.8, with `postgis` enabled):
  - geography and geometry methods and properties become `ST_*` functions: distance, the
    predicates, area, length (a polygon's perimeter), buffer (`quad_segs=32`), the WKT/WKB output,
    type and point accessors, `Lat`/`Long`/`STX`/`STY`/`STSrid`, and the constructors
    (`Point`, `STGeomFromText`, `Parse`, …). Set operations, envelope, centroid, `MakeValid` and
    `Reduce` for geometry.
  - `STAsText`/`ToString` keep SQL Server's spelling through the new `mssql_compat.spatial_text`
    helper.
  - S2P3031 notes where PostGIS answers slightly differently (buffers, geography containment on
    the boundary).
  - Fixed the PostGIS data copy, which had only been unit-tested until now:
    - geography/geometry values were read out of column order under sequential access;
    - SRID 0 is written as plain WKB, as PostGIS stores it;
    - the verifier reads PostGIS columns as EWKB.
  - The catalog reader now gives spatial and XML indexes their column (it gave none, so a GiST
    index failed to apply).
  - Container tests can use a PostGIS PostgreSQL (`postgis/postgis:18-3.6`), and the corpus scan
    migrates the three databases with geography columns with `postgis` too.
  - `mssql_compat` helpers that need an extension say so (`-- requires:`).
- **Full-text search** (WP 4.7):
  - A full-text index becomes a GIN index with a `to_tsvector` expression per column, in each
    column's language (`english` for 1033; S2P2021 for a language with no configuration, a
    varbinary document column, or a stoplist other than the system one).
  - `CONTAINS` and `FREETEXT` test each searched column against the same expressions, so the
    index is used. The condition becomes a tsquery through the new `mssql_compat` helpers
    `contains_query` (AND/OR/AND NOT, phrases, `"pre*"`, `NEAR`, `FORMSOF`, `ISABOUT`) and
    `freetext_query`. Constant conditions are worked out while planning, variables once per
    statement.
  - `CONTAINSTABLE` and `FREETEXTTABLE` are derived tables of `key` and `rank` (`ts_rank` × 1000),
    with `top_n_by_rank`. `LANGUAGE` maps to a configuration, at run time through
    `fulltext_config`.
  - `SERVERPROPERTY('LCID')` is the LCID of `default_text_search_config` (`fulltext_lcid`).
  - S2P3042 says how matching and ranks differ from SQL Server's.
  - Both readers keep the key column, each column's language and type column, and the stoplist.
  - Container tests build a SQL Server image with Full-Text Search installed
    (`Infrastructure/mssql-fts/Dockerfile`).
- A `bit` parameter's default (`@flag bit = 0`) is `DEFAULT false`; `DEFAULT 0` on a boolean
  parameter failed to apply.
- **JSON** (WP 4.6):
  - `FOR JSON AUTO` over joins nests as SQL Server does: one level per table in select-list
    order, consecutive rows grouped under a parent, an unmatched outer join as `[{}]`.
  - A procedure's FOR JSON result is one JSON column.
  - `OPENJSON` with and without `WITH` (paths, `AS JSON`), in document order.
  - `JSON_MODIFY` (lax/strict, `append`, NULL removal, nested JSON values) keeps member order,
    over `json`.
  - `ISJSON(x, type)`.
  - The new `mssql_compat` helpers are `openjson`, `json_modify` and `isjson_type`.
  - Result agreement compares JSON values parsed.
- **Table-valued parameters** (WP 4.5):
  - A `READONLY` table-type parameter becomes an array of the type's composite type, read as
    `unnest(routine.param)` in procedures and inline functions.
  - `DECLARE @t dbo.TableType` is a table variable with the type's columns, passed to a routine as
    `ARRAY(SELECT ROW(…)::type …)`, through a helper variable in a CALL.
  - S2P8003 in application code now says how to call the converted routine (an array of a mapped
    composite); the `DataTable` code itself is not rewritten.
- **hierarchyid methods are translated** (WP 4.4):
  - New `mssql_compat` helpers over the text form: `GetLevel`, `GetAncestor`, `IsDescendantOf`,
    `GetDescendant`, `GetReparentedValue`.
  - `ToString`, `Parse` and `GetRoot` need no helper.
  - `ORDER BY` a hierarchyid and `<`/`>` between two use `hierarchyid_key`, which sorts
    depth-first as SQL Server does.
  - A computed column that calls a helper is `STORED`: PostgreSQL 18 allows no user-defined
    function in a `VIRTUAL` one.
  - AdventureWorks' two recursive manager procedures, its org chart and its document tree are
    new agreement queries, all at 100.
- **xml methods are translated** over `XMLTABLE` (WP 4.3):
  - `value()`, `exist()` and `query()` in expressions, and `nodes()` in `CROSS`/`OUTER APPLY`.
  - Paths are turned into XPath 1.0. `declare namespace` becomes `XMLNAMESPACES`, and a default
    element namespace becomes a prefix on unprefixed element names.
  - `modify()` (S2P3040) and XQuery beyond XPath 1.0 (S2P3041) are reported.
  - Eight AdventureWorks XML views are new result-agreement queries.
- `CONVERT` from text with a date style reads year-first strings as SQL Server does: `yyyymmdd`;
  `yyyy-m-d` for datetime in the style's month/day order; and ISO 8601 with `T` for date and
  datetime2.
- **System-versioned temporal tables** (WP 4.2):
  - Both readers record a table's `PERIOD FOR SYSTEM_TIME` and history table.
  - The schema gets two row triggers per table: one sets the period columns, the other copies
    old rows into the history table (S2P2020).
  - `FOR SYSTEM_TIME AS OF | FROM … TO | BETWEEN | CONTAINED IN | ALL` reads both tables with
    SQL Server's period rules (S2P4014).
  - In routines, `SET (SYSTEM_VERSIONING = OFF | ON)` and `DROP | ADD PERIOD` disable and enable
    those triggers (S2P5075).
- **DDL inside routines is translated** for the forms load procedures use (WP 4.1):
  - `CREATE INDEX`, `DROP INDEX`, and `ALTER INDEX … REBUILD|REORGANIZE|DISABLE`. REBUILD creates
    a dropped (disabled) index again from its definition (S2P5071, S2P5072).
  - `NOCHECK`/`CHECK CONSTRAINT` drop the constraint and add it back `NOT VALID`, with
    `VALIDATE` under `WITH CHECK` (S2P5073).
  - `ALTER TABLE … ADD`/`DROP` of columns and constraints, and `ALTER COLUMN`.
  - `DROP PROCEDURE`/`DROP FUNCTION` become `DROP ROUTINE` (S2P5074).
  - Columnstore, xml and full-text index DDL is reported as S2P2003, as in the schema.
  - The corpus scan lists S2P5070 by statement, and fails on any internal error (S2P9001).
- Plan: Stage 4 broken into WPs 4.1–4.16, ordered by what the corpus scan and BACKLOG still
  report. `.dacpac` input and PostgreSQL 15–17 wait for the maintainer.
- **`sql2pg code` converts Entity Framework Core.**
  - `UseSqlServer` becomes `UseNpgsql`.
  - Column types, default SQL and computed SQL go through the schema converter's mappings, and
    identity columns and the default schema are converted.
  - SQL Server-only fluent calls are removed (S2P8040).
  - A loop in `OnModelCreating` names the model as the converted schema does, lower case with
    `DateTime` as `timestamp` (S2P8041).
  - SQL Server-only `EF.Functions`, temporal tables and migrations are reported (S2P8042,
    S2P8043).
  - Project files and `Directory.Packages.props` swap the SQL Server packages for Npgsql's at the
    matching versions (S2P8044).
  - A DbContext gives the same results on the migrated database after conversion. This
    completes Stage A. (WP A.6)
- **`sql2pg code` and Dapper.Contrib.**
  - `[Table]` names become the converted table names.
  - Entities whose property names differ from the converted columns are reported (S2P8030):
    Contrib's PostgreSQL adapter quotes them in Insert, Update and Delete.
  - Dialect overrides are reported (S2P8031).
  - Dapper queries, procedure calls and Contrib's Get, GetAll, Insert, Update and Delete run on
    both engines with the same results. (WP A.5)
- **`sql2pg code` converts stored procedure calls** (ADO.NET `CommandType.StoredProcedure`,
  Dapper `commandType:`).
  - The procedure's name and the names of the parameters passed become the converted ones.
  - A procedure converted to a function is read with `SELECT * FROM f(…)`.
  - A procedure is CALLed by Npgsql, with Output parameters as they are.
  - Refcursor procedures and calls whose form is unknown are reported (S2P8020, S2P8021).
  - Calls in C# and VB give the same results on the migrated database. (WP A.4)
- **`sql2pg code` translates SQL in code.**
  - It covers ADO.NET command text, Dapper's query and execute methods, and EF Core's raw SQL.
  - The text is followed back to literals, constants and once-assigned locals, translated from
    T-SQL with parameters kept, and written back in the literal's own form. EF's `{0}`
    placeholders and `FromSql` interpolation holes are kept.
  - `INSERT …; SELECT SCOPE_IDENTITY()` becomes `INSERT … RETURNING`.
  - `int` COUNT and SUM results are cast to integer.
  - `EXEC` with parameters becomes CALL or a function call.
  - SQL built at run time and procedural SQL are reported (S2P8010–S2P8013).
  - A program with T-SQL in its commands gives the same output on the migrated database after
    conversion. (WP A.3)
- **`sql2pg code` converts ADO.NET.**
  - SqlClient namespaces and types become Npgsql's, and `SqlDbType` becomes `NpgsqlDbType`
    following the type mapper.
  - `SqlException` becomes `NpgsqlException`, with known error numbers compared as SQLSTATEs.
  - SQL Server connection strings become Npgsql's.
  - What has no counterpart is reported: `SqlBulkCopy`, table-valued parameters, `SqlTypes`,
    query notifications, `InfoMessage` (S2P8001–S2P8008).
  - In C# and VB.NET. A sample program in each language prints the same on PostgreSQL after
    conversion as on SQL Server before it. (WP A.2)
- **`sql2pg code`: the start of the application code converter (Stage A).**
  - A new library, `Majorsilence.Sql2Postgre.CodeConversion`, parses C# and VB.NET with Roslyn.
    Rules record edits, and the edits are applied to the original text, so untouched code
    (comments, formatting, line endings, encoding) stays as it was.
  - `sql2pg code <path>` takes a file, a folder, a project or a solution, and writes converted
    copies to `--out` or rewrites files `--in-place`.
  - The verb has `--json` and `--source`. See `docs/code-conversion.md`.
  - The conversion rules follow in WPs A.2–A.6. (WP A.1)
- Plan: Stage A, a Roslyn-based converter for C# and VB.NET application code (ADO.NET, SQL in
  code, stored procedure calls, Dapper, Dapper.Contrib, Entity Framework Core), as WPs A.1–A.6.
- **Assessment v2.**
  - `sql2pg assess` estimates the effort, in points: Info 0, Warning 1, Error 5. Encrypted and
    CLR code, dynamic DDL, INSTEAD OF on tables, DDL triggers and external references weigh more.
    An object waiting on another weighs nothing, since its work is counted on that object. It
    also lists the objects that need the most work.
  - `--json` adds the effort, in total and per object.
  - `--html report.html` writes one self-contained HTML file: the summary, effort by kind,
    diagnostics by code and a sortable, filterable table of every object with its messages.
  - DDL inside a procedure, function or trigger reports its own code, S2P5070 (it was S2P0206).
  - A test checks that every diagnostic code has its section in `docs/diagnostics.md`.
  - The corpus agreement harness calls converted procedures: 10 calls on Northwind, pubs and
    AdventureWorks, 9 of them agreeing fully.
  - The compile scan records what is left untranslated, by kind. (WP 3.10)
- **Triggers are converted.**
  - Each event of a DML trigger is a trigger function and a `CREATE TRIGGER`. An AFTER trigger
    is `FOR EACH STATEMENT` with the transition tables `inserted` and `deleted`, so set-based
    bodies run unchanged. An INSTEAD OF trigger on a view is `FOR EACH ROW` over `NEW`/`OLD`.
  - `@@ROWCOUNT` is the number of rows the statement affected.
  - `UPDATE(column)` tests whether the value changed, joining on the primary key (S2P6001).
  - `ROLLBACK` raises an error that ends the statement.
  - These report a code: `COLUMNS_UPDATED()` (S2P6002); INSTEAD OF on a table (S2P6004); DDL and
    logon triggers (S2P6005); several triggers on one event (S2P6006, name order); a multi-statement
    INSTEAD OF body (S2P6003).
  - Statements fired on both engines leave the same rows. (WP 3.9)
- **Dynamic SQL is converted.**
  - `EXEC (string)` and `sp_executesql` become `EXECUTE`. The text is translated as T-SQL; when
    it is held in a variable, it is followed back to the SET or DECLARE that gave it its value.
  - sp_executesql parameters are `$1`, `$2`, … with `USING`, and a `SELECT @out = …` into an
    OUTPUT parameter is `EXECUTE … INTO`.
  - Pieces from variables go through `format()`:
    - `QUOTENAME(@t)` is a name (`%I`), mapped at run time as the converter maps names, schema
      map included.
    - A value between quotes is `%L`.
    - Other text is spliced in as it is (`%s`, S2P5062).
  - A dynamic SELECT's rows are the procedure's result set, through its refcursor.
  - Dynamic SQL whose text is not known, or that holds DDL or control flow, reports S2P5060.
  - The forms run on both engines with the same rows and OUTPUT values. (WP 3.8)
- **Cursors are converted.**
  - The usual `OPEN`, `FETCH NEXT … INTO`, `WHILE @@FETCH_STATUS = 0` loop becomes
    `FOR … IN query LOOP`.
  - Other cursors are `refcursor` variables, opened with their query at `OPEN`, with every
    `FETCH` direction, `@@FETCH_STATUS`, `CLOSE`, and `WHERE CURRENT OF` (the query gets
    `FOR UPDATE`).
  - Cursor variables (`SET @c = CURSOR FOR …`) are converted too.
  - FETCH past the last row leaves the variables as they were, as in T-SQL.
  - `GLOBAL` cursors report S2P5050.
  - The loop, scrolling, `WHERE CURRENT OF`, cursor variables and nested cursors run on both
    engines with the same results. (WP 3.7)
- **TRY … CATCH is converted.**
  - It becomes a block with an `EXCEPTION WHEN OTHERS` handler. The handler fills
    `ERROR_MESSAGE()` and `ERROR_NUMBER()` with `GET STACKED DIAGNOSTICS`. `ERROR_NUMBER()` maps
    common SQLSTATEs to SQL Server's numbers (2627, 547, 515, 8134, 245 and others) and keeps
    `THROW`'s own number.
  - `ERROR_SEVERITY()` is 16, `ERROR_PROCEDURE()` is the schema-qualified name,
    `ERROR_LINE()` is NULL and `ERROR_STATE()` is 1 (S2P5040). Outside CATCH, `ERROR_*()` is
    NULL. This reports S2P5043, a Warning: an error-logging procedure that reads its caller's
    error sees NULL.
  - `XACT_STATE()` and `@@TRANCOUNT` in CATCH are constants: whether a `BEGIN TRAN` may have run
    (S2P5041).
  - A `BEGIN TRAN` inside TRY commits the work before the block, and a `COMMIT` ending the TRY
    runs after it. `ROLLBACK` and `COMMIT` in CATCH are kept. The usual
    `BEGIN TRAN … COMMIT … CATCH … ROLLBACK; THROW` procedures convert and end their
    transactions as SQL Server does.
  - Other transaction control inside TRY, or a call of a procedure that ends a transaction,
    reports S2P5042. A TRY that changes data outside a transaction and then runs more
    statements reports S2P5044: PostgreSQL undoes all of it on an error, and SQL Server keeps
    what was already done.
  - Changed: `BEGIN TRAN` in a procedure now becomes `COMMIT` rather than being dropped (S2P5026).
    SQL Server had already committed the work before it, so a later `ROLLBACK` must not undo
    that work.
  - A procedure that calls one that ends a transaction is no longer converted to a function.
  - Error numbers, nested handlers and the transaction patterns run on both engines with the
    same results and the same committed data. (WP 3.6)
- **Temp tables and table variables are converted.**
  - `CREATE TABLE #t` and `SELECT … INTO #t` create a PostgreSQL temporary table `t`. Columns,
    keys, `CHECK` constraints and indexes are kept, and `CREATE INDEX` and `DROP TABLE` on a temp
    table are translated.
  - A routine drops a temp table before creating it, and again when it ends or returns. A
    procedure that returns refcursors keeps its temp tables, which the cursors still read.
  - `DECLARE @t TABLE` is a temporary table `tv_<routine>_<name>`, or `tv_<name>` in a script.
    It is created once at the start of the body, as T-SQL declares it once, and dropped when a
    procedure or script batch ends. A function's is `ON COMMIT DROP`.
  - A script batch that only uses table variables, temp tables and plain statements stays plain
    SQL rather than a `DO` block, so its result sets reach the caller.
  - `OUTPUT … INTO` a table, temp table or table variable becomes a data-modifying CTE with
    `RETURNING`, and an `INSERT` that writes its rows. This works for INSERT, UPDATE, DELETE and
    MERGE.
  - `TRUNCATE TABLE` becomes `TRUNCATE TABLE … RESTART IDENTITY`.
  - `OBJECT_ID('tempdb..#t')` becomes `to_regclass('pg_temp.t')`.
  - `SCOPE_IDENTITY()` and `@@IDENTITY` follow inserts into temp tables and table variables.
    - Fixed: an insert of rows into a table without an identity column now sets them to NULL,
      as SQL Server does.
    - Fixed: an `INSERT … SELECT` that inserts no rows now leaves them unchanged.
  - Creating a temp table makes a procedure converted to a function `VOLATILE`. Reading one no
    longer counts as immutable.
  - New codes:
    - S2P5030: a global temp table (`##t`).
    - S2P5031: `ROLLBACK` in a routine with table variables, whose rows SQL Server keeps.
    - S2P5032: a procedure calls one that creates a temp table of the same name.
    - S2P5033: a `FOREIGN KEY` on a temp table is dropped, as SQL Server ignores it too.
  - Temp tables and table variables are created by sql2pg and run twice in one session on both
    engines with the same rows. (WP 3.5)
- **Stored procedures are converted.**
  - A procedure becomes `CREATE PROCEDURE`. OUTPUT parameters are `INOUT … DEFAULT NULL`, and
    T-SQL defaults are kept.
  - A procedure whose one result set is its only output becomes `FUNCTION … RETURNS TABLE`,
    with `RETURN QUERY` and each column cast to its declared type. "Only output" means no
    OUTPUT parameters, no status code and no COMMIT or ROLLBACK, and the option
    `ResultSetStyle` must be `Function`.
  - Other procedures return their result sets through INOUT refcursor parameters (`result_set`,
    or `result_set_1`, `result_set_2`, …) opened with `OPEN … FOR`. This reports S2P5021, since
    callers change.
  - `RETURN n` sets an INOUT `return_code` parameter, which starts at 0 (S2P5022).
  - `EXEC p …` inside converted code becomes `CALL p(name => value, …)`:
    - `@v OUTPUT` is passed as is and gets the new value back. Any other value for an OUTPUT
      parameter goes through a helper variable, as SQL Server does not copy it back.
    - `EXEC @rc = p` reads the status code.
    - A call to a procedure that returns cursors passes the caller's own cursors on.
    - A procedure converted to a function is read as `SELECT * FROM f(…)`, and that is how
      `INSERT … EXEC` is converted.
    - Calls to system procedures (`sp_*`, `xp_*`) report S2P5023, and calls to unknown
      procedures report S2P5027.
  - Transactions inside a procedure:
    - `BEGIN TRAN` is dropped (S2P5026).
    - `COMMIT` and `ROLLBACK` are kept.
    - `SAVE TRAN` and `ROLLBACK` to a savepoint report S2P5024, and `@@TRANCOUNT` reports
      S2P5025.
  - `SET ROWCOUNT n` before the result sets of a procedure becomes `LIMIT n`.
  - A procedure that calls a procedure that is not converted is Manual (S2P0203), as views and
    functions already were.
  - `sql2pg translate`:
    - An `EXEC` with constant arguments is a top-level `CALL` or `SELECT * FROM f(…)`.
    - `BEGIN TRAN`, `COMMIT`, `ROLLBACK`, `SAVE TRAN` and `ROLLBACK` to a savepoint become
      `BEGIN`, `COMMIT`, `ROLLBACK`, `SAVEPOINT` and `ROLLBACK TO SAVEPOINT`.
  - Procedures of every shape are created by sql2pg and run on both engines with the same
    result sets, OUTPUT values, status codes and committed data. (WP 3.4)
- **User-defined functions are converted.**
  - A scalar function whose body is one `RETURN` becomes a `LANGUAGE sql` function with a
    SQL-standard `RETURN` body; any other scalar function is PL/pgSQL.
  - An inline table-valued function is `RETURNS TABLE (…) LANGUAGE sql` over its query. If a
    result column's type is unknown, the function is Manual with S2P5010.
  - A multi-statement table-valued function fills a temporary table `_ret_<name>` (dropped
    first, `ON COMMIT DROP`, with the declared keys) and returns its rows. INSERT, UPDATE and
    SELECT on its `@table` go to that temporary table.
  - Volatility comes from the body: VOLATILE when it writes, STABLE when it reads tables, calls a
    function that is not immutable or works with dates and times, and IMMUTABLE otherwise.
  - Parameters keep their names. A parameter after a defaulted one gets `DEFAULT NULL`
    (S2P5020).
  - Calls to converted routines convert each argument to the parameter's type as SQL Server
    does, since PostgreSQL will not narrow a bigint to an int to find the function. A trailing
    `DEFAULT` argument is left out; a `DEFAULT` before other arguments switches the rest to
    named notation.
  - A view or function that uses a function or view that is not converted is Manual
    (S2P0203); views that use converted functions now convert.
  - Fixed: INSERT, UPDATE and DELETE on a temporary table wrote its name as `"".name`.
  - Functions of every kind are created by sql2pg and called from queries on both engines with
    the same rows, including a multi-statement TVF called through CROSS APPLY. (WP 3.3)
- **Procedural T-SQL is translated to PL/pgSQL: variables, SET, SELECT assigning variables,
  IF/ELSE, WHILE/BREAK/CONTINUE, RETURN, PRINT, RAISERROR, THROW, WAITFOR DELAY, @@ROWCOUNT,
  SCOPE_IDENTITY()/@@IDENTITY, and the DML and queries between them.** `sql2pg translate` turns a
  batch that uses variables or control flow into a `DO` block.
  - Variables become `v_<name>`, all declared at the top of the body. The body starts with
    `#variable_conflict use_column`, so a bare name is a column, as in T-SQL. Leading DECLAREs
    keep their initial values in the declaration; a later DECLARE becomes an assignment at its
    place.
  - Values are converted on assignment as SQL Server converts them: a decimal assigned to an
    int is truncated, a string assigned to a shorter varchar is cut, and a bit prints as 1.
  - `SELECT @v = … FROM …` keeps SQL Server's meaning. A loop over the rows leaves the last
    row's values, and a query with no rows leaves the variables unchanged. Accumulating
    assignments (`SELECT @s = @s + name …`) are computed row by row. A plain `SELECT … INTO` is
    used where it gives the same answer: an aggregate, or at most one row (a unique key or
    TOP 1) into variables not yet assigned.
  - `@@ROWCOUNT` is read with `GET DIAGNOSTICS` after each statement, and is reset where T-SQL
    resets it (PRINT, RAISERROR, SET). The last identity comes from `RETURNING` on the INSERT, or
    the largest identity value inserted for a multi-row INSERT. The helper variables are named
    `sql2pg_rowcount` and `sql2pg_identity` (not `v_…`), so they cannot clash with a T-SQL variable.
  - New diagnostics S2P5001–S2P5009 and S2P5011. Statements not translated yet (EXEC,
    TRY/CATCH, cursors, temporary tables, transactions) stay as comments with S2P0206.
  - Checked on both engines: batches print the same messages, in the same order, on SQL Server
    and PostgreSQL 18. (WP 3.2)
- **PL/pgSQL syntax tree and writer, the base for translating procedures, functions and
  triggers.** Nodes for blocks (label, declarations, cursors, exception handlers), assignment,
  IF/ELSIF/ELSE, WHILE, LOOP, FOR over a range, a query or a dynamic query, EXIT/CONTINUE,
  RETURN/RETURN QUERY/RETURN NEXT, RAISE (the writer checks placeholders against arguments),
  ASSERT, PERFORM, EXECUTE … INTO … USING, GET [STACKED] DIAGNOSTICS, OPEN/FETCH/MOVE/CLOSE,
  COMMIT/ROLLBACK, CALL with named arguments, and SQL statements with INTO; plus
  `PgCreateRoutine` for functions and procedures with PL/pgSQL, dollar-quoted SQL or
  SQL-standard `RETURN` bodies. Bodies are dollar-quoted with `$$`, or `$body$`, `$body1$`…
  when the body contains the tag. Nested statements are indented without changing multi-line
  string literals. Routines built from every node are created and run on PostgreSQL 18 in the
  integration tests. (WP 3.1)
- **Fixed: an untranslated original that contains `/*` is written `/ *` inside its comment.**
  PostgreSQL nests block comments, so the comment never ended.

- **Result agreement on the public corpus: 180 T-SQL queries written for this repo (30 per
  corpus database: joins, aggregates, dates, strings, TOP, APPLY, CTEs, windows, ROLLUP/CUBE,
  PIVOT, views) are translated with `ScriptTranslator` and run on the SQL Server corpus database
  and on its PostgreSQL 18 migration; each scores matching rows / rows × 100.**
  `tests/…Corpus.Tests/Queries/Baselines.json` holds each query's expected score: any drop fails,
  and so does a rise of more than 5 until the baseline is updated (`SQL2PG_UPDATE_BASELINES=1`).
  179 of 180 agree exactly; the one that does not is a LIKE that SQL Server's case-insensitive
  collation matches more widely (92.9). The compile scan and the harness share one migration per database, and CI's
  container job now downloads the corpus (cached) and runs both. (WP 2.7)
- **Fixed, found by the harness: AVG of money is money and AVG of decimal(p, s) is
  decimal(38, max(s, 6)), both truncated as SQL Server truncates; SUM of real adds in float; an
  exact number compared with or combined with a `real` is converted to real, as SQL Server does
  (PostgreSQL compared in double precision, where real's 0.1 is greater than 0.1); a real cast
  to decimal or money goes through double precision (PostgreSQL's real-to-numeric cast keeps 6
  significant digits); a windowed AVG of money or decimal translates.**
  `ScriptTranslation` now has `Prelude` (the helpers) and `Body` beside `Sql`.
- **`sql2pg translate <file-or-folder> [--out dir] [--source conn|dir]` converts ad-hoc T-SQL
  scripts — application queries, reports, maintenance scripts — to PostgreSQL, writing a
  `.pgsql` and a `.diag.json` per `.sql`.** Queries and DML translate against the source's schema
  (types unknown without one); GO, USE and session SET options are dropped (`S2P0204`); SET
  IDENTITY_INSERT OFF becomes a setval; DDL (`S2P0205`) and procedural statements (`S2P0206`)
  stay as comments; mssql_compat helpers the script needs are created at its top so it runs on
  its own. (WP 2.5)
- **Views convert to PostgreSQL: CREATE VIEW (with its column list and WITH CHECK OPTION),
  indexed views as materialized views (`S2P2015`, they need refreshing), in dependency order.**
  WITH SCHEMABINDING is dropped (`S2P2016`), as is TOP 100 PERCENT … ORDER BY (`S2P4012`); a
  view that uses a routine or an unconverted view waits for Stage 3 (`S2P0203`). Every view that
  converts in the six corpus databases (35 of 45) applies on PostgreSQL 18. (WP 2.4)
- **SELECT, INSERT, UPDATE, DELETE and MERGE translate to PostgreSQL: TOP (WITH TIES, PERCENT),
  OFFSET/FETCH, APPLY as LATERAL joins, CTEs (recursive too), ROLLUP/CUBE/GROUPING SETS, set
  operations, EXISTS/IN/ANY/ALL subqueries, PIVOT and UNPIVOT, STRING_SPLIT, FOR XML PATH('')
  concatenation as string_agg (XML-escaped unless TYPE), FOR JSON PATH as json_agg, SELECT INTO
  (temp tables known to later statements), UPDATE/DELETE … FROM with joins rearranged as
  PostgreSQL wants them, and OUTPUT as RETURNING with PostgreSQL 18's old/new.** Hints are
  dropped with `S2P4002`. 58 queries and DML statements give the same rows on both engines
  against a copy of the shop fixture migrated by sql2pg. (WP 2.3)
- **T-SQL expressions translate through one translator that knows names and types: string,
  date, number, JSON, hashing, aggregate and window functions, CONVERT styles and FORMAT
  patterns, implicit conversions SQL Server makes and PostgreSQL does not, `bit` as `boolean`,
  `+` as `||` on strings, LIKE character classes as SIMILAR TO, NULLs sorted as SQL Server sorts
  them, and `NEXT VALUE FOR`.** Built-ins with no inline equivalent call `mssql_compat` helpers
  (DATEDIFF, CHARINDEX, ISNUMERIC, ISJSON, ISDATE, TRY_CAST, DATEPART(week)), plain SQL and
  PL/pgSQL created by the generated script in a new Compat phase before the tables. 180 cases
  agree on both engines, which settled (among others) that empty strings convert to 0 and
  1900-01-01, that STUFF past the end and ASCII('') are NULL, that AVG of integers truncates and
  that POWER keeps its first argument's type. Schema expressions use it too: untranslatable
  objects in the corpus fell from 51 to 8, with no new failures. (WP 2.2, WP 2.6)
- **`SemanticModel` knows what every name is and what type every expression has: tables, views
  (columns inferred from their SELECT, views over views included), table-valued function result
  columns, scalar function return types, procedure parameters, alias types; query scopes with
  aliases, derived tables, CTEs (recursive too), VALUES and APPLY, resolved inside out; expression
  types by SQL Server's data type precedence; dependencies from each module's parsed body.**
  References to another database or a linked server are reported as `S2P0301`. Every module of
  every corpus database parses, and every view resolves. (WP 2.1)
- **All six public sample databases (AdventureWorks, AdventureWorksDW, WideWorldImporters,
  WideWorldImportersDW, Northwind, pubs) migrate to PostgreSQL 18 with no apply, copy or
  checksum failures — about 7.5 million rows — and a deliberately wrong mapping is caught.**
  `scripts/download-corpus.sh` fetches them (SHA-256 checked) into the git-ignored
  `tests/corpus/`. The scan found and fixed: keys and indexes on computed columns that could not
  be translated (now held back with `S2P2014`), two unnamed checks on one table both named
  `<table>_check` (now `_check`, `_check1`), and indexes on `VIRTUAL` generated columns. (WP 1.13)
- **PostgreSQL 18 is the default target, and the only one tested for now** (`targetVersion`
  defaults to 18; tests and CI run against `postgres:18`). The Stage 1 switches for 15–17 stay;
  support for those versions is revisited once 18 is in good shape. A non-persisted computed
  column that is indexed or part of a key is created `STORED`, since PostgreSQL 18 cannot index a
  `VIRTUAL` one.
- **`sql2pg` has its verbs: `assess` (summary of objects by kind and status, the most frequent
  diagnostics, `--json` report), `schema` (phase scripts to `--out`), `apply`, `data`
  (`--tables`, `--parallel`, `--state`, `--verify count|checksum`) and `migrate` (tables,
  data, then code, indexes, constraints, foreign keys and triggers, then verification).**
  Connection strings come from options or `SQL2PG_SOURCE`/`SQL2PG_TARGET` and passwords are
  masked in every message. Exit codes: 0 success, 1 completed with Manual objects, failures or
  unverified tables, 2 usage error, 3 unexpected error. (WP 1.12)
- **`DataVerifier` checks copied tables by row count, or by an order-independent checksum
  (each row's canonical values hashed with XxHash64 and summed modulo 2^64, with the source
  values first put through the copier's own transforms).** A changed value fails the checksum
  (`S2P7102`) and a missing row the count (`S2P7101`). (WP 1.11)
- **`DataCopier` copies every converted table from SQL Server to PostgreSQL with binary `COPY`,
  several tables at once and big integer-keyed tables in key ranges, then continues identities
  and sequences where SQL Server left them and analyzes the tables.** Values cross over by
  documented rules (bit to boolean, datetimeoffset to UTC, 7th fractional digit rounded half to
  even as PostgreSQL rounds, NULs removed with `S2P7001`, spatial as WKB/EWKB, hierarchyid and
  sql_variant as text); a state file lets a rerun skip finished tables and ranges, and anything
  unfinished is cleared first so rows are never doubled. Every edge value of every type arrives
  as expected. (WP 1.10)
- **`PgApplier` runs converted objects (or a directory of phase scripts) against PostgreSQL,
  each in its own transaction, and reports what applied, failed (with SQLSTATE) or was skipped;
  `StopOnError` stops at the first failure and `RecreateDatabaseAsync` drops and recreates the
  target.** Manual tables, constraints and indexes are applied (their DDL is complete with the
  untranslatable part as a comment); Manual views, routines and triggers only with
  `ApplyManual`. (WP 1.9)
- **A database's schema converts to ordered PostgreSQL scripts: extensions, schemas, domains,
  composite types, sequences, tables (identity, generated columns, defaults, optional ICU
  collation), then primary keys, unique and check constraints, indexes and foreign keys, written
  as `01-schemas.sql` … `10-triggers.sql` plus `report.json`.** System-named constraints get
  PostgreSQL-style names (`<table>_pkey`, `<table>_<cols>_fkey`), untrusted constraints are
  `NOT VALID`, unsupported index kinds are skipped with a warning, and anything untranslatable
  stays as a comment. The shop fixture applies to PostgreSQL from both readers. (WP 1.8)
- **The PostgreSQL DDL the converter emits has a tree and a writer: schemas, extensions,
  collations, domains, composite types, sequences, tables (identity, generated, defaults,
  collations), primary keys, unique, check and foreign-key constraints (`NOT VALID`), indexes
  (`INCLUDE`, `WHERE`, `USING`), and untranslated T-SQL kept as comments that cannot close
  early.** Non-stored generated columns are `VIRTUAL` on PostgreSQL 18 and `STORED` before. (WP 1.7)
- **Defaults, check constraints, computed columns and index filters translate to PostgreSQL:
  literals, the table's columns, operators (with `+` on strings as `||` and `bit` compared with
  `true`/`false`), `CASE`/`IIF`, `CAST`/`CONVERT` without a style, and `GETDATE`,
  `SYSDATETIME`, `GETUTCDATE`, `NEWID`, `NEWSEQUENTIALID`, `ISNULL`, `UPPER`/`LOWER`/`LTRIM`/`RTRIM`,
  `ABS`, `ROUND`.** Casting a decimal or float to an integer type truncates as SQL Server does
  (PostgreSQL rounds), established by running both engines. Anything else is `S2P3001`. (WP 1.6)
- **`TypeMapper` maps every SQL Server column type to a PostgreSQL type: core types, PostGIS
  for spatial and pgvector for `vector` when enabled (`bytea` / `real[]` otherwise), domains
  for alias types, per-column overrides, and a diagnostic wherever values or behaviour change**
  (7th fractional digit, datetimeoffset offsets, rowversion, sql_variant, hierarchyid,
  case-insensitive collations). Every mapped type of the fixture creates on PostgreSQL. (WP 1.5)
- **`NameMapper` turns SQL Server names into PostgreSQL identifiers: lower case (or snake_case,
  or preserved), quoted only when PostgreSQL needs it (keywords taken from PostgreSQL 18's own
  `pg_get_keywords()`), shortened with a hash past 63 bytes (`S2P1001`), and given `_2`,
  `_3` on collisions per PostgreSQL namespace (`S2P1002`).** It answers the same way for every
  reference to a name, matching SQL Server's case-insensitive lookup. (WP 1.4)
- **`SqlServerScriptReader` reads a folder of `CREATE` scripts into the same model as the
  catalog reader, filling in what SQL Server fills in (`dbo`, default lengths, precisions and
  scales, `float(24)` as `real`, implicit NOT NULL, clustered primary keys).** A batch that does
  not parse is reported as `S2P0001` with its file and line, and reading continues. An
  integration test creates the shop fixture on SQL Server and checks both readers agree. System-
  generated constraint names are now read as null by both readers. (WP 1.3)
- **`SqlServerCatalogReader` reads a live SQL Server database into the model: tables, every
  column type, identity, defaults, computed columns, keys, foreign keys, checks, indexes
  (filtered, included, columnstore, full-text), sequences, alias and table types, modules with
  their text, and dependencies.** Encrypted modules and CLR objects are listed with
  `S2P0101`/`S2P0102`. Before this nothing could read a database. (WP 1.2)
- **The shared types exist: the SQL Server model (`SourceDatabase` and its tables, columns,
  constraints, indexes, sequences, types and modules), diagnostics with stable codes,
  `ConversionOptions` (JSON round trip, validation, permitted-extension list) and the
  conversion result.** Before this the projects were empty. (WP 1.1)
- **Golden-file tests and both-engines tests have a harness: a T-SQL case and its expected
  PostgreSQL output under `tests/*.Tests/Golden`, and one shared SQL Server and PostgreSQL
  container that run a query each and compare canonical results.** Before this there was no way
  to state a translation or an engine's behaviour as a test. (WP 0.3)
- **CI builds and tests on Ubuntu and Windows, runs the container tests against PostgreSQL 15,
  16, 17 and 18, and drafts a release with the packages on a `v*` tag.** Publishing that
  release pushes to nuget.org with Trusted Publishing. Before this there was no CI. (WP 0.2)
- **The solution builds and packs: seven packages (Model, SqlServer, Translation, Postgres,
  Data, Compat and the `sql2pg` tool) and three test projects.** Before this the repository held
  only the plan. (WP 0.1)
