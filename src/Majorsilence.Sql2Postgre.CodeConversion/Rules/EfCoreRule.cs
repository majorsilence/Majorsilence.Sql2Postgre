using System.Text;
using Majorsilence.Sql2Postgre.Model;
using Majorsilence.Sql2Postgre.Postgres;
using Majorsilence.Sql2Postgre.Translation.Names;
using Majorsilence.Sql2Postgre.Translation.Sql;
using Majorsilence.Sql2Postgre.Translation.Types;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.Text;
using Microsoft.SqlServer.TransactSql.ScriptDom;
using CSS = Microsoft.CodeAnalysis.CSharp.Syntax;
using VBS = Microsoft.CodeAnalysis.VisualBasic.Syntax;
using DatabaseModel = Majorsilence.Sql2Postgre.Translation.Semantics.SemanticModel;

namespace Majorsilence.Sql2Postgre.CodeConversion.Rules;

/// <summary>
/// Entity Framework Core, in files that import <c>Microsoft.EntityFrameworkCore</c>:
/// <list type="bullet">
/// <item><c>UseSqlServer</c> → <c>UseNpgsql</c>;</item>
/// <item>column types, default and computed SQL through the type mapper and the expression translator;</item>
/// <item>identity columns, and SQL Server-only options removed (S2P8040);</item>
/// <item>EF.Functions methods SQL Server has: DateDiff…, IsDate, IsNumeric and DateFromParts through PostgresEfFunctions (WP A.11), the others reported (S2P8042); migrations reported (S2P8043);</item>
/// <item>with <c>NameStyle = Lower</c>, a loop at the end of <c>OnModelCreating</c> that names every table, column, key, index and foreign key in lower case, as the converted schema does (S2P8041).</item>
/// </list>
/// </summary>
public sealed class EfCoreRule : ICodeRule
{
    /// <summary>Fluent calls with no Npgsql counterpart, removed from their chain.</summary>
    private static readonly HashSet<string> SqlServerOnly = new(StringComparer.OrdinalIgnoreCase)
    {
        "IsClustered", "IsMemoryOptimized", "HasFillFactor", "IsSparse", "HasDatabaseMaxSize", "HasServiceTier", "HasPerformanceLevel",
        "IsCreatedOnline", "SortInTempDb", "HasDataCompression", "UseSqlOutputClause", "UseCompatibilityLevel", "UseAzureSqlDefaults",
        "UseCollation", "HasPrecisionAndScale",
    };

    /// <summary>EF Core 10's vector search calls with no counterpart in Pgvector.EntityFrameworkCore.</summary>
    private static readonly HashSet<string> SqlServerVectorSearch = new(StringComparer.OrdinalIgnoreCase) { "HasVectorIndex", "VectorSearch" };

    /// <summary>The namespace of pgvector's distance methods (L2Distance, CosineDistance, MaxInnerProduct).</summary>
    private const string PgvectorNamespace = "Pgvector.EntityFrameworkCore";

    private static readonly HashSet<string> SqlServerFunctions = new(StringComparer.OrdinalIgnoreCase)
    {
        "DateDiffYear", "DateDiffMonth", "DateDiffWeek", "DateDiffDay", "DateDiffHour", "DateDiffMinute", "DateDiffSecond",
        "DateDiffMillisecond", "DateDiffMicrosecond", "DateDiffNanosecond", "DateFromParts", "DateTimeFromParts", "DateTime2FromParts",
        "DateTimeOffsetFromParts", "SmallDateTimeFromParts", "TimeFromParts", "IsDate", "IsNumeric", "DataLength", "Contains", "FreeText",
        "AtTimeZone", "VectorDistance",
    };

    /// <summary>
    /// A SqlVector property or field, or an EF.Functions.VectorDistance call (WP A.19): the file
    /// belongs to a model with vectors.
    /// </summary>
    public static bool DeclaresVectors(SyntaxNode root) => root.DescendantNodes().Any(n => n switch
    {
        CSS.PropertyDeclarationSyntax p => IsVector(p.Type),
        CSS.FieldDeclarationSyntax f => IsVector(f.Declaration.Type),
        CSS.ParameterSyntax { Parent.Parent: CSS.RecordDeclarationSyntax, Type: { } type } => IsVector(type),
        VBS.PropertyStatementSyntax { AsClause: VBS.SimpleAsClauseSyntax a } => IsVector(a.Type),
        VBS.FieldDeclarationSyntax f => f.Declarators.Any(d => d.AsClause is VBS.SimpleAsClauseSyntax a && IsVector(a.Type)),
        CSS.MemberAccessExpressionSyntax m => IsVectorDistance(m.Expression, m.Name.Identifier.ValueText),
        VBS.MemberAccessExpressionSyntax { Expression: { } e } m => IsVectorDistance(e, m.Name.Identifier.ValueText),
        _ => false,
    });

    private static bool IsVector(SyntaxNode type) =>
        System.Text.RegularExpressions.Regex.IsMatch(type.ToString(), @"^(?:(?:Global\.|global::)?Microsoft\.Data\.SqlTypes\.)?SqlVector\b");

    private static bool IsVectorDistance(SyntaxNode receiver, string method) =>
        method.Equals("VectorDistance", StringComparison.OrdinalIgnoreCase) && receiver.ToString().EndsWith("EF.Functions", StringComparison.OrdinalIgnoreCase);

    public void Apply(CodeContext context)
    {
        if (!context.Imports.Any(i => i.StartsWith("Microsoft.EntityFrameworkCore", StringComparison.Ordinal)))
            return;
        bool cs = context.Root is CSS.CompilationUnitSyntax;
        var names = new NameMapper(context.Options.Schema);
        bool vectors = context.Options.Schema.AllowsExtension(PermittedExtensions.Vector)
                       && (context.Options.EfVectors || DeclaresVectors(context.Root));
        foreach (var call in Invocations(context.Root))
            Invocation(context, call, names, cs, vectors);
        if (context.Path.Replace('\\', '/').Contains("/Migrations/", StringComparison.OrdinalIgnoreCase) || context.Path.StartsWith("Migrations", StringComparison.OrdinalIgnoreCase)
            || context.Text.ToString().Contains("\"SqlServer:", StringComparison.Ordinal))
            context.Report(DiagnosticCodes.EfMigrations, Severity.Warning, context.Root.GetFirstToken(),
                "An EF Core migration made for SQL Server (SqlServer: annotations, SQL Server column types): regenerate the migrations against PostgreSQL (dotnet ef migrations add) from the converted model rather than convert them.");
        Naming(context, cs);
        if (vectors)
            VectorConventions(context);
    }

    /// <summary>A fluent call: its method name token, the member access holding it, and its arguments.</summary>
    private sealed record Call(SyntaxToken Method, SyntaxNode Invocation, SyntaxNode? Access, IReadOnlyList<SyntaxNode> Arguments, string Receiver);

    private static IEnumerable<Call> Invocations(SyntaxNode root) => root.DescendantNodes().Select(n => n switch
    {
        CSS.InvocationExpressionSyntax { Expression: CSS.MemberAccessExpressionSyntax ma } i =>
            new Call(ma.Name.Identifier, i, ma, i.ArgumentList.Arguments.Select(a => (SyntaxNode)a.Expression).ToList(), ma.Expression.ToString()),
        VBS.InvocationExpressionSyntax { Expression: VBS.MemberAccessExpressionSyntax ma } i =>
            new Call(ma.Name.Identifier, i, ma, i.ArgumentList?.Arguments.OfType<VBS.SimpleArgumentSyntax>().Select(a => (SyntaxNode)a.Expression).ToList() ?? [], ma.Expression?.ToString() ?? ""),
        _ => null,
    }).OfType<Call>().ToList();

    private static void Invocation(CodeContext c, Call call, NameMapper names, bool cs, bool vectors)
    {
        string method = call.Method.ValueText;
        bool Is(string name) => method.Equals(name, StringComparison.OrdinalIgnoreCase);
        if (Is("UseSqlServer") || Is("UseAzureSql"))
        {
            c.Edit(call.Method, "UseNpgsql", "EF Core provider → Npgsql");
            if (vectors)
                UsePgvector(c, call, cs);
            if (Is("UseAzureSql"))
                c.Report(DiagnosticCodes.EfSqlServerOnly, Severity.Info, call.Method, "UseAzureSql becomes UseNpgsql; Azure SQL options do not carry over.");
        }
        else if (Is("UseIdentityColumn"))
        {
            c.Edit(TextSpan.FromBounds(call.Method.SpanStart, call.Invocation.Span.End), "UseIdentityByDefaultColumn()", "identity column");
            if (call.Arguments.Count > 0)
                c.Report(DiagnosticCodes.EfSqlServerOnly, Severity.Info, call.Method,
                    "UseIdentityColumn's seed and increment are dropped: add .HasIdentityOptions(startValue: …, incrementBy: …) if they matter (the converted schema keeps them).");
        }
        else if (Is("UseIdentityColumns"))
            c.Edit(TextSpan.FromBounds(call.Method.SpanStart, call.Invocation.Span.End), "UseIdentityByDefaultColumns()", "identity columns");
        else if (Is("HasColumnType") && call.Arguments is [var typeArgument, ..] && c.Language.StringValue(typeArgument) is { } type)
        {
            if (ColumnType(type, c.Options) is { } pg && pg != type)
                c.Edit(typeArgument, c.Language.StringLiteral(pg, typeArgument), $"column type {type} → {pg}");
        }
        else if ((Is("HasDefaultValueSql") || Is("HasComputedColumnSql")) && call.Arguments is [var sqlArgument, ..] && c.Language.StringValue(sqlArgument) is { } sql)
        {
            var model = c.Options.Model ?? DatabaseModel.Build(new SourceDatabase("", "", 160, [], [], [], [], [], []));
            var translated = CommandTranslator.Translate("SELECT " + sql, model, c.Options.Schema, c.Path);
            if (translated.Diagnostics.Any(d => d.Severity == Severity.Error) || !translated.Sql.StartsWith("SELECT ", StringComparison.Ordinal))
                c.Report(DiagnosticCodes.EfSqlServerOnly, Severity.Warning, sqlArgument, $"{method}(\"{sql}\") could not be translated: write the PostgreSQL expression.");
            else if (translated.Sql["SELECT ".Length..] is var expression && expression != sql)
                c.Edit(sqlArgument, c.Language.StringLiteral(expression, sqlArgument), $"{method} translated");
        }
        else if (Is("HasDefaultSchema") && call.Arguments is [var schemaArgument] && c.Language.StringValue(schemaArgument) is { } schema)
        {
            string converted = names.Schema(schema);
            if (converted != schema)
                c.Edit(schemaArgument, c.Language.StringLiteral(converted, schemaArgument), "default schema as converted");
        }
        else if (SqlServerOnly.Contains(method) && call.Access is not null)
        {
            // Remove ".Method(…)" from the chain, keeping what comes before it.
            var dot = call.Access switch
            {
                CSS.MemberAccessExpressionSyntax m => m.OperatorToken,
                VBS.MemberAccessExpressionSyntax m => m.OperatorToken,
                _ => default,
            };
            c.Edit(TextSpan.FromBounds(dot.SpanStart, call.Invocation.Span.End), "", $"{method} has no PostgreSQL counterpart");
            c.Report(DiagnosticCodes.EfSqlServerOnly, Severity.Info, call.Method, $"{method}(…) is SQL Server's and is removed.");
        }
        else if (Is("IsTemporal") || Is("ToTable") && call.Arguments.Any(a => a.ToString().Contains("IsTemporal", StringComparison.Ordinal)))
            c.Report(DiagnosticCodes.EfSqlServerFunction, Severity.Error, call.Method,
                "Temporal tables (IsTemporal) have no PostgreSQL counterpart: keep history with a trigger into a history table, and query it explicitly.");
        else if (SqlServerVectorSearch.Contains(method))
            c.Report(DiagnosticCodes.EfSqlServerFunction, Severity.Error, call.Method,
                $"{method} is the SQL Server provider's: the converted schema holds the vector index, and a query orders by L2Distance, CosineDistance or MaxInnerProduct ({PgvectorNamespace}) and takes the first rows.");
        else if (call.Receiver.EndsWith("EF.Functions", StringComparison.Ordinal) && SqlServerFunctions.Contains(method))
            Function(c, call, cs);
    }

    /// <summary>EF.Functions.DateDiffX parts that mssql_compat.datediff counts as SQL Server does.</summary>
    private static readonly Dictionary<string, string> DateDiffParts = new(StringComparer.OrdinalIgnoreCase)
    {
        ["DateDiffYear"] = "year", ["DateDiffMonth"] = "month", ["DateDiffWeek"] = "week", ["DateDiffDay"] = "day", ["DateDiffHour"] = "hour",
        ["DateDiffMinute"] = "minute", ["DateDiffSecond"] = "second", ["DateDiffMillisecond"] = "millisecond", ["DateDiffMicrosecond"] = "microsecond",
        ["DateDiffNanosecond"] = "nanosecond",
    };

    /// <summary>EF.Functions methods that become the PostgresEfFunctions method of the same name: the compat helper behind it, and the number of arguments.</summary>
    private static readonly Dictionary<string, (string Helper, int Arguments)> Renamed = new(StringComparer.OrdinalIgnoreCase)
    {
        ["DateTimeFromParts"] = ("datetimefromparts", 7), ["DateTime2FromParts"] = ("datetime2fromparts", 8),
        ["SmallDateTimeFromParts"] = ("smalldatetimefromparts", 5), ["TimeFromParts"] = ("timefromparts", 5),
        ["DataLength"] = ("datalength_nvarchar", 1),
        ["AtTimeZone"] = ("time_zone", 2), ["DateTimeOffsetFromParts"] = ("datetimeoffsetfromparts", 10),
    };

    /// <summary>
    /// A SQL Server EF.Functions method (WP A.11): DateDiff…, IsDate, IsNumeric and DateFromParts
    /// become PostgresEfFunctions methods, which EF maps to mssql_compat helpers and make_date;
    /// the others stay reported.
    /// </summary>
    private static void Function(CodeContext c, Call call, bool cs)
    {
        string method = call.Method.ValueText;
        var (open, close) = call.Invocation switch
        {
            CSS.InvocationExpressionSyntax i => (i.ArgumentList.OpenParenToken, i.ArgumentList.CloseParenToken),
            VBS.InvocationExpressionSyntax { ArgumentList: { } a } => (a.OpenParenToken, a.CloseParenToken),
            _ => (default, default),
        };
        bool compat = c.Options.Schema.UseCompatSchema;
        if (method.Equals("VectorDistance", StringComparison.OrdinalIgnoreCase))
        {
            VectorDistance(c, call, cs, open, close);
            return;
        }
        if (method.Equals("Contains", StringComparison.OrdinalIgnoreCase) || method.Equals("FreeText", StringComparison.OrdinalIgnoreCase))
        {
            FullText(c, call, open, close);
            return;
        }
        string? helper = null;
        string? replacement = null;
        if (DateDiffParts.TryGetValue(method, out var part) && compat && call.Arguments.Count == 2)
        {
            replacement = $"{CodeHelpers.EfFunctions}.DateDiff(\"{part}\", ";
            helper = "datediff";
        }
        else if ((method.Equals("IsDate", StringComparison.OrdinalIgnoreCase) || method.Equals("IsNumeric", StringComparison.OrdinalIgnoreCase)) && compat && call.Arguments.Count == 1)
        {
            string name = method.Equals("IsDate", StringComparison.OrdinalIgnoreCase) ? "IsDate" : "IsNumeric";
            replacement = $"({CodeHelpers.EfFunctions}.{name}(";
            helper = name.ToLowerInvariant();
            c.Edit(close, cs ? ") == 1)" : ") = 1)", $"EF.Functions.{name} → {CodeHelpers.EfFunctions}.{name} = 1");
        }
        else if (method.Equals("DateFromParts", StringComparison.OrdinalIgnoreCase) && call.Arguments.Count == 3)
            replacement = $"{CodeHelpers.EfFunctions}.DateFromParts(";
        else if (Renamed.TryGetValue(method, out var renamed) && compat && call.Arguments.Count == renamed.Arguments)
        {
            replacement = $"{CodeHelpers.EfFunctions}.{Renamed.Keys.First(k => k.Equals(method, StringComparison.OrdinalIgnoreCase))}(";
            helper = renamed.Helper;
        }
        if (replacement is null || open.RawKind == 0)
        {
            c.Report(DiagnosticCodes.EfSqlServerFunction, Severity.Error, call.Method,
                $"EF.Functions.{method} is SQL Server's: write it with what Npgsql translates (date arithmetic such as (end.Date - start.Date).Days, string methods, or EF.Functions.ILike / to_tsvector for search).");
            return;
        }
        c.Edit(TextSpan.FromBounds(call.Access!.SpanStart, open.Span.End), replacement, $"EF.Functions.{method} → {CodeHelpers.EfFunctions}");
        c.Helpers.Add(CodeHelpers.EfFunctions);
        if (helper is not null)
            c.CompatFunctions.Add(helper);
        string file = CodeHelpers.FileName(CodeHelpers.EfFunctions, c.Language.Name);
        c.Report(DiagnosticCodes.EfSqlServerFunction, Severity.Warning, call.Method,
            helper is null
                ? $"EF.Functions.{method} becomes {CodeHelpers.EfFunctions}.{method}, from a class the converter adds to the project ({file}), which EF maps to PostgreSQL's make_date "
                  + "once PostgresEfFunctions.Register(modelBuilder) runs in OnModelCreating."
                : $"EF.Functions.{method} becomes a {CodeHelpers.EfFunctions} method, from a class the converter adds to the project ({file}), which EF maps to "
                  + $"{c.Options.Schema.CompatSchemaName}.{helper} (SQL Server's behaviour) once PostgresEfFunctions.Register(modelBuilder) runs in OnModelCreating. "
                  + $"The helper must exist in the database: sql2pg code writes it to {CodeHelpers.CompatScript}. "
                  + (helper == "datediff" ? "DateTime and DateOnly arguments are covered; DateTimeOffset, TimeSpan and TimeOnly are not. " : "")
                  + (helper is "time_zone" or "datetimeoffsetfromparts" ? "A DateTimeOffset read from PostgreSQL has offset zero, where SQL Server gives the zone's: the same instant. " : "")
                  + (helper == "datalength_nvarchar" ? "A string counts UTF-16 bytes, as SQL Server does for nvarchar (EF's default); a varchar column counts one byte per character there, and the other argument types (numbers, dates) are not covered. " : ""));
    }

    /// <summary>
    /// <c>EF.Functions.Contains(column, condition[, language])</c> and <c>FreeText</c> (WP A.16) become
    /// Npgsql's <c>ToTsVector(config, column).Matches(…)</c>, the converted full-text index's
    /// expression, with the condition read by mssql_compat.contains_query or freetext_query.
    /// </summary>
    private static void FullText(CodeContext c, Call call, SyntaxToken open, SyntaxToken close)
    {
        bool contains = call.Method.ValueText.Equals("Contains", StringComparison.OrdinalIgnoreCase);
        string method = contains ? "Contains" : "FreeText";
        void Reported(string why) => c.Report(DiagnosticCodes.EfSqlServerFunction, Severity.Error, call.Method,
            $"EF.Functions.{method} was not converted: {why}. Write it as EF.Functions.ToTsVector(config, column).Matches(…), with the configuration of the column's full-text index.");

        if (!c.Options.Schema.UseCompatSchema)
        {
            Reported("its search condition is read by an mssql_compat helper, and the compat schema is disabled");
            return;
        }
        if (open.RawKind == 0 || call.Arguments.Count is not (2 or 3) || call.Arguments.Any(Named))
        {
            Reported("it takes a column, a condition and optionally a language, without names");
            return;
        }
        int? language = null;
        if (call.Arguments.Count == 3)
        {
            if (!int.TryParse(call.Arguments[2].ToString(), System.Globalization.NumberStyles.None, System.Globalization.CultureInfo.InvariantCulture, out int lcid))
            {
                Reported("its language is not a constant LCID");
                return;
            }
            language = lcid;
        }
        var (config, isXml) = FullTextColumnConfig(c.Options.Model, ColumnName(c, call.Arguments[0]));
        if (isXml)
        {
            Reported("the full-text column is xml, whose index is over its text");
            return;
        }
        config ??= language is { } l ? FullTextSearch.Config(l) ?? "simple" : null;
        if (config is null)
        {
            Reported(c.Options.Model is null
                ? "the configuration of its full-text index is not known without --source"
                : "no single full-text configuration is known for its column in --source");
            return;
        }
        string queryConfig = language is { } asked ? FullTextSearch.Config(asked) ?? "simple" : config;
        string function = contains ? "ContainsQuery" : "FreeTextQuery";
        string Literal(string value) => c.Language.StringLiteral(value, call.Arguments[0]);
        SyntaxToken CommaBefore(SyntaxNode argument) => argument.GetFirstToken().GetPreviousToken();

        c.Edit(TextSpan.FromBounds(call.Method.SpanStart, open.Span.End), $"ToTsVector({Literal(config)}, ", $"EF.Functions.{method} → text search");
        c.Edit(CommaBefore(call.Arguments[1]), $").Matches({CodeHelpers.EfFunctions}.{function}({Literal(queryConfig)},", $"EF.Functions.{method}: the condition");
        if (language is not null)
            c.Edit(TextSpan.FromBounds(CommaBefore(call.Arguments[2]).SpanStart, call.Arguments[2].Span.End), "", "the language is the configuration");
        c.Edit(close, "))", $"EF.Functions.{method}: closed");
        c.Helpers.Add(CodeHelpers.EfFunctions);
        string helper = contains ? "contains_query" : "freetext_query";
        c.CompatFunctions.Add(helper);
        c.Report(DiagnosticCodes.EfSqlServerFunction, Severity.Warning, call.Method,
            $"EF.Functions.{method} becomes PostgreSQL text search in the {config} configuration, which uses the converted full-text index; "
            + $"{CodeHelpers.EfFunctions}.{function} is {c.Options.Schema.CompatSchemaName}.{helper} (sql2pg code writes it to {CodeHelpers.CompatScript}), mapped once "
            + "PostgresEfFunctions.Register(modelBuilder) runs in OnModelCreating. Which rows match differs as S2P3042 describes: stemming and stop words are PostgreSQL's.");
    }

    // ---- vectors (WP A.19) ----

    /// <summary>
    /// <c>EF.Functions.VectorDistance(metric, a, b)</c> becomes pgvector's <c>a.CosineDistance(b)</c>,
    /// <c>a.L2Distance(b)</c> or <c>a.MaxInnerProduct(b)</c>, with <c>.ToVector()</c> on an operand
    /// that is not part of the query.
    /// </summary>
    private static void VectorDistance(CodeContext c, Call call, bool cs, SyntaxToken open, SyntaxToken close)
    {
        void Reported(string why) => c.Report(DiagnosticCodes.EfSqlServerFunction, Severity.Error, call.Method,
            $"EF.Functions.VectorDistance was not converted: {why}. Write it as a.CosineDistance(b), a.L2Distance(b) or a.MaxInnerProduct(b) ({PgvectorNamespace}).");

        if (!c.Options.Schema.AllowsExtension(PermittedExtensions.Vector))
        {
            Reported("the database is converted without the vector (pgvector) extension");
            return;
        }
        if (open.RawKind == 0 || close.RawKind == 0 || call.Arguments.Count != 3 || call.Arguments.Any(Named))
        {
            Reported("it takes a metric and two vectors, without names");
            return;
        }
        string? metric = c.Language.StringValue(call.Arguments[0]);
        string? method = metric?.ToLowerInvariant() switch
        {
            "cosine" => "CosineDistance",
            "euclidean" => "L2Distance",
            "dot" => "MaxInnerProduct",
            _ => null,
        };
        if (method is null)
        {
            Reported("its metric is not the literal \"cosine\", \"euclidean\" or \"dot\"");
            return;
        }
        var (a, b) = (call.Arguments[1], call.Arguments[2]);
        var variables = QueryVariables(call.Invocation);
        bool InQuery(SyntaxNode operand) => operand.DescendantNodesAndSelf().Any(n => n switch
        {
            CSS.IdentifierNameSyntax id => variables.Contains(id.Identifier.ValueText),
            VBS.IdentifierNameSyntax id => variables.Contains(id.Identifier.ValueText.ToLowerInvariant()),
            _ => false,
        });
        // A value that is not a variable (new SqlVector<float>(…)) goes as a parameter: EF Core would
        // write a constant into the SQL, which Pgvector.EntityFrameworkCore does not quote.
        bool Wrapped(SyntaxNode operand) => !InQuery(operand) && operand is not (CSS.IdentifierNameSyntax or CSS.MemberAccessExpressionSyntax
            or VBS.IdentifierNameSyntax or VBS.MemberAccessExpressionSyntax);
        string Before(SyntaxNode operand) => Wrapped(operand) ? "EF.Parameter(" : Parenthesized(operand) ? "(" : "";
        string After(SyntaxNode operand) => (!Wrapped(operand) && Parenthesized(operand) ? ")" : "")
            + (InQuery(operand) ? "" : ".ToVector()") + (Wrapped(operand) ? ")" : "");
        static bool Parenthesized(SyntaxNode operand) => operand is not (
            CSS.IdentifierNameSyntax or CSS.MemberAccessExpressionSyntax or CSS.InvocationExpressionSyntax or CSS.ElementAccessExpressionSyntax
            or CSS.BaseObjectCreationExpressionSyntax or CSS.PostfixUnaryExpressionSyntax or CSS.ParenthesizedExpressionSyntax
            or VBS.IdentifierNameSyntax or VBS.MemberAccessExpressionSyntax or VBS.InvocationExpressionSyntax or VBS.ObjectCreationExpressionSyntax
            or VBS.ParenthesizedExpressionSyntax);

        string reason = $"EF.Functions.VectorDistance → {method}";
        c.Edit(TextSpan.FromBounds(call.Invocation.SpanStart, a.SpanStart), Before(a), reason);
        c.Edit(TextSpan.FromBounds(a.Span.End, b.SpanStart), After(a) + $".{method}(", reason);
        if (Before(b) is { Length: > 0 } prefix)
            c.Edit(new TextSpan(b.SpanStart, 0), prefix, reason);
        if (After(b) is { Length: > 0 } suffix)
            c.Edit(new TextSpan(b.Span.End, 0), suffix, reason);

        c.Helpers.Add(CodeHelpers.SqlTypes);
        c.Helpers.Add(CodeHelpers.SqlVector);
        Import(c, cs, PgvectorNamespace);
        c.Report(DiagnosticCodes.EfSqlServerFunction, Severity.Warning, call.Method,
            $"EF.Functions.VectorDistance(\"{metric}\", …) becomes {method}, from {ProjectFiles.PgvectorEfCore}: the same distance, which a vector index of that metric can serve where the query orders by it.");
    }

    /// <summary>The names of the lambda parameters and query range variables around a node (lower case in VB): an expression using one is part of the query.</summary>
    private static HashSet<string> QueryVariables(SyntaxNode at)
    {
        var names = new HashSet<string>(StringComparer.Ordinal);
        foreach (var ancestor in at.Ancestors())
        {
            switch (ancestor)
            {
                case CSS.SimpleLambdaExpressionSyntax l:
                    names.Add(l.Parameter.Identifier.ValueText);
                    break;
                case CSS.ParenthesizedLambdaExpressionSyntax l:
                    names.UnionWith(l.ParameterList.Parameters.Select(p => p.Identifier.ValueText));
                    break;
                case CSS.QueryExpressionSyntax q:
                    names.UnionWith(q.DescendantNodesAndSelf().Select(n => n switch
                    {
                        CSS.FromClauseSyntax f => f.Identifier.ValueText,
                        CSS.JoinClauseSyntax j => j.Identifier.ValueText,
                        CSS.LetClauseSyntax let => let.Identifier.ValueText,
                        CSS.QueryContinuationSyntax into => into.Identifier.ValueText,
                        _ => null,
                    }).OfType<string>());
                    break;
                case VBS.SingleLineLambdaExpressionSyntax or VBS.MultiLineLambdaExpressionSyntax:
                    var header = ancestor is VBS.SingleLineLambdaExpressionSyntax single ? single.SubOrFunctionHeader : ((VBS.MultiLineLambdaExpressionSyntax)ancestor).SubOrFunctionHeader;
                    names.UnionWith(header.ParameterList?.Parameters.Select(p => p.Identifier.Identifier.ValueText.ToLowerInvariant()) ?? []);
                    break;
                case VBS.QueryExpressionSyntax q:
                    names.UnionWith(q.DescendantNodes().OfType<VBS.CollectionRangeVariableSyntax>().Select(v => v.Identifier.Identifier.ValueText.ToLowerInvariant()));
                    names.UnionWith(q.DescendantNodes().OfType<VBS.ExpressionRangeVariableSyntax>().Select(v => v.NameEquals?.Identifier.Identifier.ValueText.ToLowerInvariant()).OfType<string>());
                    break;
            }
        }
        return names;
    }

    /// <summary>Adds an import after the file's EF Core one, once.</summary>
    private static void Import(CodeContext c, bool cs, string ns)
    {
        if (c.Imports.Contains(ns) || c.Edits.Any(e => e.Reason == "import " + ns))
            return;
        SyntaxNode? after = cs
            ? c.Root.DescendantNodes().OfType<CSS.UsingDirectiveSyntax>().LastOrDefault(u => u.Name?.ToString().StartsWith("Microsoft.EntityFrameworkCore", StringComparison.Ordinal) == true)
            : c.Root.DescendantNodes().OfType<VBS.ImportsStatementSyntax>().LastOrDefault(i => i.ToString().Contains("Microsoft.EntityFrameworkCore", StringComparison.OrdinalIgnoreCase));
        if (after is not null)
            c.Edit(new TextSpan(after.Span.End, 0), NewLine(c) + c.Language.Import(ns).TrimEnd(), "import " + ns);
    }

    /// <summary><c>UseNpgsql(…)</c> takes <c>UseVector()</c>: the plugin that maps pgvector's Vector.</summary>
    private static void UsePgvector(CodeContext c, Call call, bool cs)
    {
        const string Reason = "UseNpgsql with pgvector's plugin";
        var (arguments, close) = call.Invocation switch
        {
            CSS.InvocationExpressionSyntax i => (i.ArgumentList.Arguments.Select(a => (SyntaxNode)a.Expression).ToList(), i.ArgumentList.CloseParenToken),
            VBS.InvocationExpressionSyntax { ArgumentList: { } l } => (l.Arguments.OfType<VBS.SimpleArgumentSyntax>().Select(a => (SyntaxNode)a.Expression).ToList(), l.CloseParenToken),
            _ => (new List<SyntaxNode>(), default(SyntaxToken)),
        };
        string added = cs ? "npgsql => npgsql.UseVector()" : "Function(npgsql) npgsql.UseVector()";
        var last = arguments.Count > 0 ? arguments[^1] : null;
        // UseSqlServer(connectionString[, o => …]): the options action is a lambda in the last place.
        switch (last)
        {
            case CSS.LambdaExpressionSyntax { ExpressionBody: { } body }:
                c.Edit(new TextSpan(body.Span.End, 0), ".UseVector()", Reason);
                break;
            case CSS.LambdaExpressionSyntax { Block: { } block } lambda:
            {
                string name = lambda switch
                {
                    CSS.SimpleLambdaExpressionSyntax s => s.Parameter.Identifier.ValueText,
                    CSS.ParenthesizedLambdaExpressionSyntax p => p.ParameterList.Parameters.FirstOrDefault()?.Identifier.ValueText ?? "npgsql",
                    _ => "npgsql",
                };
                BeforeEnd(c, block.CloseBraceToken.SpanStart, $"{name}.UseVector();", Reason);
                break;
            }
            case VBS.SingleLineLambdaExpressionSyntax { Body: VBS.ExpressionSyntax body }:
                c.Edit(new TextSpan(body.Span.End, 0), ".UseVector()", Reason);
                break;
            case VBS.MultiLineLambdaExpressionSyntax lambda:
            {
                string name = lambda.SubOrFunctionHeader.ParameterList?.Parameters.FirstOrDefault()?.Identifier.Identifier.ValueText ?? "npgsql";
                BeforeEnd(c, lambda.EndSubOrFunctionStatement.SpanStart, $"{name}.UseVector()", Reason);
                break;
            }
            case null when close.RawKind != 0:
                c.Edit(new TextSpan(close.SpanStart, 0), added, Reason);
                break;
            default:
                // A connection or a connection string; anything after it is an options action that is not written here.
                if (arguments.Count == 1 && close.RawKind != 0)
                    c.Edit(new TextSpan(close.SpanStart, 0), ", " + added, Reason);
                else
                    c.Report(DiagnosticCodes.EfSqlServerOnly, Severity.Warning, call.Method,
                        "The model uses vectors: add UseVector() to the Npgsql options this call takes (UseNpgsql(…, o => o.UseVector())).");
                break;
        }
        c.Helpers.Add(CodeHelpers.SqlTypes);
        c.Helpers.Add(CodeHelpers.SqlVector);
    }

    /// <summary>A statement as the last of a block: on its own line before the line that ends it, else just before the end.</summary>
    private static void BeforeEnd(CodeContext c, int end, string statement, string reason)
    {
        var line = c.Text.Lines.GetLineFromPosition(end);
        string indent = c.Text.ToString(TextSpan.FromBounds(line.Start, end));
        if (indent.Trim().Length == 0)
            c.Edit(new TextSpan(line.Start, 0), $"{indent}    {statement}{NewLine(c)}", reason);
        else
            c.Edit(new TextSpan(end, 0), statement + " ", reason);
    }

    /// <summary>
    /// Each DbContext's ConfigureConventions (made if there is none) maps PostgresSqlVector&lt;float&gt;
    /// properties to pgvector's Vector with PostgresVectorConverter.
    /// </summary>
    private static void VectorConventions(CodeContext c)
    {
        const string Reason = "ConfigureConventions: vector properties";
        string nl = NewLine(c);
        foreach (var type in c.Root.DescendantNodes())
        {
            SyntaxToken identifier;
            if (type is CSS.ClassDeclarationSyntax cls && cls.BaseList?.Types.Any(t => t.ToString().Contains("DbContext", StringComparison.Ordinal)) == true)
            {
                identifier = cls.Identifier;
                var method = cls.Members.OfType<CSS.MethodDeclarationSyntax>().FirstOrDefault(m => m.Identifier.ValueText == "ConfigureConventions");
                string indent = Indent(c, cls) + "    ";
                string Added(string builder, string inner) => $"{inner}{builder}.Properties<PostgresSqlVector<float>>().HaveConversion<PostgresVectorConverter>();{nl}";
                if (method?.Body is { } body)
                    c.Edit(new TextSpan(LineStart(c, body.CloseBraceToken.SpanStart), 0),
                        Added(method.ParameterList.Parameters.FirstOrDefault()?.Identifier.ValueText ?? "configurationBuilder", indent + "    "), Reason);
                else if (method is null)
                    c.Edit(new TextSpan(LineStart(c, cls.CloseBraceToken.SpanStart), 0),
                        $"{nl}{indent}protected override void ConfigureConventions(ModelConfigurationBuilder configurationBuilder){nl}{indent}{{{nl}"
                        + Added("configurationBuilder", indent + "    ") + indent + "}" + nl, Reason);
                else
                    c.Report(DiagnosticCodes.EfSqlServerOnly, Severity.Warning, method.Identifier,
                        "Add configurationBuilder.Properties<PostgresSqlVector<float>>().HaveConversion<PostgresVectorConverter>() to ConfigureConventions: the model's vector properties need it.");
            }
            else if (type is VBS.ClassBlockSyntax vb && vb.Inherits.Any(i => i.Types.Any(t => t.ToString().Contains("DbContext", StringComparison.OrdinalIgnoreCase))))
            {
                identifier = vb.ClassStatement.Identifier;
                var sub = vb.Members.OfType<VBS.MethodBlockSyntax>().FirstOrDefault(m => m.SubOrFunctionStatement.Identifier.ValueText.Equals("ConfigureConventions", StringComparison.OrdinalIgnoreCase));
                string indent = Indent(c, vb) + "    ";
                string Added(string builder, string inner) => $"{inner}{builder}.Properties(Of PostgresSqlVector(Of Single))().HaveConversion(Of PostgresVectorConverter)(){nl}";
                if (sub is not null)
                    c.Edit(new TextSpan(LineStart(c, sub.EndSubOrFunctionStatement.SpanStart), 0),
                        Added(sub.SubOrFunctionStatement.ParameterList?.Parameters.FirstOrDefault()?.Identifier.Identifier.ValueText ?? "configurationBuilder", indent + "    "), Reason);
                else
                    c.Edit(new TextSpan(LineStart(c, vb.EndClassStatement.SpanStart), 0),
                        $"{nl}{indent}Protected Overrides Sub ConfigureConventions(configurationBuilder As ModelConfigurationBuilder){nl}"
                        + Added("configurationBuilder", indent + "    ") + $"{indent}End Sub{nl}", Reason);
            }
            else
                continue;
            c.Helpers.Add(CodeHelpers.SqlTypes);
            c.Helpers.Add(CodeHelpers.SqlVector);
            c.Helpers.Add(CodeHelpers.EfVector);
            c.Report(DiagnosticCodes.EfSqlServerFunction, Severity.Warning, identifier,
                $"The model's SqlVector properties become PostgresSqlVector, mapped to pgvector's Vector by PostgresVectorConverter ({CodeHelpers.FileName(CodeHelpers.EfVector, c.Language.Name)}) in ConfigureConventions, "
                + $"with {ProjectFiles.PgvectorEfCore}'s UseVector() on UseNpgsql: sql2pg code adds the package to the project file. A configuration that builds its own NpgsqlDataSource also needs UseVector() on its builder.");
        }
    }

    private static bool Named(SyntaxNode argument) =>
        argument.Parent is CSS.ArgumentSyntax { NameColon: not null } or VBS.SimpleArgumentSyntax { IsNamed: true };

    /// <summary>The column a property access names: <c>x.Body</c>, or <c>EF.Property&lt;string&gt;(x, "Body")</c>.</summary>
    private static string? ColumnName(CodeContext c, SyntaxNode argument) => argument switch
    {
        CSS.PostfixUnaryExpressionSyntax forgiving => ColumnName(c, forgiving.Operand),
        CSS.MemberAccessExpressionSyntax m => m.Name.Identifier.ValueText,
        VBS.MemberAccessExpressionSyntax m => m.Name.Identifier.ValueText,
        CSS.InvocationExpressionSyntax { ArgumentList.Arguments: [_, var name] } i when i.Expression.ToString().Contains("EF.Property", StringComparison.Ordinal) =>
            c.Language.StringValue(name.Expression),
        VBS.InvocationExpressionSyntax { ArgumentList.Arguments: [_, VBS.SimpleArgumentSyntax name] } i when i.Expression.ToString().Contains("EF.Property", StringComparison.OrdinalIgnoreCase) =>
            c.Language.StringValue(name.Expression),
        _ => null,
    };

    /// <summary>
    /// The text search configuration of the source's full-text columns named <paramref name="column"/>,
    /// or of all its full-text columns when none is (a property can be mapped to another name), when
    /// they agree on one; and whether such a named column is xml.
    /// </summary>
    private static (string? Config, bool IsXml) FullTextColumnConfig(DatabaseModel? model, string? column)
    {
        var indexed = (model?.Source?.Tables ?? [])
            .SelectMany(t => t.Indexes.Where(i => i.Type == "fulltext" && i.FullText is not null).SelectMany(i => i.FullText!.Columns.Select(f => (
                f.Name,
                Config: FullTextSearch.ColumnConfig(f),
                Type: t.Columns.FirstOrDefault(x => x.Name.Equals(f.Name, StringComparison.OrdinalIgnoreCase))?.Type))))
            .ToList();
        var named = indexed.Where(x => x.Name.Equals(column, StringComparison.OrdinalIgnoreCase)).ToList();
        if (named.Any(x => x.Type?.Name == "xml"))
            return (null, true);
        var configs = (named.Count > 0 ? named : indexed).Select(x => x.Config).Distinct(StringComparer.Ordinal).ToList();
        return (configs.Count == 1 ? configs[0] : null, false);
    }

    /// <summary>A SQL Server column type as the PostgreSQL type the schema converter maps it to.</summary>
    private static string? ColumnType(string type, CodeConversionOptions options)
    {
        var parsed = new TSql170Parser(true).Parse(new StringReader($"DECLARE @x {type};"), out var errors);
        if (errors.Count > 0 || parsed is not TSqlScript { Batches: [{ Statements: [DeclareVariableStatement { Declarations: [{ DataType: { } dataType }] }] }] })
            return null;
        var model = options.Model ?? DatabaseModel.Build(new SourceDatabase("", "", 160, [], [], [], [], [], []));
        var names = new NameMapper(options.Schema);
        return new TypeMapper(options.Schema, names).Map(model.TypeOf(dataType, DatabaseModel.DefaultSchema) with { UserTypeName = null }, null).PgType;
    }

    // ---- naming ----

    /// <summary>
    /// What the converter adds to each DbContext's OnModelCreating (made if there is none):
    /// <c>PostgresEfFunctions.Register(modelBuilder)</c> when the project uses that class (WP A.11),
    /// and, with <c>NameStyle = Lower</c>, a loop that names every table, column, key, index and
    /// foreign key in lower case, as the converted schema does (EF Core quotes names exactly as its
    /// model has them).
    /// </summary>
    private static void Naming(CodeContext c, bool cs)
    {
        bool register = c.Helpers.Contains(CodeHelpers.EfFunctions) || c.Options.RegisterEfFunctions;
        bool lower = c.Options.Schema.NameStyle == NameStyle.Lower;
        bool snake = c.Options.Schema.NameStyle == NameStyle.SnakeCase;
        string schemaArgument = c.Options.Schema.CompatSchemaName == "mssql_compat" ? "" : ", " + c.Language.StringLiteral(c.Options.Schema.CompatSchemaName, c.Root);
        string nl = NewLine(c);
        foreach (var type in c.Root.DescendantNodes())
        {
            switch (type)
            {
                case CSS.ClassDeclarationSyntax cls when cls.BaseList?.Types.Any(t => t.ToString().Contains("DbContext", StringComparison.Ordinal)) == true:
                {
                    if (snake)
                        c.Report(DiagnosticCodes.EfNaming, Severity.Warning, cls.Identifier,
                            "The schema is converted with snake_case names: name the model to match (the EFCore.NamingConventions package's UseSnakeCaseNamingConvention does it).");
                    if (!register && !lower)
                        continue;
                    var method = cls.Members.OfType<CSS.MethodDeclarationSyntax>().FirstOrDefault(m => m.Identifier.ValueText == "OnModelCreating");
                    string indent = Indent(c, cls) + "    ";
                    string Added(string builder, string inner) =>
                        (register ? $"{inner}{CodeHelpers.EfFunctions}.Register({builder}{schemaArgument});{nl}" : "") + (lower ? CSharpLoop(builder, inner, c) : "");
                    if (method?.Body is { } body)
                    {
                        string builder = method.ParameterList.Parameters.FirstOrDefault()?.Identifier.ValueText ?? "modelBuilder";
                        c.Edit(new TextSpan(LineStart(c, body.CloseBraceToken.SpanStart), 0), Added(builder, indent + "    "), "OnModelCreating: what the converted schema needs");
                    }
                    else if (method is null)
                        c.Edit(new TextSpan(LineStart(c, cls.CloseBraceToken.SpanStart), 0),
                            $"{nl}{indent}protected override void OnModelCreating(ModelBuilder modelBuilder){nl}{indent}{{{nl}{indent}    base.OnModelCreating(modelBuilder);{nl}"
                            + Added("modelBuilder", indent + "    ") + indent + "}" + nl, "OnModelCreating: what the converted schema needs");
                    else if (method.ExpressionBody is { } arrow && !method.SemicolonToken.IsMissing)
                    {
                        // => statement; becomes a block holding the statement and what is added.
                        string builder = method.ParameterList.Parameters.FirstOrDefault()?.Identifier.ValueText ?? "modelBuilder";
                        c.Edit(TextSpan.FromBounds(method.ParameterList.Span.End, arrow.Expression.SpanStart), $"{nl}{indent}{{{nl}{indent}    ", "OnModelCreating given a block body");
                        c.Edit(method.SemicolonToken.Span, ";" + nl + Added(builder, indent + "    ") + indent + "}", "OnModelCreating: what the converted schema needs");
                    }
                    else
                        continue;
                    if (lower)
                        c.Report(DiagnosticCodes.EfNaming, Severity.Info, cls.Identifier,
                            "OnModelCreating names every table, column, key, index and foreign key in lower case, as the converted schema does (EF Core quotes names exactly as its model has them).");
                    if (register)
                        c.Helpers.Add(CodeHelpers.EfFunctions);
                    break;
                }
                case VBS.ClassBlockSyntax vb when vb.Inherits.Any(i => i.Types.Any(t => t.ToString().Contains("DbContext", StringComparison.OrdinalIgnoreCase))):
                {
                    if (snake)
                        c.Report(DiagnosticCodes.EfNaming, Severity.Warning, vb.ClassStatement.Identifier,
                            "The schema is converted with snake_case names: name the model to match (the EFCore.NamingConventions package's UseSnakeCaseNamingConvention does it).");
                    if (!register && !lower)
                        continue;
                    var sub = vb.Members.OfType<VBS.MethodBlockSyntax>().FirstOrDefault(m => m.SubOrFunctionStatement.Identifier.ValueText.Equals("OnModelCreating", StringComparison.OrdinalIgnoreCase));
                    string vbIndent = Indent(c, vb) + "    ";
                    string Added(string builder, string inner) =>
                        (register ? $"{inner}{CodeHelpers.EfFunctions}.Register({builder}{schemaArgument}){nl}" : "") + (lower ? VisualBasicLoop(builder, inner, c) : "");
                    if (sub is not null)
                    {
                        string builder = sub.SubOrFunctionStatement.ParameterList?.Parameters.FirstOrDefault()?.Identifier.Identifier.ValueText ?? "modelBuilder";
                        c.Edit(new TextSpan(LineStart(c, sub.EndSubOrFunctionStatement.SpanStart), 0), Added(builder, vbIndent + "    "), "OnModelCreating: what the converted schema needs");
                    }
                    else
                        c.Edit(new TextSpan(LineStart(c, vb.EndClassStatement.SpanStart), 0),
                            $"{nl}{vbIndent}Protected Overrides Sub OnModelCreating(modelBuilder As ModelBuilder){nl}{vbIndent}    MyBase.OnModelCreating(modelBuilder){nl}"
                            + Added("modelBuilder", vbIndent + "    ") + $"{vbIndent}End Sub{nl}", "OnModelCreating: what the converted schema needs");
                    if (lower)
                        c.Report(DiagnosticCodes.EfNaming, Severity.Info, vb.ClassStatement.Identifier,
                            "OnModelCreating names every table, column, key, index and foreign key in lower case, as the converted schema does (EF Core quotes names exactly as its model has them).");
                    if (register)
                        c.Helpers.Add(CodeHelpers.EfFunctions);
                    break;
                }
            }
        }
    }

    private static int LineStart(CodeContext c, int position) => c.Text.Lines.GetLineFromPosition(position).Start;

    private static string NewLine(CodeContext c) => c.Text.ToString().Contains("\r\n", StringComparison.Ordinal) ? "\r\n" : "\n";

    private static string Indent(CodeContext c, SyntaxNode node)
    {
        var line = c.Text.Lines.GetLineFromPosition(node.SpanStart);
        return new string(c.Text.ToString(line.Span).TakeWhile(char.IsWhiteSpace).ToArray());
    }

    /// <summary>The schema as the schema map converts it, lower case otherwise.</summary>
    private static string SchemaSwitch(CodeContext c, bool cs, string variable)
    {
        var map = c.Options.Schema.SchemaMap;
        if (map.Count == 0)
            return $"{variable}.ToLowerInvariant()";
        if (cs)
            return $"{variable}.ToLowerInvariant() switch {{ {string.Join(", ", map.Select(m => $"\"{m.Key.ToLowerInvariant()}\" => \"{m.Value}\""))}, var other => other }}";
        return string.Join("", map.Select(m => $"If({variable}.ToLowerInvariant() = \"{m.Key.ToLowerInvariant()}\", \"{m.Value}\", ")) + $"{variable}.ToLowerInvariant()" + new string(')', map.Count);
    }

    private static string CSharpLoop(string builder, string indent, CodeContext c)
    {
        string nl = NewLine(c);
        var sb = new StringBuilder();
        void Line(string text) => sb.Append(indent).Append(text).Append(nl);
        sb.Append(nl);
        Line("// sql2pg: name tables, columns, keys, indexes and foreign keys as the converted schema does.");
        Line($"foreach (var entity in {builder}.Model.GetEntityTypes())");
        Line("{");
        Line("    if (entity.GetTableName() is { } table)");
        Line("        entity.SetTableName(table.ToLowerInvariant());");
        Line("    if (entity.GetSchema() is { } schema)");
        Line($"        entity.SetSchema({SchemaSwitch(c, true, "schema")});");
        Line("    foreach (var property in entity.GetProperties())");
        Line("    {");
        Line("        property.SetColumnName(property.GetColumnName().ToLowerInvariant());");
        Line("        // datetime and datetime2 are converted to timestamp (without time zone); Npgsql's default for DateTime is timestamptz.");
        Line("        if ((property.ClrType == typeof(System.DateTime) || property.ClrType == typeof(System.DateTime?)) && property.FindAnnotation(\"Relational:ColumnType\") is null)");
        Line("            property.SetColumnType(\"timestamp without time zone\");");
        Line("    }");
        Line("    foreach (var key in entity.GetKeys())");
        Line("        key.SetName(key.GetName()?.ToLowerInvariant());");
        Line("    foreach (var foreignKey in entity.GetForeignKeys())");
        Line("        foreignKey.SetConstraintName(foreignKey.GetConstraintName()?.ToLowerInvariant());");
        Line("    foreach (var index in entity.GetIndexes())");
        Line("        index.SetDatabaseName(index.GetDatabaseName()?.ToLowerInvariant());");
        Line("}");
        return sb.ToString();
    }

    private static string VisualBasicLoop(string builder, string indent, CodeContext c)
    {
        string nl = NewLine(c);
        var sb = new StringBuilder();
        void Line(string text) => sb.Append(indent).Append(text).Append(nl);
        Line("' sql2pg: name tables, columns, keys, indexes and foreign keys as the converted schema does.");
        Line($"For Each entity In {builder}.Model.GetEntityTypes()");
        Line("    If entity.GetTableName() IsNot Nothing Then entity.SetTableName(entity.GetTableName().ToLowerInvariant())");
        Line($"    If entity.GetSchema() IsNot Nothing Then entity.SetSchema({SchemaSwitch(c, false, "entity.GetSchema()")})");
        Line("    For Each [property] In entity.GetProperties()");
        Line("        [property].SetColumnName([property].GetColumnName().ToLowerInvariant())");
        Line("        ' datetime and datetime2 are converted to timestamp (without time zone); Npgsql's default for DateTime is timestamptz.");
        Line("        If ([property].ClrType Is GetType(Date) OrElse [property].ClrType Is GetType(Date?)) AndAlso [property].FindAnnotation(\"Relational:ColumnType\") Is Nothing Then");
        Line("            [property].SetColumnType(\"timestamp without time zone\")");
        Line("        End If");
        Line("    Next");
        Line("    For Each key In entity.GetKeys()");
        Line("        key.SetName(key.GetName()?.ToLowerInvariant())");
        Line("    Next");
        Line("    For Each foreignKey In entity.GetForeignKeys()");
        Line("        foreignKey.SetConstraintName(foreignKey.GetConstraintName()?.ToLowerInvariant())");
        Line("    Next");
        Line("    For Each index In entity.GetIndexes()");
        Line("        index.SetDatabaseName(index.GetDatabaseName()?.ToLowerInvariant())");
        Line("    Next");
        Line("Next");
        return sb.ToString();
    }
}
