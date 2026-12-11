# Backlog

What was done and measured, as it lands. The plan is in
[docs/IMPLEMENTATION_PLAN.md](docs/IMPLEMENTATION_PLAN.md).

## Done

- WP 0.1 — solution skeleton.
- WP 0.2 — CI (`build.yml`) and release (`publish-nuget.yml`).
- WP 0.3 — golden runner, container fixtures, `BothEngines`, `CanonicalValue`.
- WP 1.1 — model, diagnostics, options, conversion result.
- WP 1.2 — catalog reader, `tests/fixtures/shop.sql` fixture, 37 reader tests.
- WP 1.3 — script reader; catalog/script agreement test on the shop fixture.
- WP 1.4 — name mapper with embedded PostgreSQL 18 keyword list.
- WP 1.5 — type mapper.
- WP 1.6 — schema expression translator, PgAst expression nodes, expression writer; 60 golden cases, 36 both-engines cases.
- WP 1.7 — PgAst DDL nodes and writer.
- WP 1.8 — schema translator, SchemaConverter, ScriptPlanner; 26 DDL golden cases; shop fixture applies from catalog and script.
- WP 1.9 — applier.
- WP 1.10 — data copier with range splitting, resume, identity/sequence continuation.
- WP 1.11 — data verifier (count and checksum).
- WP 1.12 — CLI; migrate of the shop fixture end to end through the CLI.
- Default target PostgreSQL 18; CI container job on 18 only.
- WP 1.13 — corpus download script, compile scan with positive control; Stage 1 (v0.1) exit criteria met on PostgreSQL 18 (also passed on 15, 16 and 17 before the default changed).
- WP 2.1 — semantic model (scopes, typing, signatures, view columns, dependencies).
- WP 2.2 — expression translator and function map; WP 2.6 — mssql_compat helpers (pulled forward: WP 2.2's tests need them).
- WP 2.3 — query and DML translator; 57 golden cases, 58 both-engines cases.
- WP 2.4 — views; corpus views 35 converted and applied, 10 Manual with specific codes.
- WP 2.5 — translate verb (ScriptTranslator).
- WP 2.7 — result-agreement harness; 180 corpus queries, 179 at 100. Stage 2 (v0.2) complete.
- WP 3.1 — PL/pgSQL AST and writer; every node compiled and run on PostgreSQL 18.
- WP 3.2 — statements and control flow; script batches with variables become DO blocks; 6 both-engines message cases, 7 golden cases.
- WP 3.3 — functions (scalar, inline TVF, multi-statement TVF); corpus compile scan 0 apply failures on all six databases with functions converted.
- WP 3.4 — procedures (CREATE PROCEDURE or set-returning function, refcursor result sets, INOUT OUTPUT parameters and return_code, EXEC → CALL, INSERT … EXEC, transactions); 11 both-engines cases. Corpus compile scan: 0 apply failures on all six databases. Procedures converted / Manual: Northwind 7/0, pubs 4/0, WideWorldImportersDW 14/10, WideWorldImporters 10/32, AdventureWorks 2/8. Manual is mostly S2P0206, from TRY/CATCH, cursors, temp tables and dynamic SQL (WP 3.5–3.8).
- WP 3.5 — temp tables and table variables (temporary tables dropped when the routine ends, table variables per routine, OUTPUT … INTO, TRUNCATE, OBJECT_ID on temp tables); 11 both-engines cases, each run twice in one session. Corpus compile scan: 0 apply failures on all six databases. Procedures converted / Manual: WideWorldImportersDW 16/8 (was 14/10); WideWorldImporters 10/32 and AdventureWorks 2/8 unchanged, as each of those procedures also has TRY/CATCH, cursors or dynamic SQL. WideWorldImporters' S2P0206 count fell from 230 to 207.
- WP 3.6 — TRY … CATCH (exception blocks, ERROR_*() from stacked diagnostics with SQL Server error numbers, transaction patterns in TRY/CATCH, BEGIN TRAN → COMMIT); 9 both-engines cases. Corpus compile scan: 0 apply failures on all six databases. Procedures converted / Manual: AdventureWorks 3/7 (was 2/8), WideWorldImportersDW 17/7 (was 16/8), WideWorldImporters 10/32 (its TRY blocks are translated, but the procedures still have dynamic SQL and cursors).
- WP 3.7 — cursors (FOR loop for the OPEN/FETCH/WHILE pattern, refcursor variables otherwise, scrolling, @@FETCH_STATUS, WHERE CURRENT OF, cursor variables); 5 both-engines cases. Corpus compile scan: 0 apply failures on all six databases. WideWorldImporters' S2P0206 count fell from 214 to 154; its 32 Manual procedures all still contain dynamic SQL (WP 3.8).
- WP 3.8 — dynamic SQL (EXEC (string) and sp_executesql as EXECUTE, parameters through USING, OUTPUT through INTO, run-time names and values through format(), dynamic result sets); 7 both-engines cases. Corpus compile scan: 0 apply failures on all six databases. WideWorldImporters: S2P0206 154 → 105; 48 S2P5060, nearly all dynamic DDL (triggers, sequences, security policies), so its Manual count is unchanged.
- WP 3.9 — triggers (per-event trigger functions, AFTER … FOR EACH STATEMENT with transition tables, INSTEAD OF on views FOR EACH ROW, UPDATE(column) by value, ROLLBACK as an error); 1 both-engines case of eight statements. Corpus compile scan: 0 apply failures on all six databases. AdventureWorks triggers: 6 converted, 4 Manual (2 INSTEAD OF on tables, S2P6004); AdventureWorks procedures 7 converted / 3 Manual (was 3/7) after XACT_STATE() outside CATCH became 1; pubs' trigger converts.
- WP 3.10 — assessment v2 (effort weights, objects needing most work, `assess --html`), S2P5070 for DDL in routines, docs coverage test, procedure calls in result agreement. Corpus: 0 apply / copy / verify failures on all six databases; no S2P9001; no generic S2P0206 left (every Manual routine and trigger has a specific code); 190 agreement queries at baseline. Stage 3 (v0.3) complete.
- WP 4.26 — COMPRESS and DECOMPRESS (`mssql_compat.decompress`, an inflate in PL/pgSQL written from RFC 1951 and 1952 with SQL Server's results for cut-off and corrupt input; `mssql_compat.compress`, gzip with stored blocks, S2P3051 Warning; conversions between binary and string types through the new `string_bytes` helpers, UTF-16LE for `nvarchar` and code page 1252 or UTF-8 for `varchar`; fixed: those conversions gave hex text or read backslashes as escapes, `SUBSTRING` of binary data worked on its hex text, `+` of two binary values failed); 1 golden file added, a both-engines test of 12 cases with data SQL Server compressed (stored, fixed and dynamic blocks). Unit: 643. Integration: 837 on each of 15–19, 0 failed (on 15 and 16 the MERGE … OUTPUT case is skipped by design). Corpus on all five versions, the same each time: 223 passed, 0 apply / copy / verify failures, no S2P9001, 206 of 207 agreement queries at 100. WideWorldImporters: Manual 5 → 4 (`Website.VehicleTemperatures`); `COMPRESS` no longer blocks the data-load simulation, which stays Manual for a spatial property and `sys.syslanguages`.
- WP 4.27 — HASHBYTES over SQL Server's bytes (a string is hashed as SQL Server stores it, through the `string_bytes` helpers of WP 4.26: UTF-16LE for `nvarchar`, the code page for `varchar` and `char` with its padding; without the compat schema `varchar` uses `convert_to` in its code page and `nvarchar` keeps UTF-8 with S2P3008; fixed: a non-ASCII `varchar` value hashed its UTF-8 bytes with no diagnostic, and a persisted computed column over `HASHBYTES` of a string failed to apply because `convert_to` is only STABLE); 7 golden files added, 4 changed; a both-engines test of 12 cases (each algorithm on `varchar`, `nvarchar` and `char`, ASCII and not, concatenated and converted inputs, persisted computed columns with an index). Unit: 650. Integration: 849 on each of 15–19, 0 failed (on 15 and 16 the MERGE … OUTPUT case is skipped by design; on 18 one SQL Server execution timeout under load passed on rerun). Corpus: on all five versions, the same each time: 223 passed, 0 apply / copy / verify failures, no S2P9001, 206 of 207 agreement queries at 100; Manual counts unchanged (WideWorldImporters 4).
- WP 4.37 — SQL Server 2025 as a source (T-SQL parsed with `TSql170Parser`; `CURRENT_DATE`; `json` → `jsonb` (S2P1109) and `vector(n)` with its dimensions, read from `sys.columns` on 2025, copied and verified; `||`/`||=`, `SUBSTRING` without a length, `UNISTR`, `BASE64_*`, `PRODUCT`, the `REGEXP_*` functions with RE2 patterns rewritten for ARE (S2P3057), `REGEXP_MATCHES`/`REGEXP_SPLIT_TO_TABLE`, the JSON constructors and aggregates, `JSON_QUERY … WITH ARRAY WRAPPER`, the vector functions, fuzzy matching (S2P3058); JSON indexes as GIN (S2P2029); vector indexes, `VECTOR_SEARCH` (S2P3060), AI functions and external models (S2P3059) and `JSON_CONTAINS` reported); 15 golden files, a both-engines test of 40 cases against SQL Server 2025 and PostgreSQL with pgvector; CI on b025d24: unit 717, integration 1039 on each of 15–19 (one skipped on 15 and 16), corpus 234 on each, no S2P9001. `VECTOR_DISTANCE('dot')` had the wrong sign. Departure: `vector(n, float16)` becomes `vector(n)`, not `halfvec(n)`.
- WP 4.32 — More of XML DML (`xml.modify()`: `delete` of every node a path finds, elements, attributes, text, comments and processing instructions, with the document's text merged and an emptied element written `<r/>`; `insert` of several nodes at once, of `{…}` enclosed expressions (escaped, NULL or empty giving an empty element), of computed `attribute` and `text` constructors, and `insert attribute` with `as first`; through `mssql_compat.xml_modify_delete`, `xml_modify_insert_nodes` and `xml_modify_insert_attributes`); 1 golden file added, 1 changed; 40 both-engines cases added (106 in all), each the document SQL Server gives. Still reported: forms SQL Server refuses (a mixed attribute value is 9313), namespace prefixes in inserted XML, decimal division.
- WP 4.31 — Graph tables, and PREDICT reported (`AS NODE` / `AS EDGE` from scripts and the catalog, `$node_id`, `$edge_id`, `$from_id`, `$to_id` as text columns holding SQL Server's JSON ids, filled and checked by the `graph` compat helper's row trigger and kept by the data copy; edge constraints as triggers that refuse or cascade as SQL Server does; `MATCH` as joins; `OBJECT_ID_FROM_NODE_ID` and the other graph functions; `sys.tables.is_node` / `is_edge`; S2P1108, and S2P3052 for `SHORTEST_PATH` / `LAST_NODE` / `STRING_AGG … WITHIN GROUP (GRAPH PATH)`, S2P3053 for `PREDICT`); 1 golden file; 19 both-engines cases. Unit with WP 4.32: 657. Integration with WP 4.32: 919 on each of 15–19, 0 failed (on 15 and 16 the MERGE … OUTPUT case is skipped by design). Corpus on all five versions: 234 passed (on 18 six scans timed out once on a strained Docker VM and passed on rerun), 0 apply / copy / verify failures, no S2P9001, 206 of 207 agreement queries at 100. WideWorldImporters: Manual 2, unchanged. Data-load orders, SQL Server / PostgreSQL: 15: 273 / 211, 16: 237 / 252, 17: 253 / 213, 18: 192 / 208, 19: 245 / 228, the six rules kept on both.
- WP 4.30 — The data-load simulation on SQL Server too (the cause of WP 4.28's test-host crash: uncapped, SQL Server filled Docker Desktop's VM, which stopped with every container in it; the test containers cap it at 3 GB with `MSSQL_MEMORY_LIMIT_MB`; a corpus test runs WideWorldImporters' `DailyProcessToCreateHistory` for 2016-06-01 to 06-03 at 60 orders a day on both engines from the same backup, with forced delayed durability on SQL Server). SQL Server / PostgreSQL 18: orders 262 / 255, lines 822 / 825, invoices 247 / 247, invoice lines 805 / 817, customer transactions 356 / 353, stock transactions 832 / 844, purchase orders 6 / 6; orders on all three days and the six business rules kept on both. 10 of 10 cases pass.
- WP 4.29 — SQL Server Audit over pgaudit (the maintainer approved `pgaudit`, 2026-12-03; `CREATE` / `ALTER` / `DROP SERVER AUDIT`, `SERVER AUDIT SPECIFICATION` and `DATABASE AUDIT SPECIFICATION` in routines and dynamic SQL as rows of `mssql_compat.server_audits`, `audit_specifications` and `audit_actions`, read by `sys.server_audits` and the two specification views; `mssql_compat.apply_audit()` sets `pgaudit.log` and `pgaudit.role` for the database from what is enabled, run by a trigger; S2P5078, S2P5079); 2 golden files added, 5 changed; an integration test on a PostgreSQL with pgaudit loaded (3 cases) and a corpus scan of WideWorldImporters with pgaudit. Unit: 655. Integration: 859 on each of 15–19, 0 failed (on 15 and 16 the MERGE … OUTPUT case is skipped by design). Corpus on all five versions: 224 passed (one pgaudit scan timed out once on 18 and passed on rerun), 0 apply / copy / verify failures, no S2P9001, 206 of 207 agreement queries at 100. WideWorldImporters with pgaudit: Manual 0 (2 without it, S2P3009 now, S2P3043 before).
- WP 4.28 — WideWorldImporters' data-load simulation (`sys.syslanguages` answered by `mssql_compat.sys_syslanguages`, the 34 rows SQL Server 2022 lists; without PostGIS a point's `Lat`, `Long`, `STX` and `STY` read from the WKB by `mssql_compat.wkb_point_coord`; found by running the converted procedures: `DATEADD` of a string is a `datetime`, `sys.tables.is_memory_optimized` was missing, a CTE in front of an `INSERT` was read as a table, `SET t.col += s.col` in a `MERGE` was ambiguous in PostgreSQL); 3 golden files added, 5 changed; a both-engines test of 7 cases. Unit: 653. Integration: 856 on each of 15–19, 0 failed (on 15 and 16 the MERGE … OUTPUT case is skipped by design). Corpus on all five versions, the same each time: 223 passed, 0 apply / copy / verify failures, no S2P9001, 206 of 207 agreement queries at 100. WideWorldImporters: Manual 4 → 2 (only the two auditing procedures, S2P3043), with and without PostGIS; the configuration procedure creates its 21 routines on PostgreSQL 18, and `DailyProcessToCreateHistory` for 2016-06-01 to 06-03 ran end to end (81 orders, 253 order lines and 88 invoices added; the last order date moves to 2016-06-03).
- WP 4.25 — WideWorldImporters' full-text configuration (CREATE and DROP of full-text catalogs and indexes in routine bodies and constant dynamic SQL, as rows of two new mssql_compat tables beside a GIN index; `sys.fulltext_catalogs` and `sys.fulltext_indexes` answered from them; S2P3042 Info; a procedure that dynamic SQL replaces with another definition is translated from that definition when its parameters and results are the same; fixed: the helpers and extensions of a routine that dynamic SQL creates reach its creator, and a computed column a routine indexes is STORED); 1 golden file added and 2 changed, a both-engines run of the configuration procedure's pattern on the full-text SQL Server. Unit: 642. Integration: 825 on each of 15–19, 0 failed (on 15 and 16 the MERGE … OUTPUT case is skipped by design). Corpus on all five versions, the same each time: 223 passed, 0 apply / copy / verify failures, no S2P9001, 206 of 207 agreement queries at 100 (the first PostgreSQL 18 run had timeouts on the loaded machine and was rerun). WideWorldImporters: Manual 7 → 5 (`Configuration_ApplyFullTextIndexing`, `Configuration_ConfigureForEnterpriseEdition`), and both run on the converted database.
- WP 4.24 — xml.modify() (`SET col.modify('…')` and `SET @x.modify('…')` as an assignment of the new mssql_compat helper `xml_modify`, which finds the target with `xpath`, counts the elements or text nodes before it and splices the document's text there: `insert` of one element constructor `as first into`, `as last into`, `into`, `before`, `after`; `replace value of` a text node, an attribute without a prefix or a typed element, with strings, numbers, `sql:column`, `sql:variable`, `data(path)` and `+ - * div` typed as XQuery types them and written as SQL Server writes each type; the readers keep the XML schema collections, whose element types are read with System.Xml; S2P3050 Info; fixed for every trigger: `UPDATE(col)` of xml and json compares the text, and a computed column a trigger names is STORED on 18 and 19); 1 golden file added and 1 changed, a both-engines grid of 57 modify() cases compared by text, a both-engines run of AdventureWorks' two triggers. Unit: 641. Integration: 824 on each of 15–19, 0 failed (on 15 and 16 the MERGE … OUTPUT case is skipped by design). Corpus on all five versions, the same each time: 223 passed, 0 apply / copy / verify failures, no S2P9001, 206 of 207 agreement queries at 100 (on 15, one scan's teardown failed to drop its database, which was still in use; it passed on rerun). AdventureWorks: Manual 2 → 0 (`iuPerson`, `iduSalesOrderDetail`).
- WP 4.23 — AdventureWorks' last Manual objects (IMMUTABLE user-defined functions a default or computed column calls created with the tables, before the table, with the functions they call; INSTEAD OF triggers on tables as BEFORE … FOR EACH ROW triggers returning NULL, with a transaction-local guard so the body's own statements on the table pass through; ROLLBACK in a trigger remembered and raised when the trigger returns; @@TRANCOUNT in a trigger 1, or 0 after its ROLLBACK; IF and WHILE conditions with a CASE at their top level in parentheses; S2P6004 now a Warning); 2 golden files added and 3 changed, a both-engines run of AdventureWorks' trigger patterns and of a computed column calling a function. Unit: 627. Integration: 766 on each of 15–19, 0 failed (on 15 and 16 the MERGE … OUTPUT case is skipped by design). Corpus on all five versions, the same each time: 223 passed, 0 apply / copy / verify failures, no S2P9001, 206 of 207 agreement queries at 100. AdventureWorks: Manual 6 → 2 (`Sales.Customer`, `AK_Customer_AccountNumber`, `dEmployee`, `dVendor`; the two left are `xml.modify()`).
- WP 4.22 — the remaining small gaps (TRY_CONVERT with a style: a date to text as CONVERT, text to datetime2 or date under 126/127 through the new IMMUTABLE helper try_convert_iso8601, styles in parentheses accepted by CONVERT and TRY_CONVERT; with IcuCollation, CHARINDEX lower-cased on the default collation on every version, REPLACE and STRING_SPLIT as case-insensitive regular expressions before 18, the regular expressions in ISNUMERIC and try_convert_iso8601 on the default collation; HISTORY_RETENTION_PERIOD and typed xml read from the catalog and scripts and reported; S2P2028, S2P3049); 3 golden files, 33 both-engines cases (27 TRY_CONVERT inputs, 5 case-insensitive searches, the readers on retention and typed xml). Unit: 625. Integration: 765 on each of 15–19, 0 failed (on 15 and 16 the MERGE … OUTPUT case is skipped by design). Corpus on all five versions, the same each time: 223 passed, 0 apply / copy / verify failures, no S2P9001, 206 of 207 agreement queries at 100. WideWorldImporters: Manual 9 → 7 (`Sales.Invoices` and `IX_Sales_Invoices_ConfirmedDeliveryTime`, which leaves out an `nvarchar(4000)` included column, S2P2026). AdventureWorks: S2P2027 0 → 6 (its typed xml columns).
- WP 4.21 — syntax the translator read past (a reflection inventory of the ScriptDom node types the source names against the property names it uses, each candidate probed; named windows as PostgreSQL's WINDOW clause, TRIM LEADING/TRAILING as ltrim/rtrim, TABLESAMPLE n PERCENT as TABLESAMPLE SYSTEM, ADD … NULL DEFAULT without WITH VALUES as ADD then SET DEFAULT, all of which were wrong or dropped without a word; WITH XMLNAMESPACES and EXEC … AS USER reported; HIDDEN, masked and Always Encrypted columns read from the catalog and scripts and reported; SET options that change results a Warning, and reported in dynamic SQL; a unit test with a reviewed list of 87 unread properties; S2P2027, S2P3048, S2P4017, S2P5063); 7 golden files, 7 both-engines cases (named windows ×2, TRIM, TABLESAMPLE ×2, ADD … DEFAULT with and without WITH VALUES, HIDDEN and masked columns read). Unit: 622. Integration: 733 on each of 15–19, 0 failed (on 15 and 16 the MERGE … OUTPUT case is skipped by design). Corpus on all five versions, the same each time: 223 passed, 0 apply / copy / verify failures, no S2P9001, 206 of 207 agreement queries at 100. WideWorldImporters: S2P2027 0 → 10 (the five masked bank-account columns of `Purchasing.Suppliers` and `Suppliers_Archive`, whose masking had been dropped silently). Every other count as after WP 4.20.
- WP 4.20 — PostgreSQL 19 (`targetVersion` 15–19, 18 still the default; CI on all five; `FIRST_VALUE`, `LAST_VALUE`, `LAG` and `LEAD` with `IGNORE NULLS` for 19, `LAG`/`LEAD` with an offset or a default by SQL Server's rule, reported before 19 instead of dropped; included columns that could overflow a btree row left out, widest first; the keyword list checked on 15–19; a PostGIS test image built for 19; S2P2026, S2P3047); 3 golden files, 7 both-engines cases (6 window-function queries, a 3800-character included value copied and inserted). Unit: 614. Integration: 727 on each of 15–19, 0 failed (on 15 and 16 the MERGE … OUTPUT case is skipped by design). Corpus on all five versions, the same each time: 223 passed (three scans on 16 timed out and passed on rerun), 0 apply / copy / verify failures, no S2P9001, 206 of 207 agreement queries at 100. AdventureWorks: S2P2026 0 → 1 (`IX_ProductReview_ProductID_Name` leaves out `Comments`; on 19 it failed to apply before the fix). Every other count as after WP 4.19.
- WP 4.19 — roles, catalog views and server feature checks (sys.database_principals and sys.database_role_members over pg_roles and pg_auth_members; CREATE ROLE, ALTER ROLE … ADD/DROP MEMBER and WITH NAME, DROP ROLE in routines and dynamic SQL, role names kept as written; sys.indexes from a new mssql_compat.index_names table; IFs on SERVERPROPERTY values PostgreSQL answers with constants decided at conversion, the branch that never runs kept as a comment; specific S2P3043 messages for audits, partitioning, files, full-text catalogs, logins and the like; S2P3046, S2P5077); 1 golden file added and 1 changed, 3 both-engines cases (roles created, given a member and dropped, with names new per run; sys.indexes for keys, a filtered index and a heap; feature checks). Unit: 609. Integration: 720 on each of 15–18, 0 failed (on 15 and 16 the MERGE … OUTPUT case is skipped by design). Corpus on all four versions, the same each time: 223 passed (two PostGIS scans on 15 timed out and passed on rerun), 0 apply / copy / verify failures, no S2P9001, 206 of 207 agreement queries at 100. WideWorldImporters: Manual 14 → 9 (procedures 11 → 6), S2P3043 26 → 12, S2P5060 23 → 5. WideWorldImportersDW: Manual 5 → 0, S2P3043 6 → 0, S2P5060 25 → 0.
- WP 4.18 — DDL in dynamic SQL (constants folded into dynamic SQL text; CREATE PROCEDURE/FUNCTION/TRIGGER in it translated as the object it creates, registered in the semantic model so callers resolve; DROP TRIGGER, ALTER SEQUENCE … RESTART and CREATE/DROP SECURITY POLICY as row-level security, in routines and dynamic SQL; SESSION_CONTEXT, STRING_ESCAPE json, CONVERT 6/7/106/107; S2P3045, S2P5076); 2 golden files, 6 both-engines cases of procedures run twice (trigger, created procedure, security policy read as an ordinary role, sequence, session context) and 7 new function-grid cases. Integration: 717 on each of 15–18, 0 failed (on 15 and 16 the MERGE … OUTPUT case is skipped by design). Corpus on all four versions, the same each time: 223 passed, 0 apply / copy / verify failures, no S2P9001, 206 of 207 agreement queries at 100. WideWorldImporters: Manual 21 → 14 (procedures 17 → 11, functions 1 → 0), S2P5060 99 → 23, S2P5070 17 → 0, S2P5027 1 → 0. WideWorldImportersDW: Manual 7 → 5, S2P5060 26 → 25.
- WP 4.17 — PostgreSQL 15, 16 and 17 (18 stays the default; `--target-version`; OUTPUT without RETURNING old/new before 18, S2P4015; WHEN NOT MATCHED BY SOURCE as CTEs before 17, S2P4016; LIKE and SIMILAR TO on the ICU case-insensitive collation; container tests convert for SQL2PG_PG_VERSION, CI on 15–18); 5 golden files and 11 both-engines cases (4 OUTPUT, 7 ICU LIKE), plus the pg_cron test image fixed. Integration: 704 tests, 0 failed on each version; all pass on 18 and 17, and on 15 and 16 one case (a procedure with MERGE … OUTPUT, S2P4015) is skipped by design. The Agent-job test, skipped below 18 in the full runs because Testcontainers could not build the pg_cron image, passed on all four after the Dockerfile fix. Corpus on all four: 223 passed (15's two WideWorldImporters scans passed on a rerun after a container read timeout), 0 apply / copy / verify failures, no S2P9001, the same object counts per database, 206 of 207 agreement queries at 100; only S2P2001 differs (STORED computed columns: AdventureWorks 3 → 8, WideWorldImporters 1 → 4 below 18).
- WP 4.16 — incremental data sync (data --since: a whole first pass, then rowversion, change tracking or whole copies per table, upserted from a staging table with tracked deletes applied; S2P7010); a container test of three passes over a rowversion table, a change-tracked table and a plain one, verified by checksum. Stage 4 complete.
- WP 4.15 — SQL Server Agent jobs (--agent-jobs reads msdb jobs with T-SQL steps in the database; each becomes a sql2pg_agent procedure of its steps; cron.schedule for each daily/weekly/monthly schedule; S2P2023, S2P2024, S2P2025); 21 unit tests (schedule mapping, the synthesised procedure) and a container test on PostgreSQL 18 with pg_cron: a real msdb job converted, scheduled in cron.job, and its procedure leaving the same log as its steps on SQL Server. Corpus: unchanged (it does not read Agent jobs).
- WP 4.14 — trigram indexes (gin_trgm_ops indexes for columns searched with a leading-wildcard LIKE in converted views and routines, dynamic SQL included, and for columns the trigramIndexes option or --trigram-index names; S2P2022); 2 golden files (one changed) and a PostgreSQL 18 test that the index is created and used. Corpus: unchanged (it runs without pg_trgm).
- WP 4.13 — remaining DML forms (UPDATE/DELETE TOP (n) and outer-join targets through ctid key queries; FOR XML RAW, AUTO over one table and PATH as xmlelement/xmlagg); 3 golden files changed or added and 24 both-engines cases (11 DML, 13 FOR XML). Corpus: 0 apply / copy / verify failures and no S2P9001; no count changed (the corpus has none of these forms outside dynamic SQL).
- WP 4.12 — error context through calls (CATCH blocks that call code publish ERROR_NUMBER/MESSAGE/PROCEDURE in sql2pg.error_* settings, republished after COMMIT/ROLLBACK, cleared at the end; ERROR_*() outside CATCH reads them); 1 golden file and 5 both-engines cases of a logging procedure called from CATCH (THROW, divide by zero, RAISERROR, ROLLBACK before logging, no error). Corpus: 0 apply / copy / verify failures and no S2P9001; AdventureWorks' 13 S2P5043 Warnings are Info, and uspLogError is Converted (was ConvertedWithWarnings).
- WP 4.11 — connection strings in configuration files (appsettings*.json with comments, web.config/app.config connectionStrings and appSettings, providerName; database projects left alone; S2P8051, S2P8052); 3 golden files and 2 unit tests (no secret in a diagnostic; folder discovery).
- WP 4.10 — catalog queries (sys.objects/tables/views/procedures/sequences/schemas/columns and INFORMATION_SCHEMA TABLES/VIEWS/COLUMNS/ROUTINES/SCHEMATA as mssql_compat views under SQL Server names, over a converter-filled table of SQL Server and PostgreSQL names; OBJECT_ID, OBJECT_NAME, SCHEMA_NAME, SCHEMA_ID, COL_LENGTH, COLUMNPROPERTY, OBJECTPROPERTY, DB_ID, DB_NAME, IS_ROLEMEMBER, SERVERPROPERTY; S2P3043, S2P3044); 1 golden file and 21 both-engines cases. Corpus: 0 apply / copy / verify failures and no S2P9001. S2P3001: WideWorldImporters 30 → 3, WideWorldImportersDW 4 → 0. S2P3043 (catalog views not answered: sys.indexes, partitions, audits, principals): 25 and 6. S2P5060 rose (WideWorldImporters 48 → 99, WideWorldImportersDW 0 → 26) because the configuration procedures now translate past their catalog checks to the dynamic DDL they run; Manual counts are unchanged.
- WP 4.9 — char semantics (char values padded with rpad where SQL Server makes them strings, padding dropped again in comparisons; CASE/COALESCE/IIF string typing by SQL Server's rules; non-Unicode LIKE on char through mssql_compat.char_like); 1 golden file and 70 both-engines cases. Corpus: 0 apply / copy / verify failures and no S2P9001; pubs/32-proc-reptq3 at 100 (was 50).
- WP 4.8 — spatial methods with PostGIS (geography and geometry methods and properties as ST_* functions with postgis enabled, constructors, spatial_text for SQL Server's WKT; S2P3031; fixes to the PostGIS data copy and verify, and to spatial/xml index columns in the catalog reader); 2 golden files and a both-engines grid of 23 queries over points, lines and polygons on postgis/postgis:18-3.6, migrated, copied and verified first. Corpus: 0 apply / copy / verify failures and no S2P9001 on all six databases; with postgis, AdventureWorks, WideWorldImporters and WideWorldImportersDW also migrate with 0 failures (14 geography columns as PostGIS types, 6.4 million rows copied and verified as EWKB). The corpus has no spatial method outside dynamic SQL.
- WP 4.7 — full-text search (full-text indexes as GIN indexes of one to_tsvector expression per column in its language; CONTAINS and FREETEXT per column through the contains_query and freetext_query helpers; CONTAINSTABLE and FREETEXTTABLE as key/rank derived tables with top_n; LANGUAGE through fulltext_config; SERVERPROPERTY('LCID'); S2P2021, S2P3042; bit parameter defaults as booleans); 1 golden file and 46 both-engines cases on a SQL Server image with Full-Text Search, including that PostgreSQL uses the index. Corpus: 0 apply / copy / verify failures and no S2P9001 on all six databases; AdventureWorks' 3 full-text indexes created (Production.Document's without its varbinary documents, S2P2021), Manual procedures 1 → 0 (uspSearchCandidateResumes converts), S2P3001 6 → 1 (the UDF in a computed column).
- WP 4.6 — JSON (FOR JSON AUTO over joins with SQL Server's nesting and grouping, FOR JSON procedure results as one column, OPENJSON with and without WITH, JSON_MODIFY keeping member order, ISJSON with a type); 1 golden file and 20 both-engines cases. Corpus: 0 apply / copy / verify failures; 5 new WideWorldImporters agreement queries (the search procedures, OPENJSON and JSON_MODIFY over CustomFields), all at 100; WideWorldImporters Manual procedures 22 → 17. Agreement now compares JSON values parsed.
- WP 4.5 — table-valued parameters (READONLY table-type parameters as composite arrays read through unnest in procedures and inline functions; DECLARE @t TableType as a table variable passed on as an array; S2P8003 guidance for application code); 1 golden file and a both-engines run called from T-SQL, from SqlClient DataTables and from Npgsql mapped-composite arrays. Corpus: 0 apply / copy / verify failures; WideWorldImporters Manual procedures 24 → 22 (InsertCustomerOrders and InvoiceCustomerOrders convert; RecordColdRoomTemperatures is natively compiled).
- WP 4.4 — hierarchyid (mssql_compat helpers for GetLevel, GetAncestor, IsDescendantOf, GetDescendant, GetReparentedValue; depth-first hierarchyid_key for ORDER BY and comparisons; GetRoot, Parse, ToString; helper-calling computed columns STORED); 1 golden file and a both-engines grid of 23 cases (8 queries, 15 GetDescendant pairs). Corpus: 0 apply / copy / verify failures on all six databases; 4 new AdventureWorks agreement queries (both recursive manager procedures, the org chart in hierarchy order, the document tree), all at 100. AdventureWorks: Manual procedures 3 → 1, S2P3001 10 → 6.
- WP 4.3 — xml methods (value, exist, query over XMLTABLE; nodes() in CROSS/OUTER APPLY; XQuery prolog namespaces and default element namespace to XPath 1.0 prefixes; modify() S2P3040, XQuery beyond XPath 1.0 S2P3041), plus CONVERT reading year-first strings under other date styles as SQL Server does; 1 golden file, 7 xml both-engines cases, 5 new CONVERT cases. Corpus: 0 apply / copy / verify failures on all six databases; 8 new AdventureWorks agreement queries over its XML views, all at 100; AdventureWorks views 20 converted, 0 Manual (was 8 Manual). AdventureWorks' S2P3001 left is hierarchyid (WP 4.4), CONTAINSTABLE (WP 4.7) and a UDF in a computed column.
- WP 4.2 — system-versioned temporal tables (period and history in both readers; period and history row triggers; FOR SYSTEM_TIME in all five forms over both tables; SYSTEM_VERSIONING and PERIOD switches in routines; S2P2020, S2P4014, S2P5075); 1 golden file and a both-engines run of updates, deletes, every FOR SYSTEM_TIME form and a load around switched-off versioning. Corpus: 0 apply / copy / verify failures and no S2P9001 on all six databases. WideWorldImporters: 17 temporal tables converted, 37 FOR SYSTEM_TIME reads translated, S2P5070 85 → 17 (DROP TRIGGER of dynamically made triggers), Manual procedures 31 → 24.
- WP 4.1 — DDL inside routines (index DDL, NOCHECK/CHECK CONSTRAINT, ADD/DROP of columns and constraints, ALTER COLUMN, DROP PROCEDURE/FUNCTION → DROP ROUTINE; S2P5071–S2P5074); 1 golden file and a both-engines run of three procedures, each run twice. Corpus: 0 apply / copy / verify failures and no S2P9001 on all six databases; the compile scan now fails on S2P9001 and breaks S2P5070 down by statement. S2P5070: WideWorldImportersDW 37 → 0, WideWorldImporters 105 → 85. The 85 left are 68 temporal-table statements (WP 4.2) and 17 DROP TRIGGER of triggers made by dynamic SQL. Manual procedures are unchanged, because their other errors remain: dynamic DDL in WideWorldImporters, and catalog functions in WideWorldImportersDW (WP 4.10).
- WP 4.36 — Graph paths (`SHORTEST_PATH` with `+` and `{1,n}`, both pattern forms and arrow directions, several hops in the repeated group, several searches, `LAST_NODE` in a following hop, in `LAST_NODE(a) = LAST_NODE(b)` and as a search's start; `STRING_AGG`, `LAST_VALUE`, `SUM`, `COUNT`, `COUNT_BIG`, `AVG`, `MIN`, `MAX` `WITHIN GROUP (GRAPH PATH)`; each search a LATERAL recursive breadth-first query that reaches every node once, no helper; S2P3056 Info; still S2P3052 outside a SELECT's WHERE, with `SELECT *`, for a FOR PATH column read outside an aggregate); 1 golden file added, 1 changed; a both-engines test of 17 cases on a graph with a cycle, a self-loop, a NULL weight, a tie and an isolated node (a view and a procedure over a search included), each result checked to be non-empty. Unit: 704. Integration on 18: 999; the code-conversion, function, time zone, graph, query, full-text and related tests: 597 of 597 on 15, 16, 17 and 19. Corpus: 234 on each of 15–19, no S2P9001 (`MigratesWithPgAudit` read-timed out on 18 for the third run in a row under load, and passed on rerun).
- WP A.16 — EF Core's full-text Contains and FreeText (`EF.Functions.Contains`/`FreeText` → `EF.Functions.ToTsVector(config, column).Matches(PostgresEfFunctions.ContainsQuery|FreeTextQuery(…))`, C# and VB, over the converted GIN index; the configuration from the source's full-text indexes (by property name, else the database's single one) or a constant language; S2P8042 a Warning where converted); 2 golden files added, 5 unit cases of the configuration choice; a both-engines run in C# (VB's converted program is held to the C# results: unconverted VB does not run on SQL Server) with the GIN index in PostgreSQL's plan. Unit: 703. Integration on 18: 982; code-conversion and full-text tests: 74 of 74 on 15, 16, 17 and 19. The corpus does not run the code converter.
- WP 4.35 — Characters code page 1252 lacks (`mssql_compat.best_fit_1252` in `string_bytes`, SQL Server 2022's best fit or ? for every character; applied to explicit `CAST`/`CONVERT`/`TRY_CAST` of Unicode values to `char`/`varchar`/`text`, to assignments to a shorter variable and in `to_codepage`; implicit writes keep the characters; S2P3055 without the compat schema; functions using only `string_bytes` are IMMUTABLE); 6 golden files added, 2 changed; a both-engines test of all 63487 BMP characters, 7 queries over a migrated table with computed columns and a schema-bound function, and the `HASHBYTES` case that left out row 3 now includes it. Unit: 696. Integration on 18: 980; the code-conversion, function, time zone, table-valued, catalog, code page, hash, compress and procedural tests: 430 of 430 on 15, 16, 17 and 19. Corpus: 234 on each of 15–19, no S2P9001 (six timeouts under load on 17, passing on rerun); statuses and diagnostic counts as before.
- WP 4.34 — sys.time_zone_info and the tzoffset date part (the view `mssql_compat.sys_time_zone_info` in the `time_zone` helper, SQL Server's 141 names with PostgreSQL's current offset and summer time; `DATEPART`/`DATENAME(tzoffset, …)` of `AT TIME ZONE`, the offset functions, `SYSDATETIMEOFFSET()` and `datetime2`; fixed: `DATEPART` and `DATENAME` of `SYSDATETIMEOFFSET()` gave UTC's parts, not the session's); 9 golden files added; 12 both-engines grid cases, a test of the session's time zone and one of the view against SQL Server's. Unit: 690. Integration on 18: 972; the code-conversion, function, time zone, table-valued and catalog tests: 375 of 375 on 15, 16, 17 and 19. Corpus: 234 on each of 15–19, no S2P9001 (Npgsql read timeouts under load on 15, 16 tests, and one on 18; all passed on rerun).
- WP A.15 — EF Core's time zone functions (`EF.Functions.AtTimeZone` and `DateTimeOffsetFromParts` → `PostgresEfFunctions` methods over `mssql_compat.at_time_zone` and `datetimeoffsetfromparts`; S2P8042 a Warning); 1 golden file changed; a C# DbContext program with the same instants on both engines, including a time that happens twice.
- WP 4.33 — Time zones (`AT TIME ZONE`, `SWITCHOFFSET`, `TODATETIMEOFFSET`, `DATETIMEOFFSETFROMPARTS`; the `time_zone` helper maps all 141 Windows zone names of SQL Server 2022 to IANA names and takes the earlier offset of a time that happens twice; local time where SQL Server reads it, S2P3054 elsewhere); 6 golden files added; 20 both-engines grid cases and a test of every zone's offsets at 20 instants. Unit: 681. Integration on 18: 958 (30 SQL Server set-up timeouts in the first run; those seven fixtures passed on rerun, 104 of 104); the code-conversion, function, time zone and table-valued tests: 282 of 282 on 15, 16, 17 and 19. Corpus: 234 on each of 15–19, no S2P9001 (one SQL Server timeout on 18 and one failed restore on 15, both passing on rerun).
- WP A.14 — Dapper's static form, and reading SqlValue (`SqlMapper.AsTableValuedParameter(rows[, typeName])` and `Dapper.SqlMapper.…` → `PostgresDapperTableValue.From(rows)`; `parameter.SqlValue` read → `PostgresSqlTypes.SqlValue(parameter)`, the SqlTypes value from the value's type, a NULL typed from the parameter's `DbType`; S2P8007 and S2P8003 Warnings); 2 golden files changed, 1 added to; a C# program run before conversion on SQL Server and after converting the database and the code on PostgreSQL with the same output (the `SqlValue` of seven output parameters of different types, the static and the qualified forms). Unit: 675. Code-conversion integration: 25 of 25 on 15, 18 and 19. The corpus does not run the code converter.
- WP A.17 — SqlClient's json and vector types in application code (`SqlJson` / `SqlVector<T>` → `PostgresSqlJson` / `PostgresSqlVector<T>`, C# and VB, in `PostgresSqlTypes`' file; `GetSqlJson` served, and `GetSqlValue` gives a `PostgresSqlJson` for jsonb; `SqlDbType.Vector` and `SqlDbTypeExtensions.Vector` → `NpgsqlDbType.Array | NpgsqlDbType.Real`, `SqlDbTypeExtensions.Json` → `Jsonb`; values through `PostgresSqlTypes.Value` as a `JsonDocument` (jsonb) and a `float[]`; generic names (`GetSqlVector<float>`, `SqlVector<float>`) are now walked; `GetSqlVector` reported); 2 golden files added, 1 changed; a C# and a VB program run on SQL Server 2025 and, converted, on PostgreSQL 15 and 18 with pgvector, with the same output. Unit: 719. Departure: `GetSqlVector` stays reported (plan, WP A.17).
- WP A.18 — Vectors in application code through the Pgvector package (approved 2026-12-11, MIT; `GetSqlVector<T>` served by `PostgresSqlTypes`' new Pgvector part, `PostgresSqlVector.cs` / `.vb`, a second file of the partial class with `PostgresSqlVector<T>`; `GetSqlValue` gives a `PostgresSqlVector<float>` for a vector column; `PostgresSqlTypes.Value` sends pgvector's `Vector`; `SqlDbType.Vector` → `DbType.Object`, `Parameters.Add(name, SqlDbType.Vector)` → `Parameters.Add(new NpgsqlParameter(name, DbType.Object))`, `p.SqlDbType = SqlDbType.Vector` → `p.DbType = DbType.Object`; the plugin registered on Npgsql's global type mapper by `PostgresSqlTypes.UseVector()`, from a module initializer in C# and before each `New SqlConnection(…)` statement in VB; `sql2pg code` converts the project files of code that uses vectors again with `Pgvector` 0.3.2 (a PackageReference next to Npgsql, without a version under central package management, a PackageVersion in `Directory.Packages.props`); vectors without the vector extension reported; a fully qualified `System.Data.SqlDbType.X` rewritten whole); 6 golden files added (`pgvector/`), 2 changed; a C# and a VB program read vectors with `GetSqlVector` and `GetSqlValue` and compare a vector parameter without a cast on SQL Server 2025 and, converted, on PostgreSQL 15 and 18. Unit: 731; integration: 1041. Departure: VB registers before making a connection, not before `Open` (plan, WP A.18). Not done: EF Core and Dapper vectors (Notes for later).
- WP A.19 — Vectors in EF Core and Dapper (`PostgresSqlVector<T>` now a struct, as `SqlVector<T>`; `PostgresVectorConverter` in `ConfigureConventions`, `UseVector()` on `UseNpgsql`, `VectorDistance` → `CosineDistance` / `L2Distance` / `MaxInnerProduct` with `.ToVector()` and `EF.Parameter` where the operand is not part of the query; `Pgvector.EntityFrameworkCore` 0.3.0 or 0.2.2 added; the projects that refer to the model's followed; a Dapper type handler of our own; `GetFieldValue<SqlVector<float>>` / `<SqlJson>` → `GetSqlVector` / `GetSqlJson`; `HasVectorIndex` and `VectorSearch` reported); 6 golden files added (`pgvector/`); a C# and a VB program give the same output on SQL Server 2025 and, converted, on PostgreSQL 15 and 18. Unit: 738; integration: 1043. Departure: `EF.Parameter` around inline vectors (plan, WP A.19).
- WP A.13 — SqlDataRecord table-valued parameters (`SqlDataRecord` / `SqlMetaData` → `PostgresDataRecord` / `PostgresMetaData`, C# and VB in one file written once per project folder: the same constructors, an `IDataRecord` with SqlDataRecord's `Set…` methods and the `SetSql…` setters; the `Microsoft.Data.SqlClient.Server` and `Microsoft.SqlServer.Server` imports removed with their line; the rows go to the routine through WP A.8's `PostgresTableValue.From` and WP A.10's `PostgresDapperTableValue.From`; S2P8003 a Warning); 1 golden file added, 1 changed; 1 engine test; a C# and a VB program run before conversion on SQL Server and after converting the database and the code on PostgreSQL with the same output (a record filled again for each row with every kind of setter, a procedure, a function in a text command, Dapper's AsTableValuedParameter; an empty sequence checked on each engine separately). Unit: 675. Code-conversion integration: 24 of 24 on 15, 18 and 19 (on 15 the first run had 11 SQL Server timeouts while another project's containers loaded the Docker VM; the rerun passed). The corpus does not run the code converter.
- WP A.12 — More of EF Core's SQL Server functions (`DateTimeFromParts`, `DateTime2FromParts`, `SmallDateTimeFromParts`, `TimeFromParts`, `DataLength` of a string (UTF-16 bytes) or `byte[]`, `DateDiffNanosecond`; five new `mssql_compat` helpers, and `datediff` gains `nanosecond`, which fixes T-SQL's `DATEDIFF(nanosecond, …)` too; still reported: `DateTimeOffsetFromParts`, full-text `Contains` / `FreeText`, `AtTimeZone`); 1 golden file changed, 1 golden DDL file changed (`datediff`); a C# DbContext program run before conversion on SQL Server and after converting the database and the code (and creating the helpers) on PostgreSQL with the same output, with `SqlQueryRaw` `DATEDIFF(nanosecond, …)` too. Unit: 673. Code-conversion integration: 21 of 21 on 15, 18 and 19. The corpus does not run the code converter.
- WP A.11 — EF Core's SQL Server functions, and the helpers code needs (`EF.Functions.DateDiffYear` … `DateDiffMicrosecond`, `IsDate`, `IsNumeric`, `DateFromParts` → `PostgresEfFunctions` methods, C# and VB, which `Register(modelBuilder)` maps to `mssql_compat.datediff`, `isdate`, `isnumeric` and `make_date`, with timestamp store types; `Register` added to each DbContext's `OnModelCreating`, `sql2pg code` converting a project's DbContext files again when another file uses the class; an expression-bodied `OnModelCreating` given a block body; each file lists the compat helpers it needs and `sql2pg code` writes them to `sql2pg-compat.sql`; S2P8042 a Warning for these, an Error for the rest); 2 golden files added, 1 changed; 1 CLI test; a C# and a VB DbContext program run before conversion on SQL Server and after converting the database and the code (and creating the helpers) on PostgreSQL with the same output (2 cases). Unit: 673. Code-conversion integration: 20 of 20 on 15, 18 and 19. The corpus does not run the code converter.
- WP A.10 — Dapper table-valued parameters (`rows.AsTableValuedParameter(…)` → `PostgresDapperTableValue.From(rows)`, a Dapper `ICustomQueryParameter` that adds an `NpgsqlParameter` of `NpgsqlDbType.Unknown` holding `PostgresTableValue.From(rows)`; C# and VB, written once per project folder with PostgresTableValue; a `DataTable` in a Dapper call's anonymous object wrapped the same way; S2P8003 a Warning, an Error for `SqlMapper.AsTableValuedParameter(rows, …)` and a `DataTable` under an implicit member name; WP A.4's `DynamicParameters` looked for in the whole method); 2 golden files added, 1 changed; 1 engine test; a C# and a VB program compiled with Dapper and run before conversion on SQL Server and after converting the database and the code on PostgreSQL with the same output (2 cases). Unit: 670. Code-conversion integration: 18 of 18 on 15, 18 and 19. The corpus does not run the code converter.
- WP A.9 — SqlTypes from application code (`SqlString`, `SqlInt32` … no longer reported: they are .NET's own; SqlDataReader's `GetSql…` getters stay as they are, served by `PostgresSqlTypes`, C# and VB, written once per project folder, which declares them as extension methods on `IDataRecord`; parameter values in a file that uses SqlTypes wrapped in `PostgresSqlTypes.Value(…)`, `SqlValue = x` → `Value = …`; S2P8007 a Warning for the getters, Info for the values, an Error for reading `SqlValue` and for `GetSqlJson`; `PostgresBulkCopy` and `PostgresTableValue` take SqlTypes in a `DataTable`); 4 golden files added, 1 changed; 1 engine test; a C# and a VB program run before conversion on SQL Server and after converting the database and the code on PostgreSQL with the same output (2 cases). Unit: 667. Code-conversion integration (with WP 4.5's TVP and A.7's bulk copy tests): 16 of 16 on 15, 18 and 19 (on 15 and 18, SQL Server timed out in the first runs while another project's container loaded the Docker VM; the reruns passed). The corpus does not run the code converter.
- WP A.8 — Table-valued parameters from application code (`SqlDbType.Structured` → `NpgsqlDbType.Unknown`, the value wrapped in `PostgresTableValue.From(…)` where it is set, `TypeName` removed; `PostgresTableValue`, C# and VB, written once per project folder, writes a `DataTable`, data reader or `IDataRecord`s as the text of the routine's composite array; S2P8003 a Warning, an Error where the value cannot be seen, for `SqlDataRecord` / `SqlMetaData` and for Dapper's `AsTableValuedParameter`; two fixes to WP A.4's stored procedure calls, below); 2 golden files added, 1 changed; 1 engine test; a C# and a VB program run before conversion on SQL Server and after converting the database and the code on PostgreSQL with the same output (3 cases). Unit: 664. Code-conversion integration: 13 of 13 on 18; with WP 4.5's TVP test, 14 of 14 on 15 and on 19. The corpus does not run the code converter, which is all this WP changes.
- WP A.7 — SqlBulkCopy over binary COPY (`SqlBulkCopy` and its companion types renamed to `PostgresBulkCopy`, a class of the same shape over Npgsql's `BeginBinaryImport` that `sql2pg code` writes once per project folder in C# or VB; mappings by name or ordinal, batches, `NotifyAfter`, `KeepIdentity` with the identity continued, a `DataTable`, `DataRow[]` or data reader; S2P8004 is a Warning that says what differs); 2 golden files added, 1 changed; 2 engine tests; a C# and a VB program run before conversion on SQL Server and after it on PostgreSQL with the same output (3 cases, on 15, 18 and 19). Unit: 661. Code-conversion integration on 18: 10 of 10.
- WP A.6 — Entity Framework Core (UseNpgsql, column types, default and computed SQL, identity, SQL Server-only calls removed, naming loop in OnModelCreating, EF.Functions and migrations reported, project file package swap); 4 golden files and a both-engines DbContext run. Stage A complete: the C# and VB samples give the same output on PostgreSQL after conversion.
- WP A.5 — Dapper and Dapper.Contrib (`[Table]` names, S2P8030/S2P8031); 2 golden files and a both-engines run of Dapper queries, a procedure call and Contrib CRUD.
- WP A.4 — stored procedure calls (ADO.NET and Dapper; function shape read with SELECT, procedures CALLed, parameters renamed); 2 golden files and a C#/VB both-engines run.
- WP A.3 — SQL in code (`CommandTranslator`: parameters mode, INSERT … RETURNING for SCOPE_IDENTITY, int COUNT/SUM casts, EXEC with parameters; `SqlInCodeRule` for ADO.NET, Dapper and EF Core sites in C# and VB); 6 translator tests, 2 golden files, and a program run on both engines after migrating the database and converting the code.
- WP A.2 — ADO.NET rule (types, SqlDbType, SqlException numbers to SQLSTATEs, connection strings, reports); 4 golden files (C# and VB), and a C# and a VB sample compiled with Roslyn and run on both engines with the same output.
- WP A.1 — CodeConversion library (edit engine, C#/VB literal reading and writing incl. verbatim and raw, input discovery for files, folders, projects and solutions), `sql2pg code` verb; 15 tests.

## Measured

Stage 1 compile scan (WP 1.13) on PostgreSQL 18, 2026-11-15. Objects by status; failures are
of objects that are not Manual.

| Database | Rows copied | Converted | With warnings | Manual | Skipped | Apply / copy / verify failures |
|---|---|---|---|---|---|---|
| AdventureWorks2022 | 760,837 | 415 | 2 | 9 | 62 | 0 / 0 / 0 |
| AdventureWorksDW2022 | 1,060,820 | 114 | 0 | 0 | 8 | 0 / 0 / 0 |
| WideWorldImporters | 4,713,833 | 294 | 5 | 30 | 50 | 0 / 0 / 0 |
| WideWorldImportersDW | 923,643 | 129 | 1 | 8 | 31 | 0 / 0 / 0 |
| Northwind | 3,308 | 73 | 0 | 0 | 23 | 0 / 0 / 0 |
| pubs | 255 | 42 | 0 | 4 | 6 | 0 / 0 / 0 |

Skipped objects are views, routines and triggers (Stage 2 and 3) and index kinds with no
PostgreSQL equivalent. Positive control (an identity typed as `date`) is reported.

After WP 2.2 (full expression translator in schema expressions), same scan, 2026-11-15: still
0 apply / copy / verify failures everywhere; Manual objects fell from 51 to 8.

| Database | Converted | With warnings | Manual | Skipped | Error diagnostics |
|---|---|---|---|---|---|
| AdventureWorks2022 | 418 | 2 | 6 | 62 | 6 |
| AdventureWorksDW2022 | 114 | 0 | 0 | 8 | 0 |
| WideWorldImporters | 318 | 11 | 2 | 50 | 2 |
| WideWorldImportersDW | 136 | 2 | 0 | 31 | 0 |
| Northwind | 73 | 0 | 0 | 23 | 0 |
| pubs | 46 | 0 | 0 | 6 | 0 |

Built-ins checked on both engines (WP 2.2): 180 cases over a value grid, all agreeing.

Result agreement (WP 2.7) on PostgreSQL 18, 2026-11-15: 30 queries per corpus database,
translated by `ScriptTranslator` and run on both engines; score = matching rows / rows × 100.
Baselines are in `tests/Majorsilence.Sql2Postgre.Corpus.Tests/Queries/Baselines.json`.

| Database | Queries | At 100 | Below 100 |
|---|---|---|---|
| AdventureWorks2022 | 30 | 30 | — |
| AdventureWorksDW2022 | 30 | 30 | — |
| WideWorldImporters | 30 | 30 | — |
| WideWorldImportersDW | 30 | 30 | — |
| Northwind | 30 | 30 | — |
| pubs | 30 | 29 | `29-like-range` 92.9: `LIKE '[A-M]%'` matches `del Castillo` under SQL Server's case-insensitive collation |

Found and fixed on the way (first run: 79 of 82 at 100): AVG of money/decimal result types and
truncation, real against exact numbers, real-to-numeric casts, windowed AVG of decimal.

## Notes for later

- Left by WP A.18 and A.19 (application code with vectors): a `PostgresSqlVector<float>` passed to an ADO.NET parameter or EF Core raw SQL in a file that does not name the type is not unwrapped (`.ToVector()`); the Dapper type handler is added only to the project that holds the vector types; a `SqlJson` property of an EF Core entity is not mapped. A `<Version>` child element of a PackageReference (rather than the attribute) is not updated when SqlClient becomes Npgsql.
- A machine with only the .NET 10 SDK builds `net10.0` alone; `Directory.Build.props` adds
  `net11.0` when the SDK is 11 or later. CI installs both SDKs.
- Package versions are central (`Directory.Packages.props`).
- `CanonicalValue` lives in `src/…Data` rather than the integration tests (the plan's WP 0.3 placement), because WP 1.11's verifier must format values exactly the same way. Its tests are unit tests.
- First container run pulls the SQL Server 2022 image (~10 minutes on a cold machine); later runs start in seconds.
- Two contract renames from the plan: `Index` → `TableIndex` (it collided with `System.Index` under implicit usings) and the dependency tuple → `ObjectDependency` record (System.Text.Json does not serialize tuples). `Sequence` also carries `CurrentValue` for WP 1.10's `setval`.
- Readers return `SourceReadResult` (database + reader diagnostics), an addition to the plan's contracts.
- SQL Server stores defaults and checks in its own normalized form: `((1))`, `([qty]>(0))`, `([email] like '%@%')`. WP 1.6 parses these, so it must accept the extra parentheses and bracketed names.
- Constraint names SQL Server generates (`PK__…`, `FK__…`, `CK__…`) are null in the model (contract change: `PrimaryKey`/`UniqueConstraint`/`ForeignKey`/`CheckConstraint.Name` are `string?`). The DDL translator (WP 1.8) must name those constraints the way PostgreSQL does (`<table>_pkey`, `<table>_<cols>_fkey`, …).
- The script reader cannot know a computed column's type (SQL Server derives it); it records `SqlServerType("computed")`. WP 1.8 needs a type for a generated column: from the catalog it has one, from scripts it must come from WP 2.1's type inference — until then such columns need a `TypeOverrides` entry or are reported.
- `NameMapper` adds `Type(ObjectName)` beside the plan's methods: SQL Server keeps types in their own namespace, PostgreSQL in the relations' one, so a type and a table of the same name collide.
- Quoting covers reserved, type/function-name and column-name keywords (catcodes R, T, C): over-quoting a lower-case name is harmless (it is the same identifier).
- `vector(n)` is modelled as `SqlServerType("vector", Length: n)` (`Precision: 16` for float16). On SQL Server 2025 the catalog reader reads `sys.columns.vector_dimensions` and `vector_base_type_desc` (`TYPE_NAME` says `varbinary`, `max_length` is 4·n + 8); the data copier reads a vector as its JSON array text and writes pgvector's binary form (WP 4.37).
- Established on both engines: CAST(decimal|float AS int) truncates in SQL Server and rounds in PostgreSQL (→ trunc()); CAST(money AS int) rounds in both; ROUND(float, n) differs for binary halves (S2P3012). Keep these in WP 2.2's FunctionMap.
- The expression half of `PgWriter` landed in WP 1.6 (golden tests need to print expressions); WP 1.7 adds the DDL half. `ScriptDomTypes` is a source file linked into SqlServer and Translation (neither may reference the other).
- Golden files are copied to the test output at build: after `SQL2PG_UPDATE_GOLDEN=1` creates a new expected file, rebuild before the normal run.
- Translation produces `TranslatedObject` (PgAst statements); `Postgres.SchemaConverter` writes them to text to make `ConvertedObject` — the writer lives in Postgres, which depends on Translation.
- A table with an untranslatable part (a default, a check, a computed column) is still valid DDL with that part commented out. WP 1.9's applier should apply Manual objects in the Tables/Constraints/Indexes/ForeignKeys phases (skipping them would break every foreign key pointing at the table) and skip Manual Code/Triggers objects by default — a deviation from the plan's `--apply-manual` default, to confirm with the maintainer.
- Disabled constraints are created NOT VALID with S2P2013 (PostgreSQL still enforces them for new rows); untrusted-but-enabled ones get S2P2004 (Info). The plan had one code for both.
- A computed column read from a script gets its type inferred from the expression (S2P2010) or, failing that, S2P2007 (Error).
- The catalog reader clamps decimal sequence bounds to bigint (a decimal(38,0) sequence would overflow the read).
- The script reader now reads CREATE SPATIAL/XML/FULLTEXT INDEX.
- PostgreSQL rounds a 7th fractional digit half to even (checked on 17: .0000005→0, .0000015→2, .0000025→2), not half away from zero as the plan guessed; the copier rounds the same way because binary COPY would truncate.
- `Sequence.CurrentValue` is now `last_used_value` (null when the sequence was never used), so setval is only issued for sequences that handed out values.
- PostGIS EWKB and pgvector binary writes are implemented and unit-tested at the byte level. The PostGIS path now runs against postgis/postgis in the container tests and the corpus (WP 4.8); pgvector's still runs against no server.
- decimal/numeric values beyond System.Decimal's 28–29 digits fail the table's copy (SqlDataReader.GetDecimal overflows) with S2P7003; reading SqlDecimal into a BigInteger-scaled numeric would fix it.
- `--recreate` (drop and recreate the target) is on `apply` and `migrate`; it is never the default.
- `migrate` exits 1 when the reader found something a person must handle (an encrypted module) even if everything else succeeded.
- WideWorldImportersDW's restore once failed inside SQL Server recovery (internal error 0x82000007) right after WideWorldImporters was restored into the same container; it passed on the rerun and in four other runs. If it recurs, restore each corpus database into a fresh container or raise the container's memory.
  - Update 2026-12-10: it did recur, in 16 of the last 30 failed CI jobs (WideWorldImportersDW, or WideWorldImporters_DataLoad for the data-load simulation, always after WideWorldImporters, all three with memory-optimized tables; SQL Server error 41316). `CorpusSource.RestoreAsync` now writes SQL Server's error log to the test output on that error, frees its caches (`CHECKPOINT`, `DBCC DROPCLEANBUFFERS`, `DBCC FREESYSTEMCACHE`), drops the half-restored database and restores once more. Its log, read in a local check of that path, shows SQL Server upgrading the restored database's in-memory engine (XTP 2.9 to 2.11) in the background after the restore reports success; a restore that starts while that upgrade runs is the suspect, not confirmed.
- The S2P3001 errors left in the corpus (WideWorldImporters 35, WideWorldImportersDW 8, AdventureWorks 6, pubs 4) are expressions WP 2.2 should cover first: NEXT VALUE FOR in defaults, LIKE with [ ] character classes, CONVERT with styles, user-defined functions in computed columns.
- Corpus view typing (WP 2.1): AdventureWorks 163/258 view columns typed (the rest are xml .value()/.query() results), AdventureWorksDW 59/59, Northwind 102/102, WideWorldImporters 32/32, pubs 6/6.
- Unqualified names in a module resolve in the module's schema first, then dbo (a heuristic that matches the usual case; SQL Server's own rule depends on the owner's default schema).
- The Compat phase now comes before Tables (file 03-compat.sql; tables are 05-tables.sql): a default or computed column may call a helper, and PostgreSQL checks it exists at CREATE TABLE.
- Differences no translation fixes, found by the both-engines grid: string comparison, REPLACE and CHARINDEX follow the column's collation (SQL Server's defaults are case-insensitive; PostgreSQL's are not), and ORDER BY on text follows each server's collation (PostgreSQL's linguistic collations ignore leading spaces). Decimal division keeps more digits in PostgreSQL than SQL Server's result-scale rules give. CONCAT and implicit date-to-string conversions format datetimes differently.
- In generated columns, CONCAT of strings and numbers becomes coalesce(x, '') || …; concat(), to_char() and the TRY_CAST helpers are not immutable, so columns using them are held back (S2P2009).
- Not translated yet (diagnostics say so): UPDATE/DELETE with the target inside an outer join, DML with TOP, FOR XML other than PATH('') concatenation, FOR JSON AUTO over joins, OUTPUT INTO together with a plain OUTPUT.
- CI flake, seen once (4c8de00, `containers (17)` only, the job started at 23:59:53 UTC): the data-load simulation on PostgreSQL raised WideWorldImporters' own trigger error "[ValidFrom] must be updated when simulating data loads", so every DataLoadSimulation test failed in setup. The other four versions passed on the same commit. The translated trigger tests `UPDATE([ValidFrom])` by comparing old and new values; if the simulation ever writes the value a row already has (a clock that does not move between two writes, say), SQL Server's UPDATE() is still true and PostgreSQL's comparison is not. Look at the translated trigger if it recurs.
- SqlClient 7.1 and Npgsql 10 with json and vector, probed for WP A.17: SqlClient's `GetValue` on a vector column gives a `SqlVector<float>` and on json a string; a NULL vector read back has `IsNull` and keeps its length; `SqlVector<T>.Null` is null (no instance) and `SqlVector<T>` is not `INullable` (`SqlJson` is); `new SqlJson("{bad")` throws `JsonReaderException`. Npgsql without a pgvector plugin writes a vector parameter as text with `NpgsqlDbType.Unknown` or as `real[]` (pgvector's assignment cast), and reads it only with `UnknownResultTypeList` / `AllResultTypesAreUnknown` (text such as `[1,2.5,-3]`); `GetFieldType`, `GetValue`, `GetString` and `GetFieldValue<byte[]>` throw, even on a prepared command.
- EF Core 10.0.15 and `Pgvector.EntityFrameworkCore` 0.3.0, probed for WP A.19: with a value converter to `Vector`, a distance method's other operand has no type mapping unless it is a `Vector` itself (`x.ToVector()`; passing the model type throws "does not have a type mapping assigned"); a constant `Vector` (`new Vector(new float[] { … })` with nothing captured) is written into the SQL unquoted (42601), so it needs `EF.Parameter`. SQL Server's `dot` distance is the negative dot product, as pgvector's `<#>`. SqlClient's Dapper refuses a `SqlVector` parameter and reads a result property. `Pgvector.Dapper` 0.3.1 depends on `System.Data.SqlClient` 4.8.6.
- Npgsql 10.0.3 with Pgvector 0.3.2, probed for WP A.18: `NpgsqlConnection.GlobalTypeMapper` is `[Obsolete]` (CS0618) but `GlobalTypeMapper.UseVector()` works for every data source built after it (`new NpgsqlConnection(cs)`, `NpgsqlDataSource.Create`, an `NpgsqlDataSourceBuilder` that does not call `UseVector` itself); a data source built before it never reads vectors (Npgsql keeps one per connection string, made when a connection gets the string: a connection constructed before the registration and opened after it cannot write a `Vector`), not after `ClearAllPools` nor `ReloadTypes`; calling it three times is harmless. Then `GetFieldType` is `Pgvector.Vector`, `GetValue` and `GetFieldValue<Vector>` give a `Vector`, `GetFieldValue<float[]>` and `<ReadOnlyMemory<float>>` throw, and `GetDataTypeName` is `public.vector`; `GetColumnSchema` and `GetSchemaTable` give no dimension (ColumnSize -1), so a NULL's length is unknown. A `Vector` parameter is written when its type is inferred, with `DataTypeName = "vector"`, or with `DbType.Object` (in the constructor; `DbType.Object` set after an `NpgsqlDbType` keeps that type), and compares with a vector column without a cast (a `float[]` gives `operator does not exist: vector <-> real[]`); `NpgsqlDbType.Unknown` and `Array | Real` refuse a `Vector`. `NpgsqlParameterCollection.Add` has no `DbType` overload; `NpgsqlParameter`'s constructors do. VB ignores `[ModuleInitializer]` (warning BC42381); VB modules can be `Partial`, with partial methods. `Pgvector.Dapper` 0.3.1 depends on `System.Data.SqlClient` 4.8.6, and `Pgvector.EntityFrameworkCore` 0.3.0 on `Npgsql.EntityFrameworkCore.PostgreSQL` 9.0.1 or later. All three Pgvector packages are MIT.
- SQL Server 2025 (17.0, compatibility level 170) as a source, probed for WP 4.37: `json` reports TYPE_NAME json, `vector` reports varbinary (the user type is vector; `max_length` is 4·n + 8); json is stored compact, keeps key order and the first of two equal keys, and refuses a bare scalar; `||` gives NULL for NULL and refuses int || int; `REGEXP_*` are RE2 (case-sensitive under a CI collation, `.` without newline unless `s`, `[^a]` with one); `EDIT_DISTANCE` is the optimal string alignment distance and follows the collation (refusing `SQL_` collations); `TOP … WITH APPROXIMATE`, `ORDER BY ALL` and float16 vectors need preview features or do not parse on 2025 itself.
- The compile scan and the agreement harness share one migration per corpus database per test run (`CorpusMigration.DefaultAsync`); its PostgreSQL database is dropped with the container.
- An INSERT that leaves out a `rowversion` column fails on PostgreSQL (the column is a NOT NULL bytea with no default, S2P1103). Stage 3's trigger work should give it a default or a trigger.
- `Module` has `IsIndexed` (an indexed view), read from sys.indexes by the catalog reader and from CREATE CLUSTERED INDEX by the script reader.
- WP 3.2 departs from the plan in two places. `SELECT @v = … FROM …` that may return several rows is a FOR loop over the rows rather than `LIMIT 1`: the loop keeps SQL Server's last-row and no-rows behaviour exactly, and S2P5002 now warns only when there is no ORDER BY. The @@ROWCOUNT and identity helpers are `sql2pg_rowcount` and `sql2pg_identity`, not `v_rowcount` and `v_scope_identity`, which a T-SQL variable `@rowcount` would collide with.
- Established on SQL Server: PRINT and RAISERROR send an empty message (`PRINT ''`, `PRINT NULL`) as a single space; PRINT, RAISERROR and SET options reset @@ROWCOUNT to 0; SET @v = … sets it to 1.
- WP 3.4 departs from the plan in these places:
  - The refcursor parameters are `result_set`, or `result_set_1`, `result_set_2`, … when there
    are several. The plan wrote `<name>_rs`.
  - A single result set can sit anywhere in a procedure that becomes a function, not only at
    the end: `RETURN QUERY` adds the rows and carries on, as SQL Server does. Three more things
    keep it a procedure: a status code (a function with `RETURNS TABLE` cannot have INOUT
    parameters), `COMMIT`/`ROLLBACK`, and a result set inside a loop.
  - OUTPUT parameters get `DEFAULT NULL`, so a caller need not pass them.
  - Two codes are added: S2P5026 (BEGIN TRAN dropped, Info) and S2P5027 (EXEC of an unknown
    procedure, Error).
  - In `sql2pg translate`, transaction statements outside a DO block become `BEGIN`, `COMMIT`,
    `ROLLBACK`, `SAVEPOINT` and `ROLLBACK TO SAVEPOINT`.
- Established on PostgreSQL 18:
  - `RETURN QUERY` needs each column's type to match `RETURNS TABLE` exactly. The type
    modifiers are dropped from both, so each column is cast to the bare type (`varchar`,
    `numeric`, and `bpchar` for char).
  - `OPEN result_set FOR …` works on an INOUT refcursor parameter, and a CALL from PL/pgSQL
    can pass it on to another procedure.
  - A function may CALL a procedure that does not commit.
- Not translated yet in procedures: rows returned by DML with `OUTPUT` (S2P0206); a result set
  inside a loop; any statement other than a result set under `SET ROWCOUNT n`; `SET ROWCOUNT`
  inside IF/WHILE or with a variable; `INSERT … EXEC` of a procedure that returns cursors
  (S2P4003).
- WP 3.5 departs from the plan in these places:
  - `ON COMMIT PRESERVE ROWS` is not written, since it is PostgreSQL's default.
  - A temp table named like a real table is not renamed `tmp_…`. References to real tables are
    always schema-qualified, so a temp table cannot hide one.
  - A table variable is `tv_<routine>_<name>`, not `tv_<name>`. Nested procedures often declare
    table variables with the same name (`@t`, `@result`); with one name per session, the
    callee's `DROP TABLE IF EXISTS` would remove the caller's. Scripts use `tv_<name>`.
  - A table variable is created at the start of the body, not where its DECLARE is: T-SQL
    declares it once, so one declared inside a loop keeps its rows across iterations. A
    function's table variables are `ON COMMIT DROP`, as WP 3.3's return table is.
  - A procedure that returns refcursors does not drop its temp tables at the end: the cursors
    read them after the procedure has returned. They go at the next call or the end of the
    session.
  - `OUTPUT … INTO` works into any table, not only table variables. The CTE gets a column list
    (`sql2pg_output (c1, …)`), so unnamed or repeated OUTPUT columns are fine.
  - After a `ROLLBACK`, each table variable is created again when the rollback removed it.
  - Four codes are added: S2P5030 (global temp table), S2P5031 (ROLLBACK with table variables),
    S2P5032 (a callee creates a temp table of the caller's name) and S2P5033 (FOREIGN KEY on a
    temp table dropped).
  - Also done: `TRUNCATE TABLE` (with `RESTART IDENTITY`), `CREATE INDEX` and `DROP TABLE` on
    temp tables, `OBJECT_ID('tempdb..#t')`, and in `sql2pg translate` a batch with table
    variables but no other procedural code stays plain SQL rather than a DO block.
- Established on SQL Server 2022:
  - `SCOPE_IDENTITY()` and `@@IDENTITY` follow inserts into temp tables and table variables.
  - An `INSERT` of one or more rows into a table without an identity column sets both to NULL.
    An `INSERT` of no rows leaves them as they were. WP 3.2 had both wrong: it kept the value
    in the first case and set NULL in the second. Both are fixed.
  - A table variable keeps its rows when the transaction is rolled back.
- Established on PostgreSQL 18:
  - `DROP TABLE` fails ("being used by active queries in this session") on a table that an open
    cursor reads.
  - `MERGE … RETURNING` can be a data-modifying CTE.
  - `to_regclass('pg_temp.t')` finds the session's temp table.
  - `CREATE INDEX ON t (…)` without a name works.
- Not translated yet for temp tables and table variables:
  - `ALTER TABLE` on a temp table, and computed columns in one (S2P0206).
  - Under `CaseInsensitive = IcuCollation`, a temp table's text columns get the default
    collation, not `sql2pg_ci`.
  - S2P5032 looks only at procedures called directly, not further down the call chain.
  - A table variable declared after a `ROLLBACK` in the text is not created again after it.
  - A table variable makes a function `VOLATILE` and needs a writable transaction, so such a
    function fails in a read-only transaction or on a standby.
- Seen while testing WP 3.5, from WP 3.4: `BEGIN TRAN` is dropped, so a `ROLLBACK` in a
  procedure called outside a transaction also undoes what the procedure did before
  `BEGIN TRAN`. SQL Server had already committed that work. Resolved in WP 3.6: `BEGIN TRAN`
  is now `COMMIT`.
- WP 3.6 departs from the plan in these places:
  - The error helpers are `sql2pg_error_message`, `sql2pg_error_number` and so on (`_2`, `_3`
    for nested CATCH blocks), not `v_error_*`, which a T-SQL `@error_message` would collide
    with. ERROR_STATE() is 1, as THROW's state is not carried.
  - ERROR_PROCEDURE() is the schema-qualified name: SQL Server 2022 returns `dbo.p`.
  - The plan made every COMMIT/ROLLBACK in a TRY an error (S2P5042). The common patterns are
    translated instead:
    - `BEGIN TRAN` in a TRY commits before the block.
    - A `COMMIT` ending the TRY runs after the block.
    - The handler keeps its `ROLLBACK`.
    - `XACT_STATE()` and `@@TRANCOUNT` in CATCH are constants that say whether a `BEGIN TRAN`
      may have run.
  - `BEGIN TRAN` becomes `COMMIT` everywhere in a routine (it was dropped in WP 3.4).
  - Two codes are added: S2P5043 (ERROR_*() outside CATCH) and S2P5044 (a TRY that changes data
    outside a transaction, which PostgreSQL undoes whole).
- Established on PostgreSQL 18:
  - `COMMIT` inside a block with an exception handler fails ("cannot commit while a
    subtransaction is active"), and so does a CALL of a committing procedure from one ("invalid
    transaction termination").
  - `COMMIT` and `ROLLBACK` inside the handler itself work, and `RAISE;` after a `ROLLBACK` in
    the handler still re-raises the error.
  - Local variables keep the values the TRY gave them when the block rolls back.
  - `GET STACKED DIAGNOSTICS … PG_EXCEPTION_DETAIL` is an empty string for errors without a
    detail.
- Established on SQL Server 2022: ERROR_NUMBER() is 8134 for division by zero, 2627 for a unique
  violation, 547 for a check violation, 245 for a failed conversion and 50000 for RAISERROR with
  a message. ERROR_PROCEDURE() is schema-qualified.
- Not translated yet in TRY … CATCH:
  - COMMIT/ROLLBACK in the middle of a TRY, or EXEC of a committing procedure inside one
    (S2P5042).
  - A TRY that changes data outside a transaction loses the changes that SQL Server would keep
    (S2P5044, Warning only).
  - ERROR_*() in a procedure called from a caller's CATCH is NULL (S2P5043, Warning).
    AdventureWorks' uspLogError and uspPrintError do this. Passing the error on through
    transaction-local settings (`set_config('sql2pg.error_number', …, true)` in each handler) would
    fix it.
  - The message text of errors PostgreSQL raises (PostgreSQL's wording).
- WP 3.7 departs from the plan in these places:
  - The FOR loop reads into helper variables (`sql2pg_fetch1`, …) and copies them into the T-SQL
    variables, rather than reading `r.a` from a record.
  - FETCH reads into the same helpers, and assigns the T-SQL variables only when a row came back.
  - Cursors are unbound `refcursor` variables `cur_<name>`, opened with the query, not
    `DECLARE c CURSOR FOR` in the declaration section. PostgreSQL then names each portal itself,
    so the same cursor name in nested procedures does not clash.
  - S2P5050 is reported only for cursors declared `GLOBAL` explicitly. SQL Server's own default
    is GLOBAL, through the database option, but undeclared cursors are used locally in practice.
- Established on PostgreSQL 18:
  - A FOR loop over no rows, and a FETCH past the last row, set their target variables to NULL.
  - `WHERE CURRENT OF` works with a refcursor variable.
  - A refcursor variable can be opened again after CLOSE.
- Not translated yet for cursors:
  - `FETCH` without `INTO`, which returns the row as a result set.
  - `@@CURSOR_ROWS` and `CURSOR_STATUS()`.
  - Cursor OUTPUT parameters (`CURSOR VARYING OUTPUT`).
  - `DEALLOCATE` without `CLOSE` before a cursor is opened again.
  - The sensitivity of DYNAMIC and KEYSET cursors (PostgreSQL's see the rows as at OPEN).
- WP 3.8 departs from the plan in these places:
  - A string in a variable (`SET @sql = …; EXEC (@sql)`, the usual corpus form) is followed back
    to the assignment that last set it. The plan looked only at the EXEC's own argument.
  - Values between quotes use `%L`, and other spliced pieces `%s`, with positional specifiers
    (`%2$L`). The translation can move pieces, for example `TOP` becomes `LIMIT` at the end.
  - Names from QUOTENAME are mapped at run time: lower case and the schema map. NameStyle
    SnakeCase reports S2P5060 for them.
  - Rows from dynamic SQL are a result set (OPEN … FOR EXECUTE); a SELECT into OUTPUT parameters
    is EXECUTE … INTO.
  - Two codes are added: S2P5061 (a name mapped at run time, Info) and S2P5062 (text spliced as it
    stands, Warning).
- Established on PostgreSQL 18:
  - `EXECUTE` with `USING` runs a string holding several statements.
  - `format()` arguments can be numbered (`%1$I`).
- Established on both engines: a value with a quote spliced between quotes breaks SQL Server's
  dynamic SQL (a syntax error). PostgreSQL's `%L` quotes it and the query runs.
- Not translated yet for dynamic SQL:
  - DDL and control flow inside the string (most of WideWorldImporters' dynamic SQL builds
    triggers, sequences and security policies).
  - A string built with `+=` or in a loop.
  - EXEC of a procedure inside the string.
  - `EXEC (…) AT linked_server`.
  - In `sql2pg translate`, a dynamic SELECT at the top of a script (it goes to a DO block, which
    returns no rows).
- WP 3.9 departs from the plan in these places:
  - Each event gets its own trigger function, not one function behind several triggers. The
    pseudo-table an event lacks is an empty query of the table (`SELECT * FROM t WHERE false`).
    A single function would fail on a statement that names `deleted` in an INSERT firing.
  - `UPDATE(column)` compares the old and new values, joining `inserted` and `deleted` on the
    primary key. The plan had it always true. It is still S2P6001, a Warning, because
    `SET c = c` differs.
  - An INSTEAD OF trigger on a view takes any body, with `inserted` as `(SELECT NEW.*)`. The plan
    allowed a single DML statement only. A longer body reports S2P6003 as a Warning, not an
    Error.
- Established on PostgreSQL 18:
  - Transition tables need a single-event trigger.
  - A statement trigger fires for an UPDATE of no rows too, as SQL Server's does.
  - `(SELECT NEW.*) AS inserted` works in a row trigger on a view.
- Seen in the corpus with WP 3.9: all ten AdventureWorks triggers were Manual. Two are INSTEAD OF
  on tables (S2P6004). The other eight call `uspLogError`, which was Manual for testing
  `XACT_STATE()` outside CATCH (S2P5025). `XACT_STATE()` outside CATCH is now 1 (S2P5041, Info).
- Not translated yet for triggers:
  - `sp_settriggerorder` (only reported, S2P6006).
  - A trigger disabled in SQL Server (it is created enabled).
  - `UPDATE(column)` for `SET c = c`.
  - Triggers on tables that are not converted.
  - A trigger's reads of `@@ROWCOUNT` after its first statement follow the usual rules.
- WP 3.10:
  - Effort weights live in `DiagnosticCodes.Weight`: Info 0, Warning 1, Error 5. Overrides:
    encrypted and CLR objects 20, parse and internal errors 10, external references, dynamic SQL,
    INSTEAD OF on tables and DDL triggers 8, refcursor result sets and DDL in a routine 3, and a
    dependent's S2P0203 0.
  - The compile scan's `Untranslated` field groups the S2P0206 and S2P5060 messages by kind. Every
    S2P0206 left in the corpus was DDL in a routine; that is now S2P5070. WideWorldImporters'
    remaining items are ALTER TABLE SET SYSTEM_VERSIONING and dynamic DDL (triggers, security
    policies, roles); WideWorldImportersDW's are index and constraint changes around loads.
  - The agreement harness calls converted procedures. `pubs/32-proc-reptq3` is at 50: the CASE
    over a `char(12)` column keeps the trailing spaces in SQL Server (char to varchar), and
    PostgreSQL's bpchar to text conversion drops them. Four of the eight rows differ only by
    padding. The fix belongs in the expression translator: `rpad` a char(n) operand that a CASE
    or `+` turns into varchar. The semantic model also types that CASE as varchar(3), the
    literal's length; SQL Server's precedence rules give varchar(12).
  - AdventureWorks' `uspGetEmployeeManagers` and `uspGetManagerEmployees` are Manual (S2P3001,
    hierarchyid methods), so they are not in the agreement set.
- WP A.2 departs from the plan in one place: `SqlException` becomes `NpgsqlException`, not
  `PostgresException`. NpgsqlException is the base class, and like SqlException it also covers
  network and timeout errors. It has `SqlState` too (null for errors that are not PostgreSQL's).
- Not converted yet in application code: connection strings in `appsettings*.json` and
  `web.config`/`app.config`; `switch` on `SqlException.Number`; property patterns
  (`ex is SqlException { Number: 2627 }`).
- WP A.3 departs from the plan in these places:
  - The application idioms are in a `CommandTranslator` beside `ScriptTranslator`, not a
    parameters mode inside it. Its command never becomes a DO block; procedural SQL is S2P8012.
  - Without `--source`, SCOPE_IDENTITY reads `lastval()` (S2P8011, Warning) rather than being
    left alone.
  - A bare SUM of an int column is cast to integer as well as COUNT. The rule is whatever SQL
    Server types as int.
- Not translated yet in SQL in code: multi-line SQL is written back without the original's
  indentation; SQL held in resources, configuration or another file.
- WP A.4 departs from the plan in these places:
  - `ParameterDirection.Output` stays Output. Npgsql leaves Output parameters out of a CALL and
    reads the INOUT value back from the row, and the converted INOUT parameter defaults to NULL
    (WP 3.4). InputOutput fails in Npgsql when the code sets no value ("Parameter cannot be
    null").
  - The parameter names the code passes are renamed to the converted procedure's (lower case).
    Npgsql uses named notation with the names quoted exactly as given. The plan said names keep
    their T-SQL spelling.
- Established with Npgsql 10: `CommandType.StoredProcedure` issues
  `CALL name("Param" => $1, …)`, with each parameter name quoted as written in the code.
- Established with Dapper.Contrib 2.0.78 and Npgsql 10: Contrib's PostgreSQL adapter quotes
  property names in INSERT, UPDATE and DELETE, but not in Get, GetAll or the key comparison. So
  with lower-case converted names, PascalCase entities fail on Insert ("column "Name" … does
  not exist"). Contrib has no column mapping and no public way to add an adapter, so this is
  reported (S2P8030) rather than fixed.
- WP A.12 departs from its plan in one place: `datediff` gets a `nanosecond` branch (an old gap in
  the helper returned NULL for it, and the translator passes `nanosecond` on), so the T-SQL
  call is fixed too.
- WP A.11 departs from its plan in one place: an expression-bodied `OnModelCreating` (which WP A.6
  only reported) is given a block body, since the test's DbContext had one and the registration
  needs a statement.
- WP A.10 departs from its plan in one place: a `DataTable` given to `DynamicParameters.Add` is not
  wrapped, because SqlClient refuses it (below), so no working code passes one. It fixes WP A.4's
  procedure calls: `DynamicParameters` filled before the block the call is in (a `using` or `if`
  block) were not renamed to the procedure's parameters, so PostgreSQL found no procedure.
- WP A.9 departs from the plan's Stage A line (`SqlTypes` → S2P8007, Error):
  - The types are not reported: `System.Data.SqlTypes` is .NET's own (System.Data.Common), not
    SqlClient's, and works with Npgsql.
  - The `GetSql…` calls are not rewritten: `PostgresSqlTypes` declares them as extension methods on
    `IDataRecord`, so `reader.GetSqlString(0)` binds to them on an `NpgsqlDataReader` and the code
    stays as it is.
  - Parameter values are wrapped in every file that uses SqlTypes, whatever their type: the
    syntax cannot tell a SqlTypes value from another, and `PostgresSqlTypes.Value` passes other
    values through unchanged.
- WP A.8 departs from the plan (WP 4.5's application-code item) in these places:
  - No record class and no `MapComposite<T>`: the rows are sent as text of no type
    (`NpgsqlDbType.Unknown`), which the server reads as the routine's parameter type, so the code
    that fills the `DataTable` stays as it is.
  - Dapper's `AsTableValuedParameter` is still reported: Dapper sends every value with a type.
  - It fixes two faults in WP A.4's stored procedure calls that a TVP program showed:
    - a command declared in `using (var c = …) { }` took the whole method as its scope, so a later
      command of the same name had its parameters renamed twice and the converter failed on the
      file (S2P9001); the scope is now the using statement (`Using` block in VB);
    - a parameter built in a variable and added with `Parameters.Add(p)` was not renamed, so the
      CALL named it as written (`"Ids"`) and PostgreSQL found no such procedure.
- WP A.6 departs from the plan in these places:
  - `ToTable`, `HasColumnName`, `[Table]` and `[Column]` names are not rewritten one by one.
    The naming loop at the end of OnModelCreating lower-cases every name the model ends up with,
    explicit or by convention, so the explicit names need no edit.
  - The loop also gives `DateTime` properties without a column type
    `timestamp without time zone`. Npgsql's EF provider maps DateTime to timestamptz by default,
    and writing an unspecified-kind DateTime there fails.
  - `EF.Functions` methods are reported rather than mapped.
- Established with EF Core 10 and Npgsql's provider 10.0.3: a model named in lower case through
  `SetTableName`/`SetColumnName` at the end of OnModelCreating, with DateTime columns typed
  `timestamp without time zone`, works against the schema sql2pg converts (query, insert with a
  database default, update, FromSqlRaw, delete).
- WP 4.1 departs from the plan in these places:
  - `DROP INDEX` keeps the statement's own `IF EXISTS` rather than always adding it, so a
    missing index fails on both engines alike.
  - `NOCHECK`/`CHECK CONSTRAINT` need no pair in one routine. NOCHECK is `DROP CONSTRAINT IF
    EXISTS`, and CHECK adds the constraint back `NOT VALID` only when it is missing. So the
    pair works when two procedures split it (load procedures do), and unpaired statements
    translate too.
  - `REBUILD` is `IF to_regclass(index) IS NULL THEN CREATE INDEX … ELSE REINDEX`, instead of
    tracking a DISABLE in the same routine.
  - Added from the corpus: `ALTER TABLE … ADD`/`DROP CONSTRAINT` (keys, foreign keys, checks,
    defaults) and `DROP PROCEDURE`/`DROP FUNCTION` → `DROP ROUTINE`. WideWorldImportersDW's
    `Configuration_PopulateLargeSaleTable` drops its keys and indexes this way.
  - Left as S2P5070: the temporal-table statements (`SET (SYSTEM_VERSIONING …)`, `ADD`/`DROP
    PERIOD`, WP 4.2), and `DROP TRIGGER` of triggers the model does not have (WideWorldImporters
    creates them with dynamic SQL, so their tables are not known).
- WP 4.2 departs from the plan in these places:
  - Two triggers rather than one: `<table>_period` (BEFORE INSERT OR UPDATE) sets the period, and
    `<table>_history` (AFTER UPDATE OR DELETE) copies old rows. SQL Server switches the two
    separately (`SYSTEM_VERSIONING` and the period), and WideWorldImporters' load procedures
    switch both. The history copy is AFTER, so a row another BEFORE trigger cancels leaves no
    history.
  - `SYSTEM_VERSIONING = OFF` disables only the history trigger, and `DROP PERIOD` the period
    trigger. The plan had one trigger disabled for both.
  - The period start is the transaction start in UTC (`now() AT TIME ZONE 'UTC'`), and the end
    of time is `…23:59:59.999999` at the column's precision, so PostgreSQL does not round it
    into the year 10000.
  - Not done: `HIDDEN` period columns (they show in `SELECT *`), the data consistency check, and
    a script's history table that SQL Server names itself (reported).
- Established with SQL Server 2022: a procedure is compiled whole before it runs. So
  `DROP PERIOD` and `ADD PERIOD` cannot share one procedure, and a static write to a
  GENERATED ALWAYS column fails at CREATE PROCEDURE. Load procedures split them, and write the
  period with dynamic SQL. `SYSTEM_VERSIONING = ON` with `DATA_CONSISTENCY_CHECK` rejects a
  period start earlier than the history's latest end.
- WP 4.3 departs from the plan in these places:
  - Everything goes through `XMLTABLE`, not `xpath()`. `value()` is a column of the target type,
    which gives the string value of the node (entities decoded, mixed content joined) and NULL
    when it is missing, as SQL Server does. A `nodes()` row is read from `'/*'` so relative paths
    start at the element. `xpath()` would read every path from the document node and return the
    node's markup rather than its value.
  - XML indexes stay S2P2003 (not created); no expression index is derived from the paths.
  - An absolute path under a `nodes()` row reads from that element as the root. This is correct
    for nodes of the root element (all of AdventureWorks), not for deeper ones.
- Established with SQL Server 2022 and PostgreSQL 18:
  - On untyped xml, SQL Server requires a static singleton in `value()`, so `(a)[1]/b` fails;
    with a schema collection, as AdventureWorks has, it passes.
  - PostgreSQL rejects `XMLNAMESPACES(DEFAULT …)`, and errors in XMLTABLE when a non-xml column
    path returns more than one node.
  - PostgreSQL converts a CAST of a literal while planning, so even a CASE branch that is not
    taken fails on a bad literal. Casting through text avoids it.
  - From text with a date style, SQL Server reads `yyyymmdd` always. For datetime and
    smalldatetime it reads `yyyy-a-b` in the style's month/day order (`2000-06-01` is 6 January
    under 103). For date and datetime2 it reads ISO 8601 with `T`, and rejects `yyyy-mm-dd`
    under styles 1, 101, 103, 104 and 110.
- WP 4.4 departs from the plan in these places:
  - The sort key is a `bigint[]`: each level's numbers, then a sentinel below any label. So array
    order is depth-first, and a dotted label (`1.1`) falls between `1` and `2` and after the
    subtree of `1`.
  - Not done: indexes on a hierarchyid column, `MIN`/`MAX`, and `ORDER BY` on an output alias
    still order the text (S2P1105 says so).
  - `GetDescendant` steps between the two children's labels (a's first number + 1 when there is
    room, otherwise one level deeper). All 15 grid pairs, dotted and negative ones included,
    match SQL Server 2022.
- Established with PostgreSQL 18: a VIRTUAL generated column may not call a user-defined
  function (an SQL function in mssql_compat included), so such a column is created STORED.
- WP 4.5 departs from the plan in these places:
  - Application code: `SqlDbType.Structured` is still reported (S2P8003), now with the call shape
    the converted routine needs (`MapComposite<T>` and a `T[]`). The plan's generated record
    class and rewritten `DataTable` code are not done: the code that fills a `DataTable` has no
    fixed shape to rewrite. The both-engines test shows the Npgsql call working against the
    converted procedure.
  - A script (not a routine) that declares a table-type variable and returns rows is still a DO
    block, which returns no rows (S2P5009).
  - Table-type keys, indexes, defaults and identity (SensorDataList's identity) are not kept in
    the composite type; callers supply every value.
- Established with PostgreSQL 18: a CALL argument may not be a subquery, so an array built
  with `ARRAY(SELECT …)` goes through a variable first.
- WP 4.6 departs from the plan in these places:
  - `JSON_MODIFY` is an mssql_compat helper over `json`, not `jsonb_set`. jsonb would reorder
    members (by length, then name) and reformat numbers; SQL Server keeps both, and appends a new
    member at the end.
  - `OPENJSON … WITH` is one `json_array_elements` with a `#>` path per column, not
    `jsonb_to_recordset`. A column of a scalar type is NULL when its path holds an object or
    array, as in SQL Server.
- Established with SQL Server 2022, for FOR JSON AUTO and JSON_MODIFY:
  - FOR JSON AUTO nests tables in the order their first column appears in the select list. A
    later column of an earlier table still goes to that table's level, and an expression joins
    the level of the column before it.
  - An unaliased table is keyed by its name as written (`dbo.City`).
  - The deepest level keeps every row.
  - A JSON_MODIFY result used directly as the new value goes in as JSON; the same text through a
    variable goes in as a string.
- WP 4.7 departs from the plan in these places:
  - The index is one GIN index with a `to_tsvector` expression per column, not one expression
    over the columns concatenated. SQL Server matches a search condition within one column
    (`CONTAINS(*, '"red" AND "fox"')` finds nothing when the words are in different columns), and
    a multicolumn GIN index serves a search of any subset of its columns.
  - The condition is parsed at run time by `mssql_compat.contains_query`, not at conversion time:
    AdventureWorks' `uspSearchCandidateResumes` passes it in a variable. The helper rewrites it in
    `to_tsquery`'s syntax and lets `to_tsquery` stem and drop stop words. It is IMMUTABLE, so a
    constant is folded while planning; a variable goes in a scalar subquery, worked out once.
  - FREETEXT is `freetext_query`: any of the stemmed words (`|`), not `websearch_to_tsquery`,
    which needs all of them.
  - `NEAR` with more than two terms checks each neighbouring pair; a distance over 100 is AND.
  - `SERVERPROPERTY('LCID')` is translated (as `default_text_search_config`'s LCID), ahead of WP
    4.10, because `uspSearchCandidateResumes` uses it.
  - Not done: full-text indexes on indexed views, `PROPERTY()` searches, `ALTER FULLTEXT INDEX`
    and `CREATE FULLTEXT INDEX` inside routines (S2P5070 as before), custom stoplists and the
    thesaurus. The corpus agreement queries do not cover full-text search: the corpus SQL Server
    is the stock image, without Full-Text Search.
- Established with SQL Server 2022 (with mssql-server-fts), for full-text search:
  - Multi-column CONTAINS needs every term in one column.
  - A prefix term works only in double quotes (`"moun*"`); `moun*` bare is the word itself.
  - A phrase is in order and adjacent; noise words in a phrase are skipped (`"the fox"` matches
    `fox`), but a noise word as an AND operand matches nothing.
  - `NEAR((a, b), n)` allows at most n words between, noise words counted, in either order unless
    TRUE. The generic `a NEAR b` / `a ~ b` matched at 21 words apart.
  - CONTAINS does not stem (`run` does not match `running`; FORMSOF(INFLECTIONAL, run) does);
    FREETEXT stems and matches any word.
  - `NOT` first, `OR NOT` and two bare words with no operator are syntax errors.
  - xml columns: element text and attribute values are indexed, tags are not. Hyphenated words
    are indexed whole only (`mail` does not match `e-mail`).
  - Ranks are integers from 0 to 1000; SERVERPROPERTY('LCID') is 1033 on the container.
  - The stock `mssql/server:2022` image has no Full-Text Search
    (`FULLTEXTSERVICEPROPERTY('IsFullTextInstalled')` = 0). The engine there is not a dpkg
    package, so installing `mssql-server-fts` brings `mssql-server` from Microsoft's repository
    along with it.
- Established with PostgreSQL 18:
  - An xml column cast to text is immutable and can be indexed; the parser skips tags, attribute
    values included. `xpath()` is not immutable.
  - `to_tsquery` drops stop words from phrases (`'the' <-> 'fox'` is `'fox'`) and from AND,
    keeping the distance (`fox <-> the <-> dog` is `fox <2> dog`). Stop words count as positions in
    `to_tsvector`, as noise words do in SQL Server's NEAR.
  - A function with `SET client_min_messages` is still folded while planning when its arguments
    are constants.
- WP 4.8 departs from the plan in these places:
  - More methods than the plan lists are mapped (the geometry set operations, envelope, centroid,
    convex hull, point accessors, `STGeometryType`, `STNumPoints` and others), each checked on both
    engines. Geography forms PostGIS has only for geometry stay S2P3030, as their results would be
    planar arithmetic on degrees.
  - Geography `STContains`/`STWithin` are `ST_Covers`/`ST_CoveredBy` (PostGIS has no geography
    ST_Contains); they differ on the boundary (S2P3031).
  - The PostGIS data copy had three faults that only a real server showed, now fixed: values read
    out of column order under sequential access, SRID 0 written with the SRID flag, and the
    verifier reading PostGIS types through Npgsql (now `ST_AsEWKB`). The catalog reader also gave
    spatial and xml indexes no columns.
  - Not done: the corpus agreement queries do not run with postgis (the harness uses the shared
    stock PostgreSQL); `MakeValid`/`Reduce`/set operations on geography; CAST of a spatial value
    to a string.
- Established with SQL Server 2022 and PostGIS 3.6 on PostgreSQL 18, for spatial values:
  - Geography distances, lengths and areas agree to about 1e-7 relative (polygon area 5e-7): both
    compute on the WGS 84 ellipsoid. `ST_Distance(…, false)` (the sphere) is 2.5e-4 off.
  - SQL Server writes WKT as `POINT (x y)` with `, ` between coordinates, drops Z and M in
    STAsText, prints up to 17 significant digits and `1E-07`; PostGIS writes `POINT(x y)`, keeps Z
    (`POINT Z (…)`), prints 15 significant digits and `0.0000001`.
  - STLength of a polygon is its perimeter (ST_Length gives 0); STCentroid is NULL for points
    and lines; STEnvelope's ring is counter-clockwise from the lower-left corner, ST_Envelope's
    clockwise.
  - STBuffer around a point is a 129-point circle, which is `ST_Buffer(…, 'quad_segs=32')` to
    1e-14 in area. Buffers of lines differ by about 2e-5, geography buffers by about 7e-4.
  - STGeometryType names are ST_GeometryType's without `ST_` (`Polygon`, `LineString`).
  - SQL Server keeps a geography longitude one ulp past 180 (WideWorldImporters' borders of
    countries 73 and 177 have 180.00000000000003); PostGIS geography stores it as 180. The copier
    writes such values (within 1e-10 of ±180/±90) as the limit, so they verify.
  - PostGIS stores SRID 0 without the EWKB SRID flag; `ST_AsEWKB` has no geography form.
  - SQL Server returns NULL for a method on values with different SRIDs; PostGIS raises an error.
- WP 4.9 departs from the plan in these places:
  - The padding is `rpad(x, n)`, not `rpad(x::text, n)` (rpad takes text, and bpchar converts).
    Comparisons drop it at the end of an operand, and through UPPER, LOWER, LTRIM, LEFT and
    SUBSTRING, whose results end where their input does. Where padding stays inside an operand
    (RIGHT, REPLACE, REVERSE), both sides are compared with rtrim, as SQL Server compares.
  - Not done: a char value assigned to a varchar variable, parameter or column, a UNION of char
    and varchar, and ISNULL(char(3), 'longer') (SQL Server truncates to the first argument's
    length) still lose or keep the wrong padding. Non-Unicode LIKE on varchar values with trailing
    spaces is not changed either.
- Established with SQL Server 2022, for char values:
  - A char(n) value keeps its trailing spaces wherever it becomes a string: CASE/IIF/COALESCE with
    a varchar branch, `+`, CAST/CONVERT to varchar, UPPER, LEFT, RIGHT, SUBSTRING, REPLACE, LTRIM,
    CONCAT, STRING_AGG, assignment to a varchar variable, UNION with varchar. `=` and LEN ignore
    them; DATALENGTH counts them.
  - Strings of different types combine to the Unicode type if any is Unicode, the varying type if
    any is varying, and the longest length (nchar(5) with varchar(10) is nvarchar(10)).
  - Non-Unicode LIKE lets the value's trailing spaces be left off, any number of them, for char
    and varchar ('ab    ' matches 'ab', 'ab_', '______', not '_______'). Unicode LIKE (nchar,
    nvarchar, or an N'' pattern) counts them, as PostgreSQL's LIKE on bpchar does. A pattern's own
    trailing spaces always count.
  - SQL_VARIANT_PROPERTY of `CASE WHEN 1 = 1 …` reports the folded branch's type, not the CASE's.
- Established with PostgreSQL 18: bpchar keeps its padding on output, in LIKE and in concat(),
  and drops it when it becomes text (`||`, casts, string functions).
- WP 4.10 departs from the plan in these places:
  - Catalog views are not mapped to pg_catalog joins one query at a time. They become views in
    mssql_compat over a table the converter fills with every object's SQL Server and PostgreSQL
    names (and a column's SQL Server type), so the views give SQL Server's names and code that
    compares names, from literals or variables, keeps working without a name mapping in the query.
  - `sp_rename`, `sp_help`, `sp_columns` and `sp_tables` are not translated (S2P5023 as before).
  - Not answered (S2P3043): sys.indexes, sys.index_columns, sys.foreign_keys, sys.types,
    sys.database_principals and the other catalog views; SERVERPROPERTY properties beyond those
    documented under S2P3044. Objects created after the conversion are not in the name table.
- Established with SQL Server 2022 and PostgreSQL 18, for the catalog:
  - A sequence that has never handed out a value reports its start value as current_value;
    pg_sequences.last_value is NULL then.
  - IS_ROLEMEMBER('db_owner') is 1 for the database owner (sa through dbo); pg_has_role on the
    database owner's oid gives the same for the PostgreSQL owner.
- WP 4.11 departs from the plan in these places:
  - `appSettings` values in web.config/app.config that are SQL Server connection strings are
    converted too, as JSON values outside `ConnectionStrings` are.
  - No both-engines test: the conversion is the one WP A.2's both-engines runs already exercise;
    the new part is finding the values in the files, which the golden files cover.
- WP 4.12 departs from the plan in these places:
  - The settings are session settings (`set_config(…, false)`), not transaction-local ones, and are
    published again after each COMMIT or ROLLBACK in the CATCH block. Established with PostgreSQL
    18: a ROLLBACK undoes a session-level set_config made in the rolled-back transaction too, and
    AdventureWorks' pattern rolls back before it calls uspLogError.
  - Only CATCH blocks that call code (EXEC, dynamic SQL, a function of the database) publish. A
    block that leaves by RETURN or by raising again leaves its error published.
- Established with SQL Server 2022: ERROR_PROCEDURE() in a procedure called from a CATCH block is
  the schema-qualified name of the procedure whose error is handled (dbo.Work), and ERROR_*() is
  NULL there again once the CATCH block has finished.
- WP 4.13 departs from the plan in these places:
  - The key is the row's ctid, not its primary key, so tables without one work too. ctid is
    unique per table and stable within a statement (a partitioned table repeats it across
    partitions; such a target is not handled specially).
  - An UPDATE whose target is in an outer join and whose SET reads the joined tables stays
    S2P4008 (Error).
  - PIVOT/UNPIVOT forms the translator does not take yet are unchanged: none were left in the
    corpus or the BACKLOG notes to measure against.
  - FOR XML AUTO over joins (nested elements), EXPLICIT and PATH names with `/` are not done.
- Established with SQL Server 2022, for FOR XML: `PATH` with no name is `PATH('row')`; NULL
  columns are left out in RAW, AUTO and PATH (as PostgreSQL's xmlattributes and xmlforest do); a
  bit is written 1 or 0; a FOR XML query with no rows returns NULL, also with ROOT.
- WP 4.14 departs from the plan in these places:
  - char columns are not indexed: their LIKE compares the column as text (WP 4.9), which an index
    on the column does not serve.
  - Only a literal pattern counts as a leading-wildcard search; `'%' + @x` built at run time does
    not (name the column with --trigram-index).
- Established with PostgreSQL 18: on a small table (20,000 short rows) the planner may scan the
  table for LIKE '%smith%' although the trigram index can serve it; with enable_seqscan off it
  uses a bitmap scan of the index.
- WP 4.15 departs from the plan in these places:
  - A job's procedure is synthesised as T-SQL (`CREATE PROCEDURE sql2pg_agent.[job] AS BEGIN …
    END`, a step that goes on after failing in TRY/CATCH) and converted like any other
    procedure, so step commands get the same translation and diagnostics.
  - "Go to step n" is not kept (S2P2024): the steps run in order.
  - Schedules are cron in UTC (or cron.timezone); SQL Server Agent ran them in the server's local
    time. Active start and end dates are not kept.
  - pg_cron installs and runs only in cron.database_name, so the target database must be that one.
- Established with SQL Server 2022 and PostgreSQL 18:
  - msdb's job tables can be filled with sp_add_job, sp_add_jobstep, sp_add_schedule and
    sp_attach_schedule while SQL Server Agent is not running, as in the container.
  - The PGDG package postgresql-18-cron installs into the postgres:18 image; the server needs
    shared_preload_libraries=pg_cron and cron.database_name at start. A build of that image once
    failed on an apt download and passed on the rerun; the test is skipped when it cannot be built.
- WP 4.16 departs from the plan in these places:
  - The rowversion mark is the database's @@DBTS before the pass, not the largest rowversion
    copied: a row changed while the pass runs is taken again next time, never missed.
  - Big tables are not split into key ranges for the incremental passes (the first pass is).
- Established with SQL Server 2022: change tracking reports a row inserted and then updated as
  one insert and a row deleted after a change as one delete, so the net change per key is what
  the sync applies; `ALTER DATABASE CURRENT SET CHANGE_TRACKING = ON` works from a user database.
- WP 4.17 departs from the plan in these places:
  - The plan's list (virtual generated columns, uuidv7, MERGE RETURNING, OLD/NEW in RETURNING,
    LIKE on nondeterministic collations) missed one 17-only form the shop tests use:
    `WHEN NOT MATCHED BY SOURCE`. Before 17 it runs as data-modifying CTEs (S2P4016).
  - `MERGE … OUTPUT` on 15 and 16 is reported (S2P4015), not rewritten: rebuilding RETURNING from
    separate UPDATE/INSERT/DELETE CTEs would change which WHEN clause takes a row.
  - The old row of an UPDATE's OUTPUT before 18 is a whole-row column of a self-joined copy,
    `(sql2pg_old.sql2pg_row).col`, so the copy hides none of the statement's unqualified columns.
  - `--target-version` was added to the CLI (it was a config-file setting only).
- Established with PostgreSQL 15, 17 and 18 (scratch containers):
  - With a nondeterministic ICU collation, 15–17 reject `LIKE` and the substring searches
    (`strpos`, `position`, `replace`, `split_part`, `string_to_array`): "nondeterministic
    collations are not supported for LIKE / substring searches". 18 accepts both. No version
    accepts `SIMILAR TO` or `~` ("… for regular expressions"), so `[a-c]` patterns on such a
    column failed on 18 too until this WP.
  - `lower(x COLLATE "default") LIKE lower(p)` and `… SIMILAR TO lower(p)` work on all four.
  - A data-modifying CTE on `MERGE` (`WITH d AS (DELETE …) MERGE …`) works on 15.
  - The official postgres images set `ENV PG_VERSION=16.16-1.pgdg13+1` (and `PG_MAJOR=16`). In
    the classic builder (Testcontainers, `DOCKER_BUILDKIT=0`) that overrides a Dockerfile
    `ARG PG_VERSION` after `FROM`, so `postgresql-${PG_VERSION}-cron` was not found; BuildKit
    builds had hidden it. The Agent-job test had been skipped wherever the image was not cached.
  - MERGE's `merge_action()` and `RETURNING` exist from 17; on 17 a deleted row's `RETURNING t.col`
    is the old value and an inserted row's the new one.
- WP 4.18 departs from the plan (written into it with this WP) in these places:
  - Dynamic `CREATE TABLE`, `CREATE TYPE … AS TABLE`, `DROP TYPE`, `ALTER DATABASE` and the
    in-memory OLTP forms stay S2P5060: in the corpus they occur only in
    `Configuration_EnableInMemory`, which also needs the server's data path and filegroups.
  - Security policies are converted only where procedures create them; the catalog reader does not
    read `sys.security_policies`.
  - `SESSION_CONTEXT`, `STRING_ESCAPE(…, 'json')` and `CONVERT` styles 6/7/106/107 were not in the
    WP's list; they blocked procedures that dynamic SQL creates, so they are in.
  - `DataLoadSimulation.Configuration_ApplyDataLoadSimulationProcedures` stays Manual: two of the
    21 routines it creates need `COMPRESS` (no core equivalent) and, without PostGIS, a spatial
    property.
- Found and fixed on the way:
  - A long `+` chain (60 pieces) is a deep tree; folding it recursively hit the depth guard, so
    the pieces are folded one by one.
  - Following dynamic SQL text back to its SET ignored assignments later in an enclosing `WHILE`.
  - Translated dynamic SQL with several statements was joined without semicolons, and dynamic SQL
    was always written for PostgreSQL 18 (WP 4.17 missed the writer's hard-coded version).
- Established with SQL Server 2022 and PostgreSQL 15–18:
  - SQL Server's row-level security filters `sa` too; PostgreSQL's does not apply to a superuser
    even with `FORCE ROW LEVEL SECURITY` (the test reads as an ordinary login role).
  - `to_json(text)::text` escapes as `STRING_ESCAPE(…, 'json')` does except for `/`, which only
    SQL Server writes as `\/` (tab, newline, backslash, quote, `NCHAR(1)` agree).
  - `to_char(…, 'Mon DD, YYYY')` and `'DD Mon YYYY'` give styles 107 and 106 under `us_english`.
- WP 4.19 departs from the recommendation it started from (NEXT_SESSION, written into the plan
  with this WP) in these places:
  - Audits, partitioning and in-memory were to keep their errors with a specific message. Most of
    those procedures test `SERVERPROPERTY(N'IsXTPSupported') = 0` first, which PostgreSQL answers
    with 0, so the branch that never runs is now a comment (S2P3046) and they convert; only the
    audit procedures, which query `sys.server_audits` outside any such check, keep their errors.
  - `sys.indexes` gets its own table, `mssql_compat.index_names`, rather than more kinds in
    `object_names`: an index has a table, a type and flags of its own.
  - `Configuration_ApplyFullTextIndexing` stays Manual: besides `sys.fulltext_*` it re-creates five
    search procedures the database already has, with full-text bodies, and the semantic model
    keeps one definition per name.
- Established with SQL Server 2022 and PostgreSQL 15–18:
  - The role procedures (create a role and add a member, each twice; remove the member; drop the
    role twice) give the same
    principals, memberships and messages on both engines, with a role name in mixed case with a
    space in it.
  - In the SQL Server 2022 test container `IsHadrEnabled` is 0 and `EngineEdition` is not 5, as
    the converter answers, so the both-engines test of feature checks uses those two.
  - PostgreSQL 16 lets a role be granted by more than one grantor, one `pg_auth_members` row
    each; `sys.database_role_members` lists each pair once.
- WP 4.20 departs from the recommendation it started from (NEXT_SESSION, written into the plan
  with this WP) in these places:
  - PostGIS on 19 was to be skipped until postgis/postgis has a 19 image. The tests build one
    instead (`Infrastructure/postgres-postgis/Dockerfile`, from PGDG's `postgresql-19-postgis-3`),
    so the spatial tests and the PostGIS corpus scans run on 19 too. When postgis/postgis
    publishes a 19 image, `Engines.PostGisImage` can use it.
  - Two fixes apply to every version, not only 19: `IGNORE NULLS`, which the converter dropped
    without a diagnostic, and included columns too wide for a btree row (S2P2026), which 19's lz4
    compression brought out.
- Established with SQL Server 2022 and PostgreSQL 15–19:
  - PostgreSQL 19's new keywords (`ignore`, `lsn`, `repack`, `respect`, `wait`) are unreserved,
    and 15–17 reserve nothing that 18 does not (`pg_get_keywords()` on each).
  - `LAG`/`LEAD(x, n, d) IGNORE NULLS`: SQL Server goes to the row n away, gives `d` only when
    that row is past the partition, and otherwise the first non-NULL value from there on, or
    NULL. PostgreSQL 19 counts n non-NULL rows and gives `d` when there are fewer (the
    standard's rule). They agree for `LAG`/`LEAD(x) IGNORE NULLS` and for `FIRST_VALUE`/
    `LAST_VALUE … IGNORE NULLS`. SQL Server 2022 accepts `IGNORE NULLS` on all four.
  - A 3800-character random ASCII value in an `INCLUDE` column fails the INSERT on PostgreSQL 18
    ("index row size 3816 exceeds btree version 4 maximum 2704"); SQL Server takes it.
  - PostgreSQL 19's `default_toast_compression` is lz4: AdventureWorks' `ProductReview.Comments`
    rows that pglz fit into `IX_ProductReview_ProductID_Name` on 18 do not fit on 19.
  - postgis/postgis has no 19 image (2026-11-20); PGDG has `postgresql-19-postgis-3` (3.7.0)
    and `postgresql-19-cron` (1.6.8).
- WP 4.21 departs from the recommendation it started from (NEXT_SESSION, written into the plan
  with this WP) in these places:
  - The candidates it named (`JSON_OBJECT`, `JSON_ARRAY`, `JSON_ARRAYAGG`'s properties) were not
    silent: the functions are reported (S2P3001). The drops were elsewhere: named windows, `TRIM`
    options, `TABLESAMPLE`, `WITH XMLNAMESPACES`, `EXEC … AS USER`, `ADD … DEFAULT` without
    `WITH VALUES`, HIDDEN / masked / encrypted columns (which the catalog reader never read), and
    `SET` in dynamic SQL.
  - Not covered, and on the reviewed list as such: `HISTORY_RETENTION_PERIOD` (PostgreSQL keeps
    the history rows) and typed `xml` (no schema validation).
- Established with SQL Server 2022 (compatibility 160) and PostgreSQL 15–19:
  - `WINDOW w AS (…)` with `OVER w` and `OVER (w ORDER BY …)`, and a window built on another
    (`running AS (byid ROWS …)`), give the same rows on both engines.
  - `TRIM(LEADING | TRAILING | BOTH chars FROM s)` agrees with `ltrim` / `rtrim` / `btrim`.
    ScriptDom reads `TRIM(LEADING FROM s)` as trimming the characters of a column named
    `leading` (reported as an unresolved column).
  - `TABLESAMPLE (100 PERCENT)` reads every row on both.
  - `ALTER TABLE … ADD c int NULL DEFAULT 0` leaves the existing rows NULL in SQL Server; with
    `WITH VALUES` they get the default; PostgreSQL's `ADD COLUMN … DEFAULT` always fills them.
  - `sys.masked_columns.masking_function` is the function as written (`email()`); the period
    columns of `GENERATED ALWAYS AS ROW START HIDDEN` have `is_hidden = 1`.
  - The TSql160 parser rejects SQL Server 2025's `TOP … WITH APPROXIMATE`, `FETCH … WITH
    APPROXIMATE`, `ORDER BY ALL` and `JSON_QUERY … WITH ARRAY WRAPPER`, and the removed `COMPUTE`.
- WP 4.22 departs from the recommendation it started from (NEXT_SESSION, written into the plan
  with this WP) in these places:
  - `TRY_CONVERT` 126 was not blocked by the computed column's immutability: `TRY_CONVERT` with
    any style was untranslated, and WideWorldImporters writes the style in parentheses
    (`(126)`), which `CONVERT` did not accept either.
  - The ICU work went beyond `REPLACE` and friends before 18: `CHARINDEX` through its helper was
    case-sensitive on 18 as well, and `ISNUMERIC` (a regular expression) failed on every version.
- Established with SQL Server 2022 and PostgreSQL 15–19:
  - `TRY_CONVERT(datetime2, s, 126)` reads `yyyy-mm-dd` or `yyyy/mm/dd`, then an upper-case `T`
    or a space and `hh:mi:ss` with a fraction of any length (rounded to the type), then `Z` or
    an offset up to ±14:00, which it ignores; also `yyyymmdd` and `Jan 2 2013`. A blank string
    is 1900-01-01. NULL for `2013-01-02T07:05`, a lower-case `t`, padding, `24:00:00`,
    `07:05:60`, a space before the offset and `+15:00`. `TRY_CONVERT(datetime, s, 126)` reads
    fewer (no seven-digit fraction, no space, no offset) and allows padding.
  - On a nondeterministic ICU collation, PostgreSQL 15–17 refuse `strpos`, `position`,
    `replace`, `split_part`, `starts_with`, LIKE and regular expressions; 18 allows all but
    `starts_with` and regular expressions. A SQL function's parameter takes the call's
    collation, so a regular expression inside a helper fails too (on 18 as well).
  - `sys.tables.history_retention_period` is -1 for INFINITE; `sys.columns.xml_collection_id`
    is 0 for untyped xml, and `is_xml_document` says DOCUMENT.
  - The catalog reader now needs SQL Server 2017 or later (`history_retention_period`).
- WP 4.23 departs from the recommendation it started from (NEXT_SESSION, written into the plan
  with this WP) in these places:
  - INSTEAD OF on a table was to keep statement-level semantics with a BEFORE ROW trigger that
    collects rows and an AFTER STATEMENT trigger that runs the body. It runs the body per row
    instead, as INSTEAD OF on views already did (S2P6003 says so for a body of more than one
    statement): AdventureWorks' two triggers behave the same per row, and a statement-level
    emulation would need a temporary table per statement.
  - Two bugs came up on the way and are fixed for every trigger and routine: `ROLLBACK` in a
    trigger raised at once (inside TRY it ran the CATCH, and dVendor's would have ended without
    an error), and an IF or WHILE condition starting with a CASE did not compile.
- Established with SQL Server 2022 and PostgreSQL 15–19:
  - An INSTEAD OF DELETE trigger on a table fires once per statement, also for a statement that
    matches no rows; `@@ROWCOUNT` in it is the statement's row count. A statement the trigger
    runs on its own table does not fire it again (an INSTEAD OF INSERT that inserts the rows
    rewritten inserts them).
  - `ROLLBACK` in a trigger does not stop the trigger: TRY ... CATCH around it does not reach the
    CATCH, and the batch ends with error 3609 afterwards.
  - PL/pgSQL reads an IF condition up to the first THEN outside parentheses: `IF CASE WHEN x THEN
    0 ELSE 1 END > 0 THEN` is a syntax error ("syntax error at end of input"), which
    `check_function_bodies = off` hides until the routine runs.
- WP 4.24 departs from the recommendation it started from (NEXT_SESSION, written into the plan
  with this WP) in these places:
  - The helper does not walk the document with `xpath` and rebuild it: `xpath` finds the target,
    `count(preceding::*) + count(ancestor::*)` (or `preceding::text()`) says which node it is,
    and the document's text, split into tags and text by one regular expression, is changed at
    that node. So any XPath 1.0 path the WP 4.3 translation gives works as a target, and the
    rest of the document keeps its text.
  - Beyond the two forms AdventureWorks uses, `insert … before/after`, attributes and predicates
    are translated too; `delete` and decimal `div` stay reported.
  - Typed xml needed the element types, so the catalog and script readers now keep each XML
    schema collection's schema documents.
  - Two bugs came up in the both-engines run and are fixed for every trigger (see Done).
- Established with SQL Server 2022 and PostgreSQL 15–19:
  - `modify()` on a NULL document fails (error 5302), also in an UPDATE where only some rows are
    NULL; a target that is not found leaves the document as it is; replacing a value with an
    empty sequence (a NULL `sql:variable`, `data()` of a missing node, text that is not a number
    in arithmetic) fails (6325).
  - `insert … into` without `as first` or `as last` inserts as the last child. Inserting an
    element whose namespace differs from the one in scope declares it (`xmlns=""`, or a prefix
    `p1` where SQL Server can). A constructor loses its whitespace-only text between tags, its
    CDATA becomes text, and `<z></z>` is written `<z/>`; replacing a text node with `""` leaves
    `<t/>`.
  - In arithmetic, a node of untyped xml is xs:double; a node of typed xml has its schema type
    (xs:decimal + xs:decimal is xs:decimal, written without trailing zeros: `8249`, `-10.123456`).
    `int` columns and variables are xs:integer, `decimal`/`numeric`/`money` xs:decimal, `float`
    xs:double, `bit` xs:boolean (`true`). An xs:double is written with 15 significant digits, in
    decimal notation from 1E-6 to below 1E6, otherwise as `3.0E6`, `9.0E-7`; zero is `0.0E0`.
    Decimal `div` gives SQL Server's own scale (`1 div 3` is `0.333333`). Typed xml stores
    values normalised: `<T>0.00</T>` reads back `<T>0</T>`, `007` as `7`.
  - Text is escaped `&lt; &amp; &gt;` and carriage return `&#x0D;`; attributes also `&quot;`,
    tab `&#x09;` and line feed `&#x0A;`. Untyped xml loses whitespace-only text nodes when SQL
    Server stores it.
  - PostgreSQL keeps whitespace-only text nodes in `xpath` (libxml2's default) and counts a
    CDATA section as a text node of its own; `namespace::*[name()='']` gives the default
    namespace in scope. On 18 and 19 a VIRTUAL generated column is NULL in a trigger's transition
    tables and in `NEW` of an AFTER row trigger.
- WP 4.25 departs from the recommendation it started from (NEXT_SESSION, written into the plan
  with this WP) in these places:
  - `sys.fulltext_catalogs` and `sys.fulltext_indexes` are answered from two mssql_compat tables
    that the converter fills (an index is listed while its GIN index exists), not from the
    PostgreSQL catalogs alone: the catalog name, KEY INDEX and change tracking have no place
    there.
  - The full-text DDL itself is translated, not only the views: the WideWorldImporters backup has
    no full-text indexes, so the configuration procedure is what creates them.
  - The replacement search procedure is translated from the dynamic statement when its
    parameters and results match the database's own.
  - Two bugs came up: helpers of dynamically created routines were not installed, and a VIRTUAL
    computed column cannot be indexed (found only by running the converted procedure on
    WideWorldImporters; the corpus scans create routines and do not run them).
- Established with SQL Server 2022 (full-text) and PostgreSQL 18:
  - CREATE FULLTEXT INDEX without ON a catalog and without a default catalog fails (9967); a
    duplicate catalog fails (7642), as do a second index on a table (7652), dropping a catalog
    that holds an index (7668) and dropping a missing index (7658). `AS DEFAULT` moves the
    default.
  - `sys.fulltext_indexes.unique_index_id` is the KEY INDEX's `index_id` in `sys.indexes`.
  - PostgreSQL cannot create an index on a VIRTUAL generated column.
- WP 4.26 departs from the recommendation it started from (NEXT_SESSION, written into the plan
  with this WP) in these places:
  - `DECOMPRESS` of input that is not gzip fails, as SQL Server does, not NULL; NULL is only
    for a stream that ends early.
  - The scope grew to every conversion between binary and string types, and to `SUBSTRING` and
    `+` on binary values: PostgreSQL's cast gave hex text without any diagnostic.
  - `RecordDeliveryVanTemperatures` was run by converting its text on its own (the procedure
    that creates it is still Manual).
- Established with SQL Server 2022 and PostgreSQL 18:
  - `COMPRESS` of no bytes is no bytes, and `DECOMPRESS` of no bytes too. `COMPRESS` is not
    deterministic to SQL Server: a computed column calling it cannot be persisted.
  - `DECOMPRESS`: a prefix of `1F 8B 08` or a stream whose DEFLATE data ends early gives NULL;
    other bytes, a reserved block type, a stored block whose length check is wrong fail (9826).
    CRC-32 and ISIZE are checked only when all 8 trailer bytes are there; bytes after them, a
    second member among them, are ignored; reserved flag bits and the header CRC are ignored.
  - `CAST` of binary to `nvarchar` pads an odd last byte with 00 and keeps NULs and lone
    surrogates; `varchar` under CP1252 maps the undefined bytes 81 8D 8F 90 9D to U+0081 and
    so on, and writes `?` or a best fit for what the code page lacks (`π` is written `p`).
  - SQL Server converts binary to a string implicitly (DECLARE, INSERT, ISNULL, COALESCE, CASE,
    CONCAT) but not a string to binary (error 257), and `+` of the two is error 402.
  - `HASHBYTES` of a `varchar` value still hashes UTF-8 bytes (`convert_to`), so a non-ASCII
    value hashes differently from SQL Server's code page bytes, and nothing reports it.
- WP 4.27 findings (SQL Server 2022, PostgreSQL 15–19):
  - A generated column over `convert_to` fails ("generation expression is not immutable"):
    `convert_to` is STABLE. The `string_bytes` helpers are IMMUTABLE, so persisted computed
    columns over `HASHBYTES` (and an index on them) now apply.
  - `CAST` of an `nvarchar` value with characters code page 1252 lacks (中, 😀) to `varchar`
    gives `?` in SQL Server; the translation keeps the characters, and hashing or converting the
    result to bytes fails (`to_codepage`, SQLSTATE 22P05) rather than hashing different bytes.

- WP 4.33 findings (SQL Server 2022; PostgreSQL 15–19):
  - SQL Server gives a local time that happens twice the earlier (daylight) offset; PostgreSQL's
    `timestamp AT TIME ZONE` the later one, so `at_time_zone` picks the earlier. A time skipped by
    the change moves forward on both.
  - SQL Server refuses `CONVERT(datetime2, <datetimeoffset>, 120)` ("The style 120 is not supported
    for conversions from datetimeoffset to datetime2").
  - Of 141 zones, two retired Windows ones keep summer time no IANA zone has (Kamchatka Standard
    Time, Mid-Atlantic Standard Time), and Morocco differs from October 2026 between the engines'
    time zone data. The mapping uses current IANA names (Europe/Kyiv, Asia/Kolkata), not the old
    aliases.
  - Not part of WP 4.33, and unchanged: `sys.time_zone_info`, and `DATEPART(tzoffset, …)`.
- WP 4.34 findings (SQL Server 2022; PostgreSQL 15–19):
  - `DATEPART(tzoffset, x)` is 0 for a `datetime2` (`DATENAME`: `+00:00`), reads the offset of a
    string literal, and is error 9810 for `datetime`, `smalldatetime`, `date` and `time`
    (`GETDATE()` included).
  - `sys.time_zone_info` is `name nvarchar(128)`, `current_utc_offset nvarchar(6)`,
    `is_currently_dst bit`, 141 rows. The `postgres:18` image's time zone data keeps Cuba on -04:00
    after November 2026, where SQL Server goes back to -05:00.
  - Not changed: SQL Server gives dates before standard time the zone's standard offset (Pacific in
    1850: -08:00), PostgreSQL the local mean time (-07:52:58), so `AT TIME ZONE` differs there.
  - A `time_zone` lookup over a list of rows costs about 100 µs a call, a `CASE` about 3 µs: the
    helper keeps the `CASE`, and the view repeats the names (a test compares them with SQL Server's).
- WP 4.35 findings (SQL Server 2022; PostgreSQL 15–19):
  - Into a code page 1252 `varchar`, SQL Server writes 441 BMP characters as a best fit and every
    other one the page lacks as `?`, the same under `SQL_Latin1_General_CP1_CI_AS`,
    `Latin1_General_CI_AS` and `Latin1_General_100_CI_AS_SC`. A supplementary character is `??`
    even under `_SC`, a lone surrogate `?`. A column assignment does the same, and so does a
    `varchar` literal written without `N`.
  - `translate` plus two `regexp_replace` calls give the same result for all 63487 characters.
- WP A.16 findings (EF Core 10, Npgsql 10, SQL Server 2022):
  - A VB lambda passes `Convert(d.Body, Object)` to `EF.Functions.Contains` and `FreeText`, which
    the SQL Server provider refuses ("not a valid reference to a property"): VB code cannot be
    using them as written there. The converted form runs on PostgreSQL.
  - PostgreSQL's english stemmer reduces `quickly` to `quick`, so a search for `quick` finds it;
    SQL Server's `FREETEXT` does not.
- WP 4.36 findings (SQL Server 2022; PostgreSQL 15–19):
  - `SHORTEST_PATH` gives one row per start and reachable node, the start included when a cycle
    returns to it; of equally short paths, and of parallel edges, it takes one. `{1,n}` needs
    n of 2 or more (13942, 13943). `STRING_AGG`, `SUM`, `COUNT` and `AVG` along a path skip NULLs,
    and `SUM` and `AVG` of `int` are `int`.
  - `sqlcmd` reads `{1,2}` as an ODBC escape: send such a query through `sp_executesql`.
  - PostgreSQL takes a window aggregate and a derived table over the recursive reference in a
    recursive term, so a true breadth-first search (each node once) needs no PL/pgSQL.
- WP A.14 findings (Microsoft.Data.SqlClient, SQL Server 2022; Npgsql 10):
  - `SqlParameter.SqlValue` of an output parameter is typed by its `SqlDbType`: `SqlInt32.Null` for a
    NULL `int`, `SqlDateTime` for a `datetime`, `SqlDecimal` for a `decimal(10,2)` (`12.50`).
  - A text command with a table-valued parameter needs the type name on Dapper's
    `AsTableValuedParameter` too (SqlClient: "The table type parameter 'Ids' must have a valid type
    name"); a stored procedure does not.
  - The T-SQL translator has no `AT TIME ZONE`, `SWITCHOFFSET` or `DATETIMEOFFSETFROMPARTS`, so
    `EF.Functions.AtTimeZone` and `DateTimeOffsetFromParts` have nothing to map to yet (they need
    Windows time zone names to IANA ones).
- WP A.13 findings (Microsoft.Data.SqlClient, SQL Server 2022):
  - SqlClient refuses an empty `IEnumerable<SqlDataRecord>` with an `ArgumentException` ("There are
    no records in the SqlDataRecord enumeration. To send a table-valued parameter with no rows, use
    a null reference for the value instead."); the converted class sends an empty table.
  - A record yielded again and again keeps the values of the row before; the setters overwrite them
    (a column left alone keeps its value), on both engines.
  - `SqlDataRecord.SetValues` accepts `DBNull.Value`.
- WP A.12 findings (SQL Server 2022; Npgsql.EntityFrameworkCore.PostgreSQL 10.0.3):
  - `precision` cannot be a PostgreSQL function parameter name (a syntax error at it); the helpers
    call it `digits`.
  - SQL Server's `DATALENGTH(nvarchar)` counts UTF-16 code units twice over: a character outside
    the Basic Multilingual Plane is four bytes (`N'a😀b'` is 8).
  - `DATEDIFF(nanosecond, …)` fits int only for spans under about 2.1 seconds.
- WP A.11 findings (EF Core 10, Microsoft.EntityFrameworkCore.SqlServer 10.0.15,
  Npgsql.EntityFrameworkCore.PostgreSQL 10.0.3; PostgreSQL 15–19):
  - A method mapped with `HasDbFunction` and returning `DateTime` takes EF's default store type for
    `DateTime` on Npgsql, `timestamptz`; compared with a converted (timestamp) column, EF refuses
    the query ("Cannot apply binary operation on types 'timestamp with time zone' and 'timestamp
    without time zone'"). `HasStoreType("timestamp without time zone")` on the function and on its
    DateTime parameters fixes it.
  - A string constant in the LINQ expression (the DateDiff part) reaches SQL as a literal, so one
    method maps to `mssql_compat.datediff(part, a, b)` for every part.
  - `mssql_compat.datediff` returns bigint; EF reads it into the method's `int` on Npgsql without
    complaint.
  - SQL Server's `DATEDIFF(millisecond | microsecond, …)` overflows int over spans of about 25 days
    and 36 minutes; the test keeps those to short spans on both engines.
  - EF finds no key on an entity whose key property is not `Id` or `<Type>Id` (VB `EventRow` with
    `EventId`): `HasKey` is needed, on both engines.
- WP A.10 findings (Dapper 2.1.89, Microsoft.Data.SqlClient, SQL Server 2022; Npgsql 10):
  - Dapper sends a `DataTable` in an anonymous object as a table-valued parameter; given to
    `DynamicParameters.Add` without `AsTableValuedParameter`, SqlClient refuses it ("The incoming
    tabular data stream (TDS) remote procedure call (RPC) protocol stream is incorrect").
  - Dapper adds an `SqlMapper.ICustomQueryParameter` by calling its `AddParameter(command, name)`
    with the member's name, so the class adds an `NpgsqlParameter` of `NpgsqlDbType.Unknown`
    itself; Npgsql's CALL names the argument after it, as WP A.4 renames it.
  - Dapper's dynamic rows (`Query(sql)`) are keyed by the column names the server returns, so
    `row.Ref` is null on PostgreSQL, where the converted column is `ref`.
- WP A.9 findings (Microsoft.Data.SqlClient, SQL Server 2022; Npgsql 10; PostgreSQL 15–19):
  - Npgsql writes no `System.Data.SqlTypes` value as a parameter; SqlClient sends each as its type
    (`SqlString` → nvarchar, `Null` → NULL).
  - Setting `Value = DBNull.Value` on a parameter made with `AddWithValue` makes SqlClient infer it
    again, as nvarchar: inserting it into a varbinary column fails (SqlException, "Implicit
    conversion from data type nvarchar …"). Typed Nulls (`SqlBinary.Null`) keep the type.
  - SqlClient's `GetSqlValue` gives `DateTime` for `datetime2` and `date`, `TimeSpan` for `time`,
    and `DBNull.Value` for their NULLs; `SqlDateTime` only for `datetime` and `smalldatetime`.
  - Npgsql 10 reads `date` as `DateOnly` and `time` as `TimeOnly` (`GetValue`, `GetFieldType`);
    `GetDateTime` and `GetFieldValue<TimeSpan>` still read them. `GetDataTypeName` includes the
    type modifier (`timestamp(3) without time zone`), which is how `GetSqlValue` tells a converted
    `datetime` from other timestamps.
  - SqlBulkCopy and table-valued parameters take SqlTypes values in a `DataTable` (`SqlString`
    columns, `SqlInt32.Null`).
- WP A.8 findings (Microsoft.Data.SqlClient, SQL Server 2022; Npgsql 10; PostgreSQL 15–19):
  - SqlClient refuses a `DataTable` with a deleted row: `DeletedRowInaccessibleException` when the
    command runs. `PostgresTableValue.From` reads the rows the same way, so it throws the same.
  - In a text command (`SELECT … FROM dbo.f(@ids)`) SqlClient requires `TypeName` ("The table
    type parameter '@Ids' must have a valid type name"); for a stored procedure it does not.
  - Npgsql's `NpgsqlDbType.Unknown` sends the value's text with no type (OID 0); PostgreSQL
    resolves it to the routine's parameter type in `CALL p(x => $1)` and `f($1)`, and reads an
    array of row literals (`{"(\"a\",\"\",)"}`) with the composite's input function: an unquoted
    empty field is NULL, `""` an empty string.
- WP A.7 findings (Microsoft.Data.SqlClient, SQL Server 2022; Npgsql 10):
  - SqlBulkCopy refuses mappings that name some source columns and give the ordinals of others
    ("Mappings must be either all name or all ordinal based."), and the same on the destination
    side; an ordinal source with named destinations is allowed.
  - With `KeepIdentity` the identity continues after the values written; PostgreSQL's identity
    sequence does not, so the class moves it on with `setval` after the copy.
  - `OperationAbortedException` has no public constructor; the class throws
    `OperationCanceledException` when `SqlRowsCopied` sets `Abort`.
  - MSBuild reads `X.cs.txt` as a Czech satellite resource (`cs` culture); the helper resources need
    `WithCulture="false"`.
- WP 4.32 findings (SQL Server 2022):
  - `delete` evaluates its path once and removes every node it finds; deleting the root leaves an
    empty document, adjacent text nodes merge, and an element emptied by a delete is written
    `<r/>`.
  - An enclosed expression in inserted content is escaped as text; an empty string or NULL gives
    an empty element `<a/>`. Decimal `2.50` is written `2.5`, float `1.5` as `1.5`.
  - An attribute constructor whose value mixes text and an enclosed expression is error 9313;
    inserting an attribute the element already has is 6308; `as first` puts an attribute first.
  - `sql:column` is not allowed in `SET @x.modify(...)` (no row); `sql:variable` is.
- WP 4.31 findings (SQL Server 2022):
  - A node id is JSON, `{"type":"node","schema":"dbo","table":"Person","id":0}`; SQL Server
    parses ids case-insensitively and in any key order. An extra key, a decimal id, another table
    or garbage gives NULL, so the insert fails with 515; an explicit `$node_id` of another table
    is 13921. `$from_id` and `$to_id` cannot be updated (271).
  - Unaliased pseudo-columns are returned as `$node_id_<32 hex digits>`.
  - Edge constraints fail with 547, "conflicted with the EDGE constraint" on insert and "the EDGE
    REFERENCE constraint" on deleting a node an edge uses (without `ON DELETE CASCADE`).
- WP 4.30 findings (SQL Server 2022 on Linux in Docker Desktop's WSL 2 VM, 8 GB, 2 CPUs):
  - SQL Server sizes its memory from the machine; with no cap, WideWorldImporters' simulation
    stopped the whole VM (no error in SQL Server's log; Docker Desktop and every container went
    down). Capped at 3 GB it peaks at about 1.7 GB.
  - Each row the simulation writes to a memory-optimized, durable table is a commit that waits on
    `FLUSHFILEBUFFERS`; on the VM's disk a day took over ten minutes. `DELAYED_DURABILITY = FORCED`
    makes three days take about a minute.
  - The simulation draws at random (`NEWID()`, `RAND()`), so two runs on one engine differ as much
    as the two engines do (SQL Server alone: 280 and 262 orders for the same three days).
- WP 4.29 findings (SQL Server 2022 on Linux, PostgreSQL 15–19 with pgaudit):
  - An audit and a specification are created disabled (`is_state_enabled` 0); `WWI_Audit` and its specifications therefore audit nothing until `STATE = ON`.
  - `DROP SERVER AUDIT` of an audit that has specifications succeeds and drops them. An enabled audit cannot be dropped (33071, "requires audit to be disabled"), nor an enabled specification (33071). A missing audit is 15151 ("Cannot drop the audit …, because it does not exist or you do not have permission"); a missing specification, or an audit a specification names that is not there, is 33073; a duplicate audit is 15530.
  - pgaudit: `pgaudit.log` and `pgaudit.role` are set per database with `ALTER DATABASE … SET` (a new session picks them up); `ALTER SYSTEM` cannot run in a function. Object auditing logs what a role granted the privilege could do (`AUDIT: OBJECT`); `ddl` and `role` classes log as `AUDIT: SESSION`. `postgresql-<n>-pgaudit` is in the PGDG repository of the postgres images, 15–19.
  - WideWorldImporters' database specification branch is behind `SERVERPROPERTY('IsXTPSupported')`, which is 0 here (S2P3046), so the procedure creates the server audit and server specification only.
- WP 4.28 findings (SQL Server 2022, PostgreSQL 15–19):
  - `sys.syslanguages` has 11 columns and 34 rows; `datefirst` and `langid` are small integers and
    `upgrade` is NULL-able. The rows are fixed by the server version, so the view carries them.
  - `geography::STGeomFromText('POINT(x y z m)', …)` keeps only x and y in `STAsBinary()`; an empty
    point is written as an empty MULTIPOINT, and `Lat`, `Long`, `STX`, `STY` of anything but a
    point are NULL. `geography.STX` is an error (6592), not NULL.
  - The converted `DailyProcessToCreateHistory` needs `Configuration_ApplyDataLoadSimulationProcedures`
    first (it creates the 21 routines by dynamic SQL); the `bit` parameters are `boolean` in
    PostgreSQL, so a call passes `true`/`false`.
  - Not compared with SQL Server's run: the test host crashed running the original procedures in
    the SQL Server container (before and after this change), so the row counts above are
    PostgreSQL's only.
