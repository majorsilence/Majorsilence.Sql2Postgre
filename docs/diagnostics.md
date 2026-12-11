# Diagnostics

Every diagnostic the converter reports has a stable code: `S2P` and four digits. A code is never
reused for a different meaning. Severity decides an object's status: any **Error** makes it
`Manual` (a person must finish it), any **Warning** makes it `ConvertedWithWarnings`, and
**Info** changes nothing.

| Range | Area |
|---|---|
| S2P0xxx | Input / reading / parsing |
| S2P1xxx | Types, names, collations |
| S2P2xxx | Schema objects (constraints, indexes, sequences) |
| S2P3xxx | Expressions and built-in functions |
| S2P4xxx | Queries and DML |
| S2P5xxx | Procedural code |
| S2P6xxx | Triggers |
| S2P7xxx | Data copy and verification |
| S2P9xxx | Internal errors (a bug: the converter threw) |

## S2P0xxx — input, reading, parsing

### S2P0001 ParseError (Error)

A batch of a T-SQL script did not parse. The message gives the file, line and the parser's
complaint. The batch is skipped and reading continues with the next one, so objects it created
are missing from the conversion. Fix the script (often a missing `GO` between two `CREATE`
statements that must each start a batch) and read it again.

### S2P0101 EncryptedModule (Error)

The view, function, procedure or trigger was created `WITH ENCRYPTION`, so SQL Server does not
reveal its text and there is nothing to convert. It is listed so it is not forgotten. Supply its
original `CREATE` script (for example through the script reader) to convert it.

### S2P0102 ClrObject (Error)

The object is a CLR function, procedure, aggregate or trigger: compiled .NET code, not T-SQL.
PostgreSQL cannot run it; reimplement it in SQL or PL/pgSQL by hand.

### S2P0201 NotYetSupported (Info)

Views are converted from Stage 2, and functions, procedures and triggers from Stage 3. Until
then they are listed in the output as skipped, so the report shows everything that remains.

### S2P0202 DependencyCycle (Warning)

Objects in one phase depend on each other in a cycle, so no order satisfies all of them. They
are emitted in name order; applying may need them run twice, or one rewritten to break the cycle.

### S2P0203 DependsOnUnconverted (Error)

The view uses something that is not converted: a function or procedure (routines are converted
in Stage 3), or another view that needs a person. It cannot be created until that exists, so it
is held back, and the views built on it with it.

### S2P0204 SessionStatementDropped (Info or Warning)

A script's `USE` or session `SET` option (`NOCOUNT`, `ANSI_NULLS`, `DATEFORMAT`, `ROWCOUNT`,
`TRANSACTION ISOLATION LEVEL`, …) is dropped, in a script, a routine or dynamic SQL. A PostgreSQL
connection stays in one database; set an isolation level with `BEGIN ISOLATION LEVEL …` where it
matters.

The converted code behaves as SQL Server does with its defaults (`us_english`, `ANSI_NULLS ON`,
…). An option that changes the results of the statements after it is a **Warning**, and the
message says what it changes:

| Option | Changes |
|---|---|
| `SET DATEFIRST` | `DATEPART(weekday, …)`, `DATETRUNC(week, …)`, `@@DATEFIRST` |
| `SET DATEFORMAT` | how strings convert to dates |
| `SET LANGUAGE` | `DATENAME`, month and day names in conversions, the date format |
| `SET ROWCOUNT n` in a script | how many rows later statements return or change (in a routine it is translated, as `LIMIT` on its result sets) |
| `ANSI_NULLS`, `CONCAT_NULL_YIELDS_NULL`, `ANSI_WARNINGS`, `ARITHABORT`, `ANSI_DEFAULTS` `OFF` | comparisons and concatenation with NULL, arithmetic errors |
| `QUOTED_IDENTIFIER OFF` | double-quoted text is a string; the converter reads it as a name |
| `IMPLICIT_TRANSACTIONS`, `NUMERIC_ROUNDABORT` `ON` | transactions; rounding errors |
| `NOEXEC`, `FMTONLY`, `PARSEONLY` `ON` | whether the statements run at all |

The rest (`NOCOUNT`, `LOCK_TIMEOUT`, `DEADLOCK_PRIORITY`, `TRANSACTION ISOLATION LEVEL`, the
`ON` defaults, …) are an Info.

### S2P0205 DdlInScript (Error)

`sql2pg translate` met DDL (`CREATE TABLE`, `ALTER TABLE`, `CREATE INDEX`, …). Schema objects are
converted by `sql2pg schema`, which orders them and creates their keys and indexes after the data;
the statement is kept as a comment.

### S2P0206 ProceduralStatement (Error)

A procedural statement that is not translated yet (DDL has its own code, S2P5070). Variables, `SET`, `IF`, `WHILE`, `PRINT`, `RAISERROR`,
`THROW`, `EXEC` of a procedure, result sets, transaction control, `TRY … CATCH`, cursors,
dynamic SQL (S2P5060 when it cannot be), temp tables and table variables are translated. `FETCH` without `INTO` (which returns the row as a result set), a cursor used
without being declared in the same code, and `WHERE CURRENT OF` with joined tables also get
this code.
`ALTER TABLE` on a temp table and computed columns in one also get this code. In a procedure, a result set inside a loop,
rows returned by DML with `OUTPUT`, and any statement other than a result set under
`SET ROWCOUNT n` also get this code. The statement is kept as a comment.

### S2P0301 ExternalReference (Error)

The code names an object in another database (`otherdb.dbo.t`) or on a linked server
(`srv.db.dbo.t`). A PostgreSQL database cannot query another one directly; bring that data into
this database, or reach it with an extension the maintainer approves.

## S2P1xxx — types, names, collations

### S2P1001 IdentifierTruncated (Warning)

PostgreSQL identifiers are at most 63 bytes (UTF-8); longer ones are silently cut by the
server, which can make two names equal. sql2pg shortens the name itself to its first 54 bytes,
`_`, and 8 hex digits of a hash of the whole name, so different long names stay different. Code
that refers to the object by its old name must use the new one; consider renaming it to
something shorter with a name map.

### S2P1002 IdentifierCollision (Warning)

Two different SQL Server names become the same PostgreSQL name (for example `OrderID` and
`Order_ID` under snake_case, or a table and an index that share a name: PostgreSQL keeps tables,
views, sequences, indexes and types in one namespace per schema). The later one gets `_2`, `_3`, …
Check that code referring to it uses the new name.

### S2P1101 FractionalSecondsReduced (Info)

`datetime2(7)`, `time(7)` and `datetimeoffset(7)` keep 100-nanosecond precision; PostgreSQL
keeps microseconds. The column becomes `(6)` and copied values are rounded to the microsecond.

### S2P1102 OffsetNotPreserved (Warning)

`datetimeoffset` stores each value's UTC offset as well as the instant. `timestamptz` stores
the instant only (and shows it in the session's time zone). Code that reads the original offset
(`DATEPART(tz, …)`, `SWITCHOFFSET`) needs another column to keep it.

### S2P1103 RowversionSemantics (Warning)

SQL Server sets a `rowversion` column on every insert and update. In PostgreSQL it is an
ordinary `bytea` column holding the copied values and nothing updates it. Optimistic
concurrency that compares it needs a trigger that sets a new value, or the system column `xmin`.

### S2P1104 SqlVariantAsText (Warning)

`sql_variant` holds values of different types in one column. It becomes `text` holding each
value's string form; the type of each value is lost.

### S2P1105 HierarchyIdAsText (Warning)

`hierarchyid` becomes `text` holding its string form (`/1/3/`). Its methods become `mssql_compat`
helpers over that text: `GetLevel`, `GetAncestor`, `IsDescendantOf`, `GetDescendant` and
`GetReparentedValue`. `ToString`, `Parse` and a cast are the text itself, and `GetRoot` is `/`.
A computed column that calls one is `STORED`, since PostgreSQL 18 allows no user-defined function
in a `VIRTUAL` one.

`ORDER BY` a hierarchyid and `<`/`>` between two compare `mssql_compat.hierarchyid_key(x)`,
which orders depth-first as SQL Server does (a parent before its children, `/2/` before `/10/`,
dotted and negative labels in their places). Some things still order the text: an index on the
column, `MIN`/`MAX`, and `ORDER BY` on an output alias of one. Use the key there if the order
matters.

### S2P1106 SpatialAsWkb (Warning)

The `postgis` extension is disabled in the options, so a `geography`/`geometry` column becomes
`bytea` holding well-known binary. Enable `postgis` to keep it as a spatial type.

### S2P1107 VectorAsArray (Warning)

The `vector` (pgvector) extension is disabled, so a `vector(n)` column becomes `real[]`.
Enable `vector` to keep it as a vector type with distance operators.

### S2P1108 GraphTable (Info, Warning)

A node or edge table (`CREATE TABLE … AS NODE | AS EDGE`). PostgreSQL has no graph tables; the
converted table keeps SQL Server's pseudo-columns as `text` columns of the same names, holding the
same JSON ids (`{"type":"node","schema":"dbo","table":"Person","id":0}`): `"$node_id"` on a node
table; `"$edge_id"`, `"$from_id"` and `"$to_id"` on an edge table, first, as `SELECT *` lists
them. The `mssql_compat` `graph` helper keeps them:

- The table's row trigger (`<table>_graph`) gives a new row the next id from the table's sequence
  (`<table>_graph_id_seq`, from 0). An id given in the `INSERT` must be one of this table (else
  SQL Server's message, *JSON data for INSERT/UPDATE of graph pseudocolumn … is malformed*), and
  the numbers continue after it. `$from_id` and `$to_id` are written in SQL Server's form (key
  order and the case of names do not matter, as in SQL Server); a value that is not a node id of a
  graph table becomes NULL, which the NOT NULL column refuses, as SQL Server does. None of the
  three can be updated.
- A unique index on the id stands for SQL Server's (`GRAPH_UNIQUE_INDEX_…`).
- An edge constraint (`CONNECTION (a TO b, …)`) is a trigger on the edge table that refuses an
  edge whose nodes are not of a listed pair, or are not there (SQLSTATE 23503, SQL Server's
  message), and one on each node table it names that deletes the node's edges (`ON DELETE
  CASCADE`) or refuses to delete a node that has edges.
- The data copy copies SQL Server's ids, and the sequence continues after the highest. SQL Server
  continues after the highest id it ever gave, so a node deleted after the highest one was given
  is numbered again here. Without a constraint an edge may name a node that is not there, as in
  SQL Server.

`MATCH(a-(e)->b)` becomes `e."$from_id" = a."$node_id" AND e."$to_id" = b."$node_id"` (the arrow's
direction picks the ends; chains and `AND` give one pair per hop). `OBJECT_ID_FROM_NODE_ID`,
`GRAPH_ID_FROM_NODE_ID`, `NODE_ID_FROM_PARTS` and their edge forms are `mssql_compat.graph_object_id`,
`graph_number` and `graph_id_from_parts`; object ids are PostgreSQL oids (S2P3044).
`sys.tables` has `is_node` and `is_edge`.

A result column that is a pseudo-column without an alias is named `$node_id` here and
`$node_id_<32 hex digits>` in SQL Server.

Warning: the compat schema is disabled, so nothing fills the ids.

### S2P1109 JsonAsJsonb (Info)

SQL Server 2025's `json` type (a column, variable, parameter or result) becomes `jsonb`. Both hold
the parsed document, and SQL Server's JSON functions read the same values from either. What
differs is the document written back as text (`CAST(j AS nvarchar(max))`, a client reading the
column):

- `jsonb` orders an object's keys (shorter keys first, then by bytes); `json` keeps them as written.
- Of two equal keys, `jsonb` keeps the last value and `json` the first.
- Numbers keep their digits in `jsonb` (`1e3` is `1000`); `json` writes a number with an exponent
  in its own form (`1000.0000000000`).
- `jsonb` writes a space after `:` and `,`; `json` writes none.

`json` refuses a document that is a bare scalar (`5`, `"s"`); `jsonb` accepts it.

### S2P1199 UnknownType (Error)

There is no mapping for the column's type. The column is written as `text`; add a
`typeOverrides` entry (`"schema.table.column": "<postgres type>"`) to choose a type.

### S2P1301 CaseInsensitiveCollation (Info)

The column's collation is case-insensitive (`…_CI_…`), so SQL Server compares `'a' = 'A'` as
equal. PostgreSQL's default collations are case-sensitive. With
`caseInsensitive: "icuCollation"` the column gets a nondeterministic ICU collation instead.

### S2P1302 LikeOnNondeterministic (Warning)

A column gets the case-insensitive ICU collation (`IcuCollation`), which is nondeterministic,
and the target is before PostgreSQL 18. PostgreSQL 15–17 allow neither `LIKE` nor substring
searches (`strpos`, `position`, `replace`, `split_part`, `string_to_array`) on such a column.
PostgreSQL 18 allows both; no version allows regular expressions (`SIMILAR TO`, `~`).

The converter rewrites what it translates on such a column (or an expression of it) as a
case-insensitive match on the default collation, as SQL Server matches under `_CI`:

| T-SQL | Rewritten | When |
|---|---|---|
| `LIKE` | `lower(name COLLATE "default") LIKE lower('b%')` | before 18 |
| `SIMILAR TO` (T-SQL's `[a-c]` patterns) | the same with `SIMILAR TO` | every version |
| `CHARINDEX` | `charindex(lower(…), lower(…))` on the default collation | every version (the helper's search would be case-sensitive on 18) |
| `REPLACE` | `regexp_replace(name COLLATE "default", escaped find, replacement, 'gi')` | before 18 |
| `STRING_SPLIT` | `regexp_split_to_table(name COLLATE "default", escaped separator, 'i')` | before 18 |

The mssql_compat helpers that use regular expressions (`ISNUMERIC`, `TRY_CONVERT` with style
126) run them on the default collation, so they work on such a column on every version.
Substring searches written by hand in code the converter passes through (`strpos`, `position`,
`split_part`) fail before 18: target PostgreSQL 18, or keep the default collation for those
columns. `lower()` makes a few characters longer (`İ`), which can move a `CHARINDEX` position.

### S2P1401 ExtensionRequired (Info)

The object uses one of the permitted extensions (named in the message). The generated script
creates it with `CREATE EXTENSION IF NOT EXISTS`; the target server must have it installed.

## S2P2xxx — schema objects

### S2P2001 GeneratedColumnStored (Info)

A computed column that is not `PERSISTED` is calculated on read in SQL Server. PostgreSQL 18
has the same (`VIRTUAL`); before 18 a generated column is always `STORED`, so it takes space and
is calculated on write. Values are the same.

A computed column or default may call a user-defined function when the function is IMMUTABLE
(it reads no table, and calls only immutable functions): the function, and those it calls, are
then created with the tables, before the table (in `05-tables.sql`). PostgreSQL 18 allows no
user-defined function in a `VIRTUAL` column, so such a column is `STORED`. A function that reads
a table, or whose result can change (`GETDATE()`), cannot be created before the tables, and the
column is reported (S2P3001) and left out (S2P2014 for what uses it).

So is a column that a procedure indexes (`CREATE INDEX` or `CREATE FULLTEXT INDEX`, also in
dynamic SQL of known text), as an indexed column of the source is: PostgreSQL cannot index a
`VIRTUAL` column.

A column that a trigger on its table names is `STORED` too: PostgreSQL 18 gives a `VIRTUAL`
generated column no value (NULL) in a trigger's `inserted` and `deleted` transition tables, or
in `NEW`, where SQL Server's trigger reads the computed value (AdventureWorks'
`iduSalesOrderDetail` reads `inserted.LineTotal`).

### S2P2002 ClusteredIgnored (Info)

SQL Server keeps a table's rows in its clustered index order. PostgreSQL has no clustered
indexes: the index is an ordinary B-tree. `CLUSTER table USING index` reorders the rows once if
that matters for performance.

### S2P2003 IndexTypeUnsupported (Warning)

Columnstore, XML and memory-optimized hash indexes have no PostgreSQL equivalent, nor do spatial
indexes when `postgis` is disabled. The index is not created; queries still work but may be
slower. A full-text index becomes a GIN index (see S2P3042); it gets this code only when none of
its columns can be indexed as text (all of them hold varbinary or image documents).

### S2P2004 ConstraintNotValid (Info)

SQL Server does not trust the constraint (it was added `WITH NOCHECK`), so existing rows may
break it. It is created `NOT VALID`: PostgreSQL checks new and changed rows only. Run
`ALTER TABLE … VALIDATE CONSTRAINT …` once the data is cleaned.

### S2P2005 TableTypeAsComposite (Info)

A table type (`CREATE TYPE … AS TABLE`) becomes a composite type. Its keys, indexes, defaults
and identity are not kept; a caller supplies every value.

- **A table-valued parameter** (`@t dbo.T READONLY`) becomes `t dbo.t[]`. The body reads `@t` as
  `unnest(routine.t)`, in procedures and inline functions alike.
- **A variable of the type** (`DECLARE @t dbo.T`) becomes a table variable with its columns. Passed
  to a routine, it becomes `ARRAY(SELECT ROW(…)::type FROM it)`, through a helper variable for a
  CALL, which allows no subquery.
- **From other SQL**, pass `ARRAY[ROW(…)::type, …]`.
- **From application code**, the converted code passes the rows as `PostgresTableValue.From(rows)`
  with `NpgsqlDbType.Unknown` (S2P8003).

### S2P2006 SequenceTypeChanged (Info)

PostgreSQL sequences are `smallint`, `integer` or `bigint`. A `decimal`/`numeric` sequence
becomes `bigint`, with its bounds limited to bigint's range.

### S2P2007 ComputedColumnTypeUnknown (Error)

A computed column read from a script has no declared type, and its expression does not make one
evident (for example it calls a function). The column is left out of the table and kept as a
comment. Add `"typeOverrides": { "schema.table.column": "<postgres type>" }`, or read from the
live database, whose catalog knows the type.

### S2P2008 IdentityTypeChanged (Info)

SQL Server allows `IDENTITY` on `decimal(p,0)`/`numeric(p,0)`; a PostgreSQL identity column must
be `smallint`, `integer` or `bigint`. The column becomes `integer` (p ≤ 9) or `bigint`.

### S2P2009 GeneratedNotImmutable (Error)

A non-persisted computed column may use values that change (`GETDATE()`, `NEWID()`); a
PostgreSQL generated column must be immutable. The column is left out and kept as a comment.
Compute the value in the query that reads it, or use a view.

### S2P2010 ComputedColumnTypeInferred (Info)

A computed column read from a script has no declared type; the type shown was worked out from
its expression. Exact decimals become an unconstrained `numeric`, since SQL Server's
result-precision rules do not carry over. Override it if a specific precision matters.

### S2P2011 RowGuidColIgnored (Info)

`ROWGUIDCOL` marks a column for SQL Server replication and `$ROWGUID`. PostgreSQL has neither;
the column stays an ordinary `uuid`.

### S2P2012 SparseIgnored (Info)

`SPARSE` saves space for mostly-NULL columns in SQL Server. PostgreSQL stores NULLs in a bitmap
already, so the column is created normally.

### S2P2013 DisabledConstraintEnforced (Warning)

The constraint is disabled in SQL Server (`NOCHECK CONSTRAINT`), so SQL Server does not check
it at all. It is created `NOT VALID`, which skips existing rows, but PostgreSQL still checks
every new and changed row. Drop the constraint if it should stay off.

### S2P2014 UsesUntranslatedColumn (Error)

A primary key, unique constraint, check, foreign key or index uses a column that was left out of
the table because its definition could not be translated (usually a computed column calling a
user-defined function that reads tables or is not immutable, or a `hierarchyid` method). It is kept as a comment. Once the column has
been added by hand, create this object too.

### S2P2015 MaterializedViewRefresh (Warning)

An indexed view becomes a materialized view. SQL Server keeps an indexed view's rows current as
the tables change; PostgreSQL stores a materialized view's rows when it is created and on
`REFRESH MATERIALIZED VIEW`, so something must refresh it (after loads, or on a schedule).

### S2P2016 ViewOptionDropped (Info)

`WITH SCHEMABINDING` and `VIEW_METADATA` are dropped. PostgreSQL views always depend on what
they read (a table a view uses cannot be dropped without `CASCADE`), which is what
SCHEMABINDING asks for.

### S2P2020 SystemVersioning (Info)

The table has a `PERIOD FOR SYSTEM_TIME`. PostgreSQL has no temporal tables, so two row
triggers do SQL Server's work:

- `<table>_period` (`BEFORE INSERT OR UPDATE`) sets the period start to the transaction's start
  time in UTC (`now() AT TIME ZONE 'UTC'`, as SQL Server stamps it). It sets the period end to
  `9999-12-31 23:59:59.999999`, the end of time at the column's precision (PostgreSQL keeps
  microseconds).
- `<table>_history` (`AFTER UPDATE OR DELETE`, only with `SYSTEM_VERSIONING = ON`) copies the
  old row into the history table, its period ended at that time.

The history table is an ordinary table, and the data copy keeps both tables' period values.
Unlike SQL Server, PostgreSQL lets code write the period columns and the history table; the
period trigger overwrites what is written to the current table. Without `SYSTEM_VERSIONING`,
or when the history table is not in the source, only the period trigger is created. A script
that versions a table without naming `HISTORY_TABLE` gets this code as a Warning: the table
SQL Server creates is not in the script.

### S2P2021 FullTextSettingUnmapped (Warning or Info)

Something about a full-text index, or a search's `LANGUAGE`, that PostgreSQL text search has no
counterpart for:

- **A language with no built-in configuration** (Warning). The configurations cover English
  (1033, 2057), German, French, Spanish, Italian, Dutch, Portuguese (1046, 2070), Danish,
  Norwegian (Bokmål), Swedish, Russian, Turkish, Romanian, Greek, Arabic, Catalan, Indonesian,
  Lithuanian, Hindi, Tamil and Serbian. The neutral language (0) is `simple`. Any other language
  (Chinese, Japanese, Korean, Thai, Czech, Polish, …) is indexed with `simple`: lower-cased words
  split at spaces and punctuation, with no stemming and no stop words. Languages without spaces
  between words need a parser of their own.
- **A varbinary or image column** (Warning), usually with a `TYPE COLUMN`. SQL Server reads its
  documents through a filter for each file type; PostgreSQL has none, so the index leaves the
  column out. Extract the text into a column of its own (in the application, or while loading)
  and index that.
- **A stoplist other than the system one** (Info). With `STOPLIST = OFF`, SQL Server indexes
  every word; PostgreSQL's configuration still drops its stop words. A custom stoplist's words
  are not carried over. A text search dictionary built from the list can replace the
  configuration's.

### S2P2022 TrigramIndex (Info or Warning)

A column gets a pg_trgm index, `CREATE INDEX … USING gin (col gin_trgm_ops)`, so `LIKE '%…%'`
searches can use an index (a B-tree serves only a fixed prefix). It is created, with `pg_trgm`
enabled, for each varchar, nvarchar or text column of a converted table that:

- the converted views and routines search with a leading-wildcard `LIKE` (a pattern that starts
  with `%` or `_`), or
- the options name in `trigramIndexes` (`sql2pg.json`) or `--trigram-index schema.table.column`.

The index takes space and slows writes a little, so it is reported (Info). Take `pg_trgm` out of
the extensions to leave such indexes out. It is a Warning when a column the options name is not
a text column of a converted table, or is not written `schema.table.column`; then no index is
created.

### S2P2023 AgentScheduleUnmapped (Warning or Info)

A SQL Server Agent job (read with `--agent-jobs`) is converted, but one of its schedules is not
scheduled. Warning when cron cannot express the schedule:

- it runs once, when SQL Server Agent starts, or when the computer is idle;
- it runs every N days, weeks or months (N > 1), which cron cannot count from a start date;
- it runs on a relative day ("the second Tuesday of the month");
- it runs every N seconds, or every N minutes or hours that do not divide the hour or day.

Info when the job has no schedule, or `pg_cron` is not enabled (the job is converted as a
procedure, and not scheduled). Schedule the procedure by hand in either case.

### S2P2024 AgentStepUnconverted (Warning)

A SQL Server Agent job step that the job's procedure leaves out or changes:

- a step that is not T-SQL (CmdExec, PowerShell, SSIS, …), or that runs in another database;
- a step that goes on to another step by number (the procedure runs the steps in order);
- msdb could not be read, so no job is converted.

Run a left-out step another way, as a pg_cron job of its own or with the operating system's
scheduler.

### S2P2025 AgentJobScheduled (Info)

A SQL Server Agent job is scheduled with pg_cron:

- **The procedure.** The job's T-SQL steps in this database become one procedure in the
  `sql2pg_agent` schema, in step order. A step that goes on to the next step when it fails runs in
  TRY/CATCH; "quit with success" is RETURN; "quit with failure" (the default) lets the error end
  the procedure.
- **The schedule.** Each schedule becomes `cron.schedule('<job>', '<cron>', 'CALL
  sql2pg_agent."<job>"()')`. A disabled job or schedule is switched off with `cron.alter_job`.
- **Where it runs.** pg_cron runs jobs in the database `cron.database_name` names, and creates
  its extension only there: set it to the target database. Times are UTC unless `cron.timezone`
  says otherwise; SQL Server Agent used the server's local time.

### S2P2026 IncludedColumnDropped (Warning)

An index's included columns (`INCLUDE (…)`) are left out of the PostgreSQL index, widest first,
because with them the index's longest possible row is longer than a btree index row may be
(2704 bytes, a third of a page). SQL Server limits only an index's keys; PostgreSQL stores the
included columns in the btree row as well, and a row that does not fit fails the `INSERT` or
`UPDATE` (or the `CREATE INDEX`, when the data copied in already has one):

```
ERROR:  index row size 3816 exceeds btree version 4 maximum 2704 for index "ix_review_product"
```

The longest value the column's type allows is counted, uncompressed: up to 3 bytes in UTF-8 for
each character of `nvarchar(n)`, and of `varchar(n)` (except under a UTF-8 collation, 1); no limit
for `max` types. Compression often makes long values fit, but how well depends on the data, and on
`default_toast_compression`, which is lz4 from PostgreSQL 19 (pglz before). In AdventureWorks,
`IX_ProductReview_ProductID_Name` includes `Comments nvarchar(3850)`, whose rows fit on 18 and not
on 19.

Queries give the same results. An index-only scan cannot return the columns left out, so a query
that read only the index in SQL Server also reads the table.

### S2P2027 ColumnFeatureDropped (Warning)

A column has a SQL Server property PostgreSQL columns do not have; the column is created without
it:

- **HIDDEN** (a temporal table's period columns): SQL Server's `SELECT *` leaves the column out,
  PostgreSQL's returns it. List the columns in queries that must not see it.
- **Dynamic data masking** (`MASKED WITH (FUNCTION = 'email()')`): SQL Server shows a reader
  without `UNMASK` masked values; PostgreSQL shows every reader with `SELECT` on the table the
  values. Restrict the column with column privileges (`REVOKE SELECT (col)`), or a view that
  masks it.
- **Typed xml** (`xml(dbo.Schema)`, `xml(DOCUMENT dbo.Schema)`): SQL Server validates the values
  against the XML schema collection; PostgreSQL's `xml` checks only that they are well-formed. A
  `CHECK` constraint with `xpath_exists` can test what matters. (Typed xml variables and
  parameters in routines are not reported.)
- **Always Encrypted** (`ENCRYPTED WITH (…)`): SQL Server stores only ciphertext and the client
  holds the keys; PostgreSQL stores the column in the clear. The data copy reads it as SQL Server
  sends it, which is ciphertext unless the source connection string has
  `Column Encryption Setting=Enabled` and the client can reach the keys.

The catalog reader takes these from `sys.columns` (`is_hidden`, `encryption_type_desc`,
`xml_collection_id`, `is_xml_document`), `sys.masked_columns` and `sys.xml_schema_collections`;
the script reader from the column definition. In a routine,
`ALTER TABLE … ADD` or `ALTER COLUMN` with one of them is not translated (S2P5070).

### S2P2028 HistoryRetention (Warning)

A system-versioned table has `HISTORY_RETENTION_PERIOD = 6 MONTHS` (or days, weeks, years): SQL
Server deletes history rows older than that in the background. The converted history table keeps
every row. If they must go, delete them on a schedule, for example with pg_cron:

```sql
DELETE FROM public.pricehistory WHERE validto < (now() AT TIME ZONE 'UTC') - interval '6 months';
```

The catalog reader takes the period from `sys.tables` (`history_retention_period`, SQL Server
2017 and later); the script reader from `SYSTEM_VERSIONING = ON (…)` in `CREATE TABLE` and
`ALTER TABLE … SET`. `INFINITE` is not reported.

### S2P2029 JsonIndex (Info)

A SQL Server 2025 JSON index (`CREATE JSON INDEX ix ON t (doc) [FOR ('$.a', …)]`) becomes a GIN
index on the column, which is `jsonb` (S2P1109). GIN serves jsonb's containment and path operators
(`@>`, `?`, `@?`); the index's paths are not kept, since GIN indexes the whole document. The
translated `JSON_VALUE(doc, '$.a')` reads `doc #>> '{a}'`: for a lookup on one path, an
expression index on that expression serves it better.

## S2P3xxx — expressions and built-in functions

### S2P3001 UnsupportedExpression (Error)

The expression uses T-SQL the translator does not handle yet (the message names the part). A
default, check constraint, computed column or index filter containing it is left out of the
PostgreSQL definition and kept beside it as a `/* sql2pg:untranslated … */` comment. Write the
PostgreSQL equivalent by hand.

### S2P3002 NotSequential (Info)

`NEWSEQUENTIALID()` produces increasing GUIDs. Before PostgreSQL 18 it becomes
`gen_random_uuid()`, whose values are random: inserts are no longer in key order. On PostgreSQL
18 it becomes `uuidv7()`, which is time-ordered.

### S2P3003 ConvertStyleUnsupported (Error)

`CONVERT` with a style the translator does not know, or a style that is not a literal. The date
and time styles 1–7, 10–12, 20–25, 101–108, 110–112, 114, 120, 121 and 126 are translated
(to `to_char` / `to_date` / `to_timestamp`), and money styles 1 and 2. The month names of styles
6, 7, 106 and 107 (`Jan 05, 2024`) are English, as `to_char`'s `Mon` writes them and SQL Server
does under `us_english`. Write the conversion by hand with `to_char`.

From text, SQL Server also reads some year-first strings under a style that is not year-first,
and the translation does the same (established on SQL Server 2022):

- `yyyymmdd`, always;
- for datetime and smalldatetime, `yyyy-a-b` (with a time or not) as year, then month and day in
  the style's order, so `2000-06-01` is 6 January under 103;
- for date and datetime2, ISO 8601 with a `T`.

`TRY_CONVERT` with a style: from a date or time to text it is `CONVERT`'s translation (it cannot
fail); from text to datetime2 or date under 126 or 127 see S2P3049; other styles are this error.

### S2P3004 FormatUnsupported (Error)

`FORMAT` with a culture other than en-US, a standard format letter (`'d'`, `'C'`, …) or a custom
specifier the translator does not know. Custom date patterns (`yyyy-MM-dd HH:mm`) and the
`N`/`F` number formats are translated to `to_char`.

### S2P3005 DateFirstAssumed (Info)

`DATEPART(weekday, …)` and `DATEPART(week, …)` depend on `SET DATEFIRST`. The translation
assumes SQL Server's default, 7 (weeks start on Sunday, which is day 1). Code that sets
`DATEFIRST` differently needs the expression adjusted.

### S2P3006 ProceduralGlobal (Error)

`@@ROWCOUNT`, `@@ERROR`, `SCOPE_IDENTITY()`, the `ERROR_*()` functions and the like describe the
statement or error just before them, so they mean something only in procedural code, which
Stage 3 translates.

### S2P3007 JsonPathUnsupported (Error)

`JSON_VALUE`, `JSON_QUERY`, `JSON_MODIFY` or `OPENJSON` with a path that is not a simple literal
`$.a.b[2]` path: a `strict` path (other than in `JSON_MODIFY`), a wildcard, or a variable. Rewrite
it with PostgreSQL's `jsonb_path_query`.

Translated forms, all over `json` rather than `jsonb`, so a document keeps its member order and
number forms as SQL Server does:

- `JSON_MODIFY` is the `mssql_compat.json_modify` helper:
  - `lax` (the default) or `strict`, and `append`;
  - in lax mode a NULL removes an object member (an array element becomes null), and a missing
    member is added last;
  - a missing array is created for `append`; a missing parent or index changes nothing;
  - a value from `JSON_MODIFY`, `JSON_QUERY` or `FOR JSON` goes in as JSON, anything else as its
    JSON form (a string as a string).
- `OPENJSON` without `WITH` gives `key`, `value` and `type` in document order (the
  `mssql_compat.openjson` helper).
- `OPENJSON … WITH` gives one row per array element (an object is one row). Each column is read
  by its path (`$.column` when none): a scalar converted to the column's type, NULL for an object
  or array; under `AS JSON`, the object or array as text.
- `ISJSON(x, VALUE | ARRAY | OBJECT | SCALAR)`.

### S2P3008 HashEncodingDiffers (Warning)

`HASHBYTES` hashes the bytes SQL Server stores for a string: UTF-16LE for `nchar`/`nvarchar`,
the collation's code page for `char`/`varchar` (see "Binary and string conversions" under
S2P3051). The translation hashes the same bytes through the `mssql_compat` `string_bytes`
helpers, so hashes match. Only when the compat schema is disabled is an `nvarchar` value hashed
as UTF-8, which this warning reports: the same text then gives a different hash, and stored hashes
computed by SQL Server will not match. (A `varchar` value needs no helper: it is hashed with
`convert_to` in its code page.)

### S2P3009 ExtensionDisabled (Error)

The construct needs one of the permitted extensions (`pgcrypto` for `HASHBYTES('SHA1')` and
`CRYPT_GEN_RANDOM`, `vector` for `VECTOR_DISTANCE`), and the options disable it.

### S2P3010 AmbiguousPlus (Warning)

The operands of `+` have no known type (a column the translator could not resolve, for
example), so it is kept as addition. If they are strings, it must be `||`.

### S2P3012 FloatRounding (Warning)

`ROUND` on a `float` or `real` rounds the binary value in SQL Server: `2.55` is stored as
`2.5499…`, so `ROUND(2.55E0, 1)` is `2.5`. PostgreSQL can round only `numeric`, and the value
cast to `numeric` is the decimal `2.55`, which rounds to `2.6`. Values that end in 5 at the
rounding digit can differ by one unit in the last place.

### S2P3013 UnresolvedColumn (Warning)

A column reference could not be resolved to a table, view or derived table in scope, so it is
written by its name without knowing its type (and conversions that depend on the type are not
made). Usually the column belongs to an object the reader did not see.

### S2P3014 ByteLengthDiffers (Warning)

`DATALENGTH` of an `nvarchar` counts UTF-16 bytes (2 per character) in SQL Server; `octet_length`
counts UTF-8 bytes, so the results differ for non-ASCII text and by a factor of two for ASCII.

### S2P3015 CollationIgnored (Info)

A `COLLATE` clause in an expression is dropped; the comparison uses the column's own collation.

### S2P3020 CompatDisabled (Error)

The translation needs an `mssql_compat` helper (for `DATEDIFF`, `CHARINDEX`, `ISNUMERIC`,
`TRY_CAST`, …) and `useCompatSchema` is false. Enable it, or rewrite the expression by hand.

### S2P3030 SpatialMethod (Error)

A spatial method or property that is not translated:

- **Without `postgis`** (the columns are WKB in bytea, S2P1106), no spatial method is, and of the
  properties only a point's `Lat` and `Long` (geography) and `STX` and `STY` (geometry) are:
  `mssql_compat.wkb_point_coord` reads them from the WKB, and gives NULL for anything but a
  point, as SQL Server does. `Z`, `M` and `STSrid` are not in the WKB SQL Server's `STAsBinary()`
  writes.
- **With `postgis`**, methods become PostGIS functions on the geography and geometry columns:
  - `STDistance`, `STIntersects`, `STDisjoint`, `STEquals`, `STContains`, `STWithin`;
  - `STArea`, `STLength` (a polygon's perimeter, as in SQL Server), `STBuffer`;
  - `STAsText`/`ToString` (`mssql_compat.spatial_text`, in SQL Server's spelling), `STAsBinary`;
  - `STGeometryType`, `STNumPoints`, `STNumGeometries`, `STDimension`, `STIsValid`, `STIsEmpty`,
    `STIsClosed`;
  - `STStartPoint`, `STEndPoint`, `STPointN`, `STGeometryN`;
  - the properties `Lat`, `Long`, `STX`, `STY`, `Z`, `M` and `STSrid`;
  - `geography::Point(lat, long, srid)`, `geometry::Point(x, y, srid)`, `STGeomFromText` and the
    other `…FromText` and `…FromWKB` methods, and `Parse` (SRID 4326 for geography, 0 for
    geometry).
- **Geometry only:**
  - `STTouches`, `STOverlaps`, `STCrosses`;
  - `STEnvelope`, `STCentroid` (NULL except for polygons, as in SQL Server), `STConvexHull`,
    `STBoundary`;
  - `STIntersection`, `STUnion`, `STDifference`, `STSymDifference`, `MakeValid` and `Reduce`
    (`ST_Simplify`; both use Douglas-Peucker).

  The geography forms of these get this code: PostGIS has them only for geometry, and on
  geography the result would come from planar arithmetic on degrees.

Any other method (`STCurveToLine`, `STRelate`, `Filter`, …) gets this code too. Results are
compared with SQL Server's on both engines (BACKLOG): geography distances, lengths and areas agree
to about 1e-7, as both compute on the WGS 84 ellipsoid. Two values differ in SRID: SQL Server
returns NULL for a method on two values with different SRIDs, and PostGIS raises an error.

### S2P3031 SpatialResultsDiffer (Info)

A spatial method maps to a PostGIS function that answers slightly differently:

- `STBuffer` becomes `ST_Buffer(…, 'quad_segs=32')`. Around a point that is the same 129-point
  circle SQL Server draws. Buffers of lines, polygons and geography values place their vertices
  differently, so their areas differ in the fourth or fifth significant digit.
- Geography `STContains` and `STWithin` become `ST_Covers` and `ST_CoveredBy`, which PostGIS has
  for geography (`ST_Contains`/`ST_Within` it has only for geometry). A point on the boundary,
  such as a line's end point, counts as inside, where SQL Server says it is not.

### S2P3040 XmlModify (Error)

An xml `modify()` the converter does not translate (S2P3050 lists what it does): `insert` or
`replace value of` forms beyond those, or `modify()` outside `UPDATE … SET x.modify(…)` and
`SET @x.modify(…)`. PostgreSQL's xml type has no update functions. Build the new
document instead, in the application or with `xmlelement`/`xmlconcat`, and assign it. For a
value inside it, store that value in a column of its own.

### S2P3041 XQueryUnsupported (Error)

An xml method's path uses XQuery that XPath 1.0 lacks, which is all PostgreSQL evaluates. That
covers FLWOR (`for`, `let`, `return`), variables, `sql:column`/`sql:variable`, `data()`,
`xs:` casts, constructors, conditionals, and a path that is not a literal.

The rest is translated, over `XMLTABLE`:

- `value(path, type)` is a column of that type;
- `exist(path)` is `boolean(path)`, as a bit;
- `query(path)` is an xml column, empty when nothing matches;
- `nodes(path)` in `CROSS`/`OUTER APPLY` is an XMLTABLE in FROM, one xml row per node.

A `nodes()` row is an element, so paths under it start there, as in SQL Server. An absolute path
under a `nodes()` row reads from that element as the root: it works for nodes taken from the
document's root element.

The prolog's `declare namespace` become `XMLNAMESPACES`. PostgreSQL has no default namespace, so
`declare default element namespace` gives every unprefixed element name a prefix of its own.
`string(.)[1]`, XQuery's singleton marker after a function, loses its `[1]`.

### S2P3042 FullTextSearch (Info or Warning)

Full-text search goes through PostgreSQL text search.

- **The index.** A full-text index becomes one GIN index with a `to_tsvector('config', column)`
  expression for each column, in the column's language; an xml column is indexed as its text,
  whose tags the parser skips.
- **CONTAINS and FREETEXT.** Each searched column is tested on its own
  (`to_tsvector(…, a) @@ q OR to_tsvector(…, b) @@ q`). SQL Server, too, matches a condition
  within one column, so `CONTAINS(*, '"red" AND "fox"')` needs both words in the same column.
  The query expressions are the index's, so the index is used.
- **The condition.** It becomes a tsquery through `mssql_compat.contains_query`, which
  rewrites SQL Server's grammar into `to_tsquery`'s:
  - `AND`/`&`, `OR`/`|` and `AND NOT`/`&!` become `&`, `|` and `& !`;
  - a quoted phrase becomes `<->`, and `"pre*"` becomes `pre:*`;
  - `NEAR((a, b), n[, TRUE])` becomes `a <1> b | … | a <n+1> b`, and the reverse too unless
    `TRUE` (at most n words between them);
  - `FORMSOF(…)` and `ISABOUT(…)` become `|` of their terms.
- **FREETEXT** uses `mssql_compat.freetext_query`, which matches any of the stemmed words.
  For a constant condition PostgreSQL works the tsquery out once while planning; for a variable,
  once per statement.
- **CONTAINSTABLE and FREETEXTTABLE** become a derived table of the matching rows' `key` (the
  KEY INDEX column) and `rank`, so `JOIN … ON t.id = k.[KEY]` works as it did. `top_n_by_rank`
  becomes `ORDER BY rank DESC LIMIT n`.
- **LANGUAGE** changes only how the condition is read, as in SQL Server: a constant picks the
  configuration, and a variable goes through `mssql_compat.fulltext_config(lcid)`.
- **SERVERPROPERTY('LCID')** is the LCID of PostgreSQL's `default_text_search_config`.
- **Full-text DDL in routines** (WP 4.25), also in dynamic SQL. PostgreSQL has no full-text
  catalogs, so a catalog is a row of `mssql_compat.fulltext_catalogs`, the `catalog` helper's
  table that `sys.fulltext_catalogs` reads; the converter fills it with the source's catalogs.
  - `CREATE FULLTEXT CATALOG name [AS DEFAULT]` adds a row (the default one moves to it);
    `DROP FULLTEXT CATALOG` removes it.
  - `CREATE FULLTEXT INDEX` creates the GIN index the schema converter would, and records it in
    `mssql_compat.fulltext_indexes` with its KEY INDEX, catalog and change tracking, which
    `sys.fulltext_indexes` lists while the GIN index exists. `DROP FULLTEXT INDEX` drops both.
    A search of the table (`CONTAINS`, `FREETEXTTABLE`…) translates when a routine creates its
    index, as when the source has it.
  - As in SQL Server, these fail: a full-text index without `ON catalog` when there is no
    default catalog; a second catalog of a name or index on a table; dropping a catalog that does
    not exist or that holds an index; dropping an index that does not exist.
  - `CHANGE_TRACKING`, `STOPLIST` and `FILEGROUP` change nothing in PostgreSQL, which keeps a
    GIN index up to date as rows change (sys.fulltext_indexes reports the change tracking as
    written). A catalog's `ACCENT_SENSITIVITY = OFF` is a Warning (S2P2021): text search matches
    accents as written.

Which rows match is close to SQL Server's, but not the same:

- **Stemming.** Words are stemmed by the configuration, so `CONTAINS(c, 'run')` also matches
  "running", where SQL Server needs `FORMSOF(INFLECTIONAL, run)`.
- **Stop words.** The configuration's stop words are not SQL Server's noise words. A term made
  only of stop words is dropped with its operator, where SQL Server matches nothing (`"fox" AND
  "the"`).
- **Word breaking.** Hyphenated words are indexed whole and as their parts (`e-mail` matches
  `mail`), and xml attribute values are not indexed. No thesaurus, and `ISABOUT` weights are
  ignored.
- **Ranks.** `RANK` is `ts_rank` × 1000 as an integer: order rows by it, but don't compare its
  values with SQL Server's.

The Warning form names a varbinary column that `*` leaves out (S2P2021).

### S2P3043 CatalogViewUnsupported (Error)

A SQL Server catalog view, or a `SERVERPROPERTY` property, the converter does not answer. The
views it answers are `sys.objects`, `sys.tables`, `sys.views`, `sys.procedures`,
`sys.sequences`, `sys.schemas`, `sys.columns`, `sys.indexes`, `sys.fulltext_catalogs`,
`sys.fulltext_indexes`, `sys.database_principals`, `sys.database_role_members`,
`sys.syslanguages`, `sys.time_zone_info`, `sys.server_audits`, `sys.server_audit_specifications`,
`sys.database_audit_specifications` (see S2P5078), and
`INFORMATION_SCHEMA.TABLES`, `VIEWS`, `COLUMNS`, `ROUTINES` and
`SCHEMATA` (see S2P3044). For anything else, query PostgreSQL's own catalogs (`pg_catalog`,
`information_schema`) instead.

The views of SQL Server features PostgreSQL does not have say so in the message:

| Views | Feature |
|---|---|
| `sys.server_audit_specification_details`, `sys.database_audit_specification_details` | The actions of an audit specification. The converter keeps them (`mssql_compat.audit_actions`) but does not answer these views; see S2P5078. |
| `sys.partition_functions`, `sys.partition_schemes`, `sys.partition_range_values`, `sys.partition_parameters` | Partition functions and schemes. PostgreSQL partitions a table declaratively (`PARTITION BY`), and the converter does not partition tables. |
| `sys.filegroups`, `sys.database_files`, `sys.master_files`, `sys.data_spaces`, `sys.destination_data_spaces` | Files and filegroups. A PostgreSQL database lives in the data directory; tablespaces are the nearest thing. |
| `sys.fulltext_index_columns`, `sys.fulltext_stoplists` | Full-text index columns and stoplists: the converter's full-text indexes are GIN indexes (S2P3042); `sys.fulltext_catalogs` and `sys.fulltext_indexes` are answered. |
| `sys.memory_optimized_tables_internal_attributes`, `sys.hash_indexes` | In-Memory OLTP. |
| `sys.server_principals`, `sys.sql_logins`, `sys.server_role_members` | Logins: PostgreSQL roles are the server's, and `sys.database_principals` lists them. |
| `sys.configurations` | Server settings: `pg_settings`, under other names. |
| `sys.dm_*` | Dynamic management views: PostgreSQL's statistics views (`pg_stat_*`) have other columns. |

Code that only reaches these views after a check of the feature (`IF SERVERPROPERTY(N'IsXTPSupported') = 0 … ELSE …`)
is not translated at all: see S2P3046.

### S2P3044 CatalogEmulated (Info)

Code that asks SQL Server about itself is answered from the converted database:

- **The views.** `sys.*` and `INFORMATION_SCHEMA.*` views become views in `mssql_compat`
  (`mssql_compat.sys_tables`, `mssql_compat.information_schema_columns`, …). They list the
  converted objects under their **SQL Server names**, so `WHERE SCHEMA_NAME(schema_id) = N'Sales'
  AND name = @table` works as before, with literals and variables alike.
- **The name table.** The converter writes every converted schema, table, view, routine, sequence
  and column, with its SQL Server and PostgreSQL names and a column's SQL Server type, into
  `mssql_compat.object_names` when the `catalog` helper is created.
- **The functions.** `OBJECT_ID`, `OBJECT_NAME`, `SCHEMA_NAME`, `SCHEMA_ID`, `COL_LENGTH`
  (SQL Server's byte lengths), `COLUMNPROPERTY` (`IsIdentity`, `AllowsNull`, `ColumnId`,
  `Precision`, `Scale`) and `OBJECTPROPERTY` (`IsUserTable`, `IsView`, `IsProcedure`, the
  function kinds) are `mssql_compat` functions over the same table.
- **Ids** are PostgreSQL oids: they agree between the views and the functions, not with SQL
  Server's numbers.
- **`sys.indexes`** lists each converted table's primary key, unique constraints and indexes
  under their SQL Server names (the PostgreSQL name when SQL Server generated the name), with
  `type` and `type_desc` as the source has them: the clustered index is `1 CLUSTERED` with
  `index_id` 1, a table without one has a `0 HEAP` row, and the others are numbered from 2 in
  the order the source lists them (SQL Server numbers them by creation, which is usually the
  same). An index the converter does not create (columnstore, xml) is not listed, nor is one a
  routine has dropped since; one created after the conversion is not listed either.
- **`sys.database_principals`** lists the PostgreSQL roles (not the predefined `pg_*` ones):
  a role that can log in is a SQL user (`S`, default schema `dbo`), one that cannot is a
  database role (`R`), and `public` is there with id 0. Roles belong to the PostgreSQL server,
  so every database lists the same ones. Fixed database roles (`db_owner`, `db_datareader`, …)
  are not listed. **`sys.database_role_members`** is `pg_auth_members`.
- **`sys.syslanguages`** lists the 34 languages SQL Server 2022 lists, with its rows (names,
  aliases, date formats, first days, month and day names, LCIDs). PostgreSQL has no server
  languages (dates and messages follow `lc_time` and `lc_messages`), so the view only lists them:
  `SET LANGUAGE` and `@@LANGUAGE` are not affected.
- **`sys.time_zone_info`** lists SQL Server 2022's 144 zone names (141, and Alberta, British Columbia and
  Manitoba, which later 2022 images added), with `current_utc_offset` and
  `is_currently_dst` from PostgreSQL's time zone data for the IANA zone each maps to
  (`mssql_compat.sys_time_zone_info`, part of the `time_zone` helper, not the name table). The
  engines' data can differ: Kamchatka and Mid-Atlantic Standard Time have a summer time in
  SQL Server that no IANA zone has, Morocco and Cuba differ from late 2026, and the three Canadian
  zones (permanent summer time) agree on the offset but not always on `is_currently_dst`.
- **Without the table:**
  - `DB_ID`, `DB_NAME` read `pg_database`.
  - `IS_ROLEMEMBER` is `pg_has_role`; `db_owner` is the database's owner.
  - `SERVERPROPERTY` answers `ProductVersion`, `ServerName`, `MachineName`, `InstanceName`,
    `Collation` and `LCID` from PostgreSQL. The features PostgreSQL lacks (`IsXTPSupported`,
    `IsPolybaseInstalled`, `IsHadrEnabled`, …) are 0, `IsFullTextInstalled` is 1 (full-text
    search is converted), and `EngineEdition` is 3 (code tests it for 5, Azure SQL Database).

Objects created after the conversion (by dynamic SQL, say) are not in the table. Neither are the
system objects SQL Server lists: these views show only user objects (`is_ms_shipped` is 0).

### S2P3045 SessionContext (Info)

`SESSION_CONTEXT(N'key')` reads the PostgreSQL setting `sql2pg.session_key`, the key in lower
case (PostgreSQL folds setting names): `current_setting('sql2pg.session_key', true)`, which is
NULL until it is set, as SESSION_CONTEXT is NULL for a key never set. The value is text (SQL
Server's is `sql_variant`). Where SQL Server code or the application calls
`sp_set_session_context`, set the value with `SET sql2pg.session_key = '…'` or
`set_config('sql2pg.session_key', …, false)`. A key that is not a literal plain name (letters,
digits, `_`) is not translated (S2P3001).

### S2P3046 FeatureBranchNotTaken (Warning)

An IF tests a server property that PostgreSQL answers with a constant (S2P3044):
`IsXTPSupported`, `IsPolybaseInstalled`, `IsHadrEnabled`, `IsClustered`, `IsSingleUser` and
`IsAdvancedAnalyticsInstalled` are 0, `IsFullTextInstalled` is 1 and `EngineEdition` is 3. The
condition is then decided when the routine is converted, as SQL Server would decide it on a
server without the feature: the branch that runs is translated, and the one that never runs
stays in the routine as a `sql2pg:untranslated` comment.

```sql
IF SERVERPROPERTY(N'IsXTPSupported') = 0
    PRINT N'Warning: In-memory tables cannot be created on this edition.';
ELSE
BEGIN
    ALTER DATABASE CURRENT ADD FILEGROUP InMemory_Data CONTAINS MEMORY_OPTIMIZED_DATA;
    …
END;
```

becomes the `RAISE NOTICE` alone, with the `ELSE` block commented out. Configuration
procedures that switch on In-Memory OLTP, columnstore indexes, partitioning or PolyBase this
way convert, and do what they do on SQL Server editions without those features.

A condition counts only when it reads nothing but these properties and integers (`=`, `<>`, `<`,
`>`, `AND`, `OR`, `NOT`, `CAST(… AS int)`); `IF SERVERPROPERTY(N'IsXTPSupported') = 0 AND
@force = 1` is translated as written.

### S2P3047 IgnoreNulls (Error)

`FIRST_VALUE`, `LAST_VALUE`, `LAG` or `LEAD` with `IGNORE NULLS`, for a target before
PostgreSQL 19. From 19 it is written as it is (`last_value(x) IGNORE NULLS OVER (…)`), with the
same results as SQL Server. `RESPECT NULLS` is the default on both engines and is left out.

`LAG` and `LEAD` with an offset other than 1, or a default, differ between the engines: SQL
Server goes to the row n away (past the partition's edge it gives the default) and takes the
first non-NULL value from there on, or NULL; PostgreSQL counts n non-NULL rows, and gives the
default when there are fewer. So for 19 these become SQL Server's rule written out:

```sql
CASE WHEN lead(true, 2, false) OVER w
     THEN first_value(x) IGNORE NULLS OVER (w ROWS BETWEEN 2 FOLLOWING AND UNBOUNDED FOLLOWING)
     ELSE 0 END                                    -- LEAD(x, 2, 0) IGNORE NULLS OVER w
```

The offset must then be a number (`LEAD(x, @n) IGNORE NULLS` is reported, on 19 too).

### S2P3048 XmlNamespaces (Error)

`WITH XMLNAMESPACES ('urn:x' AS x) …` declares namespace prefixes for the query's `FOR XML` element
names and its xml methods' paths. It is not translated: without it, `FOR XML` would write the
prefixes (`x:row`) with no declaration, and the paths would not match. Write the namespace into
the PostgreSQL query (`xmlattributes('urn:x' AS "xmlns:x")` on the root element, or
`xpath(…, ARRAY[ARRAY['x', 'urn:x']])`).

Target PostgreSQL 19, or rewrite the query without `IGNORE NULLS`. Carrying the last non-NULL
value forward, for example, is `max(x) OVER (PARTITION BY grp)` over a subquery that numbers the
groups with `count(x) OVER (ORDER BY …) AS grp`.

### S2P3049 TryConvertIso (Info)

`TRY_CONVERT(datetime2 | date, s, 126 | 127)` becomes `mssql_compat.try_convert_iso8601(s)`,
cast to the target type. It reads what SQL Server 2022 reads under those styles:

- `yyyy-mm-dd` (or `yyyy/mm/dd`), then optionally an upper-case `T` or a space and `hh:mi:ss`
  with a fraction of any length, then optionally `Z` or an offset up to `±14:00`, which SQL
  Server ignores (the time is kept as written);
- `yyyymmdd`;
- a blank string, which is `1900-01-01`.

Anything else is NULL: a date or time that does not exist, `24:00:00`, `2013-01-02T07:05`,
padding, a lower-case `t`. One difference: SQL Server also reads a date with a month name
(`Jan 2 2013`) under these styles; the helper gives NULL.

The helper is IMMUTABLE (it reads no setting), so a computed column can use it, as
WideWorldImporters' `Sales.Invoices.ConfirmedDeliveryTime` does.

### S2P3050 XmlModifyRebuilt (Info)

`UPDATE … SET col.modify('…')` or `SET @x.modify('…')` becomes an assignment of the rebuilt
document. The mssql_compat `xml_modify` helpers find the target with `xpath` and change the
document's text at that node:

```sql
UPDATE person.person
SET demographics = mssql_compat.xml_modify_insert(person.demographics, '(/d:IndividualSurvey)[1]',
    CAST('{{"d","http://…/IndividualSurvey"}}' AS text[]), '<TotalPurchaseYTD>0.00</TotalPurchaseYTD>',
    'http://…/IndividualSurvey', 'first')
FROM inserted WHERE …;
```

- `insert <element constructor> as first into | as last into | into | before | after (path)[1]`.
  The constructor is written as SQL Server writes the node (whitespace-only text between tags
  dropped, CDATA as text, `<a></a>` as `<a/>`). Its elements take the prolog's default element
  namespace; where the namespace in scope differs, the inserted element declares it with `xmlns`.
- A sequence of element constructors and `text {expr}` (`insert (<a/>, text {"t"}, <b/>) …`),
  in order (`xml_modify_insert_nodes`).
- Enclosed expressions (`{expr}`, the value forms below) in an element's content and as the whole
  value of an attribute (`<n k="{sql:variable("@v")}">x{sql:column("c")}y</n>`): the value is
  escaped and written as SQL Server writes its type; an empty sequence (NULL) writes nothing, so
  an element left with nothing inside is `<n/>`. `{{` and `}}` are braces.
- `insert attribute name {expr}` (or a sequence of them) `as first into | as last into | into
  (path)[1]`; an attribute the element has already fails, as SQL Server's 6308
  (`xml_modify_insert_attributes`).
- `delete path`: every node the path finds in the document as it is, elements (with what is
  inside them), attributes, text nodes, comments and processing instructions
  (`xml_modify_delete`). Text on both sides of a deleted node runs together, an element left
  empty is `<a/>`, and deleting the root element leaves an empty document, as in SQL Server.
- `replace value of (path)[1] with expr`, the target a text node (`text()`), an attribute
  without a prefix, or (typed xml) an element of simple type. `expr` is a string or number
  literal, `sql:column`, `sql:variable`, `data(path)`, `string(path)` or a path, or `+ - * div`
  and unary `-` of them. They are typed as XQuery types them: a node of untyped xml is
  xs:double in arithmetic, a node of typed xml has the type the column's XML schema collection
  gives its element, `int`/`bigint`… are xs:integer, `decimal`/`money` xs:decimal, `float`
  xs:double, `bit` xs:boolean. The result is written as SQL Server writes the type: integers and
  decimals without trailing zeros (`8249`), doubles with 15 significant digits, in scientific
  notation below 1E-6 and from 1E6 (`3.0E6`, `0.0E0`), booleans `true`/`false`.
- As in SQL Server: a NULL document fails ("cannot be called on a null value"), so does a new
  value that is empty (NULL, or text that is not a number in arithmetic), and a target that is
  not found leaves the document as it is.

Differences: where SQL Server writes a prefix for the inserted element's namespace
(`<p1:z xmlns:p1="urn:x"/>`), the helper writes `<z xmlns="urn:x"/>`, the same element; and typed
xml in SQL Server stores values normalised (`<T>0.00</T>` reads back as `<T>0</T>`, as `value()`
sees either way), where PostgreSQL keeps the text the constructor or assignment wrote.

Still S2P3040: namespace prefixes in a constructor, an attribute with a prefix, an attribute
value that mixes text and an enclosed expression (SQL Server refuses it, 9313), a path in an
enclosed expression (SQL Server inserts copies of the nodes it finds; `data()` or `string()` of
it converts), computed element names, attributes inserted `before` or `after` a node, `div` of
decimals or integers (SQL Server's scale for the quotient), `idiv`, `mod`, `()`, and
`sql:column`/`sql:variable` of other types (dates, binary).

### S2P3051 CompressStored (Warning)

`COMPRESS(x)` becomes `mssql_compat.compress(<the bytes of x>)`: valid gzip that `DECOMPRESS`
(SQL Server's or `mssql_compat.decompress`) reads, written with stored (uncompressed) DEFLATE
blocks. Two differences:

- It is not smaller than the value (about 23 bytes larger).
- Its bytes differ from those SQL Server writes for the same value, so comparing compressed
  values, for example a new `COMPRESS(x)` with a migrated column, does not match. Compare the
  decompressed values.

`DECOMPRESS(x)` becomes `mssql_compat.decompress(x)`, which reads any gzip, so migrated data
needs no change. As SQL Server: empty input gives empty; a stream cut short gives NULL; input that
is not gzip or DEFLATE fails (SQLSTATE `XX001`); the CRC-32 and length are checked when all eight
trailer bytes are there; what follows them is ignored. It is PL/pgSQL, about 1.5 ms for a value
of 400 bytes (PostgreSQL 18), so a query that decompresses many rows is much slower than on SQL
Server: filter before decompressing, or keep a decompressed column.

#### Binary and string conversions

`CAST`, `CONVERT` and implicit conversions between binary and string types keep the bytes, as SQL
Server does, through the `mssql_compat` `string_bytes` helpers (PostgreSQL's own cast would write
hex text):

- `nchar`, `nvarchar`: UTF-16LE (`to_utf16le`, `from_utf16le`).
- `char`, `varchar`: the collation's code page (`to_codepage`, `from_codepage`): 1252 for the
  `Latin1_General` and `SQL_Latin1_General_CP1_` collations and when the script names none,
  UTF-8 for `_UTF8` collations. Other code pages are reported (S2P3001).

`+` of two binary values concatenates them, and `SUBSTRING` of binary data returns bytes.
`HASHBYTES` of a string hashes the same bytes (S2P3008).

A value PostgreSQL's text cannot hold (U+0000, a surrogate without its pair) fails, as does
reading or writing the bytes `81 8D 8F 90 9D`, which code page 1252 leaves undefined.

**Characters code page 1252 lacks.** SQL Server writes them into a `char` or `varchar` as a best
fit (`Łódź` → `Lódz`, `π` → `p`) or `?` (`??` for a character outside the Basic Multilingual
Plane). `mssql_compat.best_fit_1252` does the same, and is applied:

- to a `CAST`, `CONVERT`, `TRY_CAST` or `TRY_CONVERT` of an `nvarchar` or `nchar` value to `char`,
  `varchar` or `text` of code page 1252, and to an assignment to a variable shorter than the value;
- before the bytes of a `char` or `varchar` value are taken (`to_codepage`).

Any other implicit conversion (an `nvarchar` value written to a `varchar` column, variable or
parameter without a `CAST`) keeps the characters, so the converted database can hold text SQL
Server would have replaced. A UTF-8 collation keeps every character on both. Collations of other
code pages keep them too, where SQL Server replaces those their page lacks.

### S2P3052 GraphMatchUnsupported (Error)

A graph search the converter does not translate; the statement stays as a comment. `SHORTEST_PATH`
converts in a `SELECT`'s `WHERE` (S2P3056). It is reported:

- in an `UPDATE`, `DELETE` or `MERGE`, with `FOR XML` or `FOR JSON`, or with `SELECT *`;
- `LAST_NODE` of a node that is not the last of a search's repeated group;
- a `FOR PATH` table's column read outside a `WITHIN GROUP (GRAPH PATH)` aggregate, or such an
  aggregate of values from two searches (SQL Server refuses both too).

Write the statement as a recursive CTE over the edge table's `"$from_id"` and `"$to_id"`, or move
the search into a view or derived table and join to it.

### S2P3053 PredictUnsupported (Error)

`PREDICT(MODEL = …, DATA = …)` scores a machine-learning model (a native-scoring or ONNX model)
inside SQL Server. PostgreSQL has no model scoring and no permitted extension adds one: score the
rows in the application, or propose an extension to the maintainer. The statement stays as a
comment.

### S2P3054 OffsetKeptAsInstant (Warning)

`AT TIME ZONE`, `SWITCHOFFSET`, `TODATETIMEOFFSET` and `DATETIMEOFFSETFROMPARTS` give a
`datetimeoffset`, which is `timestamptz` in PostgreSQL: the instant, without the offset. Zone
names are Windows names (`sys.time_zone_info`), which `mssql_compat.time_zone` maps to PostgreSQL's
IANA names (an unknown one raises SQL Server's error).

Where SQL Server reads the value's wall-clock time, the translation computes the local time in the
zone or offset, and nothing is reported:

- `CAST` or `CONVERT` to `datetime`, `datetime2`, `smalldatetime`, `date` or `time`, and the same
  conversion on assignment to a variable of those types
  (`CAST(x AT TIME ZONE 'UTC' AT TIME ZONE 'Central Standard Time' AS datetime)` converts a UTC time
  to Central, as in SQL Server);
- `DATEPART`, `DATENAME`, `YEAR`, `MONTH`, `DAY`.

`DATEPART(tzoffset, …)` (or `tz`) gives the zone's or offset's minutes, and `DATENAME` the
`+05:30` text. Besides the offset expressions above, it is translated for:

- `SYSDATETIMEOFFSET()`: the session `TimeZone`'s offset (SQL Server gives the server's). The
  other date parts of `SYSDATETIMEOFFSET()` are the session's local time too;
- a `datetime2`: 0 (`+00:00`), as in SQL Server.

It is an Error (S2P3001) for a `datetimeoffset` read from a column or a variable, whose offset
`timestamptz` does not keep, and for `datetime`, `smalldatetime`, `date` and `time`, where SQL
Server raises error 9810.

`DATEDIFF` counts in UTC, as SQL Server does. Anywhere else (returned as it is, stored in a
`datetimeoffset` column, converted to text) the value is the instant, shown in the session's
`TimeZone`: this Warning. Set the session's `TimeZone`, or cast to `datetime2` where the local time
is what is wanted.

### S2P3055 CodePageCharactersKept (Info)

Converting an `nvarchar` value to `char` or `varchar`, SQL Server writes a character the code page
lacks as its best fit or `?`. The converter does the same with `mssql_compat.best_fit_1252`; with
the compat schema disabled the conversion keeps the character, and this says so.

### S2P3056 GraphShortestPath (Info)

`SHORTEST_PATH` becomes a `LATERAL` recursive query beside the start table: a breadth-first search
that reaches each node once, so the rows are one shortest path from each start to every node it can
reach (the start too, when a cycle returns to it), as in SQL Server. `+` and `{1,n}`, both pattern
forms, several hops in the repeated group, several searches and `LAST_NODE` convert; the
`WITHIN GROUP (GRAPH PATH)` aggregates run over arrays the search collects along the path.

- **Ties.** Where several paths to a node are equally short, either engine takes one of them, not
  necessarily the same one, so an aggregate along the path can differ.
- **Speed.** One search per start row. Each keeps the nodes it has reached in an array, so a search
  that reaches many thousands of nodes slows down faster than the graph grows (one start over 3,000
  nodes and 9,000 edges took 0.7 s on PostgreSQL 15). Index the edge table's `"$from_id"` (and
  `"$to_id"` for searches against the arrows), and filter the start rows in `WHERE`.

### S2P3057 RegexDialect (Warning, Error)

SQL Server 2025's `REGEXP_LIKE`, `REGEXP_COUNT`, `REGEXP_INSTR`, `REGEXP_SUBSTR` and
`REGEXP_REPLACE` become PostgreSQL's functions of the same names, which take the same arguments in
the same order. The patterns are a different dialect, RE2 in SQL Server and ARE in PostgreSQL, so
a literal pattern is rewritten: `.` becomes `[^\n]` (RE2's dot leaves out a newline unless the `s`
flag is given), `\b`/`\B` become `\y`/`\Y`, and `\z` becomes `\Z`. The `m` flag becomes `w`
(`^` and `$` at line ends), and a leading `(?i)` becomes the `i` flag. Both are case-sensitive
whatever the column's collation; a case-insensitive column is read with `COLLATE "default"`.

- **Warning:** the pattern is not a literal (a column or variable), so it goes to PostgreSQL as it
  is, with the newline flag nearest RE2's: `p`, which also keeps `[^…]` from matching a newline,
  where RE2's does. `\b` there is a backspace. A lazy quantifier (`+?`) sets the greediness of the
  whole ARE pattern, where RE2 sets it per quantifier.
- **Error:** the pattern uses what ARE lacks (`\p{…}` Unicode classes, `\Q…\E`, named groups,
  flags past the start), the flags are not a literal or not `c`, `i`, `m` or `s`, or a
  `REGEXP_REPLACE` with a start or an occurrence targets PostgreSQL 15 (its `regexp_replace` has
  them from 16).

### S2P3058 FuzzyMatchAccents (Warning)

`EDIT_DISTANCE`, `EDIT_DISTANCE_SIMILARITY`, `JARO_WINKLER_DISTANCE` and `JARO_WINKLER_SIMILARITY`
(SQL Server 2025) become the mssql_compat helpers of `fuzzy.sql`, which compare the strings
character by character. SQL Server compares them as their collation does (an explicit `COLLATE`,
else a column's, else the database's): under a case-insensitive collation both strings are
lower-cased first, so `AB` and `ab` are 0 apart in both. An accent-insensitive collation (`_AI`)
also makes `e` and `é` the same character in SQL Server, which the helpers do not: that call gets
this warning. (SQL Server refuses these functions under a `SQL_` collation.)

### S2P3059 AiModel (Error)

SQL Server 2025's AI functions (`AI_GENERATE_EMBEDDINGS`, `AI_GENERATE_CHUNKS`, and the preview
`AI_*` functions) and `CREATE EXTERNAL MODEL` call a model endpoint from inside the database.
PostgreSQL has nothing that does, and calling out of the server is not something a permitted
extension provides: call the model from the application and store what it returns (in a `vector`
column, say). The statement stays in the output as a comment.

### S2P3060 VectorSearch (Error)

`VECTOR_SEARCH` (a SQL Server 2025 preview feature: an approximate nearest-neighbour search on a
vector index) is not translated. With pgvector the search is a query on the table ordered by the
distance, `ORDER BY embedding <=> @v LIMIT n` (`<->` for the euclidean metric, `<#>` for dot),
which an `hnsw` index makes approximate. Vector indexes are not created either (S2P2003).

## S2P4xxx — queries and DML

### S2P4001 TopPercent (Info)

`TOP n PERCENT` becomes `LIMIT (SELECT ceil(count(*) * n / 100.0) FROM (…))`: the query is run
once to count its rows and again to return them.

### S2P4002 HintDropped (Info)

Table hints (`WITH (NOLOCK)`, `INDEX(…)`), join hints (`LOOP`, `HASH`, `MERGE`) and `OPTION (…)`
are dropped: PostgreSQL's planner takes no hints. `NOLOCK`'s dirty reads have no PostgreSQL
counterpart; readers never block writers there anyway.

### S2P4003 InsertExec (Error)

`INSERT … EXEC procedure` works when the procedure is converted to a set-returning function
(one result set, no OUTPUT parameters, status code or transaction control): it becomes
`INSERT … SELECT * FROM f(…)`. When the procedure returns its rows through refcursors, the
statement is kept as a comment.

### S2P4004 IdentityInsert (Info)

`SET IDENTITY_INSERT … ON` is not needed: identity columns are `GENERATED BY DEFAULT`, so they
accept explicit values. Afterwards the identity's sequence must be moved past those values.

### S2P4005 QuirkyUpdate (Error)

`UPDATE … SET @v = column = expression` assigns a variable row by row in an order SQL Server does
not guarantee. Rewrite it with a window function.

### S2P4008 UpdateFromOuterJoin (Info or Error)

The table an `UPDATE` or `DELETE` changes sits inside an outer join of its `FROM` clause.
PostgreSQL names the target outside `FROM`, so the rows are picked by their `ctid` from the whole
`FROM` clause first: `WHERE t.ctid IN (SELECT t.ctid FROM t LEFT JOIN … WHERE …)` (Info).

It is an Error when the `UPDATE`'s `SET` reads the other tables of the join: the key query alone
cannot give their values. Join them in a CTE that the `UPDATE` reads instead.

### S2P4009 DmlTop (Info or Error)

`UPDATE` and `DELETE` with `TOP (n)` change an arbitrary n rows, in SQL Server and after
conversion alike: the rows are picked by a key query, `WHERE t.ctid IN (SELECT t.ctid … LIMIT
n)` (Info). To choose which rows, pick them in a CTE with `ORDER BY`.

It is an Error for `TOP … PERCENT` and `WITH TIES` in `UPDATE`/`DELETE`, and for `INSERT TOP` and
`MERGE TOP`.

### S2P4010 ForXmlUnsupported (Error)

`FOR XML` that is not translated. What is translated:

- **`PATH('')` concatenation** becomes `string_agg`.
- **`RAW`, `AUTO` over one table, and `PATH`** become one `xmlelement` per row, joined with
  `xmlagg` in the query's order:
  - RAW and AUTO write the columns as attributes, or as elements with `ELEMENTS`;
  - PATH writes elements, `@name` columns as attributes, and `text()` or unnamed columns as text;
  - NULL columns are left out, a bit is 1 or 0, `ROOT` wraps the rows, and the result is text
    unless `TYPE`.

What gets this code: `EXPLICIT`, `AUTO` over a join (it nests the tables), `PATH` names with `/`,
`ELEMENTS XSINIL`, `XMLDATA`/`XMLSCHEMA`, and an unnamed column in RAW or AUTO.

### S2P4011 ForJsonUnsupported (Error)

`FOR JSON` over `SELECT *`, or with an unnamed column. The rest is translated, with the JSON text
spaced differently (`{"a" : 1}`) but the same JSON:

- `FOR JSON PATH`: dotted names, `ROOT`, `INCLUDE_NULL_VALUES` and `WITHOUT_ARRAY_WRAPPER`.
- `AUTO` over one table.
- `AUTO` over joined tables, nested as SQL Server nests them:
  - one level per table, in the order its first column appears in the select list, under the
    table's alias (its name as written when it has none);
  - a column at its table's level wherever it stands, and an expression at the level of the
    column before it;
  - rows grouped into one parent while the parent's columns stay the same from row to row, in
    the query's order;
  - an outer join with no match is `[{}]`.

A procedure's FOR JSON result is one text column, as in SQL Server.

### S2P4012 ViewOrderIgnored (Info)

A view's `TOP 100 PERCENT … ORDER BY` is dropped; SQL Server does not honour that order either.

### S2P4013 OutputInto (Error)

A statement has both `OUTPUT … INTO` and a plain `OUTPUT`. `OUTPUT … INTO` alone is translated:
the statement becomes a data-modifying CTE with `RETURNING`, and an `INSERT` writes its rows to
the table, temp table or table variable.

### S2P4014 SystemTimeQuery (Info)

`FROM t FOR SYSTEM_TIME …` becomes a subquery under the table's name or alias. It reads the
table and its history table (`UNION ALL`), each filtered as SQL Server defines the form, with
start and end the period columns:

| Form | Rows whose period |
|---|---|
| `AS OF t` | `start <= t AND end > t` |
| `FROM a TO b` | `start < b AND end > a` |
| `BETWEEN a AND b` | `start <= b AND end > a` |
| `CONTAINED IN (a, b)` | `start >= a AND end <= b` |
| `ALL` | every row |

It is a Warning when the table has no history table in the source: only the current rows are
read. Times are UTC, as in SQL Server.

### S2P4017 TableSample (Info or Error)

`TABLESAMPLE (n PERCENT) [REPEATABLE (seed)]` (or `TABLESAMPLE SYSTEM (n)`) becomes
`TABLESAMPLE SYSTEM (n) [REPEATABLE (seed)]`, an Info: both engines sample whole pages, so which
rows, and how many, differ from run to run and between the engines, and `REPEATABLE` repeats a
sample only on the same engine and data. `TABLESAMPLE (100 PERCENT)` reads every row on both.

`TABLESAMPLE (n ROWS)` is an Error: PostgreSQL's core sampling takes a percentage, and the method
that takes a row count (`tsm_system_rows`) is not a permitted extension. Write it as a percentage.

## S2P5xxx — procedural code

Parameters keep their names and are written `<routine>.<name>` in the body; local variables
become `v_<name>`, all declared at the top of the body, and `#variable_conflict use_column`
makes a bare name a column, as it is in T-SQL. A script batch that uses variables or control
flow becomes a `DO` block.

### S2P4015 OutputBefore18 (Info, Warning or Error)

`OUTPUT` for a target before PostgreSQL 18. From 18, `inserted` and `deleted` are `RETURNING`'s
`new` and `old`. PostgreSQL 15–17 have no `old`/`new` in `RETURNING`, which sees the target row
only: the new row of `INSERT` and `UPDATE`, the removed row of `DELETE`. So:

| Statement | Before 18 |
|---|---|
| `INSERT … OUTPUT inserted.*`, `DELETE … OUTPUT deleted.*` | the target's columns (no diagnostic) |
| `UPDATE … OUTPUT inserted.*` | the target's columns (no diagnostic) |
| `UPDATE … OUTPUT deleted.*` | **Info:** the old row from a copy of the table joined by primary key, `FROM (SELECT sql2pg_old AS sql2pg_row, sql2pg_old.key AS sql2pg_k1 FROM t AS sql2pg_old) AS sql2pg_old`, read as `(sql2pg_old.sql2pg_row).column`. **Warning** when the table has no primary key and the join is on `ctid`: a row that another transaction updates while this one waits for it is skipped, because its `ctid` changes. |
| `MERGE … OUTPUT` on 17 | `inserted.c` is `CASE WHEN merge_action() = 'DELETE' THEN NULL ELSE t.c END`, and `deleted.c` the same for `'INSERT'`, as SQL Server's pseudo-table is NULL for the rows it does not see. |
| `MERGE … OUTPUT deleted` on 17, when the MERGE updates | **Error:** `RETURNING` sees only an updated row's new values. |
| `MERGE … OUTPUT` on 15 and 16 | **Error:** `MERGE … RETURNING` is new in PostgreSQL 17. |

Target PostgreSQL 18 to keep the plain `old`/`new` form, or rewrite the statement (for example,
read the old values into a temporary table before the `MERGE`).

### S2P4016 MergeBySource (Info)

`MERGE … WHEN NOT MATCHED BY SOURCE` for a target before PostgreSQL 17, which has no such
clause. Each by-source action runs as a data-modifying CTE of the statement, on the target rows
that no source row matches:

```sql
WITH sql2pg_by_source_1 AS (DELETE FROM shop.product AS t
WHERE NOT EXISTS (SELECT 1 FROM source AS s WHERE t.product_id = s.id) AND t.product_id = 5)
MERGE INTO shop.product AS t USING source AS s ON t.product_id = s.id
WHEN MATCHED THEN …
```

The result is the same: those rows match no source row, so the `MERGE`, which sees the same
snapshot, leaves them alone. A later by-source clause skips the rows an earlier one's condition
took. With only by-source clauses, the last action is the statement itself. The source is read
twice, so a volatile source (`NEWID()`) can differ between the two reads, and `@@ROWCOUNT` after
the statement counts only the `MERGE`'s own rows.

### S2P5001 VariableRedeclared (Error)

A variable is declared twice with different types. A PL/pgSQL body declares each variable once;
rename one of them.

### S2P5002 SelectAssignmentOrder (Warning)

`SELECT @v = col FROM …` over a query that may return several rows and has no ORDER BY. Like
SQL Server, the translation assigns from every row in turn (a `FOR` loop), so the last row's
values remain, but which row comes last is arbitrary on both engines. Add an ORDER BY, or a
condition that selects one row.

### S2P5003 ErrorStopsExecution (Info)

The routine runs statements after a DML statement without `SET XACT_ABORT ON` or `TRY`. SQL
Server continues after most statement-level errors; PostgreSQL stops the routine at the first
error and rolls back to the caller. Code that checks `@@ERROR` after each statement relied on the
first behaviour.

### S2P5004 ErrorGlobal (Warning)

`@@ERROR` outside a `CATCH` block is translated as `0`: if the previous statement had failed,
PostgreSQL would already have left the routine. Error handling belongs in `TRY … CATCH`.

### S2P5005 GotoLabel (Error)

`GOTO` and statement labels have no PL/pgSQL equivalent. Rewrite the jump as a loop with `EXIT`
or `CONTINUE`, or as `IF` blocks.

### S2P5006 SelectAssignmentAccumulates (Error)

`SELECT @v = @v + … FROM …` builds a value row by row. The translation handles this with a loop
over the rows when the expression uses only the rows' columns; with aggregates, grouping,
DISTINCT or subqueries it cannot. Rewrite with an aggregate (`STRING_AGG`, `SUM`).

### S2P5007 RaiserrorStops (Info)

`RAISERROR` with severity 11 or more, outside `TRY`, and not followed by `RETURN`: SQL Server
reports the error and continues with the next statement; PostgreSQL's `RAISE EXCEPTION` ends the
routine.

### S2P5008 RaiserrorUntranslatable (Error)

`RAISERROR` with a message number (its text is in `sys.messages`, which PostgreSQL does not
have), or with a message held in a variable and formatted with arguments. Write the message as a
literal, or use `THROW`.

### S2P5009 ResultSetInBlock (Error)

A script batch that uses variables or control flow is translated as a `DO` block, and a `DO`
block cannot return rows. The statement that would return rows (a `SELECT`, or `OUTPUT` without
`INTO`) is kept as a comment. Turn the batch into a function, or select into a temporary table and
query it after the block.

### S2P5010 FunctionColumnTypeUnknown (Error)

An inline table-valued function's result column has no type the converter can work out (an
expression over something it cannot type), so `RETURNS TABLE (…)` cannot be written. Cast the
column to its type in the function's query.

### S2P5011 RaiserrorFormat (Warning)

The `RAISERROR` message uses flags, a width, a precision, or `%x`/`%o`. PostgreSQL's `RAISE`
substitutes each argument in its plain text form at `%`, so the padding or base is lost.

### S2P5012 ParameterRenamed (Info)

A table-valued function has a parameter named like one of its result columns
(`@PersonID` and a `PersonID` column). PostgreSQL does not allow that, so the parameter becomes
`p_<name>`. Callers that pass arguments by position are unaffected; named arguments must use the
new name.

### S2P5020 ParameterDefaultAdded (Info)

In PostgreSQL every parameter after one with a default must have a default too; SQL Server has
no such rule. The later parameters get `DEFAULT NULL`, which changes nothing for callers that
pass every argument.

### S2P5021 ResultSetCursor (Warning)

The procedure returns rows and could not become a set-returning function. It has OUTPUT
parameters, a status code, `COMMIT`/`ROLLBACK`, or more than one result set; or the options ask
for `Refcursor`. Each result set comes back through an `INOUT … refcursor` parameter
(`result_set`, or `result_set_1`, `result_set_2`, … when there are several), opened with
`OPEN … FOR <select>`. Callers change: call the procedure and `FETCH ALL FROM` each cursor in the
same transaction. Passing your own names makes that easier:
`CALL p(…, result_set_1 => 'c1'); FETCH ALL FROM c1;`. A call from another converted procedure
passes the caller's own cursors on.

### S2P5022 ReturnCodeParameter (Info)

The procedure ends with `RETURN <value>`. PostgreSQL procedures return no value, so the status
code comes back in an extra `INOUT return_code integer DEFAULT NULL` parameter. It is set to 0
at the start, as SQL Server returns 0 when `RETURN` gives none. `EXEC @rc = p` in converted code
reads it.

### S2P5023 SystemProcedure (Error)

`EXEC sp_…` or `EXEC xp_…` calls a SQL Server system procedure, which PostgreSQL does not have.
The call is kept as a comment: rewrite it with the PostgreSQL feature that does the same job
(`ALTER … RENAME` for `sp_rename`, the catalogs for `sp_help`, and so on). `sp_executesql` is
dynamic SQL (S2P0206 until it is translated).

### S2P5024 Savepoint (Error)

`SAVE TRANSACTION`, or `ROLLBACK TRANSACTION` to a savepoint name, inside a routine. PL/pgSQL has
no savepoint statements. The nearest equivalent is a `BEGIN … EXCEPTION … END` block, which rolls
back what its body did when an error is caught. In an ad-hoc script outside a `DO` block, the
statements become `SAVEPOINT` and `ROLLBACK TO SAVEPOINT`.

### S2P5025 TranCount (Error)

`@@TRANCOUNT` outside a `CATCH` block. It counts nested `BEGIN TRANSACTION`s, and PostgreSQL
has one transaction and no count. A routine always runs inside a transaction, so the test has no
translation. The statement using it is kept as a comment. Inside `CATCH` it is translated
(S2P5041), and `XACT_STATE()` is translated everywhere (S2P5041).

### S2P5026 BeginTransactionDropped (Info)

`BEGIN TRANSACTION` inside a procedure or a `DO` block becomes `COMMIT`. When an application
calls the procedure outside a transaction, SQL Server has already committed each statement
before `BEGIN TRANSACTION` on its own, and `COMMIT` keeps that work as well.
A new transaction then starts. Inside `TRY` the `COMMIT` goes just before the `TRY` block
(PL/pgSQL cannot end a transaction inside a block with an exception handler).

`COMMIT` and `ROLLBACK` become PL/pgSQL's `COMMIT` and `ROLLBACK`. They work when the procedure
is called with `CALL` outside an explicit transaction block, and fail ("invalid transaction
termination") inside one. A procedure that ends a transaction, or calls one that does, is never
converted to a function. A second `BEGIN TRANSACTION` nested inside the first commits the outer
transaction's work so far, which SQL Server would not.

### S2P5027 UnknownProcedure (Error)

`EXEC` names a procedure that is not in the source database (it lives in another database, was
excluded, or does not exist). The call is kept as a comment.

### Temp tables and table variables

Both become PostgreSQL temporary tables, which belong to the session:

- `#t` is the temporary table `t`. A routine runs `DROP TABLE IF EXISTS t` before it creates the
  table, and drops it again when it ends or returns, as SQL Server does. The exception is a
  procedure that returns refcursors: they read the table after the procedure has ended, so it
  stays until the next call or the end of the session. A script's temp tables last as long as
  the session, as in SQL Server.
- `@t` is the temporary table `tv_<routine>_<name>`, or `tv_<name>` in a script. It is created
  at the start of the body, since T-SQL declares a table variable once however often its
  `DECLARE` runs. A procedure or script batch drops it when it ends; a function's is
  `ON COMMIT DROP`.
- Columns, keys, `CHECK` constraints and indexes are kept. Index names are left to PostgreSQL,
  since they share the temporary schema with the tables.
- `SCOPE_IDENTITY()` follows inserts into temp tables and table variables with an identity
  column. As in SQL Server, inserting rows into a table without one sets it to NULL.
- `OBJECT_ID('tempdb..#t')` is `to_regclass('pg_temp.t')`, as an integer.
- `TRUNCATE TABLE` restarts the table's identity (`RESTART IDENTITY`), as SQL Server's does.
- Creating a temporary table makes a function `VOLATILE`. It cannot run in a read-only
  transaction or on a hot standby.

### TRY … CATCH

`BEGIN TRY … END TRY BEGIN CATCH … END CATCH` becomes a block with an exception handler:
`BEGIN … EXCEPTION WHEN OTHERS THEN … END;`.

- When a statement in the TRY fails, PostgreSQL undoes everything the TRY did and runs the
  handler. The SQL Server code usually does the same with `ROLLBACK` in `CATCH`. See S2P5044 for
  where the two differ.
- The handler starts with `GET STACKED DIAGNOSTICS` for the `ERROR_*()` functions the CATCH block
  uses. `ERROR_MESSAGE()` is the message, which for errors PostgreSQL raises is PostgreSQL's
  wording. A nested CATCH block has its own variables, so `ERROR_*()` after it reads the outer
  error again, as in SQL Server.
- `ERROR_NUMBER()` maps the SQLSTATE to SQL Server's number:

  | Error | SQLSTATE | Number |
  |---|---|---|
  | Unique or primary key violation | 23505 | 2627 |
  | Foreign key violation | 23503 | 547 |
  | Check violation | 23514 | 547 |
  | NULL into a NOT NULL column | 23502 | 515 |
  | Division by zero | 22012 | 8134 |
  | Arithmetic overflow | 22003 | 8115 |
  | String data would be truncated | 22001 | 8152 |
  | Conversion failed | 22P02 | 245 |
  | Date/time conversion failed | 22007 | 241 |
  | Date/time out of range | 22008 | 242 |
  | Deadlock or serialization failure | 40P01, 40001 | 1205 |

  `THROW n, …` keeps its number. `RAISERROR` with a message, and anything else, is 50000.
- `ERROR_SEVERITY()` is 16. `ERROR_PROCEDURE()` is the procedure's schema-qualified name, as
  SQL Server 2017 and later return it.
- `THROW;` re-raises the error as it was (`RAISE;`).
- In a TRY, `BEGIN TRAN` commits the work before the TRY block, and a `COMMIT` ending the TRY
  runs right after the block. `COMMIT` and `ROLLBACK` in the handler stay as they are. With these,
  the usual patterns end their transactions as SQL Server does:
  - `BEGIN TRY BEGIN TRAN … COMMIT END TRY BEGIN CATCH IF XACT_STATE() <> 0 ROLLBACK; THROW; END CATCH`
  - `BEGIN TRAN; BEGIN TRY … COMMIT END TRY BEGIN CATCH ROLLBACK … END CATCH`

### Cursors

- **The usual loop.** `DECLARE c CURSOR FOR …; OPEN c; FETCH NEXT FROM c INTO @a, @b;
  WHILE @@FETCH_STATUS = 0 BEGIN … FETCH NEXT FROM c INTO @a, @b; END; CLOSE c; DEALLOCATE c;`
  becomes `FOR … IN <query> LOOP … END LOOP;`. The cursor must be used nowhere else (no other
  `FETCH`, no `WHERE CURRENT OF`), and the loop must have no `CONTINUE`. In T-SQL a `CONTINUE`
  would skip the `FETCH`.
- **Any other use** of a cursor is a `refcursor` variable named `cur_<name>`:
  - `OPEN` opens it with the cursor's query. Variables in the query are read at that point, as
    in T-SQL.
  - It is `SCROLL` when the cursor is declared `SCROLL`, `STATIC`, `KEYSET` or `DYNAMIC`, or
    when a `FETCH` moves other than forward. `FETCH NEXT`, `PRIOR`, `FIRST`, `LAST`, `ABSOLUTE`
    and `RELATIVE` are kept.
  - `CLOSE` is kept, and `DEALLOCATE` produces nothing.
  - Cursor variables (`DECLARE @c CURSOR; SET @c = CURSOR FOR …`) work the same way.
- **FETCH and FOR loops read into helper variables.** The T-SQL variables take the row only when
  there is one. PL/pgSQL would set them to NULL past the end of the rows; T-SQL leaves them as
  they were.
- **@@FETCH_STATUS** is 0 or -1, set by each `FETCH`.
- **WHERE CURRENT OF c** is kept, and the cursor's query gets `FOR UPDATE`, which PostgreSQL
  needs to locate the row.
- **Changes made while a cursor is open.** A PostgreSQL cursor reads the rows as they were when
  it was opened. A T-SQL `DYNAMIC` cursor, which is the default, also sees rows that change or
  appear while it is open.

### S2P5030 GlobalTempTable (Error)

A global temporary table (`##t`) is shared by every session. PostgreSQL's temporary tables
belong to one session, so there is no equivalent: use a real table, and delete its rows when
they are no longer needed.

### S2P5031 TableVariableRollback (Warning)

A routine with table variables runs `ROLLBACK`. SQL Server keeps a table variable's rows when a
transaction rolls back. In PostgreSQL the table variable is a temporary table, so the rollback
undoes its rows, and its creation too when that was in the same transaction. The table is
created again, empty, after the `ROLLBACK`. Code that logs into a table variable and writes
the log after rolling back loses those rows.

### S2P5032 TempTableReplaced (Warning)

A procedure creates a temp table and calls a procedure that creates one with the same name. In
SQL Server each procedure sees its own. In PostgreSQL there is one table of that name per
session: the callee's `DROP TABLE IF EXISTS` removes the caller's, and the caller's later
statements fail or read the wrong rows. Rename one of the two tables.

### S2P5033 TempTableForeignKey (Info)

A `FOREIGN KEY` on a temp table is dropped. SQL Server does not enforce foreign keys on
temporary tables either (it skips them with a warning).

### S2P5040 ErrorLineState (Info)

`ERROR_LINE()` is NULL, because PostgreSQL reports the line in the error's context text, not as
a number. `ERROR_STATE()` is 1, because PostgreSQL errors have no state number.

### S2P5041 TransactionState (Info)

`XACT_STATE()` outside a `CATCH` block is 1, because PL/pgSQL code always runs in an active,
committable transaction. SQL Server returns 0 outside a transaction, and -1 in code called from
a CATCH block whose transaction is doomed: AdventureWorks' `uspLogError` tests for -1.

`XACT_STATE()` or `@@TRANCOUNT` in a `CATCH` block is a constant:

- -1 (`XACT_STATE()`) or 1 (`@@TRANCOUNT`) when a `BEGIN TRAN` may have run, in the TRY or
  before it. A `ROLLBACK` under the test then undoes the work since that `BEGIN TRAN`. The TRY's
  own work is already undone.
- 0 when no `BEGIN TRAN` comes before. The test is then false, as in SQL Server, and earlier
  work is not rolled back.


In a trigger, `@@TRANCOUNT` is 1, also in CATCH, since the trigger runs inside the triggering
statement's transaction; after the trigger's `ROLLBACK` it is 0. A `ROLLBACK` in a trigger does
not stop it: as in SQL Server, the rest of the trigger runs, and the trigger then fails the
triggering statement, which undoes it and its transaction (SQL Server ends the batch with error
3609). Work the trigger does after its `ROLLBACK` is undone too, where SQL Server keeps it.
### S2P5042 TransactionInTry (Error)

`COMMIT` or `ROLLBACK` inside `TRY`, other than a `COMMIT` that ends it, or `EXEC` of a procedure
that ends a transaction. PL/pgSQL cannot end a transaction inside a block with an exception
handler ("cannot commit while a subtransaction is active", "invalid transaction termination").
Move the transaction control out of the TRY, for example ending the TRY with the `COMMIT`.

### S2P5043 ErrorFunctionOutsideCatch (Info)

An `ERROR_*()` function outside a `CATCH` block, as in an error-logging procedure that a `CATCH`
block calls (AdventureWorks' `uspLogError`). SQL Server returns the calling block's error there,
and NULL when no error is being handled. The converted code does the same:

- A `CATCH` block that calls a procedure, dynamic SQL or a function of the database publishes its
  error in session settings: `set_config('sql2pg.error_number' | 'sql2pg.error_message' |
  'sql2pg.error_procedure', …, false)`.
- When the block finishes, it sets them empty again.
- `ERROR_*()` elsewhere reads them with `current_setting(…, true)`. `ERROR_SEVERITY()` is 16 and
  `ERROR_STATE()` 1 while an error is published; `ERROR_LINE()` is NULL.

The settings are session settings, and the block publishes its error again after each COMMIT or
ROLLBACK in it: such a block often rolls back before it logs the error, and PostgreSQL undoes a
setting made in a transaction that rolls back. A `CATCH` block that leaves by `RETURN` or by
raising again leaves its error published until the next block that publishes one.

### S2P5050 GlobalCursor (Error)

A cursor declared `GLOBAL`, or used as `OPEN GLOBAL c`. A global cursor outlives the code that
declares it: another batch or procedure on the connection can fetch from it. A PL/pgSQL cursor
belongs to the routine that opens it. Declare it `LOCAL`, or return the rows another way.

### Dynamic SQL

`EXEC (string)`, `EXECUTE (string)` and `EXEC sp_executesql` become PL/pgSQL `EXECUTE`.

- **Where the text comes from.** It is the literal, or the string built from literal pieces. A
  variable (`EXEC (@sql)`) is traced back to the `SET @sql = …` or `DECLARE @sql … = …` that last
  gave it its value. Nothing else may assign the variable in between.
- **How it is translated.** The text is parsed and translated as T-SQL. It may hold SELECT,
  INSERT, UPDATE, DELETE, MERGE and TRUNCATE statements. The dynamic batch sees only its own
  parameters, as in SQL Server.
- **sp_executesql parameters.** `@p` becomes `$1`, `$2`, …, in the order of the parameter list.
  The caller's values go in `USING`, converted to the declared types.
  `SELECT @out = … ` into an OUTPUT parameter becomes `EXECUTE … INTO` the caller's variable.
- **Pieces that are not literals.** They are filled in with `format()`:
  - `QUOTENAME(x)` is a name (`%I`). It is mapped at run time as the converter maps names: lower
    case, and the schema map for a schema (S2P5061).
  - A piece between quotes (`'… = ''' + @v + ''''`) is a value (`%L`), which `format()` quotes. A
    value containing a quote therefore works, where in SQL Server it broke the statement.
  - Any other piece is spliced in as it is (`%s`). A number cast to text is fine. Other text is
    used as it stands (S2P5062).
- **Rows.** Rows from a dynamic SELECT are one of the procedure's result sets, returned through
  its refcursor (`OPEN … FOR EXECUTE`).

### S2P5060 DynamicSqlUntranslatable (Error)

The dynamic SQL is kept as a comment, for one of these reasons:

- Its text cannot be followed back to a literal. For example, it is a parameter, it is built
  with `+=`, or it is assigned in a loop.
- It does not parse.
- It contains statements other than queries, DML, the DDL a routine may run (S2P5071–S2P5079)
  and routine and trigger definitions: `DECLARE`, `IF`, `EXEC`, `CREATE TABLE`, `CREATE TYPE`,
  `ALTER DATABASE`.
- It creates a procedure, function or trigger from names or values put in at run time, or one
  that another statement creates with a different definition, or one whose own translation
  fails (the error is that translation's). A procedure with another definition than the
  database's own is translated from the dynamic definition (WP 4.25) when its callers see the
  same thing: the same parameters, status code, result sets and their columns, and whether it
  ends transactions (WideWorldImporters' full-text search procedures). Otherwise, and for
  functions and triggers, it stays here.
- It reads a variable it does not declare.
- It assigns something other than an OUTPUT parameter.
- A value is spliced into the middle of a string literal (`'%' + @v + '%'`).
- It names objects at run time under `NameStyle = SnakeCase`.

**What is known before it runs (WP 4.18).** A string held in a variable is followed back to the
SET or DECLARE that last gave it its value. Pieces that are constants there are part of the text,
as SQL Server puts it together: literals, variables last set to constants (cut to their declared
length), `NCHAR(13)`/`CHAR(10)`, `QUOTENAME` of a constant, `CAST` of a number to a string, and
`CASE`, `COALESCE` and `ISNULL` over constants. A variable is not a constant when anything between
that assignment and the EXEC may change it, including a later statement of a `WHILE` around the
EXEC. A comparison of constants is decided only when it comes out the same under a
case-sensitive and a case-insensitive collation.

**DDL in dynamic SQL.** With its text known, dynamic SQL may also run:

- `CREATE PROCEDURE`, `CREATE FUNCTION`, `CREATE TRIGGER` (and `CREATE OR ALTER`, `ALTER`): the
  object is translated as one of the database's own would be, and `EXECUTE` creates the
  PostgreSQL routine (and trigger). Procedures that call a procedure only dynamic SQL creates
  resolve it.
- The DDL a routine may run itself (S2P5071–S2P5079): index, constraint and column changes,
  `DROP PROCEDURE`/`FUNCTION`, `DROP TRIGGER`, security policies, `ALTER SEQUENCE … RESTART`.

Each translated statement runs as an `EXECUTE` of its own, so a trigger (a function and a
trigger) or a list of statements also works with sp_executesql's parameters. A number put in at
run time where T-SQL takes only a number (`RESTART WITH ' + CAST(@n AS nvarchar(20))`) is
`%s` in `format()`.

### S2P5061 DynamicIdentifier (Info)

A name in dynamic SQL comes from a variable through `QUOTENAME`. It is mapped at run time with
`lower()`, and, in schema position, the schema map (`dbo` → `public`). It must therefore name an
object as the converter named it.

### S2P5062 DynamicSqlSpliced (Warning)

Text from a variable is spliced into dynamic SQL as it stands (`%s`). SQL Server would have run
it as T-SQL. If it holds T-SQL syntax (a column list with `[brackets]`, `TOP`, `+` string
concatenation), PostgreSQL gets it unchanged, so check what the variable can hold.

### S2P5044 TryUndoesWrites (Warning)

A TRY changes data, outside a transaction, and has more statements after that. If a later
statement fails, SQL Server keeps the changes already made, because each was committed on its
own, and only the failing statement is undone. PostgreSQL's exception block undoes everything
the TRY did. Wrap the TRY's work in `BEGIN TRAN … COMMIT` if all-or-nothing is what the code
means. If it is not, split the TRY.

### S2P5063 DynamicSqlContext (Warning)

`EXEC ('…') AS USER = 'name'` (or `AS LOGIN`) runs the SQL as that user in SQL Server. The
converted `EXECUTE` runs it as the caller, with the caller's privileges: it may succeed where SQL
Server's would fail, or the other way round. To run it as a role, put `SET ROLE name` before it
and `RESET ROLE` after; the caller must be a member of the role.

### S2P5070 DdlInRoutine (Error)

A procedure, function or trigger runs DDL that is not translated. That covers:

- `ALTER TABLE … SET (…)` other than `SYSTEM_VERSIONING`, and `SWITCH`;
- `CREATE`/`DROP` of a table or view, `CREATE TRIGGER` written in the routine itself, and
  `DROP TRIGGER` of a trigger that is neither the database's own nor one its procedures create
  with dynamic SQL of known text;
- `ALTER INDEX … DISABLE` of an index the source model does not have;
- `NOCHECK`/`CHECK CONSTRAINT` of a constraint the routine neither added nor the model has;
- an unnamed constraint, and a column with a computed value or inline constraints;
- any other `CREATE`, `ALTER` or `DROP`.

Rewrite the statement for PostgreSQL, or move it out of the routine; it stays as a comment.

Index, constraint and column changes on real tables, and dropping procedures and functions, are
translated (S2P5071 to S2P5074). So are, since WP 4.18:

- `DROP TRIGGER`: `DROP TRIGGER … ON table` and `DROP ROUTINE` of the trigger function, for each
  event the converter made one for (`_insert`, `_update`, `_delete` when there are several). The
  table and events come from the trigger's definition: the database's own, or a `CREATE TRIGGER`
  that a procedure runs as dynamic SQL (S2P5074, Info).
- `ALTER SEQUENCE … RESTART [WITH n]`, which is the same in PostgreSQL.
- `CREATE`/`DROP SECURITY POLICY` (S2P5076).
- `CREATE ROLE`, `ALTER ROLE … ADD MEMBER` / `DROP MEMBER` / `WITH NAME =`, `DROP ROLE` (S2P5077,
  since WP 4.19).

Temp tables are not affected: their DDL is translated. In an ad-hoc script, DDL is S2P0205.

### S2P5071 IndexDdlInRoutine (Info)

Index DDL in a routine was translated:

- `CREATE INDEX` names the index, table and columns as the schema converter does. `CLUSTERED`,
  the filegroup or partition scheme, and `WITH` options are dropped. `DROP_EXISTING = ON`
  becomes a `DROP INDEX IF EXISTS` first.
- `DROP INDEX ix ON t` and `DROP INDEX t.ix` become `DROP INDEX schema.ix`, since PostgreSQL index
  names are per schema.
- `ALTER INDEX … REBUILD` creates the index from its definition in the source model when the index
  is missing (`DISABLE` dropped it), and is `REINDEX INDEX` otherwise.
- `ALTER INDEX … REORGANIZE` is `REINDEX INDEX`, which rebuilds the whole index (PostgreSQL has no
  lighter form). `ALTER INDEX ALL … REBUILD|REORGANIZE` is `REINDEX TABLE`.
- DDL on an index PostgreSQL does not have (a columnstore or xml index, S2P2003) is dropped. A
  full-text index is a GIN index: `CREATE` and `DROP FULLTEXT INDEX` create and drop it (S2P3042).

### S2P5072 IndexDisabled (Warning)

`ALTER INDEX … DISABLE` drops the index: PostgreSQL cannot disable one. A later
`ALTER INDEX … REBUILD`, in the same routine or another, creates it again from its definition. If
the code disables an index to stop it being used rather than to speed up a load, the index is
gone until then.

### S2P5073 ConstraintDisabled (Warning)

PostgreSQL cannot switch a constraint off, so:

- `ALTER TABLE t NOCHECK CONSTRAINT c` (or `ALL`: the table's foreign keys and checks) becomes
  `ALTER TABLE t DROP CONSTRAINT IF EXISTS c`.
- `CHECK CONSTRAINT c` adds the constraint back `NOT VALID` when it is missing. Like SQL Server,
  this leaves the rows loaded in between unchecked (`is_not_trusted`). Under `WITH CHECK CHECK
  CONSTRAINT`, `VALIDATE CONSTRAINT` then checks them.

The definition comes from the source model, or from an `ADD CONSTRAINT` earlier in the routine.
Both statements work whichever routine runs the other. While the constraint is off, PostgreSQL
has no constraint at all; SQL Server keeps a disabled one.

### S2P5074 SchemaChangeInRoutine (Warning)

The routine changes the schema at run time:

- `ALTER TABLE … ADD` of columns (type, NOT NULL, default, identity) and of named primary key,
  unique, foreign key, check and default constraints (`WITH NOCHECK` → `NOT VALID`);
- `DROP COLUMN` and `DROP CONSTRAINT` (a default constraint becomes `ALTER COLUMN … DROP
  DEFAULT`);
- `ALTER COLUMN` (`TYPE … USING`, then `SET`/`DROP NOT NULL`: SQL Server makes the column nullable
  unless NOT NULL is given);
- `DROP PROCEDURE` and `DROP FUNCTION`, which become `DROP ROUTINE`, since a procedure may have
  become a function.

The converted schema, and the code converted against it, do not see these changes until the
routine runs. Statements in other routines that use an added column may need a second look.

### S2P5075 SystemVersioningInRoutine (Info)

A routine switches a temporal table's parts off or on, as load procedures do around a load.
Each becomes `ALTER TABLE … DISABLE`/`ENABLE TRIGGER` on the triggers of S2P2020:

- `ALTER TABLE t SET (SYSTEM_VERSIONING = OFF | ON (HISTORY_TABLE = h))` switches the history
  trigger. The `DATA_CONSISTENCY_CHECK` is not run.
- `ALTER TABLE t DROP | ADD PERIOD FOR SYSTEM_TIME` switches the period trigger. With it off,
  code may write the period columns, as SQL Server allows once the period is dropped.

Switching on versioning into a history table other than the source's, or on a table without a
period in the source, stays S2P5070.

### S2P5076 SecurityPolicy (Info or Error)

A routine (or its dynamic SQL) creates or drops a security policy. It becomes PostgreSQL
row-level security:

- **CREATE SECURITY POLICY p** gives each table it names
  `ALTER TABLE … ENABLE ROW LEVEL SECURITY` and `FORCE ROW LEVEL SECURITY` (SQL Server applies
  the policy to the table's owner too), and one permissive policy per command, `p_select`,
  `p_insert`, `p_update` and `p_delete`. There is one per command because PostgreSQL ORs the
  permissive policies of a command, while SQL Server applies every predicate:

  | Predicate | Becomes |
  |---|---|
  | `FILTER` | `USING` of the SELECT, UPDATE and DELETE policies |
  | `BLOCK … AFTER INSERT` | `WITH CHECK` of the INSERT policy |
  | `BLOCK … AFTER UPDATE` | `WITH CHECK` of the UPDATE policy |
  | `BLOCK … BEFORE UPDATE` | `USING` of the UPDATE policy |
  | `BLOCK … BEFORE DELETE` | `USING` of the DELETE policy |
  | `BLOCK` (no operation) | all four |

  A predicate is its inline function over the table's columns,
  `EXISTS (SELECT 1 FROM fn(col))`, and the predicates of one policy are AND-ed. A command
  with none gets `true`. With `STATE = OFF` the policies are created and row-level security is
  not switched on.
- **DROP SECURITY POLICY p** drops those policies from each table of p and switches row-level
  security off there (`NO FORCE`, `DISABLE`). The tables come from the `CREATE SECURITY POLICY`
  that a procedure of the database runs as dynamic SQL. A policy no procedure creates is an
  Error, as is `ALTER` or `DROP` of a predicate inside `CREATE SECURITY POLICY`.

A superuser, or a role with `BYPASSRLS`, still sees every row: connect the application as an
ordinary role for the policy to apply. Security policies in the source catalog
(`sys.security_policies`) are not read; only those that procedures create are converted.

### S2P5077 RoleDdl (Info)

A routine (or its dynamic SQL) creates, changes or drops a database role. It becomes a
PostgreSQL role:

| T-SQL | PostgreSQL |
|---|---|
| `CREATE ROLE r [AUTHORIZATION o]` | `CREATE ROLE r` (a role that cannot log in; a PostgreSQL role has no owner) |
| `ALTER ROLE r ADD MEMBER m` | `GRANT r TO m` |
| `ALTER ROLE r DROP MEMBER m` | `REVOKE r FROM m` |
| `ALTER ROLE r WITH NAME = n` | `ALTER ROLE r RENAME TO n` |
| `DROP ROLE [IF EXISTS] r` | `DROP ROLE [IF EXISTS] r` |

- **Names are kept as written**, case and spaces included (`"Sales Team"`): roles are not
  schema objects, so the name style does not apply, and a name dynamic SQL puts in with
  `QUOTENAME(@role)` is used as it is (`format('CREATE ROLE %I', role)`). SQL Server compares
  role names without regard to case; PostgreSQL does not.
- **Roles belong to the server**, not to one database: every database on the PostgreSQL server
  sees a role a procedure creates, and two converted databases that create the same role
  share it.
- **Privileges.** Creating, renaming and dropping roles needs `CREATEROLE`; adding a member needs
  `ADMIN` on the role (PostgreSQL 16 gives the creator that), so the procedure must run as such a
  role. A role with members, or that owns objects, cannot be dropped in either engine.
- Users (`CREATE USER`) and the fixed database roles (`db_datareader`, …) are not translated
  (S2P5070); `sp_addrolemember` and `sp_droprolemember` are system procedures (S2P5023).

### S2P5078 AuditDdl (Info)

A routine (or its dynamic SQL) creates, changes or drops a SQL Server Audit: `CREATE` / `ALTER` /
`DROP SERVER AUDIT`, `SERVER AUDIT SPECIFICATION` or `DATABASE AUDIT SPECIFICATION`. It needs the
`pgaudit` extension (without it the statement is S2P3009, as the audit views were S2P3043), loaded
with `shared_preload_libraries` before the schema is applied (`CREATE EXTENSION pgaudit` fails
otherwise).

| T-SQL | PostgreSQL |
|---|---|
| `CREATE SERVER AUDIT a …` | a row of `mssql_compat.server_audits`, disabled unless `STATE = ON` |
| `ALTER SERVER AUDIT a WITH (STATE = ON)` / `MODIFY NAME` | an `UPDATE` of that row (an error when there is none) |
| `CREATE SERVER` / `DATABASE AUDIT SPECIFICATION s FOR SERVER AUDIT a ADD (…)` | a row of `audit_specifications` and a row of `audit_actions` per group or action |
| `ALTER … SPECIFICATION s ADD (…)`, `DROP (…)`, `WITH (STATE = …)` | rows added to or deleted from `audit_actions`, an `UPDATE` of the state |
| `DROP SERVER AUDIT a`, `DROP … SPECIFICATION s` | the `DELETE` (an error when there is none; a specification still naming an audit stops its `DROP`) |

`sys.server_audits`, `sys.server_audit_specifications` and `sys.database_audit_specifications`
list them (id, name, `is_state_enabled`). A trigger on the three tables runs
`mssql_compat.apply_audit()`, which sets, for the database, with `ALTER DATABASE … SET`:

- `pgaudit.log` to the classes of the action groups (and `DATABASE::` actions) of every enabled
  specification of an enabled audit. As in SQL Server an audit and its specifications are created
  disabled, so they log nothing until `STATE = ON`.
- `pgaudit.role` to `mssql_compat_audit`, a role the function creates and grants SELECT, INSERT,
  UPDATE or DELETE on the tables the enabled object actions name. pgaudit's object auditing logs
  what that role could do.

| Action group | pgaudit |
|---|---|
| `DATABASE_CHANGE_GROUP`, `DATABASE_OBJECT_CHANGE_GROUP`, `SCHEMA_OBJECT_CHANGE_GROUP`, the `*_OWNERSHIP_CHANGE_GROUP`s, `SERVER_OBJECT_CHANGE_GROUP` | `ddl` (all DDL, wider than the group) |
| `DATABASE_PRINCIPAL_CHANGE_GROUP`, `SERVER_PRINCIPAL_CHANGE_GROUP`, the role member, password and permission change groups | `role` |
| `SCHEMA_OBJECT_ACCESS_GROUP`, `DATABASE_OBJECT_ACCESS_GROUP` | `read` and `write` |
| `SELECT` / `INSERT` / `UPDATE` / `DELETE` ON `OBJECT::t` | object auditing of that table |
| … ON `SCHEMA::s` | object auditing of the tables the schema has when the specification is applied |
| … ON `DATABASE::d` | `read` (SELECT) and `write` (the others); `EXECUTE` is `function` |

- **The role needs privileges**: `CREATE ROLE`, `ALTER DATABASE` on the database and the right to
  set `pgaudit.log` (a superuser, or `GRANT SET ON PARAMETER`). A new session picks the settings up.
- The converter owns `pgaudit.log` and `pgaudit.role` of the database once a specification
  changes: a value set by hand is replaced the next time `apply_audit()` finds it different from
  what is enabled (nothing is touched when they agree).
- The target of an audit (a file, the Application or Security log) is the PostgreSQL server log,
  where pgaudit writes. Its other options are not kept.
- The database specification branch of WideWorldImporters' `Configuration_ApplyAuditing` runs only
  when `SERVERPROPERTY('IsXTPSupported')` is not 0, which is 0 here (S2P3046): the procedure
  creates the server audit and server specification, as it does on an edition without In-Memory
  OLTP.

### S2P5079 AuditActionUnmapped (Warning)

Part of an audit pgaudit has no counterpart for. The row is kept (so `DROP` of it works) and
audits nothing, or more than SQL Server would:

- an action group with no pgaudit class: logins and logouts and failed logins (PostgreSQL's
  `log_connections` and `log_disconnections` log those, and a failed login always), `AUDIT_CHANGE_GROUP`,
  `TRACE_CHANGE_GROUP`, backup and restore, `DBCC` and the rest;
- an action other than SELECT, INSERT, UPDATE and DELETE on a table (`EXECUTE`, `RECEIVE`,
  `REFERENCES`), or on a type of object other than a table, schema or the database;
- `BY` a principal other than `public` (pgaudit logs every role), a column list (the whole table is
  audited), an audit `WHERE` predicate (everything the settings cover is logged), an `ON_FAILURE`
  other than `CONTINUE`, and a target other than the Application or Security log;
- `ON SCHEMA::s`, which audits the tables the schema has when the specification is applied: a table
  created later is not audited until the next change to the specification.

## S2P6xxx — triggers

DML triggers are converted; each event (INSERT, UPDATE, DELETE) becomes a trigger function and
a `CREATE TRIGGER` of its own. A trigger with one event keeps its name; one with several gets
`_insert`, `_update` and `_delete`. This is because PostgreSQL allows transition tables only on
single-event triggers.

- **AFTER (and FOR) triggers** are `AFTER … FOR EACH STATEMENT` with
  `REFERENCING NEW TABLE AS inserted OLD TABLE AS deleted`.
  - Set-based T-SQL over `inserted` and `deleted` runs as it is, once per statement, as in SQL
    Server.
  - The pseudo-table an event does not have (`deleted` on INSERT, `inserted` on DELETE) is an
    empty query of the table (`SELECT * FROM t WHERE false`).
  - `@@ROWCOUNT` at the start is the number of rows the statement affected. As in SQL Server,
    `SET NOCOUNT ON` resets it, so test it first.
- **INSTEAD OF triggers on views** are `INSTEAD OF … FOR EACH ROW`. `inserted` is the one row
  (`SELECT NEW.*`), and so is `deleted` (`SELECT OLD.*`).
- **The function returns** NULL, or the row for an INSTEAD OF trigger, so that PostgreSQL counts
  it as done.
- **ROLLBACK** in a trigger raises an error ("transaction rolled back by trigger …"). That ends
  the statement and its transaction, as SQL Server ends the batch. `BEGIN TRAN` in a trigger is
  dropped.
- **Applied last.** Triggers are applied in the Triggers phase, after the data is copied, so the
  copy does not fire them.
- **Dropped options.** Trigger options (`EXECUTE AS`, `WITH ENCRYPTION`) and
  `NOT FOR REPLICATION` are dropped (Info, S2P0204).

### S2P6001 UpdateColumnAssumed (Warning)

`UPDATE(column)` in an UPDATE trigger. SQL Server answers whether the statement's SET list names
the column. PostgreSQL does not tell a trigger which columns were set, so the translation tests
whether the value changed in some row:

- AFTER trigger: `inserted` and `deleted` are joined on the primary key, so a row whose key
  changed counts as changed. A table without a primary key gives true.
- INSTEAD OF trigger: `NEW.c IS DISTINCT FROM OLD.c`.

An xml or json column has no equality operator in PostgreSQL, so its text is compared
(`c::text`); a document written differently but equal counts as changed, as it would in SQL
Server, where any SET of the column counts.

The answers differ only for `SET c = c`, where the value does not change. `UPDATE(column)` is
true in an INSERT trigger and false in a DELETE trigger, as in SQL Server.

### S2P6002 ColumnsUpdated (Error)

`COLUMNS_UPDATED()` returns a bitmap of the columns the statement set. PostgreSQL has no
equivalent. Compare `inserted` with `deleted` column by column instead.

### S2P6003 InsteadOfPerRow (Warning)

An INSTEAD OF trigger (on a view, or on a table: S2P6004) runs once per row in PostgreSQL, and
once per statement in SQL Server. This is reported when its body is more than one statement. The body sees one row in
`inserted`/`deleted` each time, so code that counts or aggregates them, or that should run once,
needs a look.

### S2P6004 InsteadOfTable (Warning)

An INSTEAD OF trigger on a table, which PostgreSQL allows on views only. It becomes a `BEFORE …
FOR EACH ROW` trigger that runs the body, with `inserted` / `deleted` as the row, and returns
NULL, so the row is changed only by what the body does:

```sql
CREATE TRIGGER dvendor BEFORE DELETE ON purchasing.vendor FOR EACH ROW EXECUTE FUNCTION purchasing.dvendor();
```

While the body runs, a transaction-local setting (`sql2pg.instead_of_<trigger>`) is on, and the
trigger lets a row through when it is: a statement the body runs on the table itself (the
`UPDATE` that marks a row deleted, the `INSERT` of rewritten rows) is not intercepted again, as
SQL Server does not fire the trigger again for it.

Differences, established on SQL Server 2022:

- SQL Server fires the trigger once per statement, also for a statement that matches no rows;
  PostgreSQL once per row, and not for no rows (S2P6003 for a body of more than one statement).
- The statement reports 0 rows changed in PostgreSQL (each row's trigger returned NULL), and
  `@@ROWCOUNT` after it is 0; SQL Server reports rows (2 for a statement that matched two rows
  whose trigger updated both).

### S2P6005 DdlTrigger (Error)

A DDL trigger (`ON DATABASE`, `ON ALL SERVER`) or a logon trigger. PostgreSQL's event triggers
fire on DDL commands with a different model (and need superuser). Rewrite it as one if it is
still needed.

### S2P6006 TriggerOrder (Info)

A table has several triggers for one event. PostgreSQL fires them in name order. SQL Server fires
them in its own order, which `sp_settriggerorder` sets. Rename them if the order matters.

## S2P7xxx — data copy and verification

### S2P7001 NulCharacterRemoved (Warning)

SQL Server strings may contain the NUL character (`CHAR(0)`); PostgreSQL text cannot. Each NUL
is removed during the copy, and the message says how many in which column. Values that differed
only by NULs are now equal, which can break a unique index.

### S2P7002 SpatialZmDropped (Warning)

Some spatial values had Z (elevation) or M (measure) coordinates. The copy reads them as
well-known binary, which carries X and Y only, so Z and M are lost.

### S2P7003 TableCopyFailed (Error)

Copying a table, or setting a sequence's position, failed; the message has the error. Other
tables are still copied. Fix the cause and run the copy again: tables already finished (with
`--state`) are skipped, and this one is cleared and copied afresh.

### S2P7101 RowCountMismatch (Error)

The table has a different number of rows in PostgreSQL than in SQL Server. Usually the copy
failed part-way (see `S2P7003`) or rows changed in SQL Server after the copy; copy the table
again.

### S2P7102 ChecksumMismatch (Error)

The table has the same number of rows on both sides, but some values differ after allowing for
the documented transforms (rounding, UTC, NUL removal…). Compare the table's rows to find which;
rows changed in SQL Server after the copy are the usual cause.

### S2P7010 IncrementalSync (Info)

How `sql2pg data --since state.json` brought a table up to date. The state file records each
table's mode and high-water mark; the first run copies every table whole. Later runs use:

- **rowversion** (a rowversion column and a primary key): the rows whose rowversion is above the
  database's last rowversion (`@@DBTS`) at the previous run. Deleted rows are not seen; they stay
  in PostgreSQL.
- **changetracking** (change tracking on the table, and a primary key): `CHANGETABLE(CHANGES …)`
  since the previous run's version, deletes included. When the retention period has passed since
  then, the table is copied whole again.
- **full** (neither): the whole table again.

Changed rows are upserted from a staging table (`INSERT … ON CONFLICT (pk) DO UPDATE`) and
tracked deletes applied, in one transaction per table. Identities and sequences then move past
the new values. Run with `--verify checksum` after the last pass, with writes to SQL Server
stopped.

## S2P8xxx — application code (`sql2pg code`)

See [code-conversion.md](code-conversion.md) for what `sql2pg code` changes. These codes point
at a line and column in a C# or VB.NET file.

### S2P8001 SqlExceptionToNpgsql (Warning)

`SqlException` becomes `NpgsqlException`. That is the base of `PostgresException`, so it also
catches network and timeout errors, as `SqlException` did. Errors are identified by `SqlState`, a
five-character SQLSTATE such as `23505`, not by `Number`. Comparisons with known numbers are
rewritten (2627 and 2601 → 23505, 547 → 23503 or 23514, 515 → 23502, 1205 → 40P01, 8152 →
22001, 8134 → 22012, 245 → 22P02, 50000 → P0001). Messages are PostgreSQL's, so code that parses
or shows them may need a look.

### S2P8002 SqlExceptionMember (Error)

A `SqlException` member with no counterpart (`Errors`, `Class`, `LineNumber`, `Procedure`,
`State`, `Server`), or an error number the converter cannot map. For example, -2 is a SqlClient
timeout, which surfaces in Npgsql as an `NpgsqlException` with a `TimeoutException` inside.
Test the SQLSTATE of the same PostgreSQL error (PostgreSQL manual, appendix A) or the exception
type.

### S2P8003 TableValuedParameter (Warning or Error)

`SqlDbType.Structured`, a table-valued parameter. The converted routine takes an array of the
table type's composite type (S2P2005). The converter adds `PostgresTableValue` to the project
(`PostgresTableValue.cs` or `.vb`, in the folder of the `.csproj`/`.vbproj`, once) and, for each
such parameter:

- `SqlDbType.Structured` becomes `NpgsqlDbType.Unknown`: Npgsql sends the value as text of no
  type, and PostgreSQL reads it as the routine's parameter type.
- The value becomes `PostgresTableValue.From(value)`, where it is set: `Value = x` in an
  initializer, `p.Value = x`, `Parameters.Add(…, SqlDbType.Structured).Value = x`,
  `AddWithValue(name, x)` with the type set after, or `new SqlParameter(name, x)`. `From` writes
  the rows of a `DataTable`, a data reader or `IDataRecord`s as the text of the composite array,
  columns by position as SqlClient sends them.
- `TypeName` is removed: `NpgsqlParameter` has none, and the routine's parameter gives the type.

`SqlDataRecord` and `SqlMetaData` (the rows of an `IEnumerable<SqlDataRecord>`) become
`PostgresDataRecord` and `PostgresMetaData`, classes the converter adds to the project
(`PostgresDataRecord.cs` or `.vb`), with the same constructors and `Set…` methods (`SetInt32`,
`SetString`, `SetDBNull`, `SetValues`, the `SetSql…` setters, …); the
`Microsoft.Data.SqlClient.Server` and `Microsoft.SqlServer.Server` imports are removed. The rows go
to the routine as above (`Value = records` is wrapped in `PostgresTableValue.From`). A Warning:
an empty sequence is an empty table, where SqlClient throws an `ArgumentException`; values are not
checked against their column's type; and `SqlMetaData`'s other members (`InferFromValue`, `Adjust`,
collation options) do not exist.

With Dapper (in a file that imports it), `rows.AsTableValuedParameter(…)` becomes
`PostgresDapperTableValue.From(rows)`, from a second class the converter adds
(`PostgresDapperTableValue.cs` or `.vb`): a Dapper parameter that adds itself to the command as an
`NpgsqlParameter` of `NpgsqlDbType.Unknown` holding `PostgresTableValue.From(rows)`. A `DataTable`
passed as a value, which Dapper sends as a table-valued parameter, is wrapped the same way where
the syntax shows it is one: a member of the anonymous object given to a `Query…` or `Execute…`
call or to `new DynamicParameters(…)`, holding a variable declared as `DataTable` or made with
`new DataTable(…)`.

Warning: what differs from SqlClient. The table type's defaults, identity and keys are not applied
(the composite type has none), so give every column a value; and a value is read by its column
type's input function, from the text `From` writes.

Error, where the code must change:

- the converter cannot see where the value is set (the parameter comes from elsewhere): pass
  `PostgresTableValue.From(rows)` as the value;
- Dapper's `AsTableValuedParameter` without its receiver (`using static Dapper.SqlMapper`): write
  `rows.AsTableValuedParameter()`, which converts. The static form with a receiver,
  `SqlMapper.AsTableValuedParameter(rows[, typeName])`, converts too;
- a `DataTable` passed to Dapper under an implicit member name (`new { table }`): name the member
  (`new { table = table }`), which converts.

From SQL, pass `ARRAY[ROW(…)::public.orderlist, …]`. A table-valued parameter in a text command
must name a routine that takes it (`SELECT … FROM public.f(@ids)`): text of no type read as a
table (`FROM @ids`) has no type to be read as.

### S2P8004 SqlBulkCopy (Warning)

`SqlBulkCopy` has no Npgsql class of the same shape, so the converter adds one to the project:
`PostgresBulkCopy` (`PostgresBulkCopy.cs` or `.vb`, in the folder of the `.csproj`/`.vbproj`, once),
over Npgsql's binary COPY (`BeginBinaryImport`). `SqlBulkCopy`, `SqlBulkCopyOptions`,
`SqlBulkCopyColumnMapping`, `SqlRowsCopiedEventArgs` and `SqlRowsCopiedEventHandler` are renamed to
its types, which keep the members applications use: the constructors (connection, options and
transaction; or a connection string), `DestinationTableName`, `ColumnMappings` (by name or ordinal,
all one way on each side, as SqlBulkCopy requires), `BatchSize` (one COPY per batch),
`BulkCopyTimeout`, `NotifyAfter` with `SqlRowsCopied` (and `Abort`), and `WriteToServer` /
`WriteToServerAsync` of a `DataTable` (with a row state), `DataRow[]` or data reader.

As SqlBulkCopy: without mappings, columns go by position; an identity column gets the value
PostgreSQL gives it unless `KeepIdentity`, and with `KeepIdentity` the identity continues after
the values written. Names are matched to the converted table: the destination as given, else
without brackets, in lower case, and `dbo` as `public`; a column ignoring case and underscores.

Differences:

- COPY checks constraints and fires triggers whatever the options say; SqlBulkCopy does neither
  unless `CheckConstraints` or `FireTriggers` is given.
- A NULL is written as NULL; SqlBulkCopy without `KeepNulls` writes the column's default.
- `TableLock`, `UseInternalTransaction`, `EnableStreaming` and the encryption option change
  nothing.
- `Abort` throws `OperationCanceledException`; SqlClient throws `OperationAbortedException`, which
  only SqlClient can create.

### S2P8005 IntegratedSecurity (Warning)

A connection string asks for Windows authentication (`Integrated Security`,
`Trusted_Connection`). It is dropped. PostgreSQL signs in with a user name and password, or with
Kerberos (GSSAPI) configured on the server. Add `Username` and `Password`, or set up GSSAPI.

### S2P8006 ConnectionStringKeyDropped (Info)

Connection string keys with no Npgsql counterpart are dropped: `MultipleActiveResultSets`,
`TrustServerCertificate`, `MultiSubnetFailover`, `Packet Size`, `Workstation ID`, and the like.
It is a Warning for a named instance (`server\instance`) or LocalDB, which PostgreSQL does not
have: give the PostgreSQL server's port instead.

### S2P8007 SqlTypes (Warning, Info or Error)

`System.Data.SqlTypes` (`SqlString`, `SqlInt32`, …) is .NET's own and keeps working with Npgsql.
Two things were SqlClient's, and `sql2pg code` handles both with `PostgresSqlTypes`, a class it adds
to the project (C# or VB):

- **Warning:** SqlDataReader's getters (`GetSqlString`, `GetSqlInt32`, … `GetSqlValue`,
  `GetSqlValues`). The class gives any data reader the same getters as extension methods, so the
  calls stay as they are. What differs:
  - a `SqlString` has the default culture and compare options, not the column's collation;
  - a `SqlDecimal` has the value's precision and scale, not the column's;
  - `GetSqlValue` takes the type from the PostgreSQL column: a converted `tinyint` gives
    `SqlInt16` (not `SqlByte`) and a converted `money` gives `SqlDecimal` (not `SqlMoney`).
    `timestamp(3)` and `timestamp(0)` columns give `SqlDateTime`, so a `datetime2(3)` or
    `datetime2(0)` column does too, where SqlClient gives `DateTime`.
- **Info:** SqlTypes values as parameters. Npgsql writes none, so in a file that uses SqlTypes each
  parameter value (other than a literal or `DBNull.Value`) is wrapped in
  `PostgresSqlTypes.Value(…)`, which gives the plain value SqlClient sends (`Null` →
  `DBNull.Value`). `SqlValue = x` becomes `Value = …` the same way. A value set where the
  converter cannot see it is a parameter (a parameter reached through a method call, say) is not
  wrapped: wrap it yourself.
- **Warning:** reading `parameter.SqlValue` (an output parameter after the call, say) becomes
  `PostgresSqlTypes.SqlValue(parameter)`: the SqlTypes value for the parameter's value (`int` →
  `SqlInt32`, `string` → `SqlString`, `DateTime` → `SqlDateTime` where it fits), a NULL typed from the
  parameter's `DbType`. A converted `money` gives `SqlDecimal` (SqlClient: `SqlMoney`), a `tinyint`
  `SqlInt16`.
- **Warning:** SqlClient's own SqlTypes, `SqlJson` and `SqlVector<T>` (`Microsoft.Data.SqlTypes`),
  become `PostgresSqlJson` and `PostgresSqlVector<T>`, classes of the same shape (their
  constructors, `Null`, `IsNull`, `Value`, `CreateNull`, `Length`, `Memory`), and `GetSqlJson` is
  served like the other getters (`GetSqlValue` gives a `PostgresSqlJson` for a `jsonb` column). A
  json column is `jsonb` (S2P1109), so `Value` has PostgreSQL's spacing and key order.
- **Warning:** vectors (`SqlVector<T>`, `GetSqlVector`, `SqlDbType.Vector` or
  `SqlDbTypeExtensions.Vector`), WP A.18. Npgsql reads and writes pgvector's `vector` only through a
  type plugin, the `Pgvector` package (pgvector-dotnet, MIT, approved 2026-12-11). The file gets
  the part of `PostgresSqlTypes` that uses it (`PostgresSqlVector.cs` / `.vb`), and `sql2pg code`
  adds `Pgvector` 0.3.2 to the project file (S2P8044); add it by hand where the project file is not
  converted. `GetFieldValue<SqlVector<float>>(i)` becomes `GetSqlVector<float>(i)` and
  `GetFieldValue<SqlJson>(i)` `GetSqlJson(i)` (WP A.19); `GetFieldValueAsync` of either is an
  Error. In a project that uses Dapper, `PostgresDapperVector.cs` / `.vb` gives it a type handler
  for `PostgresSqlVector<float>`. Then:
  - `GetSqlVector<T>` gives a `PostgresSqlVector<T>` (float elements), and `GetSqlValue` a
    `PostgresSqlVector<float>` for a vector column. A NULL vector has `Length` 0, where SqlClient
    gives the column's dimension: PostgreSQL does not send it. `GetValue` gives pgvector's
    `Vector`, where SqlClient gives a `SqlVector<float>`.
  - A vector value is sent as pgvector's `Vector`, which compares with a vector column without a
    cast. `SqlDbType.Vector` becomes `DbType.Object`, so Npgsql takes the type from the value (no
    `NpgsqlDbType` writes a `Vector`): `Parameters.Add(name, SqlDbType.Vector)` becomes
    `Parameters.Add(new NpgsqlParameter(name, DbType.Object))`, and `p.SqlDbType =
    SqlDbType.Vector` becomes `p.DbType = DbType.Object`.
  - The plugin is registered on Npgsql's global type mapper by `PostgresSqlTypes.UseVector()`,
    since a connection made from a connection string has no data source builder. Npgsql 10 marks
    the global mapper obsolete; the helper suppresses that warning. Npgsql makes one data source
    per connection string when the first connection gets the string (its constructor, not
    `Open`), and one made before the registration never reads vectors, so the call must come
    first. In C# a module initializer makes it when the assembly loads. VB has no module
    initializers: the converter calls `PostgresSqlTypes.UseVector()` before each statement in the
    file that makes a connection (`New SqlConnection(…)`), and if a connection is made elsewhere
    first, call it once at startup (`Sub Main`). Code that builds its own `NpgsqlDataSourceBuilder` can call
    `builder.UseVector()`.
- **Error:** vectors when the database is converted without the `vector` extension: its vector
  columns are `real[]`, which the plugin does not read or write (use `GetFieldValue<float[]>` and
  send a `float[]`, or convert with the extension). Also getters of newer SqlClient types with no
  counterpart, and `SqlValue` read through `?.` or in a `With` block.

### S2P8008 SqlClientOnly (Error)

A SqlClient feature with no Npgsql counterpart:

- `SqlDependency`: use LISTEN/NOTIFY with a trigger that calls `pg_notify`.
- `InfoMessage`: PRINT/RAISERROR messages arrive through `NpgsqlConnection.Notice`.
- `ExecuteXmlReader`: select the xml and read it as a string.
- `SqlCredential` and access tokens: use a password provider.
- `SqlDbType.Udt`.
- Connection statistics.

### S2P8010 SqlBuiltAtRunTime (Error)

SQL passed to a command, Dapper or EF Core is built at run time: concatenated with a variable,
`string.Format`, an interpolated string outside EF Core's `FromSql`, or a variable assigned more
than once. Translation needs the text where it is written. Translate the pieces by hand, or build
the SQL from constants and pass values as parameters. Names that must vary (a sort column) need a
fixed list of allowed names in the code.

### S2P8011 IdentityFromLastval (Warning)

`INSERT …; SELECT SCOPE_IDENTITY()` is translated without the schema, so the identity column is
not known. The value comes from `lastval()`, the last value any sequence gave in the session,
which is SQL Server's `@@IDENTITY` rather than `SCOPE_IDENTITY()`: a trigger that inserts
elsewhere changes it. Run `sql2pg code` with `--source`, and the INSERT returns its identity
column (`INSERT … RETURNING`).

### S2P8012 ProceduralSqlInCommand (Error)

A command's SQL declares variables or uses control flow (`DECLARE`, `IF`, `WHILE`, `BEGIN … END`).
A PostgreSQL command is one or more plain statements. Move the logic into a function or
procedure and call it, or into the application code.

### S2P8013 CompatHelperInCode (Warning)

The translated SQL calls `mssql_compat` helpers (for example `charindex`, `datediff`). `sql2pg
schema` creates only the helpers the schema needs, so `sql2pg code` writes the ones the converted
code calls (SQL in code, and EF functions, S2P8042) to `sql2pg-compat.sql` at the output's root:
`CREATE SCHEMA IF NOT EXISTS` and a `CREATE OR REPLACE FUNCTION` for each, in the compat schema
the options name. Run it once against the converted database.

### S2P8020 ProcedureCursors (Error)

The code calls, as a stored procedure, a procedure converted with refcursor result sets
(S2P5021). Its rows do not come back as a reader. Call it inside a transaction, then run
`FETCH ALL FROM <cursor>` for each cursor parameter and read each with its own data reader.
Pass the cursor names (`result_set_1 => 'c1'`) to make that easier.

### S2P8021 ProcedureShapeUnknown (Warning)

The converter cannot tell how this stored procedure call should look after conversion:

- without `--source`, or for a procedure not in the source database, it does not know whether
  the procedure became a function (read with `SELECT * FROM f(…)`) or a procedure (CALL); only
  its name is converted;
- the parameters are not passed where the converter can see them (built in a loop, or in another
  method).

Npgsql names a CALL's arguments after the parameters exactly, so they must be named as the
converted procedure's are.

### S2P8030 DapperContribColumns (Warning)

A Dapper.Contrib entity has property names that differ from the converted column names (with
`NameStyle` Lower, any property with capitals). Contrib's PostgreSQL adapter quotes property
names in `Insert`, `Update` and `Delete` (`"Name"`), so they must equal the column names exactly;
`Get` and `GetAll` do not quote them, and keep working. Contrib has no column mapping, so the
converter cannot fix this by itself. Rename the properties, or write those statements with
Dapper's `Execute` and plain SQL.

### S2P8031 DapperContribAdapter (Info)

The code sets `SqlMapperExtensions.GetDatabaseType` or implements `ISqlAdapter`. With Npgsql,
Contrib picks its PostgreSQL adapter from the connection's type name (`npgsqlconnection`), so an
override that picks SQL Server's dialect must go.

### S2P8040 EfSqlServerOnly (Info)

An EF Core option or fluent call that is SQL Server's was removed or changed:

- removed: `IsClustered`, `IsMemoryOptimized`, `HasFillFactor`, `IsSparse`, `UseCompatibilityLevel`,
  `UseCollation`, the Azure service tier calls, and the like;
- `UseAzureSql` becomes `UseNpgsql`;
- `UseIdentityColumn(seed, increment)` becomes `UseIdentityByDefaultColumn()`. Add
  `HasIdentityOptions` if the seed matters; the converted schema keeps it.

It is a Warning when `HasDefaultValueSql` or `HasComputedColumnSql` could not be translated.

### S2P8041 EfNaming (Info)

EF Core quotes table and column names exactly as its model has them (`"Customers"."Name"`), and
the converted schema's names are lower case (`NameStyle = Lower`). So the converter adds a loop
at the end of `OnModelCreating` (or adds the method):

- every table, column, key, index and foreign key is named in lower case;
- schemas go through the schema map (`dbo` → `public`);
- `DateTime` properties without a column type get `timestamp without time zone`, the type
  datetime and datetime2 are converted to. Npgsql's default for `DateTime` is
  `timestamp with time zone`.

An expression-bodied `OnModelCreating` is given a block body to hold it. It is a Warning under
`NameStyle = SnakeCase`, where the model needs a snake_case convention.

### S2P8042 EfSqlServerFunction (Warning or Error)

An `EF.Functions` method that only SQL Server translates.

**Warning:** `DateDiffYear` … `DateDiffNanosecond`, `IsDate`, `IsNumeric`, `DateFromParts`,
`DateTimeFromParts`, `DateTime2FromParts`, `SmallDateTimeFromParts`, `TimeFromParts`,
`DateTimeOffsetFromParts`, `AtTimeZone` and `DataLength` become methods of `PostgresEfFunctions`, a class the converter adds to the project
(C# or VB), which EF maps to SQL functions:

- `DateDiff("day", a, b)` → `mssql_compat.datediff('day', a, b)`, which counts boundaries crossed
  as SQL Server does (`DATEDIFF(year, '2024-12-31', '2025-01-01')` is 1; weeks start on Sunday);
- `IsDate(s)`, `IsNumeric(s)` → `mssql_compat.isdate`, `mssql_compat.isnumeric`; the converter
  compares them with 1 (`(PostgresEfFunctions.IsDate(s) == 1)`), since they return 1 or 0;
- `DateFromParts(y, m, d)` → PostgreSQL's `make_date`;
- `DateTimeFromParts`, `DateTime2FromParts`, `SmallDateTimeFromParts`, `TimeFromParts` →
  `mssql_compat` helpers over `make_timestamp` and `make_time` (`fractions` counts units of
  10^-`precision` seconds);
- `AtTimeZone(x, zone)` → `mssql_compat.at_time_zone` (SQL Server's Windows zone names, S2P3054) and
  `DateTimeOffsetFromParts` → `mssql_compat.datetimeoffsetfromparts`. Both give the instant: a
  `DateTimeOffset` read from PostgreSQL has offset zero, where SQL Server gives the zone's;
- `DataLength(s)` of a string → `mssql_compat.datalength_nvarchar`, which counts UTF-16 bytes as SQL
  Server does for `nvarchar` (EF's default for a string; a `varchar` column counts one byte per
  character there, and the converter cannot tell); of a `byte[]` → `octet_length`. DataLength of
  numbers and dates does not compile against it.

The converter adds `PostgresEfFunctions.Register(modelBuilder)` to each DbContext's
`OnModelCreating` (making one if there is none); `sql2pg code` converts a project's DbContext
files again when another of its files uses the class. The `mssql_compat` helpers must exist in
the database: `sql2pg code` writes them to `sql2pg-compat.sql` (S2P8013). `DateDiff` takes
`DateTime` and `DateOnly` values; `DateTimeOffset`, `TimeSpan` and `TimeOnly` arguments do not
compile against it: write those with what Npgsql translates.

**Full-text search (Warning).** `Contains(column, condition[, language])` and `FreeText(…)` become
Npgsql's text search, over the expression the converted full-text index has, so the index is used:

```csharp
EF.Functions.ToTsVector("english", d.Body).Matches(PostgresEfFunctions.ContainsQuery("english", condition))
```

`ContainsQuery` and `FreeTextQuery` are `mssql_compat.contains_query` and `freetext_query`, which
read SQL Server's condition. Which rows match differs as S2P3042 describes (PostgreSQL's
stemmer also matches `quickly` for `quick`, say).

The configuration is the full-text index's, read from `--source`: of the indexed columns named as
the property is, else of all the database's full-text columns, when they agree. A constant
`language` argument sets how the condition is read, and stands for the configuration when
`--source` does not give one.

**Error:** full-text search with no configuration to be known (no `--source` and no language, or
columns that disagree), a language that is not a constant, named arguments, an xml full-text
column or a disabled compat schema; the other `EF.Functions` methods only SQL Server has; and
temporal tables (`IsTemporal`). Write the query with what Npgsql translates, for example
`EF.Functions.ILike` or `ToTsVector`. Keep history with a trigger instead of a temporal table.

**Vectors (Warning, WP A.19).** `VectorDistance(metric, a, b)` becomes pgvector's method from
`Pgvector.EntityFrameworkCore`, the same distance as SQL Server's:

| SQL Server's metric | Method | PostgreSQL |
|---|---|---|
| `"cosine"` | `a.CosineDistance(b)` | `a <=> b` |
| `"euclidean"` | `a.L2Distance(b)` | `a <-> b` |
| `"dot"` | `a.MaxInnerProduct(b)` | `a <#> b` (the negative inner product, as SQL Server's `dot`) |

A vector index of that metric can serve a query that orders by one. An operand that does not use a
lambda parameter or range variable is passed as `.ToVector()`; one written inline
(`new SqlVector<float>(…)`) also in `EF.Parameter(…)`, since EF Core would put a constant into the
SQL, which the plugin does not quote.

The model's `SqlVector<float>` properties keep their type, `PostgresSqlVector<float>`, which
`PostgresVectorConverter` maps to pgvector's `Vector` in each DbContext's `ConfigureConventions`
(made if there is none), and `UseNpgsql` gets `UseVector()`. `sql2pg code` does this for the
contexts of a project that declares such a property, or refers to one that does, and adds
`Pgvector.EntityFrameworkCore` to the project file. A configuration that builds its own
`NpgsqlDataSource` needs `UseVector()` on its builder too. A Warning (S2P8040) says where
`UseNpgsql`'s options are not written in the call and need `UseVector()` by hand.

**Error:** `VectorDistance` with a metric that is not one of the three literals, or with the
`vector` extension disabled; and `HasVectorIndex` and `VectorSearch`, which are the SQL Server
provider's.

### S2P8043 EfMigrations (Warning)

An EF Core migration made for SQL Server (`SqlServer:` annotations, SQL Server column types). Do
not convert migrations: regenerate them against PostgreSQL from the converted model
(`dotnet ef migrations add`). The database itself comes from `sql2pg migrate`.

### S2P8044 PackageReplaced (Info or Warning)

A package reference changed in a project file or `Directory.Packages.props`:

- `Microsoft.EntityFrameworkCore.SqlServer` → `Npgsql.EntityFrameworkCore.PostgreSQL`, at the
  release for the same EF Core major (8 → 8.0.11, 9 → 9.0.4, 10 → 10.0.3);
- the `.NetTopologySuite` plugin the same way;
- `Microsoft.Data.SqlClient` and `System.Data.SqlClient` → `Npgsql`;
- `Pgvector` 0.3.2 added (WP A.18) when the project's code uses vectors (S2P8007): a
  `PackageReference` next to the Npgsql one (without a version under central package management),
  and a `PackageVersion` in a `Directory.Packages.props` above the project. It needs Npgsql 8.0.5
  or later.

- `Pgvector.EntityFrameworkCore` (WP A.19) next to the EF Core provider's reference when the
  model uses vectors: 0.3.0, or 0.2.2 for EF Core 8.

It is a Warning when the matching version is not known (EF Core 7 and earlier): set it by hand. It
is a Warning too when a project whose code uses vectors has no Npgsql or SqlClient package to put
`Pgvector` next to: add it by hand.

### S2P8051 DatabaseProjectSkipped (Info)

A SQL Server database project (`.sqlproj`, `.dbproj`) is left as it is. Its objects are
converted by `sql2pg schema`, from the database or from its scripts, not as a project.

### S2P8052 ConfigConnectionString (Info)

A connection string in a configuration file became an Npgsql connection string, with the same
conversion as in code (S2P8005 and S2P8006 report what it could not keep):

- `appsettings*.json`: any string value that is a SQL Server connection string, in
  `ConnectionStrings` or anywhere else. Comments are allowed.
- `web.config`, `app.config` and their transforms: `<add connectionString="…">` in
  `connectionStrings`, and `<add value="…">` in `appSettings`. A `providerName` of
  `System.Data.SqlClient` or `Microsoft.Data.SqlClient` becomes `Npgsql`.

The file's text is edited in place, so its formatting and comments stay. The message names the
setting (`ConnectionStrings:Default`, `'Shop'`), never its value, which may hold a password.

## S2P9xxx — internal errors

### S2P9001 InternalError (Error)

The converter threw an exception while converting the object. This is a bug in sql2pg, not in
the database. The object's original T-SQL is kept in the output as a comment. Please report it
with the message (no private schema needed: a minimal `CREATE` statement that reproduces it is
best).
