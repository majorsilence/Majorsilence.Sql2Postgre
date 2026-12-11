using Majorsilence.Sql2Postgre.Translation.PgAst;
using Microsoft.SqlServer.TransactSql.ScriptDom;

namespace Majorsilence.Sql2Postgre.Translation.Sql;

/// <summary>
/// SQL Server 2025's JSON constructors and aggregates as PostgreSQL's json functions (15 and up).
/// The NULL rules are SQL Server's defaults unless written: <c>JSON_OBJECT</c> and
/// <c>JSON_OBJECTAGG</c> keep a NULL value (<c>NULL ON NULL</c>), <c>JSON_ARRAY</c> and
/// <c>JSON_ARRAYAGG</c> leave it out (<c>ABSENT ON NULL</c>). The result is <c>json</c>, so a
/// constructor inside another nests as a document; its text is spaced as PostgreSQL spaces json
/// (<c>{"a" : 1}</c>) where SQL Server writes it without spaces, as for FOR JSON (S2P4011).
/// </summary>
public sealed partial class ExpressionTranslator
{
    /// <summary>Whether the call says <c>ABSENT ON NULL</c> (or, with neither, the default).</summary>
    private static bool AbsentOnNull(FunctionCall f, bool byDefault) =>
        f.AbsentOrNullOnNull is [{ Value: var first }, ..]
            ? first.Equals("ABSENT", StringComparison.OrdinalIgnoreCase)
            : byDefault;

    /// <summary>
    /// A value for a json function: a string literal as text (PostgreSQL's json functions cannot
    /// infer an unknown literal's type), and JSON_QUERY's or JSON_MODIFY's text as json, since SQL
    /// Server nests what they return as a document, not as a string.
    /// </summary>
    private PgExpr JsonArgument(ScalarExpression e, ExpressionContext c)
    {
        var value = Scalar(e, c);
        return e switch
        {
            StringLiteral or NullLiteral => new PgCast(value, "text"),
            FunctionCall { FunctionName.Value: var name } when name.Equals("JSON_QUERY", StringComparison.OrdinalIgnoreCase)
                || name.Equals("JSON_MODIFY", StringComparison.OrdinalIgnoreCase) => new PgCast(value, "json"),
            _ => value,
        };
    }

    /// <summary>
    /// <c>JSON_QUERY(x, path WITH ARRAY WRAPPER)</c> (SQL Server 2025): every value the path finds, in
    /// an array. The path is SQL/JSON in both, so it goes to <c>jsonb_path_query_array</c> as written;
    /// the array's objects come back with jsonb's key order (S2P1109).
    /// </summary>
    private PgExpr JsonQueryWrapped(FunctionCall f, ExpressionContext c)
    {
        if (f.Parameters is not [var document, StringLiteral { Value: var path }])
            throw Untranslatable(f, "JSON_QUERY WITH ARRAY WRAPPER without a literal path");
        var array = new PgFunctionCall("jsonb_path_query_array", [new PgCast(Scalar(document, c), "jsonb"), new PgCast(PgLiteral.String(path), "jsonpath")]);
        return new PgCast(array, "text");
    }

    private PgExpr JsonObject(FunctionCall f, ExpressionContext c)
    {
        var pairs = f.JsonParameters.Select(p => (Key: (PgExpr)new PgCast(Text(p.JsonKeyName, c), "text"), Value: JsonArgument(p.JsonValue, c))).ToList();
        if (!AbsentOnNull(f, byDefault: false))
            return new PgFunctionCall("json_build_object", pairs.SelectMany(p => new[] { p.Key, p.Value }).ToList());
        // ABSENT ON NULL: the pairs as rows, the NULL values left out, put back together in order.
        var rows = string.Join(", ", pairs.Select((_, i) => $"({i + 1}, {{{2 * i}}}, to_json({{{2 * i + 1}}}))"));
        return new PgTemplate(
            $"(SELECT COALESCE(json_object_agg(k, v ORDER BY n), '{{}}') FROM (VALUES {rows}) AS json_pairs (n, k, v) WHERE v IS NOT NULL)",
            pairs.SelectMany(p => new[] { p.Key, p.Value }).ToList());
    }

    private PgExpr JsonArray(FunctionCall f, ExpressionContext c)
    {
        var values = f.Parameters.Select(p => JsonArgument(p, c)).ToList();
        bool neverNull = f.Parameters.All(p => p is Literal and not NullLiteral);
        if (!AbsentOnNull(f, byDefault: true) || neverNull)
            return new PgFunctionCall("json_build_array", values);
        var rows = string.Join(", ", values.Select((_, i) => $"({i + 1}, to_json({{{i}}}))"));
        return new PgTemplate(
            $"(SELECT COALESCE(json_agg(v ORDER BY n), '[]') FROM (VALUES {rows}) AS json_items (n, v) WHERE v IS NOT NULL)",
            values);
    }

    /// <summary><c>JSON_OBJECTAGG(key : value)</c>: NULL for no rows, as in SQL Server.</summary>
    private PgExpr JsonObjectAggregate(FunctionCall f, ExpressionContext c)
    {
        if (f.JsonParameters is not [var pair])
            throw Untranslatable(f, "JSON_OBJECTAGG without one key : value pair");
        var value = JsonArgument(pair.JsonValue, c);
        return new PgFunctionCall("json_object_agg", [new PgCast(Text(pair.JsonKeyName, c), "text"), value])
        {
            Filter = AbsentOnNull(f, byDefault: false) ? new PgIsNull(value, true) : null,
        };
    }

    /// <summary><c>JSON_ARRAYAGG(value [ORDER BY …])</c>: NULL for no rows, as in SQL Server.</summary>
    private PgExpr JsonArrayAggregate(FunctionCall f, ExpressionContext c)
    {
        if (f.Parameters.Count != 1)
            throw Untranslatable(f, "JSON_ARRAYAGG without one value");
        var value = JsonArgument(f.Parameters[0], c);
        return new PgFunctionCall("json_agg", [value])
        {
            OrderBy = f.JsonOrderByClause?.OrderByElements.Select(o => SortKey(o, c)).ToList() ?? [],
            Filter = AbsentOnNull(f, byDefault: true) ? new PgIsNull(value, true) : null,
        };
    }
}
