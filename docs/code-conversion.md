# Converting application code

`sql2pg code` converts C# and VB.NET code that uses SQL Server, through ADO.NET, Dapper,
Dapper.Contrib or Entity Framework Core, so that it uses PostgreSQL through Npgsql. It changes
what has to change. Anything it cannot change gets an `S2P8xxx` diagnostic (see
[diagnostics.md](diagnostics.md)).

```
sql2pg code <path> --out <folder> [--source <database or scripts>] [--config sql2pg.json] [--json report.json]
sql2pg code <path> --in-place ...
```

- `<path>` is a `.cs` or `.vb` file, a folder (searched recursively, skipping `bin/` and `obj/`), a
  `.csproj`/`.vbproj` (the files under its folder), or a `.sln`/`.slnx` (its projects). Project
  files and `Directory.Packages.props` are converted too (package references), and so are
  configuration files: `appsettings*.json`, `web.config` and `app.config` (connection strings).
- `--out` writes converted copies, mirroring the input tree. `--in-place` rewrites the files
  where they are. Keep them under version control, so the change can be reviewed as a diff.
- `--source` is the same as for `sql2pg schema`. With it, the converter knows the tables, identity
  columns and the PostgreSQL form of each stored procedure. Without it, rewrites that need that
  knowledge are reported instead of made.
- `--config` gives the conversion options the database is converted with. Name style, schema
  map and type overrides must match, so that names in the code match the converted schema.

## How it works

Each file is parsed with Roslyn, the C# or VB.NET compiler platform. Rules find what to change
and record edits: a span of the original text and its replacement. The edits are applied to the
original text, so formatting, comments, line endings and the file's encoding are kept. A file no
rule touches is written back byte for byte. Two edits that overlap are a converter bug, so the
file is left as it was with S2P9001.

The exit code is 0 when no file needs a person, and 2 when any file has an Error diagnostic.

## What is converted

The rules are added work package by work package (Stage A in the
[implementation plan](IMPLEMENTATION_PLAN.md)):

| Area | Work package |
|---|---|
| Edit engine, input discovery, `sql2pg code` | A.1 (done) |
| ADO.NET types, `SqlDbType`, exceptions, connection strings | A.2 (done) |
| SQL strings in code (ADO.NET, Dapper, EF Core raw SQL) | A.3 (done) |
| Stored procedure calls | A.4 (done) |
| Dapper and Dapper.Contrib | A.5 (done) |
| Entity Framework Core | A.6 (done) |
| Connection strings in configuration files | 4.11 (done) |

## ADO.NET

In a file that imports `Microsoft.Data.SqlClient` or `System.Data.SqlClient`, or names their
types in full:

- **Namespaces and types.** The import becomes `Npgsql`, plus `NpgsqlTypes` when `NpgsqlDbType`
  is used. These types are renamed:

  | SqlClient | Npgsql |
  |---|---|
  | `SqlConnection` | `NpgsqlConnection` |
  | `SqlCommand` | `NpgsqlCommand` |
  | `SqlDataReader` | `NpgsqlDataReader` |
  | `SqlParameter` | `NpgsqlParameter` |
  | `SqlParameterCollection` | `NpgsqlParameterCollection` |
  | `SqlTransaction` | `NpgsqlTransaction` |
  | `SqlDataAdapter` | `NpgsqlDataAdapter` |
  | `SqlCommandBuilder` | `NpgsqlCommandBuilder` |
  | `SqlConnectionStringBuilder` | `NpgsqlConnectionStringBuilder` |
  | `SqlClientFactory` | `NpgsqlFactory` |
  | `SqlBatch` | `NpgsqlBatch` |
  | `SqlBatchCommand` | `NpgsqlBatchCommand` |
  | `SqlException` | `NpgsqlException` (S2P8001) |

  Fully qualified names (`Microsoft.Data.SqlClient.SqlConnection`) are renamed too.
- **SqlDbType.** `SqlDbType.X` becomes `NpgsqlDbType.Y` for the PostgreSQL type the schema
  converter gives that SQL Server type. For example, `NVarChar` → `Varchar`, `Int` → `Integer`,
  `Bit` → `Boolean`, `DateTime2` → `Timestamp`, `DateTimeOffset` → `TimestampTz`,
  `UniqueIdentifier` → `Uuid`, `Decimal`/`Money` → `Numeric` and `VarBinary` → `Bytea`. The
  `SqlDbType` property becomes `NpgsqlDbType`. `DbType` is provider-neutral and stays as it is.
- **Errors.** `SqlException` becomes `NpgsqlException`. Comparisons of `.Number` with a known
  SQL Server error number, on a caught exception, parameter or local, become SQLSTATE
  comparisons: `ex.Number == 2627` → `ex.SqlState == "23505"`.
- **Connection strings.** A string literal that is a SQL Server connection string (a server
  key, and a database or credential key) is rewritten for Npgsql:
  - `Server`/`Data Source` → `Host` and `Port` (from `host,port`);
  - `Initial Catalog` → `Database`;
  - `User ID` → `Username`;
  - `Encrypt=True` → `SSL Mode=Require`;
  - timeouts and pool sizes are kept;
  - Windows authentication (S2P8005) and SQL Server-only keys (S2P8006) are dropped and
    reported.

  Configuration files are converted the same way (S2P8052): every connection string in
  `appsettings*.json` (comments allowed), `connectionStrings` and `appSettings` entries in
  `web.config`/`app.config` (whose SqlClient `providerName` becomes `Npgsql`). The files are
  edited in place, and diagnostics name the setting, never its value. Database projects
  (`.sqlproj`, `.dbproj`) are left as they are (S2P8051).
- **Classes added to the project.** Where Npgsql has nothing of the same shape, the converter
  writes a class of its own, in C# or VB, once into the project's folder (the folder of the
  `.csproj`/`.vbproj`, else the input's root):
  - `SqlBulkCopy` (S2P8004, Warning) → `PostgresBulkCopy`, the same members over Npgsql's binary
    COPY;
  - table-valued parameters (S2P8003, Warning): `SqlDbType.Structured` → `NpgsqlDbType.Unknown`,
    the value wrapped in `PostgresTableValue.From(…)`, which writes a `DataTable` or data reader as
    the text of the converted routine's composite array; `TypeName` is removed. With Dapper,
    `rows.AsTableValuedParameter(…)` (and a `DataTable` in a call's anonymous object) becomes
    `PostgresDapperTableValue.From(rows)`, a parameter that adds itself the same way;
  - `SqlDataRecord` and `SqlMetaData` (the rows of an `IEnumerable<SqlDataRecord>`) →
    `PostgresDataRecord` and `PostgresMetaData`, with the same constructors and setters;
  - SqlTypes (S2P8007): `SqlString`, `SqlInt32` and the rest are .NET's own and stay. The
    reader's `GetSql…` getters stay too, served by `PostgresSqlTypes` (extension methods on any
    data reader); parameter values in a file that uses SqlTypes go through
    `PostgresSqlTypes.Value(…)`, since Npgsql writes no SqlTypes value; reading `parameter.SqlValue`
    becomes `PostgresSqlTypes.SqlValue(parameter)`. SqlClient's `SqlJson` and `SqlVector<T>` become
    `PostgresSqlJson` and `PostgresSqlVector<T>`, and `GetSqlJson` is served (WP A.17);
  - vectors (S2P8007, WP A.18) go through pgvector's Npgsql plugin, the `Pgvector` package, which
    `sql2pg code` adds to the project file: `GetSqlVector<T>` and `GetSqlValue` give a
    `PostgresSqlVector<T>` (from `PostgresSqlVector.cs` / `.vb`, the part of `PostgresSqlTypes` that
    uses the package), a vector parameter is sent as pgvector's `Vector` and compares with a vector
    column without a cast, and `SqlDbType.Vector` becomes `DbType.Object`. The plugin is registered
    on Npgsql's global type mapper before the first connection is made: by a module initializer
    in C#, and in VB by a `PostgresSqlTypes.UseVector()` call the converter puts before each
    statement that makes a connection;
  - vectors in EF Core (S2P8042, WP A.19): entities keep `PostgresSqlVector<float>`, which
    `PostgresVectorConverter` (`PostgresEfVector.cs` / `.vb`) maps to pgvector's `Vector` in each
    DbContext's `ConfigureConventions`; `UseNpgsql` gets `UseVector()`;
    `EF.Functions.VectorDistance("cosine" | "euclidean" | "dot", a, b)` becomes
    `a.CosineDistance(b)`, `a.L2Distance(b)` or `a.MaxInnerProduct(b)`; and the project file gets
    `Pgvector.EntityFrameworkCore`;
  - vectors with Dapper (WP A.19): a type handler (`PostgresDapperVector.cs` / `.vb`) reads and
    writes `PostgresSqlVector<float>` properties, scalars and parameters;
  - `GetFieldValue<SqlVector<float>>(i)` and `GetFieldValue<SqlJson>(i)` become
    `GetSqlVector<float>(i)` and `GetSqlJson(i)` (WP A.19).
- **Reported:** SqlClient-only features (S2P8008), and an `AsTableValuedParameter` call with no
  receiver (S2P8003, Error).
- **Check by hand with vectors:** a `PostgresSqlVector<float>` taken from an object and passed to
  an ADO.NET parameter or to EF Core raw SQL, in a file that does not name the type (pass
  `.ToVector()`); and Dapper calls in another project than the one that holds the vector
  properties (`sql2pg code` says where to add the handler).

## SQL in code

SQL found in these places is translated from T-SQL and written back where it was:

| Where | What |
|---|---|
| ADO.NET | `new SqlCommand(sql, …)`, `new SqlDataAdapter(sql, …)`, `command.CommandText = sql` (also in an object initializer) |
| Dapper (files that import `Dapper`) | `Query`, `QueryFirst…`, `QuerySingle…`, `QueryMultiple`, `Execute`, `ExecuteScalar`, `ExecuteReader` and their `Async` forms: the first argument, or `sql:` |
| EF Core | `FromSqlRaw`, `ExecuteSqlRaw(Async)`, `SqlQueryRaw` (with `{0}` placeholders); `FromSql`, `FromSqlInterpolated`, `ExecuteSql(Async)`, `ExecuteSqlInterpolated(Async)`, `SqlQuery` (interpolated) |

- **Where the text comes from.** It can be a string literal, a concatenation of literals, a
  `const` or `static readonly` field, or a local assigned only where it is declared. When it
  comes from a declaration, the declaration's value is rewritten, once. Text built at run time is
  reported (S2P8010) and left alone. A bare name (`"dbo.GetOrders"`) is a stored procedure, which
  WP A.4 covers.
- **How it is written back.** In the literal's own form (regular, verbatim, raw), on one line when
  the original was on one line. SQL that translates to the same text is not touched. If the
  translation has an error, the site is left as it was and the error is reported at its line.
- **Parameters.** `@name` stays `@name`, which Npgsql binds by name. EF Core's `{0}` placeholders
  and the holes of an interpolated `FromSql` are kept as they were.
- **Changes for application code** (beyond the T-SQL translation of queries, see
  [diagnostics.md](diagnostics.md)):
  - `INSERT …; SELECT SCOPE_IDENTITY()` (or `@@IDENTITY`, cast or not) becomes one
    `INSERT … RETURNING` of the identity column, as numeric (what SCOPE_IDENTITY returns) under
    the code's own cast. This needs `--source`; without it the value comes from `lastval()`
    (S2P8011).
  - A top-level `COUNT` or `SUM` that SQL Server types as `int` is cast to integer. PostgreSQL's
    are bigint, which `(int)command.ExecuteScalar()` cannot unbox.
  - `EXEC proc @a, @b` with parameters becomes `CALL proc(a => @a, b => @b)`, or `SELECT * FROM
    f(…)` for a procedure converted to a function (that needs `--source`).
  - Procedural T-SQL in a command is reported (S2P8012). `mssql_compat` helpers the SQL needs
    are reported (S2P8013) and written to `sql2pg-compat.sql` at the output's root, to run once
    against the database.

## Stored procedure calls

These are found in two places. In ADO.NET, a command whose `CommandType` is
`CommandType.StoredProcedure`, set in an initializer or by assignment, with its name from the
constructor or `CommandText`. In Dapper, a call with `commandType: CommandType.StoredProcedure`.

- **The name** becomes the converted procedure's (`[dbo].[GetOrders]` → `public.getorders`).
- **Parameter names** become the converted procedure's parameter names. This applies to
  `Parameters.Add("@Name", …)`, `new SqlParameter("@Name", …)`, `DynamicParameters.Add` and
  anonymous objects. Npgsql names a CALL's arguments after the parameters exactly, in quotes.
- **What the call becomes** depends on the procedure's converted form, which needs `--source`:
  - A procedure converted to a function (one result set and nothing else) is read with
    `SELECT * FROM f(name => @name, …)`, and `CommandType.StoredProcedure` becomes
    `CommandType.Text`.
  - A procedure stays `CommandType.StoredProcedure`, which Npgsql runs as `CALL`.
    `Direction = Output` parameters work as they are. Npgsql leaves them out of the CALL, the
    converted INOUT parameter defaults to NULL, and Npgsql reads its value back. A
    `ReturnValue` parameter is reported: the status code comes back in the INOUT parameter
    `return_code`.
  - A procedure that returns refcursors is reported (S2P8020).
- **Without the schema,** only the name is converted (S2P8021).

## Dapper and Dapper.Contrib

- **Dapper.** Calls are SQL sites (see SQL in code) and stored procedure calls (see above).
  Nothing else changes: Dapper maps columns to properties ignoring case, so lower-case column
  names fill PascalCase properties.
- **Dapper.Contrib.** In files that import `Dapper.Contrib.Extensions`:
  - `[Table("dbo.Item")]` and `[Table("[Sales].[Order Header]")]` become the converted names
    (`public.item`, `sales."order header"`). Contrib writes the name into its SQL as it is.
  - `[Key]` and `[ExplicitKey]` work with Npgsql. Contrib's PostgreSQL adapter returns the key
    with `RETURNING`.
  - Contrib's PostgreSQL adapter quotes property names in `Insert`, `Update` and `Delete`, so an
    entity whose property names differ from the converted column names is reported (S2P8030).
    `Get` and `GetAll` work either way.

## Entity Framework Core

In files that import `Microsoft.EntityFrameworkCore`:

- **The provider.** `UseSqlServer(…)` becomes `UseNpgsql(…)`. Options Npgsql also has
  (`EnableRetryOnFailure`, `CommandTimeout`, `MigrationsAssembly`) stay; SQL Server-only ones
  are removed (S2P8040).
- **The model.**
  - `HasColumnType("nvarchar(50)")` → `"varchar(50)"`, through the same type mapper as the schema.
  - `HasDefaultValueSql("getdate()")` → `"localtimestamp"`, and `HasComputedColumnSql("[A] + ' ' + [B]")`
    → `"a || ' ' || b"`, through the same expression translator.
  - `HasDefaultSchema("dbo")` → `"public"`.
  - `UseIdentityColumn` → `UseIdentityByDefaultColumn`.
  - `IsClustered`, `IsMemoryOptimized` and other SQL Server-only calls are removed from their
    chain (S2P8040).
- **Names.** EF Core quotes names exactly as its model has them, so a loop added at the end of
  `OnModelCreating` names every table, column, key, index and foreign key as the converted
  schema does: lower case, with schemas through the schema map. It also gives `DateTime`
  properties `timestamp without time zone`, the converted type of datetime and datetime2
  (S2P8041). An expression-bodied `OnModelCreating` is given a block body.
- **SQL Server's EF functions** (S2P8042, Warning): `EF.Functions.DateDiffDay(a, b)` and the other
  `DateDiff…` methods, `IsDate`, `IsNumeric`, `DateFromParts`, `DateTimeFromParts`,
  `DateTime2FromParts`, `SmallDateTimeFromParts`, `TimeFromParts`, `DateTimeOffsetFromParts`,
  `AtTimeZone` and `DataLength` become methods of
  `PostgresEfFunctions`, a class the converter adds to the project, which EF maps to
  `mssql_compat` helpers and PostgreSQL's `make_date` and `octet_length`, with SQL Server's
  results. `PostgresEfFunctions.Register(modelBuilder)` is added to `OnModelCreating` (in the
  DbContext's file, wherever the queries are), and the helpers go to `sql2pg-compat.sql`.
- **Full-text search** (S2P8042, Warning): `EF.Functions.Contains` and `FreeText` become
  `EF.Functions.ToTsVector(config, column).Matches(…)` over the converted full-text index, with the
  index's configuration read from `--source` and the condition read by
  `PostgresEfFunctions.ContainsQuery` or `FreeTextQuery`. Without a configuration to be known they
  are reported.
- **Raw SQL** (`FromSqlRaw`, `FromSql`, `ExecuteSql…`) is translated like other SQL in code.
- **Vectors** (S2P8042, WP A.19): a `SqlVector<float>` property is mapped through pgvector's EF
  Core plugin, and `EF.Functions.VectorDistance` becomes pgvector's distance methods (see above).
  A project's contexts and `UseNpgsql` calls are changed when it, or a project it refers to,
  declares such a property.
- **Reported:** other `EF.Functions` methods only SQL Server translates, `HasVectorIndex` and
  `VectorSearch`, and temporal tables (S2P8042).
  Migrations made for SQL Server are reported too; regenerate them instead of converting them
  (S2P8043).
- **Project files.** `Microsoft.EntityFrameworkCore.SqlServer` becomes
  `Npgsql.EntityFrameworkCore.PostgreSQL` at the release for the same EF Core major, and
  `Microsoft.Data.SqlClient` becomes `Npgsql`. This applies in `.csproj`, `.vbproj` and
  `Directory.Packages.props` (S2P8044). A project whose code uses vectors gets the `Pgvector`
  package next to Npgsql, and a `Directory.Packages.props` above it a `PackageVersion` for it;
  one whose EF Core model uses vectors gets `Pgvector.EntityFrameworkCore` too.
