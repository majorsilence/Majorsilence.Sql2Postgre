using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.Text;
using CSS = Microsoft.CodeAnalysis.CSharp.Syntax;
using VBS = Microsoft.CodeAnalysis.VisualBasic.Syntax;

namespace Majorsilence.Sql2Postgre.CodeConversion.Rules;

/// <summary>
/// WP A.10: Dapper's table-valued parameters, in a file that imports Dapper. Each becomes
/// <c>PostgresDapperTableValue.From(rows)</c>, a parameter that adds itself as an NpgsqlParameter of
/// <c>NpgsqlDbType.Unknown</c> holding the rows as the text of the routine's composite array:
/// <list type="bullet">
/// <item><c>rows.AsTableValuedParameter(…)</c>: the call (<see cref="Kind.Call"/>);</item>
/// <item>a <c>DataTable</c> passed as a value, which Dapper sends as a table-valued parameter, where
/// the syntax shows it is one: a member of the anonymous object passed to a <c>Query…</c> or
/// <c>Execute…</c> call or to <c>new DynamicParameters(…)</c> (<see cref="Kind.Value"/>). SqlClient
/// refuses a DataTable given to <c>DynamicParameters.Add</c> without AsTableValuedParameter, so that
/// is not looked for;</item>
/// <item>what cannot be rewritten: the static form <c>SqlMapper.AsTableValuedParameter(rows)</c>, and
/// a <c>DataTable</c> under an implicit member name (<c>new { table }</c>) (<see cref="Kind.Refused"/>).</item>
/// </list>
/// </summary>
internal static class DapperTableValues
{
    public enum Kind { Call, Value, Refused }

    /// <summary>One site.</summary>
    /// <param name="At">Where to report.</param>
    /// <param name="Rows">The rows expression (Call, Value).</param>
    /// <param name="Tail">For a call: <c>.AsTableValuedParameter(…)</c> (the static form: what follows the rows), which is replaced by <c>)</c>.</param>
    /// <param name="Head">For the static form: <c>SqlMapper.AsTableValuedParameter(</c>, which is replaced by the call that takes the rows; empty for the extension form.</param>
    /// <param name="Why">For a refused site: what to do.</param>
    public sealed record Site(Kind Kind, SyntaxNode At, SyntaxNode? Rows = null, TextSpan Tail = default, string? Why = null, TextSpan Head = default);

    private const string Method = "AsTableValuedParameter";

    private const string StaticForm = "AsTableValuedParameter without its receiver (a using static of Dapper's SqlMapper) is not rewritten: write rows.AsTableValuedParameter(), which the converter turns into PostgresDapperTableValue.From(rows).";

    private const string ImplicitName = "A DataTable passed under an implicit member name (new { table }) is not rewritten: name the member (new { table = table }), and the converter passes it as PostgresDapperTableValue.From(table).";

    private static bool IsDapperCall(string method) => method.StartsWith("Query", StringComparison.OrdinalIgnoreCase) || method.StartsWith("Execute", StringComparison.OrdinalIgnoreCase);

    private static bool IsDataTableType(string type) => type.Split('.')[^1].Equals("DataTable", StringComparison.OrdinalIgnoreCase);

    public static List<Site> CSharp(SyntaxNode root)
    {
        var sites = new List<Site>();
        foreach (var call in root.DescendantNodes().OfType<CSS.InvocationExpressionSyntax>())
        {
            switch (call.Expression)
            {
                case CSS.MemberAccessExpressionSyntax { Name.Identifier.ValueText: Method } m:
                    if (m.Expression.ToString() is "SqlMapper" or "Dapper.SqlMapper")
                    {
                        // SqlMapper.AsTableValuedParameter(rows[, typeName]): the rows are the first argument.
                        if (call.ArgumentList.Arguments.Count is 1 or 2 && call.ArgumentList.Arguments[0].NameColon is null)
                        {
                            var rows = call.ArgumentList.Arguments[0].Expression;
                            sites.Add(new Site(Kind.Call, m.Name, rows, TextSpan.FromBounds(rows.Span.End, call.Span.End),
                                Head: TextSpan.FromBounds(call.SpanStart, rows.SpanStart)));
                        }
                        else
                            sites.Add(new Site(Kind.Refused, m.Name, Why: "SqlMapper.AsTableValuedParameter takes the rows, then the type name: write it with those two arguments."));
                    }
                    else
                        sites.Add(new Site(Kind.Call, m.Name, m.Expression, TextSpan.FromBounds(m.OperatorToken.SpanStart, call.Span.End)));
                    break;
                case CSS.IdentifierNameSyntax { Identifier.ValueText: Method } bare:
                    sites.Add(new Site(Kind.Refused, bare, Why: StaticForm));
                    break;
                case CSS.MemberAccessExpressionSyntax { Name.Identifier.ValueText: var method } m when IsDapperCall(method):
                    var param = call.ArgumentList.Arguments.FirstOrDefault(a => a.NameColon?.Name.Identifier.ValueText == "param")
                                ?? (call.ArgumentList.Arguments.Count > 1 && call.ArgumentList.Arguments[1].NameColon is null ? call.ArgumentList.Arguments[1] : null);
                    if (param?.Expression is CSS.AnonymousObjectCreationExpressionSyntax anonymous)
                        Members(anonymous, sites);
                    break;
            }
        }
        foreach (var creation in root.DescendantNodes().OfType<CSS.ObjectCreationExpressionSyntax>())
            if (creation.Type.ToString().Split('.')[^1] == "DynamicParameters"
                && creation.ArgumentList?.Arguments is [{ Expression: CSS.AnonymousObjectCreationExpressionSyntax anonymous }])
                Members(anonymous, sites);
        return sites;
    }

    private static void Members(CSS.AnonymousObjectCreationExpressionSyntax anonymous, List<Site> sites)
    {
        foreach (var member in anonymous.Initializers)
        {
            if (!IsDataTable(member.Expression))
                continue;
            sites.Add(member.NameEquals is null
                ? new Site(Kind.Refused, member.Expression, Why: ImplicitName)
                : new Site(Kind.Value, member.Expression, member.Expression));
        }
    }

    /// <summary><c>new DataTable(…)</c>, or a variable or parameter declared as a DataTable or made with <c>new DataTable(…)</c>.</summary>
    private static bool IsDataTable(CSS.ExpressionSyntax value)
    {
        if (value is CSS.ObjectCreationExpressionSyntax created)
            return IsDataTableType(created.Type.ToString());
        if (value is not CSS.IdentifierNameSyntax variable)
            return false;
        var scope = (SyntaxNode?)variable.FirstAncestorOrSelf<CSS.TypeDeclarationSyntax>() ?? variable.SyntaxTree.GetRoot();
        if (scope.DescendantNodes().OfType<CSS.ParameterSyntax>().Any(p => p.Identifier.ValueText == variable.Identifier.ValueText && p.Type is { } t && IsDataTableType(t.ToString())))
            return true;
        return Declarators(variable).Any(d => d.Parent is CSS.VariableDeclarationSyntax declaration
                                              && (IsDataTableType(declaration.Type.ToString())
                                                  || d.Initializer?.Value is CSS.ObjectCreationExpressionSyntax made && IsDataTableType(made.Type.ToString())));
    }

    private static IEnumerable<CSS.VariableDeclaratorSyntax> Declarators(CSS.IdentifierNameSyntax variable)
    {
        var scope = (SyntaxNode?)variable.FirstAncestorOrSelf<CSS.TypeDeclarationSyntax>() ?? variable.SyntaxTree.GetRoot();
        return scope.DescendantNodes().OfType<CSS.VariableDeclaratorSyntax>().Where(d => d.Identifier.ValueText == variable.Identifier.ValueText);
    }

    public static List<Site> VisualBasic(SyntaxNode root)
    {
        var sites = new List<Site>();
        foreach (var call in root.DescendantNodes().OfType<VBS.InvocationExpressionSyntax>())
        {
            var args = call.ArgumentList?.Arguments.OfType<VBS.SimpleArgumentSyntax>().ToList() ?? [];
            switch (call.Expression)
            {
                case VBS.MemberAccessExpressionSyntax m when Is(m.Name.Identifier, Method):
                    if (m.Expression is null)
                        sites.Add(new Site(Kind.Refused, m.Name, Why: StaticForm));
                    else if (m.Expression.ToString() is var target && (target.Equals("SqlMapper", StringComparison.OrdinalIgnoreCase) || target.Equals("Dapper.SqlMapper", StringComparison.OrdinalIgnoreCase)))
                    {
                        if (args.Count is 1 or 2 && args[0].NameColonEquals is null)
                        {
                            var rows = args[0].Expression;
                            sites.Add(new Site(Kind.Call, m.Name, rows, TextSpan.FromBounds(rows.Span.End, call.Span.End),
                                Head: TextSpan.FromBounds(call.SpanStart, rows.SpanStart)));
                        }
                        else
                            sites.Add(new Site(Kind.Refused, m.Name, Why: "SqlMapper.AsTableValuedParameter takes the rows, then the type name: write it with those two arguments."));
                    }
                    else
                        sites.Add(new Site(Kind.Call, m.Name, m.Expression, TextSpan.FromBounds(m.OperatorToken.SpanStart, call.Span.End)));
                    break;
                case VBS.IdentifierNameSyntax bare when Is(bare.Identifier, Method):
                    sites.Add(new Site(Kind.Refused, bare, Why: StaticForm));
                    break;
                case VBS.MemberAccessExpressionSyntax m when IsDapperCall(m.Name.Identifier.ValueText):
                    var param = args.FirstOrDefault(a => a.NameColonEquals is { } n && Is(n.Name.Identifier, "param"))
                                ?? (args.Count > 1 && args[1].NameColonEquals is null ? args[1] : null);
                    if (param?.Expression is VBS.AnonymousObjectCreationExpressionSyntax anonymous)
                        Members(anonymous, sites);
                    break;
            }
        }
        foreach (var creation in root.DescendantNodes().OfType<VBS.ObjectCreationExpressionSyntax>())
            if (Is(creation.Type.ToString().Split('.')[^1], "DynamicParameters")
                && creation.ArgumentList?.Arguments is [VBS.SimpleArgumentSyntax { Expression: VBS.AnonymousObjectCreationExpressionSyntax anonymous }])
                Members(anonymous, sites);
        return sites;
    }

    private static bool Is(SyntaxToken token, string text) => token.ValueText.Equals(text, StringComparison.OrdinalIgnoreCase);

    private static bool Is(string a, string b) => a.Equals(b, StringComparison.OrdinalIgnoreCase);

    private static void Members(VBS.AnonymousObjectCreationExpressionSyntax anonymous, List<Site> sites)
    {
        foreach (var member in anonymous.Initializer.Initializers)
        {
            switch (member)
            {
                case VBS.NamedFieldInitializerSyntax named when IsDataTable(named.Expression):
                    sites.Add(new Site(Kind.Value, named.Expression, named.Expression));
                    break;
                case VBS.InferredFieldInitializerSyntax inferred when IsDataTable(inferred.Expression):
                    sites.Add(new Site(Kind.Refused, inferred.Expression, Why: ImplicitName));
                    break;
            }
        }
    }

    private static bool IsDataTable(VBS.ExpressionSyntax value)
    {
        if (value is VBS.ObjectCreationExpressionSyntax created)
            return IsDataTableType(created.Type.ToString());
        if (value is not VBS.IdentifierNameSyntax variable)
            return false;
        var scope = (SyntaxNode?)variable.FirstAncestorOrSelf<VBS.TypeBlockSyntax>() ?? variable.SyntaxTree.GetRoot();
        if (scope.DescendantNodes().OfType<VBS.ParameterSyntax>().Any(p => Is(p.Identifier.Identifier, variable.Identifier.ValueText) && p.AsClause?.Type is { } t && IsDataTableType(t.ToString())))
            return true;
        return Declarators(variable).Any(d => d.AsClause is VBS.SimpleAsClauseSyntax simple && IsDataTableType(simple.Type.ToString())
                                              || d.AsClause is VBS.AsNewClauseSyntax { NewExpression: VBS.ObjectCreationExpressionSyntax made } && IsDataTableType(made.Type.ToString())
                                              || d.Initializer?.Value is VBS.ObjectCreationExpressionSyntax assigned && IsDataTableType(assigned.Type.ToString()));
    }

    private static IEnumerable<VBS.VariableDeclaratorSyntax> Declarators(VBS.IdentifierNameSyntax variable)
    {
        var scope = (SyntaxNode?)variable.FirstAncestorOrSelf<VBS.TypeBlockSyntax>() ?? variable.SyntaxTree.GetRoot();
        return scope.DescendantNodes().OfType<VBS.VariableDeclaratorSyntax>().Where(d => d.Names.Any(n => Is(n.Identifier, variable.Identifier.ValueText)));
    }
}
