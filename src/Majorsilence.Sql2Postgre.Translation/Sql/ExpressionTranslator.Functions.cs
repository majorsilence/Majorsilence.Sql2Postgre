using System.Globalization;
using Majorsilence.Sql2Postgre.Model;
using Majorsilence.Sql2Postgre.Translation.Names;
using Majorsilence.Sql2Postgre.Translation.PgAst;
using Majorsilence.Sql2Postgre.Translation.Semantics;
using Microsoft.SqlServer.TransactSql.ScriptDom;

namespace Majorsilence.Sql2Postgre.Translation.Sql;

/// <summary>The built-in functions: each T-SQL function and what it becomes, with SQL Server's behaviour where the two differ.</summary>
public sealed partial class ExpressionTranslator
{
    private PgExpr Function(FunctionCall f, ExpressionContext c)
    {
        // x.f(…) is a user function in schema x, unless x is a column here (then it is a method).
        if (f.CallTarget is MultiPartIdentifierCallTarget { MultiPartIdentifier.Identifiers.Count: 1 } schemaTarget
            && c.Scope.ResolveColumn([schemaTarget.MultiPartIdentifier.Identifiers[0].Value]) is null)
            return UserFunction(f, schemaTarget.MultiPartIdentifier.Identifiers[0].Value, c);
        if (f.CallTarget is ExpressionCallTarget { Expression: ScalarSubquery sq } && f.FunctionName.Value.Equals("value", StringComparison.OrdinalIgnoreCase)
            && XmlValueSubquery is not null)
            return XmlValueSubquery(sq.QueryExpression, c);
        if (model.XmlMethodTarget(f, c.Scope, c.Schema) is { } xml)
            return XmlMethod(f, xml, c);
        if (model.HierarchyIdCall(f, c.Scope, c.Schema) is { } hierarchy)
            return HierarchyIdMethod(f, hierarchy, c);
        if (model.SpatialCall(f, c.Scope, c.Schema) is { } spatial)
            return SpatialMethod(f, spatial, c);
        if (f.CallTarget is not null)
            throw MethodCall(f);

        string name = f.FunctionName.Value.ToUpperInvariant();
        var a = f.Parameters;
        PgExpr Arg(int i) => Scalar(a[i], c);
        PgExpr TextArg(int i) => Text(a[i], c);
        // A string function's input: a char value with its padding, as SQL Server passes it.
        PgExpr PaddedArg(int i) => PaddedText(a[i], c);
        void Arity(params int[] allowed)
        {
            if (!allowed.Contains(a.Count))
                throw Untranslatable(f, $"{name} with {a.Count} argument(s)");
        }
        PgFunctionCall Call(string pg, params PgExpr[] args) => new(pg, args);

        if (f.WithinGroupClause?.HasGraphPath == true)
            return PathAggregate(f, name, c);
        if (f.OverClause is not null)
            return Windowed(f, name, c);
        if (IsAggregate(name))
            return Aggregate(f, name, c);
        if (model.ResolveRoutine(SchemaName(f.FunctionName), c.Schema) is { } udf && model.Routine(udf) is not null)
            return UserFunction(f, udf.Schema, c);

        if (CatalogFunction(name, f, c) is { } catalog)
            return catalog;
        if (RegexFunction(name, f, c) is { } regex)
            return regex;

        switch (name)
        {
            // ---- dates and times ----
            case "GETDATE" or "SYSDATETIME" or "CURRENT_TIMESTAMP":
                Arity(0);
                return new PgKeyword("localtimestamp");
            case "GETUTCDATE" or "SYSUTCDATETIME":
                Arity(0);
                return new PgAtTimeZone(Call("now"), PgLiteral.String("utc"));
            case "SYSDATETIMEOFFSET":
                Arity(0);
                return Call("now");
            case "DATEADD":
                Arity(3);
                return DateAdd(f, c);
            case "DATEDIFF" or "DATEDIFF_BIG":
                Arity(3);
                return Compat("datediff", [PgLiteral.String(DatePart(a[0], f)), AsTimestamp(a[1], c), AsTimestamp(a[2], c)], c, f);
            case "DATEPART":
                Arity(2);
                return DatePartOf(DatePart(a[0], f), a[1], f, c);
            case "YEAR" or "MONTH" or "DAY":
                Arity(1);
                return DatePartOf(name.ToLowerInvariant(), a[0], f, c);
            case "DATENAME":
                Arity(2);
                return DatePart(a[0], f) switch
                {
                    "month" => Call("to_char", WallClock(a[1], c), PgLiteral.String("FMMonth")),
                    "weekday" => Call("to_char", WallClock(a[1], c), PgLiteral.String("FMDay")),
                    "tzoffset" => TzOffset(a[1], asText: true, f, c),
                    var part => new PgCast(DatePartOf(part, a[1], f, c), "text"),
                };
            case "EOMONTH":
                Arity(1, 2);
                PgExpr months = a.Count == 2 ? new PgBinary("+", Arg(1), new PgLiteral("1")) : new PgLiteral("1");
                return new PgCast(new PgBinary("-",
                    new PgBinary("+", Call("date_trunc", PgLiteral.String("month"), new PgCast(Arg(0), "timestamp")),
                        new PgBinary("*", months, new PgLiteral("interval '1 month'"))),
                    new PgLiteral("interval '1 day'")), "date");
            case "DATEFROMPARTS":
                Arity(3);
                return Call("make_date", Arg(0), Arg(1), Arg(2));
            case "DATETIMEFROMPARTS":
                Arity(7);
                return Call("make_timestamp", Arg(0), Arg(1), Arg(2), Arg(3), Arg(4),
                    new PgBinary("+", Arg(5), new PgBinary("/", Arg(6), new PgLiteral("1000.0"))));
            case "ISDATE":
                Arity(1);
                return Compat("isdate", [new PgCast(TextArg(0), "text")], c, f);

            // ---- strings ----
            case "LEN":
                Arity(1);
                return Call("length", Call("rtrim", TextArg(0)));
            case "DATALENGTH":
                Arity(1);
                if (TypeRules.IsUnicode(TypeOf(a[0], c)))
                    c.Report(DiagnosticCodes.ByteLengthDiffers, Severity.Warning,
                        "DATALENGTH of a Unicode string counts UTF-16 bytes (2 per character) in SQL Server; octet_length counts UTF-8 bytes.");
                return Call("octet_length", Arg(0));
            case "CHARINDEX":
            {
                Arity(2, 3);
                // The helper, even without a start: strpos finds an empty needle at 1, CHARINDEX never finds it (0).
                PgExpr needle = TextArg(0), haystack = PaddedArg(1);
                if (MentionsCaseInsensitiveColumn(a[0], c) || MentionsCaseInsensitiveColumn(a[1], c))
                {
                    // Under the case-insensitive collation the search is case-insensitive in SQL Server;
                    // PostgreSQL before 18 allows no substring search on it, and the helper's would be
                    // case-sensitive on 18. Both sides lower-cased, on the default collation.
                    needle = Lowered(needle);
                    haystack = Lowered(haystack);
                }
                return Compat("charindex", a.Count == 2 ? [needle, haystack] : [needle, haystack, Arg(2)], c, f);
            }
            case "SUBSTRING":
            {
                // SQL Server 2025 makes the length optional: to the end, as substr's two-argument form.
                Arity(2, 3);
                // Of binary data, its bytes: as text it would be their hex digits.
                var value = TypeRules.IsBinary(TypeOf(a[0], c)) ? Arg(0) : PaddedArg(0);
                return a.Count == 2 ? Call("substr", value, Arg(1)) : Call("substr", value, Arg(1), Arg(2));
            }
            case "LEFT" or "RIGHT":
                Arity(2);
                return Call(name.ToLowerInvariant(), PaddedArg(0), Arg(1));
            case "REPLACE":
                Arity(3);
                if (options.TargetVersion < 18 && (MentionsCaseInsensitiveColumn(a[0], c) || MentionsCaseInsensitiveColumn(a[1], c)))
                    return CaseInsensitiveReplace(PaddedArg(0), a[1], TextArg(1), TextArg(2));
                return Call("replace", PaddedArg(0), TextArg(1), TextArg(2));
            case "REVERSE":
                Arity(1);
                return Call("reverse", PaddedArg(0));
            case "REPLICATE":
                Arity(2);
                return Call("repeat", PaddedArg(0), Arg(1));
            case "SPACE":
                Arity(1);
                return Call("repeat", PgLiteral.String(" "), Arg(0));
            case "STUFF" when a.Count == 4 && a[1] is IntegerLiteral { Value: "1" } && a[2] is IntegerLiteral:
                // STUFF(s, 1, n, r), the usual way to drop a leading separator: only an empty s is out
                // of range at start 1, and NULLIF turns it into the NULL STUFF gives.
                return new PgTemplate("overlay({0} placing {1} from 1 for {2})", [Call("NULLIF", TextArg(0), PgLiteral.String("")), TextArg(3), Arg(2)]);
            case "STUFF":
                Arity(4);
                // STUFF gives NULL for a start outside the string or a negative length; overlay would not.
                return new PgCase(null, [new PgWhen(
                        new PgBinary("AND", new PgBetween(Arg(1), new PgLiteral("1"), Call("length", TextArg(0))), new PgBinary(">=", Arg(2), new PgLiteral("0"))),
                        new PgTemplate("overlay({0} placing {1} from {2} for {3})", [TextArg(0), TextArg(3), Arg(1), Arg(2)]))], null);
            case "UPPER" or "LOWER":
                Arity(1);
                return Call(name.ToLowerInvariant(), PaddedArg(0));
            case "LTRIM" or "RTRIM":
                Arity(1, 2);
                return a.Count == 1 ? Call(name.ToLowerInvariant(), name == "LTRIM" ? PaddedArg(0) : TextArg(0)) : Call(name.ToLowerInvariant(), name == "LTRIM" ? PaddedArg(0) : TextArg(0), TextArg(1));
            case "TRIM":
            {
                Arity(1, 2);
                // TRIM([LEADING | TRAILING | BOTH] [characters FROM] s) (SQL Server 2022): LEADING keeps
                // the end of the value, so its char padding too, as LTRIM does.
                string trim = f.TrimOptions?.Value.ToUpperInvariant() switch
                {
                    "LEADING" => "ltrim",
                    "TRAILING" => "rtrim",
                    _ => "btrim",
                };
                PgExpr value = trim == "ltrim" ? PaddedArg(a.Count - 1) : TextArg(a.Count - 1);
                return a.Count == 1 ? Call(trim, value) : Call(trim, value, TextArg(0));
            }
            case "CONCAT" when c.RequireImmutable && a.All(x => TypeRules.IsString(TypeOf(x, c)) || TypeRules.IsExactNumeric(TypeOf(x, c)) || x is StringLiteral):
                // concat() is only STABLE in PostgreSQL (it formats any type); in a generated column
                // the same result for strings and numbers is coalesce(…, '') || ….
                return a.Select(x => x is StringLiteral ? Scalar(x, c)
                        : Call("COALESCE", TypeRules.IsString(TypeOf(x, c)) ? Scalar(x, c) : new PgCast(Scalar(x, c), "text"), PgLiteral.String("")))
                    .Aggregate((l, r) => new PgBinary("||", l, r));
            case "CONCAT":
            case "CONCAT_WS":
            {
                // A binary argument is converted to the result's string type, as SQL Server does.
                var result = new SqlServerType(a.Any(x => TypeRules.IsUnicode(TypeOf(x, c))) ? "nvarchar" : "varchar", -1);
                return Call(name.ToLowerInvariant(), a.Select((x, i) => AsString(x, Arg(i), result, c)).ToArray());
            }
            case "OBJECT_ID_FROM_NODE_ID" or "OBJECT_ID_FROM_EDGE_ID":
                Arity(1);
                return CompatIn("graph", "graph_object_id", [new PgCast(TextArg(0), "text"), PgLiteral.String(name.Contains("NODE", StringComparison.Ordinal) ? "node" : "edge")], c, f);
            case "GRAPH_ID_FROM_NODE_ID" or "GRAPH_ID_FROM_EDGE_ID":
                Arity(1);
                return CompatIn("graph", "graph_number", [new PgCast(TextArg(0), "text"), PgLiteral.String(name.Contains("NODE", StringComparison.Ordinal) ? "node" : "edge")], c, f);
            case "NODE_ID_FROM_PARTS" or "EDGE_ID_FROM_PARTS":
                Arity(2);
                return CompatIn("graph", "graph_id_from_parts",
                    [PgLiteral.String(name.StartsWith("NODE", StringComparison.Ordinal) ? "node" : "edge"), new PgCast(Arg(0), "integer"), new PgCast(Arg(1), "bigint")], c, f);
            // ---- SQL Server 2025 ----
            case "BASE64_ENCODE":
            {
                Arity(1, 2);
                // PostgreSQL breaks the text every 76 characters; SQL Server does not. URL-safe is
                // - and _ for + and /, without the = padding.
                var plain = Call("translate", Call("encode", Arg(0), PgLiteral.String("base64")), new PgLiteral("E'\\n'"), PgLiteral.String(""));
                var urlSafe = Call("rtrim", Call("translate", Call("encode", Arg(0), PgLiteral.String("base64")), new PgLiteral("E'+/\\n'"), PgLiteral.String("-_")), PgLiteral.String("="));
                return a.Count == 1 || a[1] is IntegerLiteral { Value: "0" } ? plain
                    : a[1] is IntegerLiteral { Value: "1" } ? urlSafe
                    : new PgCase(null, [new PgWhen(new PgBinary("=", new PgCast(Arg(1), "integer"), new PgLiteral("1")), urlSafe)], plain);
            }
            case "BASE64_DECODE":
                Arity(1);
                return Compat("base64_decode", [new PgCast(TextArg(0), "text")], c, f);
            case "UNISTR":
                Arity(1, 2);
                return Unistr(f, c);
            case "EDIT_DISTANCE":
            {
                Arity(2, 3);
                var (x, y) = FuzzyArguments(f, c);
                return CompatIn("fuzzy", "edit_distance", a.Count == 2 ? [x, y] : [x, y, new PgCast(Arg(2), "integer")], c, f);
            }
            case "EDIT_DISTANCE_SIMILARITY":
            {
                Arity(2);
                var (x, y) = FuzzyArguments(f, c);
                return CompatIn("fuzzy", "edit_distance_similarity", [x, y], c, f);
            }
            case "JARO_WINKLER_DISTANCE" or "JARO_WINKLER_SIMILARITY":
            {
                Arity(2);
                var (x, y) = FuzzyArguments(f, c);
                var similarity = CompatIn("fuzzy", "jaro_winkler", [x, y], c, f);
                return name == "JARO_WINKLER_DISTANCE"
                    ? new PgBinary("-", new PgLiteral("1"), similarity)
                    : new PgCast(Call("round", new PgCast(new PgBinary("*", similarity, new PgLiteral("100")), "numeric")), "integer");
            }
            case "JSON_OBJECT":
                return JsonObject(f, c);
            case "JSON_ARRAY":
                return JsonArray(f, c);
            case "COMPRESS":
                Arity(1);
                return Compressed(f, c);
            case "DECOMPRESS":
                Arity(1);
                return Decompressed(f, c);
            case "ASCII" or "UNICODE":
                Arity(1);
                // ASCII('') is NULL in SQL Server, 0 in PostgreSQL.
                return Call("ascii", Call("NULLIF", TextArg(0), PgLiteral.String("")));
            case "CHAR" or "NCHAR":
                Arity(1);
                return Call("chr", Arg(0));
            case "QUOTENAME":
                Arity(1);
                return new PgBinary("||", new PgBinary("||", PgLiteral.String("["), Call("replace", TextArg(0), PgLiteral.String("]"), PgLiteral.String("]]"))), PgLiteral.String("]"));
            case "STRING_ESCAPE" when a.Count == 2 && a[1] is StringLiteral { Value: var kind } && kind.Equals("json", StringComparison.OrdinalIgnoreCase):
                // to_json escapes as SQL Server does (\", \\, \b \f \n \r \t, \u00XX for other control
                // characters), except '/', which SQL Server writes \/. The surrounding quotes come off.
                return Call("replace",
                    Call("regexp_replace", new PgCast(Call("to_json", TextArg(0)), "text"), PgLiteral.String("^\"|\"$"), PgLiteral.String(""), PgLiteral.String("g")),
                    PgLiteral.String("/"), PgLiteral.String("\\/"));
            case "STRING_ESCAPE":
                throw Untranslatable(f, "STRING_ESCAPE");
            case "FORMAT":
                Arity(2, 3);
                return Format(f, c);

            // ---- logic and nulls ----
            case "ISNULL":
                Arity(2);
                return new PgFunctionCall("COALESCE", [Branch(a[0], f, c), Branch(a[1], f, c)]);
            case "CHOOSE":
                if (a.Count < 2)
                    throw Untranslatable(f, "CHOOSE without choices");
                return new PgCase(Arg(0), a.Skip(1).Select((x, i) => new PgWhen(new PgLiteral((i + 1).ToString(CultureInfo.InvariantCulture)), Branch(x, f, c))).ToList(), null);
            case "ISNUMERIC":
                Arity(1);
                return Compat("isnumeric", [new PgCast(TextArg(0), "text")], c, f);

            // ---- numbers ----
            case "ABS" or "SIGN" or "EXP" or "SQRT" or "SIN" or "COS" or "TAN" or "ASIN" or "ACOS" or "ATAN" or "DEGREES" or "RADIANS":
                Arity(1);
                return Call(name.ToLowerInvariant(), Arg(0));
            case "CEILING":
                Arity(1);
                return Call("ceil", Arg(0));
            case "FLOOR":
                Arity(1);
                return Call("floor", Arg(0));
            case "ATN2":
                Arity(2);
                return Call("atan2", Arg(0), Arg(1));
            case "SQUARE":
                Arity(1);
                return Call("power", new PgCast(Arg(0), "double precision"), new PgLiteral("2"));
            case "POWER":
                Arity(2);
                // POWER returns the type of its first argument: on an integer the result is truncated to one.
                var power = Call("power", Arg(0), Arg(1));
                return TypeRules.IsInteger(TypeOf(a[0], c))
                    ? new PgCast(Call("trunc", power), types.Map(TypeOf(a[0], c)!).PgType)
                    : power;
            case "LOG":
                Arity(1, 2);
                return a.Count == 1 ? Call("ln", Arg(0)) : Call("log", Arg(1), Arg(0));
            case "LOG10":
                Arity(1);
                return Call("log", Arg(0));
            case "PI":
                Arity(0);
                return Call("pi");
            case "RAND":
                if (a.Count > 0)
                    throw Untranslatable(f, "RAND with a seed");
                return Call("random");
            case "ROUND":
                Arity(2, 3);
                return Round(f, c);

            // ---- identifiers, session, misc ----
            case "NEWID":
                Arity(0);
                return Call("gen_random_uuid");
            case "NEWSEQUENTIALID":
                Arity(0);
                if (options.TargetVersion >= 18)
                    return Call("uuidv7");
                c.Report(DiagnosticCodes.NotSequential, Severity.Info,
                    "NEWSEQUENTIALID() becomes gen_random_uuid(): values are not ordered. PostgreSQL 18's uuidv7() is time-ordered; target 18 to use it.");
                return Call("gen_random_uuid");
            case "SUSER_SNAME" or "SUSER_NAME" or "USER_NAME" or "ORIGINAL_LOGIN" when a.Count == 0:
                return new PgKeyword("current_user");
            case "SESSION_CONTEXT" when a is [StringLiteral { Value: var key }] && SessionKey(key) is { } setting:
                c.Report(DiagnosticCodes.SessionContext, Severity.Info,
                    $"SESSION_CONTEXT(N'{key}') reads the session setting {setting} (NULL until set): set it with SET {setting} = '…' or set_config('{setting}', …, false) where SQL Server calls sp_set_session_context.");
                return Call("current_setting", PgLiteral.String(setting), PgLiteral.True);
            case "DB_NAME" when a.Count == 0:
                return Call("current_database");

            case "OBJECT_ID" when a.Count is 1 or 2 && TempTableName(a[0]) is { } temp:
                // OBJECT_ID('tempdb..#t'): whether the session has the temp table (its oid as an int, or NULL).
                return new PgCast(new PgCast(Call("to_regclass", PgLiteral.String("pg_temp." + NameMapper.Quote(names.Alias(temp)))), "oid"), "integer");
            case "HOST_NAME":
                Arity(0);
                return new PgCast(Call("inet_client_addr"), "text");
            case "APP_NAME":
                Arity(0);
                return Call("current_setting", PgLiteral.String("application_name"));
            case "SCOPE_IDENTITY" or "IDENT_CURRENT" or "ERROR_MESSAGE" or "ERROR_NUMBER" or "ERROR_LINE"
                or "ERROR_PROCEDURE" or "ERROR_SEVERITY" or "ERROR_STATE" or "XACT_STATE" or "COLUMNS_UPDATED":
                if (ProceduralFunction?.Invoke(name, f, c) is { } procedural)
                    return procedural;
                throw Untranslatable(f, $"{name}() in a plain query", DiagnosticCodes.ProceduralGlobal);

            // ---- JSON ----
            // json, not jsonb: SQL Server returns a fragment as written, and jsonb would reformat it.
            case "JSON_VALUE":
                Arity(2);
                return new PgBinary("#>>", JsonDocument(a[0], c), PgLiteral.String(JsonPath(a[1], f)));
            case "JSON_QUERY" when f.WithArrayWrapper:
                return JsonQueryWrapped(f, c);
            case "JSON_QUERY":
                Arity(1, 2);
                return new PgCast(a.Count == 1 ? JsonDocument(a[0], c) : new PgBinary("#>", JsonDocument(a[0], c), PgLiteral.String(JsonPath(a[1], f))), "text");
            case "ISJSON" when a.Count == 2:
                return IsJsonOfType(f, c);
            case "ISJSON":
                Arity(1);
                return Compat("isjson", [new PgCast(TextArg(0), "text")], c, f);
            case "JSON_MODIFY":
                Arity(3);
                return JsonModify(f, c);

            // ---- hashing, random bytes, vectors (permitted extensions where core has none) ----
            case "HASHBYTES":
                Arity(2);
                return HashBytes(f, c);
            case "CRYPT_GEN_RANDOM":
                Arity(1);
                return Extension(PermittedExtensions.PgCrypto, Call("gen_random_bytes", Arg(0)), f, c);
            case "VECTOR_DISTANCE":
                Arity(3);
                return VectorDistance(f, c);
            case "VECTOR_NORM":
                Arity(2);
                return Extension(PermittedExtensions.Vector, VectorNorm(Arg(0), NormType(f, a[1]), f), f, c);
            case "VECTOR_NORMALIZE":
            {
                Arity(2);
                string norm = NormType(f, a[1]);
                var v = Arg(0);
                // l2_normalize for the Euclidean norm; the others divide each element by the norm.
                PgExpr normalized = norm == "norm2"
                    ? Call("l2_normalize", v)
                    : new PgCast(new PgTemplate("ARRAY(SELECT x / {1} FROM unnest(CAST({0} AS real[])) WITH ORDINALITY AS e (x, i) ORDER BY i)", [v, VectorNorm(v, norm, f)]), "vector");
                return Extension(PermittedExtensions.Vector, normalized, f, c);
            }
            case "VECTORPROPERTY":
                Arity(2);
                return (a[1] as StringLiteral)?.Value.ToLowerInvariant() switch
                {
                    "dimensions" => Extension(PermittedExtensions.Vector, Call("vector_dims", Arg(0)), f, c),
                    // pgvector's vector holds float32, the type every SQL Server vector becomes.
                    "basetype" => new PgCast(PgLiteral.String("float32"), "text"),
                    _ => throw Untranslatable(f, "VECTORPROPERTY with a property other than 'Dimensions' or 'BaseType'"),
                };
            default:
                throw Untranslatable(f, $"the function {f.FunctionName.Value}");
        }
    }

    /// <summary>The temp table a name literal such as <c>'tempdb..#t'</c> or <c>N'#t'</c> names, without its <c>#</c>.</summary>
    private static string? TempTableName(ScalarExpression e)
    {
        if (e is not StringLiteral { Value: var written })
            return null;
        int dot = written.LastIndexOf('.');
        string last = written[(dot + 1)..].Trim('[', ']');
        string prefix = dot < 0 ? "" : written[..dot].TrimStart('[');
        bool inTempdb = prefix.Length == 0 || prefix.StartsWith("tempdb", StringComparison.OrdinalIgnoreCase);
        return inTempdb && last.StartsWith('#') && !last.StartsWith("##", StringComparison.Ordinal) ? last.TrimStart('#') : null;
    }

    private static SchemaObjectName SchemaName(Identifier name)
    {
        var s = new SchemaObjectName();
        s.Identifiers.Add(name);
        return s;
    }

    /// <summary>
    /// The PostgreSQL setting a SESSION_CONTEXT key is kept in (<c>sql2pg.session_key</c>, lower
    /// case as PostgreSQL folds setting names), or null for a key that is not a plain name.
    /// </summary>
    public static string? SessionKey(string key) =>
        key.Length is > 0 and <= 50 && key.All(ch => char.IsAsciiLetterOrDigit(ch) || ch == '_')
            ? "sql2pg.session_" + key.ToLowerInvariant()
            : null;

    private static UntranslatableException MethodCall(FunctionCall f)
    {
        string method = f.FunctionName.Value.ToUpperInvariant();
        bool spatial = method.StartsWith("ST", StringComparison.Ordinal) || method is "LAT" or "LONG" or "POINT";
        return Untranslatable(f, spatial ? "a spatial method" : "a method call (xml, hierarchyid or spatial)",
            spatial ? DiagnosticCodes.SpatialMethod : DiagnosticCodes.UnsupportedExpression);
    }

    /// <summary>
    /// Whether calls to user-defined functions are translated anywhere. In a table's own
    /// expressions (defaults, computed columns) they are not, except the ones
    /// <see cref="TableFunction"/> allows: the table is created before most functions.
    /// </summary>
    public bool UserFunctions { get; init; } = true;

    /// <summary>
    /// Whether a table definition may call the function (when <see cref="UserFunctions"/> is
    /// false): it is created with the tables, before them. Records the call when it may.
    /// </summary>
    public Func<ObjectName, bool>? TableFunction { get; init; }

    /// <summary>A user-defined scalar function: called by its mapped name (it is converted in Stage 3).</summary>
    private PgExpr UserFunction(FunctionCall f, string schema, ExpressionContext c)
    {
        var name = new ObjectName(schema, f.FunctionName.Value);
        if (!UserFunctions && TableFunction?.Invoke(name) != true)
            throw Untranslatable(f, $"the user-defined function {name} in a table definition (it reads tables, or its result can change, so it cannot be created before the tables)");
        if (model.Routine(name) is not { } routine)
            throw Untranslatable(f, $"the function {name}, which is not in this database");
        return new PgFunctionCall(names.Routine(name).Qualified, RoutineArguments(f.Parameters, routine, c));
    }

    /// <summary>
    /// The arguments of a call to a converted routine, each converted to its parameter's type as
    /// SQL Server converts it (PostgreSQL picks a function by its argument types and will not narrow
    /// a bigint to an int by itself). DEFAULT at the end is left out; DEFAULT before other arguments
    /// switches the rest to named notation (<c>param =&gt; value</c>).
    /// </summary>
    public IReadOnlyList<PgExpr> RoutineArguments(IList<ScalarExpression> args, RoutineInfo routine, ExpressionContext c)
    {
        int count = args.Count;
        while (count > 0 && args[count - 1] is DefaultLiteral)
            count--;
        var result = new List<PgExpr>();
        bool named = false;
        for (int i = 0; i < count; i++)
        {
            var parameter = i < routine.Parameters.Count ? routine.Parameters[i] : null;
            if (args[i] is DefaultLiteral)
            {
                named = parameter is not null ? true : throw Untranslatable(args[i], "DEFAULT for an argument the routine does not declare");
                continue;
            }
            var value = parameter is null ? Scalar(args[i], c) : ConvertTo(args[i], parameter.Type, c);
            result.Add(named ? new PgTemplate($"{NameMapper.Quote(names.Alias(parameter!.Name))} => {{0}}", [value]) : value);
        }
        return result;
    }

    private PgExpr Extension(string extension, PgExpr call, TSqlFragment source, ExpressionContext c)
    {
        if (!options.AllowsExtension(extension))
            throw Untranslatable(source, $"this (it needs the {extension} extension, which is disabled)", DiagnosticCodes.ExtensionDisabled);
        c.Extensions.Add(extension);
        return call;
    }

    /// <summary>
    /// <c>UNISTR(s[, escape])</c>: PostgreSQL's <c>unistr</c> reads the same <c>\XXXX</c>,
    /// <c>\+XXXXXX</c> and surrogate-pair escapes. PostgreSQL has no escape argument, so another
    /// escape character is rewritten to <c>\</c> in a literal string; of any other string it is reported.
    /// </summary>
    private PgExpr Unistr(FunctionCall f, ExpressionContext c)
    {
        var a = f.Parameters;
        if (a.Count == 1 || a[1] is StringLiteral { Value: "\\" })
            return new PgFunctionCall("unistr", [new PgCast(Text(a[0], c), "text")]);
        if (a[1] is not StringLiteral { Value: [var escape] } || a[0] is not StringLiteral { Value: var s })
            throw Untranslatable(f, "UNISTR with an escape character other than \\, on a string that is not a literal");
        var text = new System.Text.StringBuilder();
        for (int i = 0; i < s.Length; i++)
        {
            if (s[i] == escape && i + 1 < s.Length && s[i + 1] == escape)
            {
                text.Append(escape == '\\' ? "\\\\" : escape.ToString());
                i++;
            }
            else if (s[i] == escape)
                text.Append('\\');
            else if (s[i] == '\\')
                text.Append("\\\\");
            else
                text.Append(s[i]);
        }
        return new PgFunctionCall("unistr", [PgLiteral.String(text.ToString())]);
    }

    // ---- aggregates and windows ----

    /// <summary>Whether a built-in function name (upper case) is an aggregate.</summary>
    public static bool IsAggregate(string name) => name is "COUNT" or "COUNT_BIG" or "SUM" or "AVG" or "MIN" or "MAX"
        or "STDEV" or "STDEVP" or "VAR" or "VARP" or "STRING_AGG" or "GROUPING" or "CHECKSUM_AGG" or "APPROX_COUNT_DISTINCT"
        or "PRODUCT" or "JSON_OBJECTAGG" or "JSON_ARRAYAGG";

    /// <param name="values">The arguments already translated (a GRAPH PATH aggregate's), or null to translate f's.</param>
    private PgExpr Aggregate(FunctionCall f, string name, ExpressionContext c, IReadOnlyList<PgExpr>? values = null)
    {
        bool distinct = f.UniqueRowFilter == UniqueRowFilter.Distinct;
        bool star = f.Parameters is [ColumnReferenceExpression { ColumnType: ColumnType.Wildcard }];
        var args = values ?? (star ? [] : f.Parameters.Select(p => Scalar(p, c)).ToList());
        PgFunctionCall Agg(string pg, IReadOnlyList<PgExpr> arguments) => new(pg, arguments) { Distinct = distinct, Star = star };
        return name switch
        {
            "COUNT" or "COUNT_BIG" => Agg("count", args),
            // SUM of real adds in float in SQL Server; PostgreSQL would add in real.
            "SUM" when TypeOf(f.Parameters[0], c)?.Name == "real" =>
                Agg("sum", [new PgCast(args[0], "double precision")]),
            "SUM" or "MIN" or "MAX" => Agg(name.ToLowerInvariant(), args),
            // AVG of integers is an integer in SQL Server (the average truncated); PostgreSQL returns numeric.
            "AVG" when TypeRules.IsInteger(TypeOf(f.Parameters[0], c)) =>
                new PgCast(new PgFunctionCall("trunc", [Agg("avg", args)]), types.Map(TypeOf(f.Parameters[0], c)!).PgType),
            // AVG of money is money (4 decimals) and of decimal(p, s) is decimal(38, max(s, 6)), the
            // average truncated toward zero; PostgreSQL's numeric average carries 16 digits or more.
            "AVG" when TypeOf(f.Parameters[0], c) is { Name: "money" or "smallmoney" or "decimal" or "numeric" } t
                && TypeRules.SumOrAverage(t, average: true) is { } result =>
                new PgCast(new PgFunctionCall("trunc", [Agg("avg", args), new PgLiteral((result.Scale ?? 4).ToString(System.Globalization.CultureInfo.InvariantCulture))]),
                    types.Map(result).PgType),
            "AVG" => Agg("avg", args),
            "STDEV" => Agg("stddev_samp", args),
            "STDEVP" => Agg("stddev_pop", args),
            "VAR" => Agg("var_samp", args),
            "VARP" => Agg("var_pop", args),
            "GROUPING" => Agg("GROUPING", args),
            "APPROX_COUNT_DISTINCT" => new PgFunctionCall("count", args) { Distinct = true },
            "PRODUCT" => Product(f, args, distinct, c),
            "JSON_OBJECTAGG" => JsonObjectAggregate(f, c),
            "JSON_ARRAYAGG" => JsonArrayAggregate(f, c),
            "STRING_AGG" => new PgFunctionCall("string_agg", [PaddedText(f.Parameters[0], c), args[1]])
            {
                OrderBy = f.WithinGroupClause?.OrderByClause?.OrderByElements.Select(o => SortKey(o, c)).ToList() ?? [],
            },
            _ => throw Untranslatable(f, $"the aggregate {name}"),
        };
    }

    /// <summary>
    /// SQL Server 2025's <c>PRODUCT</c>, the mssql_compat aggregate of the argument's result type:
    /// int for the smaller integers, bigint, decimal(38, 6) for decimal and money, float for float
    /// and real (see product.sql).
    /// </summary>
    private PgExpr Product(FunctionCall f, IReadOnlyList<PgExpr> args, bool distinct, ExpressionContext c)
    {
        var type = TypeOf(f.Parameters[0], c);
        string pgType = type?.Name switch
        {
            "tinyint" or "smallint" or "int" or "bit" => "integer",
            "bigint" => "bigint",
            "real" or "float" => "double precision",
            _ => "numeric",
        };
        var call = (PgFunctionCall)Compat("product", [new PgCast(args[0], pgType)], c, f) with { Distinct = distinct };
        return pgType == "numeric" ? new PgCast(call, types.Map(TypeRules.BuiltinReturnType("PRODUCT", [type])!).PgType) : call;
    }

    private PgExpr Windowed(FunctionCall f, string name, ExpressionContext c)
    {
        var over = Window(f.OverClause!, c);
        if (IsAggregate(name))
            return Aggregate(f, name, c) switch
            {
                PgFunctionCall call => call with { Over = over },
                // AVG with its result truncated: trunc(avg(x)) or trunc(avg(x), scale), the window on avg.
                PgCast { Operand: PgFunctionCall { Name: "trunc", Arguments: [PgFunctionCall avg, ..] } trunc } cast =>
                    cast with { Operand = trunc with { Arguments = [avg with { Over = over }, .. trunc.Arguments.Skip(1)] } },
                // PRODUCT of decimal: CAST(product(x) AS numeric(38, 6)), the window on product.
                PgCast { Operand: PgFunctionCall call } cast => cast with { Operand = call with { Over = over } },
                _ => throw Untranslatable(f, "this windowed aggregate"),
            };
        string? pg = name switch
        {
            "ROW_NUMBER" or "RANK" or "DENSE_RANK" or "NTILE" or "LAG" or "LEAD" or "FIRST_VALUE" or "LAST_VALUE" or "CUME_DIST" or "PERCENT_RANK" => name.ToLowerInvariant(),
            _ => null,
        };
        if (pg is null)
            throw Untranslatable(f, $"the window function {name}");
        // RESPECT NULLS is the default on both engines; IGNORE NULLS is new in PostgreSQL 19.
        bool ignoreNulls = f.IgnoreRespectNulls is [{ Value: var first }, ..]
            && first.Equals("IGNORE", StringComparison.OrdinalIgnoreCase);
        if (ignoreNulls && options.TargetVersion < 19)
            throw new UntranslatableException(DiagnosticCodes.IgnoreNulls,
                $"{name} … IGNORE NULLS needs PostgreSQL 19 (the target is {options.TargetVersion}): target 19, or rewrite it without IGNORE NULLS: {Text(f)}");
        var args = f.Parameters.Select(p => Scalar(p, c)).ToList();
        if (ignoreNulls && name is "LAG" or "LEAD" && !(args.Count == 1 || (args.Count == 2 && f.Parameters[1] is IntegerLiteral { Value: "1" })))
            return OffsetIgnoringNulls(f, name, args, over);
        return new PgFunctionCall(pg, args) { Over = over, IgnoreNulls = ignoreNulls };
    }

    /// <summary>
    /// <c>LAG</c>/<c>LEAD(x, n, default) IGNORE NULLS</c> with an offset other than 1, or a default.
    /// SQL Server goes to the row n away: past the partition's edge it is the default, otherwise the
    /// first non-NULL value from that row on (away from the current row), or NULL. PostgreSQL 19
    /// counts n non-NULL rows instead (the standard's rule), so the two agree only for
    /// <c>lag(x) IGNORE NULLS</c>. Here the row n away is tested with <c>lag(true, n, false)</c>, and the
    /// value is <c>last_value(x) IGNORE NULLS</c> over the rows from it on.
    /// </summary>
    private static PgCase OffsetIgnoringNulls(FunctionCall f, string name, List<PgExpr> args, PgWindow over)
    {
        if (f.Parameters[1] is not IntegerLiteral { Value: var n })
            throw new UntranslatableException(DiagnosticCodes.IgnoreNulls,
                $"{name} … IGNORE NULLS with an offset that is not a number: PostgreSQL's frame needs it written out: {Text(f)}");
        bool lead = name == "LEAD";
        var exists = new PgFunctionCall(lead ? "lead" : "lag", [new PgKeyword("true"), args[1], new PgKeyword("false")]) { Over = over };
        var value = new PgFunctionCall(lead ? "first_value" : "last_value", [args[0]])
        {
            IgnoreNulls = true,
            Over = over with
            {
                Frame = lead ? $"ROWS BETWEEN {n} FOLLOWING AND UNBOUNDED FOLLOWING" : $"ROWS BETWEEN UNBOUNDED PRECEDING AND {n} PRECEDING",
            },
        };
        return new PgCase(null, [new PgWhen(exists, value)], args.Count > 2 ? args[2] : null);
    }

    private PgWindow Window(OverClause over, ExpressionContext c) =>
        Window(over.WindowName, over.Partitions, over.OrderByClause, over.WindowFrameClause, c);

    /// <summary>A window of a query's WINDOW clause (SQL Server 2022): <c>WINDOW w AS ([base] PARTITION BY … ORDER BY … frame)</c>.</summary>
    public PgNamedWindow NamedWindow(WindowDefinition w, ExpressionContext c) =>
        new(WindowName(w.WindowName), Window(w.RefWindowName, w.Partitions, w.OrderByClause, w.WindowFrameClause, c));

    /// <summary>A window name as PostgreSQL writes it: folded like an alias.</summary>
    private string WindowName(Identifier name) => names.Alias(name.Value);

    private PgWindow Window(Identifier? name, IList<ScalarExpression> partitions, OrderByClause? orderBy, WindowFrameClause? frameClause, ExpressionContext c)
    {
        string? frame = frameClause is { } wf
            ? $"{(wf.WindowFrameType == WindowFrameType.Rows ? "ROWS" : "RANGE")} " + (wf.Bottom is null
                ? Delimiter(wf.Top, c)
                : $"BETWEEN {Delimiter(wf.Top, c)} AND {Delimiter(wf.Bottom, c)}")
            : null;
        return new PgWindow(partitions.Select(p => Scalar(p, c)).ToList(),
            orderBy?.OrderByElements.Select(o => SortKey(o, c)).ToList() ?? [], frame, name is null ? null : WindowName(name));
    }

    private string Delimiter(WindowDelimiter d, ExpressionContext c) => d.WindowDelimiterType switch
    {
        WindowDelimiterType.UnboundedPreceding => "UNBOUNDED PRECEDING",
        WindowDelimiterType.UnboundedFollowing => "UNBOUNDED FOLLOWING",
        WindowDelimiterType.CurrentRow => "CURRENT ROW",
        WindowDelimiterType.ValuePreceding => $"{Text(d.OffsetValue)} PRECEDING",
        _ => $"{Text(d.OffsetValue)} FOLLOWING",
    };

    /// <summary>
    /// An ORDER BY key. SQL Server sorts NULLs first ascending and last descending; PostgreSQL the
    /// other way round, so every key says which it wants.
    /// </summary>
    public PgSortKey SortKey(ExpressionWithSortOrder o, ExpressionContext c)
    {
        bool descending = o.SortOrder == SortOrder.Descending;
        return new PgSortKey(Ordered(o.Expression, c), descending, NullsFirst: !descending);
    }

    // ---- dates ----

    /// <summary>A DATEPART/DATEADD/DATEDIFF part, by its canonical name.</summary>
    private static string DatePart(ScalarExpression part, TSqlFragment source)
    {
        // ScriptDom reads the part keyword (day, mm, …) as an IdentifierLiteral.
        string written = part switch
        {
            IdentifierLiteral id => id.Value,
            ColumnReferenceExpression { MultiPartIdentifier.Identifiers: [var id] } => id.Value,
            StringLiteral s => s.Value,
            _ => throw Untranslatable(source, "a date part that is not a keyword"),
        };
        return written.ToLowerInvariant() switch
        {
            "year" or "yy" or "yyyy" => "year",
            "quarter" or "qq" or "q" => "quarter",
            "month" or "mm" or "m" => "month",
            "dayofyear" or "dy" or "y" => "dayofyear",
            "day" or "dd" or "d" => "day",
            "week" or "wk" or "ww" => "week",
            "weekday" or "dw" or "w" => "weekday",
            "hour" or "hh" => "hour",
            "minute" or "mi" or "n" => "minute",
            "second" or "ss" or "s" => "second",
            "millisecond" or "ms" => "millisecond",
            "microsecond" or "mcs" => "microsecond",
            "nanosecond" or "ns" => "nanosecond",
            "iso_week" or "isowk" or "isoww" => "iso_week",
            "tzoffset" or "tz" => "tzoffset",
            var other => throw Untranslatable(source, $"the date part '{other}'"),
        };
    }

    /// <summary>A value SQL Server would read as a datetime: a string becomes timestamp; timestamptz is taken in UTC.</summary>
    private PgExpr AsTimestamp(ScalarExpression e, ExpressionContext c)
    {
        // A datetimeoffset with a zone of its own compares and counts in UTC, as SQL Server does.
        if (IsOffsetExpression(e))
            return new PgAtTimeZone(Instant(e, c), PgLiteral.String("UTC"));
        var t = TypeOf(e, c);
        var x = Scalar(e, c);
        return t?.Name switch
        {
            "datetimeoffset" => new PgAtTimeZone(x, PgLiteral.String("UTC")),
            "date" or "time" => new PgCast(x, "timestamp"),
            null or "char" or "varchar" or "nchar" or "nvarchar" => new PgCast(x, "timestamp"),
            _ => x,
        };
    }

    private PgExpr DateAdd(FunctionCall f, ExpressionContext c)
    {
        string part = DatePart(f.Parameters[0], f);
        string unit = part switch
        {
            "year" => "1 year",
            "quarter" => "3 months",
            "month" => "1 month",
            "dayofyear" or "day" or "weekday" => "1 day",
            "week" => "7 days",
            "hour" => "1 hour",
            "minute" => "1 minute",
            "second" => "1 second",
            "millisecond" => "1 millisecond",
            "microsecond" => "1 microsecond",
            _ => throw Untranslatable(f, $"DATEADD by {part}"),
        };
        var number = f.Parameters[1];
        PgExpr n = Scalar(number, c);
        // DATEADD truncates a fractional number of units; interval arithmetic would not.
        if (!TypeRules.IsInteger(TypeOf(number, c)) && number is not IntegerLiteral)
            n = new PgFunctionCall("trunc", [n]);
        var dateType = TypeOf(f.Parameters[2], c);
        var date = dateType is null || TypeRules.IsString(dateType) ? new PgCast(Scalar(f.Parameters[2], c), "timestamp") : Scalar(f.Parameters[2], c);
        PgExpr sum = new PgBinary("+", date, new PgBinary("*", n, new PgLiteral($"interval '{unit}'")));
        // A date plus an interval is a timestamp in PostgreSQL; DATEADD on a date returns a date.
        return dateType?.Name == "date" ? new PgCast(sum, "date") : sum;
    }

    private PgExpr DatePartOf(string part, ScalarExpression date, TSqlFragment source, ExpressionContext c)
    {
        if (part == "tzoffset")
            return TzOffset(date, asText: false, source, c);
        var d = WallClock(date, c);
        PgExpr Extract(string field) => new PgCast(new PgTemplate($"extract({field} FROM {{0}})", [d]), "integer");
        switch (part)
        {
            case "year" or "quarter" or "month" or "day" or "hour" or "minute":
                return Extract(part);
            case "dayofyear":
                return Extract("doy");
            case "iso_week":
                return Extract("week");
            case "second":
                return new PgCast(new PgFunctionCall("floor", [new PgTemplate("extract(second FROM {0})", [d])]), "integer");
            case "millisecond":
                return new PgBinary("%", new PgCast(new PgFunctionCall("floor", [new PgTemplate("extract(milliseconds FROM {0})", [d])]), "integer"), new PgLiteral("1000"));
            case "microsecond":
                return new PgBinary("%", new PgCast(new PgTemplate("extract(microseconds FROM {0})", [d]), "integer"), new PgLiteral("1000000"));
            case "weekday":
                c.Report(DiagnosticCodes.DateFirstAssumed, Severity.Info,
                    "DATEPART(weekday) depends on SET DATEFIRST; the translation assumes the default, 7 (Sunday is day 1).");
                return new PgBinary("+", Extract("dow"), new PgLiteral("1"));
            case "week":
                c.Report(DiagnosticCodes.DateFirstAssumed, Severity.Info,
                    "DATEPART(week) depends on SET DATEFIRST; the translation assumes the default, 7 (weeks start on Sunday).");
                return Compat("datepart_week", [d], c, source);
            default:
                throw Untranslatable(source, $"DATEPART({part})");
        }
    }

    // ---- rounding ----

    private PgExpr Round(FunctionCall f, ExpressionContext c)
    {
        var x = Scalar(f.Parameters[0], c);
        if (TypeOf(f.Parameters[0], c)?.Name is "float" or "real")
        {
            x = new PgCast(x, "numeric");
            c.Report(DiagnosticCodes.FloatRounding, Severity.Warning,
                "ROUND on a float rounds its binary value in SQL Server and its decimal value in PostgreSQL; a value ending in 5 at the rounding digit can round the other way.");
        }
        bool truncate = f.Parameters.Count == 3 && f.Parameters[2] is not IntegerLiteral { Value: "0" };
        return new PgFunctionCall(truncate ? "trunc" : "round", [x, Scalar(f.Parameters[1], c)]);
    }

    // ---- JSON ----

    /// <summary>A simple SQL/JSON path (<c>$.a.b[2]</c>, optionally lax) as a PostgreSQL text-array path (<c>{a,b,2}</c>).</summary>
    private static string JsonPath(ScalarExpression path, TSqlFragment source)
    {
        if (path is not StringLiteral { Value: var text })
            throw Untranslatable(source, "a JSON path that is not a literal", DiagnosticCodes.JsonPathUnsupported);
        text = text.Trim();
        if (text.StartsWith("lax ", StringComparison.OrdinalIgnoreCase))
            text = text[4..].TrimStart();
        if (text.StartsWith("strict ", StringComparison.OrdinalIgnoreCase) || !text.StartsWith('$'))
            throw Untranslatable(source, "a strict or non-root JSON path", DiagnosticCodes.JsonPathUnsupported);
        var parts = new List<string>();
        int i = 1;
        while (i < text.Length)
        {
            if (text[i] == '.')
            {
                int start = ++i;
                if (i < text.Length && text[i] == '"')
                {
                    int end = text.IndexOf('"', i + 1);
                    parts.Add(text[(i + 1)..end]);
                    i = end + 1;
                    continue;
                }
                while (i < text.Length && text[i] is not ('.' or '['))
                    i++;
                parts.Add(text[start..i]);
            }
            else if (text[i] == '[')
            {
                int end = text.IndexOf(']', i);
                if (end < 0 || !int.TryParse(text.AsSpan(i + 1, end - i - 1), NumberStyles.None, CultureInfo.InvariantCulture, out _))
                    throw Untranslatable(source, "a JSON path with a wildcard or expression", DiagnosticCodes.JsonPathUnsupported);
                parts.Add(text[(i + 1)..end]);
                i = end + 1;
            }
            else
                throw Untranslatable(source, "this JSON path", DiagnosticCodes.JsonPathUnsupported);
        }
        return "{" + string.Join(',', parts.Select(p => p.Contains(',') || p.Contains('"') || p.Contains(' ') ? "\"" + p.Replace("\"", "\\\"") + "\"" : p)) + "}";
    }

    // ---- hashing and vectors ----

    private PgExpr HashBytes(FunctionCall f, ExpressionContext c)
    {
        if (f.Parameters[0] is not StringLiteral { Value: var algorithm })
            throw Untranslatable(f, "HASHBYTES with an algorithm that is not a literal");
        var type = TypeOf(f.Parameters[1], c);
        PgExpr input = TypeRules.IsString(type) ? HashedBytes(f.Parameters[1], type!, c) : Scalar(f.Parameters[1], c);
        return algorithm.ToUpperInvariant() switch
        {
            "MD5" => new PgFunctionCall("decode", [new PgFunctionCall("md5", [input]), PgLiteral.String("hex")]),
            "SHA2_256" => new PgFunctionCall("sha256", [input]),
            "SHA2_512" => new PgFunctionCall("sha512", [input]),
            "SHA1" or "SHA" => Extension(PermittedExtensions.PgCrypto, new PgFunctionCall("digest", [input, PgLiteral.String("sha1")]), f, c),
            _ => throw Untranslatable(f, $"HASHBYTES('{algorithm}')"),
        };
    }

    /// <summary>
    /// The bytes SQL Server hashes for a string: the bytes it stores (UTF-16LE for nchar and
    /// nvarchar, the collation's code page for char and varchar). Without the compat schema a
    /// varchar value is encoded in its code page directly, and an nvarchar value is hashed as UTF-8
    /// with a warning.
    /// </summary>
    private PgExpr HashedBytes(ScalarExpression value, SqlServerType type, ExpressionContext c)
    {
        var text = PaddedText(value, c);
        if (options.UseCompatSchema)
            return Encoded(text, type, c, value);
        if (!TypeRules.IsUnicode(type))
            return new PgFunctionCall("convert_to", [text, PgLiteral.String(CodePage(type, value))]);
        c.Report(DiagnosticCodes.HashEncodingDiffers, Severity.Warning,
            "HASHBYTES hashes an nvarchar value's UTF-16 bytes in SQL Server; without the compat schema the translation hashes its UTF-8 bytes, so hashes differ for the same text.");
        return new PgFunctionCall("convert_to", [text, PgLiteral.String("UTF8")]);
    }

    /// <summary>
    /// The two strings of EDIT_DISTANCE or JARO_WINKLER, compared as the collation compares them:
    /// lower-cased under a case-insensitive one (an explicit COLLATE first, then a column's, then
    /// the database's). Accent-insensitivity is not reproduced (S2P3058).
    /// </summary>
    private (PgExpr A, PgExpr B) FuzzyArguments(FunctionCall f, ExpressionContext c)
    {
        var first = f.Parameters[0];
        var second = f.Parameters[1];
        string? collation = (first as PrimaryExpression)?.Collation?.Value ?? (second as PrimaryExpression)?.Collation?.Value
            ?? TypeOf(first, c)?.Collation ?? TypeOf(second, c)?.Collation ?? model.Source?.DefaultCollation;
        if (collation?.Contains("_AI", StringComparison.OrdinalIgnoreCase) == true)
            c.Report(DiagnosticCodes.FuzzyMatchAccents, Severity.Warning,
                $"The collation {collation} ignores accents; {f.FunctionName.Value} on PostgreSQL tells 'e' and 'é' apart: {Text(f)}");
        bool caseInsensitive = collation?.Contains("_CI", StringComparison.OrdinalIgnoreCase) == true;
        PgExpr Prepared(ScalarExpression e)
        {
            var text = new PgCast(Text(e, c), "text");
            return caseInsensitive ? Lowered(text) : OnDefaultCollation(text);
        }
        return (Prepared(first), Prepared(second));
    }

    /// <summary>A JSON function's document: SQL Server 2025's json is already jsonb; text is read as json.</summary>
    private PgExpr JsonDocument(ScalarExpression e, ExpressionContext c) =>
        TypeOf(e, c)?.Name == "json" ? Scalar(e, c) : new PgCast(Scalar(e, c), "json");

    /// <summary>VECTOR_NORM's and VECTOR_NORMALIZE's norm: <c>norm1</c>, <c>norm2</c> or <c>norminf</c>.</summary>
    private static string NormType(FunctionCall f, ScalarExpression type) =>
        (type as StringLiteral)?.Value.ToLowerInvariant() is { } norm && norm is "norm1" or "norm2" or "norminf"
            ? norm
            : throw Untranslatable(f, $"{f.FunctionName.Value} with a norm other than 'norm1', 'norm2' or 'norminf' written out");

    /// <summary>A vector's norm: pgvector's vector_norm (Euclidean), or the sum or largest of the elements' absolute values.</summary>
    private static PgExpr VectorNorm(PgExpr v, string norm, FunctionCall f) => norm switch
    {
        "norm2" => new PgFunctionCall("vector_norm", [v]),
        "norm1" => new PgTemplate("(SELECT sum(abs(y)) FROM unnest(CAST({0} AS real[])) AS norm_elements (y))::double precision", [v]),
        _ => new PgTemplate("(SELECT max(abs(y)) FROM unnest(CAST({0} AS real[])) AS norm_elements (y))::double precision", [v]),
    };

    private PgExpr VectorDistance(FunctionCall f, ExpressionContext c)
    {
        if (f.Parameters[0] is not StringLiteral { Value: var metric })
            throw Untranslatable(f, "VECTOR_DISTANCE with a metric that is not a literal");
        var a = Scalar(f.Parameters[1], c);
        var b = Scalar(f.Parameters[2], c);
        PgExpr distance = metric.ToLowerInvariant() switch
        {
            "cosine" => new PgBinary("<=>", a, b),
            "euclidean" => new PgBinary("<->", a, b),
            // SQL Server's dot distance is the negative inner product, as pgvector's <#> is.
            "dot" => new PgBinary("<#>", a, b),
            _ => throw Untranslatable(f, $"VECTOR_DISTANCE('{metric}')"),
        };
        return Extension(PermittedExtensions.Vector, distance, f, c);
    }
}
