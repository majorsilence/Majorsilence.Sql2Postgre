using Majorsilence.Sql2Postgre.Model;
using Majorsilence.Sql2Postgre.Shared;
using Majorsilence.Sql2Postgre.Translation.Names;
using Majorsilence.Sql2Postgre.Translation.PgAst;
using Microsoft.SqlServer.TransactSql.ScriptDom;

namespace Majorsilence.Sql2Postgre.Translation.Sql;

/// <summary>
/// Full-text DDL a routine runs (WP 4.25). PostgreSQL has no full-text catalogs: they are rows of
/// the catalog helper's <c>fulltext_catalogs</c>, which sys.fulltext_catalogs reads. A full-text
/// index becomes the GIN index the schema converter makes of one, recorded in
/// <c>fulltext_indexes</c> for sys.fulltext_indexes. What fails in SQL Server fails here: no
/// default catalog, a catalog or index that exists already, dropping one that does not, and
/// dropping a catalog that holds an index (the table's foreign key).
/// </summary>
public sealed partial class ProceduralTranslator
{
    private PgName FullTextTable(string table, TSqlFragment source, BodyState st)
    {
        if (!_x.Options.UseCompatSchema)
            throw ExpressionTranslator.Untranslatable(source, "full-text DDL (it needs the mssql_compat catalog helper, and the compat schema is disabled)",
                DiagnosticCodes.CompatDisabled);
        st.C.CompatFunctions.Add(CatalogViews.Helper);
        return new PgName(_x.Options.CompatSchemaName, table);
    }

    private void ReportFullTextDdl(BodyState st) =>
        st.C.Report(DiagnosticCodes.FullTextSearch, Severity.Info,
            "Full-text DDL: a full-text catalog is a row of mssql_compat.fulltext_catalogs (PostgreSQL has none), and a full-text index the GIN index "
            + "the converter makes of one, recorded in mssql_compat.fulltext_indexes; sys.fulltext_catalogs and sys.fulltext_indexes read them.");

    /// <summary><c>CREATE FULLTEXT CATALOG name [AS DEFAULT]</c>: a new row, the default one when it says so.</summary>
    private List<PgPlStatement> CreateFullTextCatalog(CreateFullTextCatalogStatement create, BodyState st)
    {
        var catalogs = FullTextTable("fulltext_catalogs", create, st);
        ReportFullTextDdl(st);
        if (create.Options.OfType<OnOffFullTextCatalogOption>().Any(o => o.OptionKind == FullTextCatalogOptionKind.AccentSensitivity && o.OptionState == OptionState.Off))
            st.C.Report(DiagnosticCodes.FullTextSettingUnmapped, Severity.Warning,
                $"Full-text catalog {create.Name.Value} has ACCENT_SENSITIVITY = OFF; PostgreSQL text search matches accents as written (the unaccent extension is not one the converter may use).");
        var result = new List<PgPlStatement>();
        if (create.IsDefault)
            result.Add(new PgSqlStatement(new PgUpdate(catalogs, null, [new PgAssignment("is_default", new PgKeyword("false"))])));
        result.Add(new PgSqlStatement(new PgInsert(catalogs, ["name", "is_default"],
            new PgValues([[PgLiteral.String(create.Name.Value), new PgKeyword(create.IsDefault ? "true" : "false")]]))));
        return result;
    }

    /// <summary><c>DROP FULLTEXT CATALOG name</c>: its row; an error when there is none (or when an index is in it).</summary>
    private List<PgPlStatement> DropFullTextCatalog(DropFullTextCatalogStatement drop, BodyState st)
    {
        var catalogs = FullTextTable("fulltext_catalogs", drop, st);
        ReportFullTextDdl(st);
        // Plain SQL, so dynamic SQL can run it too: fulltext_catalog(name) raises when there is none.
        return
        [
            new PgSqlStatement(new PgDelete(catalogs, null)
            {
                Where = new PgBinary("=", new PgColumnRef("name"),
                    new PgFunctionCall($"{NameMapper.Quote(catalogs.Schema)}.fulltext_catalog", [PgLiteral.String(drop.Name.Value)])),
            }),
        ];
    }

    /// <summary>
    /// <c>CREATE FULLTEXT INDEX ON t (…) KEY INDEX k [ON catalog]</c>: the GIN index, after its row
    /// (whose key and catalog fail a second index on the table, or a catalog that is not there).
    /// </summary>
    private List<PgPlStatement> CreateFullTextIndex(CreateFullTextIndexStatement create, BodyState st)
    {
        var (table, pg, model) = RealTable(create.OnName, st);
        if (model is null)
            return UnsupportedIndex(create, create.OnName, "", "full-text", st);
        var index = FullTextIndexReader.Read(create, table, model.PrimaryKey, model.Uniques, model.Indexes,
            message => st.C.Report(DiagnosticCodes.FullTextSettingUnmapped, Severity.Warning, message));
        var keys = FullTextSearch.GinKeys(model, index.FullText!, _names, _ => true,
            (severity, message) => st.C.Report(DiagnosticCodes.FullTextSettingUnmapped, severity, message));
        if (keys.Count == 0)
            return UnsupportedIndex(create, create.OnName, "", "full-text", st);
        var catalogs = FullTextTable("fulltext_catalogs", create, st);
        var indexes = FullTextTable("fulltext_indexes", create, st);
        ReportFullTextDdl(st);
        string name = _names.Index(table, index.Name);
        var result = new List<PgPlStatement>();
        // Plain SQL, so dynamic SQL can run it too: fulltext_default_catalog() raises when there is
        // no default catalog, and the row's foreign key refuses a catalog that does not exist.
        PgExpr catalog = index.FullText!.Catalog is { } written
            ? PgLiteral.String(written)
            : new PgFunctionCall($"{NameMapper.Quote(catalogs.Schema)}.fulltext_default_catalog", []);
        result.Add(new PgSqlStatement(new PgInsert(indexes, ["source_schema", "source_table", "target_schema", "target_name", "key_index", "catalog", "change_tracking"],
            new PgValues([[PgLiteral.String(table.Schema), PgLiteral.String(table.Name), PgLiteral.String(pg.Schema), PgLiteral.String(name),
                PgLiteral.String(create.KeyIndexName.Value), catalog, PgLiteral.String(ChangeTrackingState(index.FullText.ChangeTracking))]]))));
        result.Add(new PgSqlStatement(new PgCreateIndex(name, pg, keys, [], Method: "gin")));
        return result;
    }

    /// <summary><c>DROP FULLTEXT INDEX ON t</c>: the GIN index (an error when there is none) and its row.</summary>
    private List<PgPlStatement> DropFullTextIndex(DropFullTextIndexStatement drop, BodyState st)
    {
        var (table, pg, _) = RealTable(drop.TableName, st);
        var indexes = FullTextTable("fulltext_indexes", drop, st);
        ReportFullTextDdl(st);
        return
        [
            new PgSqlStatement(new PgDropIndex(new PgName(pg.Schema, _names.Index(table, FullTextIndexReader.IndexName(table))), false)),
            new PgSqlStatement(new PgDelete(indexes, null)
            {
                Where = new PgBinary("AND", new PgBinary("=", new PgColumnRef("source_schema"), PgLiteral.String(table.Schema)),
                    new PgBinary("=", new PgColumnRef("source_table"), PgLiteral.String(table.Name))),
            }),
        ];
    }

    /// <summary>sys.fulltext_indexes.change_tracking_state: A (AUTO), M (MANUAL) or O (OFF).</summary>
    private static string ChangeTrackingState(string description) => description switch
    {
        "MANUAL" => "M",
        "OFF" => "O",
        _ => "A",
    };
}
