using Microsoft.CodeAnalysis;
using CS = Microsoft.CodeAnalysis.CSharp;
using CSS = Microsoft.CodeAnalysis.CSharp.Syntax;
using VB = Microsoft.CodeAnalysis.VisualBasic;
using VBS = Microsoft.CodeAnalysis.VisualBasic.Syntax;

namespace Majorsilence.Sql2Postgre.CodeConversion.Rules;

/// <summary>
/// WP A.9: the expressions that set a parameter's value, in a file that uses System.Data.SqlTypes.
/// Npgsql writes no SqlTypes value, so each is wrapped in <c>PostgresSqlTypes.Value(…)</c>, which
/// gives the plain value SqlClient sends. Found by syntax:
/// <c>AddWithValue(name, x)</c>, <c>new SqlParameter(name, x)</c>, <c>Value = x</c> or
/// <c>SqlValue = x</c> in its initializer, <c>.SqlValue = x</c>, and <c>.Value = x</c> on a
/// parameter (<c>Parameters[…]</c>, <c>Parameters.Add(…)</c>, <c>CreateParameter()</c>, or a
/// variable declared as or holding one). Literals and <c>DBNull.Value</c> are left alone.
/// </summary>
internal static class SqlTypesValues
{
    private static readonly HashSet<string> ParameterTypes = new(StringComparer.OrdinalIgnoreCase)
    {
        "SqlParameter", "DbParameter", "IDbDataParameter", "IDataParameter",
    };

    private static bool IsParameterType(string type) => ParameterTypes.Contains(type.Split('.')[^1]);

    private static bool IsDbType(string text) => text.Contains("DbType.", StringComparison.OrdinalIgnoreCase);

    public static IEnumerable<SyntaxNode> CSharp(SyntaxNode root)
    {
        foreach (var node in root.DescendantNodes())
        {
            switch (node)
            {
                case CSS.InvocationExpressionSyntax { Expression: CSS.MemberAccessExpressionSyntax { Name.Identifier.ValueText: "AddWithValue" }, ArgumentList.Arguments: [_, var value] }:
                    if (Wrappable(value.Expression))
                        yield return value.Expression;
                    break;
                case CSS.BaseObjectCreationExpressionSyntax creation when IsCreation(creation):
                    if (creation.ArgumentList?.Arguments is [_, var second] && !IsDbType(second.Expression.ToString()) && Wrappable(second.Expression))
                        yield return second.Expression;
                    foreach (var a in creation.Initializer?.Expressions.OfType<CSS.AssignmentExpressionSyntax>() ?? [])
                        if (a.Left is CSS.IdentifierNameSyntax { Identifier.ValueText: "Value" or "SqlValue" } && Wrappable(a.Right))
                            yield return a.Right;
                    break;
                case CSS.AssignmentExpressionSyntax { Left: CSS.MemberAccessExpressionSyntax { Name.Identifier.ValueText: var name, Expression: var target } } a
                    when a.IsKind(CS.SyntaxKind.SimpleAssignmentExpression) && Wrappable(a.Right)
                         && (name == "SqlValue" || name == "Value" && IsParameter(target)):
                    yield return a.Right;
                    break;
            }
        }
    }

    private static bool Wrappable(CSS.ExpressionSyntax value) =>
        value is not (CSS.LiteralExpressionSyntax or CSS.InterpolatedStringExpressionSyntax)
        && value.ToString() is not ("DBNull.Value" or "System.DBNull.Value");

    /// <summary><c>new SqlParameter(…)</c>, or <c>new(…)</c> where a parameter type is declared.</summary>
    private static bool IsCreation(CSS.BaseObjectCreationExpressionSyntax creation) => creation switch
    {
        CSS.ObjectCreationExpressionSyntax o => IsParameterType(o.Type.ToString()),
        CSS.ImplicitObjectCreationExpressionSyntax { Parent: CSS.EqualsValueClauseSyntax { Parent: CSS.VariableDeclaratorSyntax { Parent: CSS.VariableDeclarationSyntax d } } } => IsParameterType(d.Type.ToString()),
        _ => false,
    };

    /// <summary>An expression that is a command parameter.</summary>
    private static bool IsParameter(CSS.ExpressionSyntax target)
    {
        switch (target)
        {
            case CSS.ElementAccessExpressionSyntax { Expression: CSS.MemberAccessExpressionSyntax { Name.Identifier.ValueText: "Parameters" } }:
                return true;
            case CSS.InvocationExpressionSyntax call:
                return IsParameterCall(call);
            case CSS.ParenthesizedExpressionSyntax p:
                return IsParameter(p.Expression);
            case CSS.IdentifierNameSyntax variable:
                string name = variable.Identifier.ValueText;
                var scope = (SyntaxNode?)target.FirstAncestorOrSelf<CSS.TypeDeclarationSyntax>() ?? target.SyntaxTree.GetRoot();
                foreach (var p in scope.DescendantNodes().OfType<CSS.ParameterSyntax>())
                    if (p.Identifier.ValueText == name && p.Type is { } type && IsParameterType(type.ToString()))
                        return true;
                foreach (var d in scope.DescendantNodes().OfType<CSS.VariableDeclaratorSyntax>())
                {
                    if (d.Identifier.ValueText != name || d.Parent is not CSS.VariableDeclarationSyntax declaration)
                        continue;
                    if (IsParameterType(declaration.Type.ToString()))
                        return true;
                    if (d.Initializer?.Value is CSS.InvocationExpressionSyntax call && IsParameterCall(call)
                        || d.Initializer?.Value is CSS.BaseObjectCreationExpressionSyntax creation && IsCreation(creation))
                        return true;
                }
                return false;
            default:
                return false;
        }
    }

    /// <summary><c>….Parameters.Add(…)</c>, <c>….Parameters.AddWithValue(…)</c>, <c>….CreateParameter()</c>.</summary>
    private static bool IsParameterCall(CSS.InvocationExpressionSyntax call) => call.Expression is CSS.MemberAccessExpressionSyntax
    {
        Name.Identifier.ValueText: var method, Expression: var receiver,
    } && (method == "CreateParameter"
          || method is "Add" or "AddWithValue" && receiver is CSS.MemberAccessExpressionSyntax { Name.Identifier.ValueText: "Parameters" });

    public static IEnumerable<SyntaxNode> VisualBasic(SyntaxNode root)
    {
        foreach (var node in root.DescendantNodes())
        {
            switch (node)
            {
                case VBS.InvocationExpressionSyntax { Expression: VBS.MemberAccessExpressionSyntax m, ArgumentList.Arguments: [_, VBS.SimpleArgumentSyntax value] }
                    when Is(m.Name, "AddWithValue") && Wrappable(value.Expression):
                    yield return value.Expression;
                    break;
                case VBS.ObjectCreationExpressionSyntax creation when IsParameterType(creation.Type.ToString()):
                    if (creation.ArgumentList?.Arguments is [_, VBS.SimpleArgumentSyntax second] && !IsDbType(second.Expression.ToString()) && Wrappable(second.Expression))
                        yield return second.Expression;
                    if (creation.Initializer is VBS.ObjectMemberInitializerSyntax initializer)
                        foreach (var f in initializer.Initializers.OfType<VBS.NamedFieldInitializerSyntax>())
                            if ((Is(f.Name, "Value") || Is(f.Name, "SqlValue")) && Wrappable(f.Expression))
                                yield return f.Expression;
                    break;
                case VBS.AssignmentStatementSyntax { Left: VBS.MemberAccessExpressionSyntax { Expression: { } target } m } a
                    when a.IsKind(VB.SyntaxKind.SimpleAssignmentStatement) && Wrappable(a.Right)
                         && (Is(m.Name, "SqlValue") || Is(m.Name, "Value") && IsParameter(target)):
                    yield return a.Right;
                    break;
            }
        }
    }

    private static bool Is(VBS.SimpleNameSyntax name, string text) => name.Identifier.ValueText.Equals(text, StringComparison.OrdinalIgnoreCase);

    private static bool Is(SyntaxToken name, string text) => name.ValueText.Equals(text, StringComparison.OrdinalIgnoreCase);

    private static bool Wrappable(VBS.ExpressionSyntax value) =>
        value is not (VBS.LiteralExpressionSyntax or VBS.InterpolatedStringExpressionSyntax)
        && !value.ToString().Equals("DBNull.Value", StringComparison.OrdinalIgnoreCase)
        && !value.ToString().Equals("System.DBNull.Value", StringComparison.OrdinalIgnoreCase);

    private static bool IsParameter(VBS.ExpressionSyntax target)
    {
        switch (target)
        {
            case VBS.InvocationExpressionSyntax { Expression: VBS.MemberAccessExpressionSyntax m } call:
                // cmd.Parameters("@x") and cmd.Parameters.Item("@x") index the collection.
                return Is(m.Name, "Parameters")
                       || Is(m.Name, "Item") && m.Expression is VBS.MemberAccessExpressionSyntax inner && Is(inner.Name, "Parameters")
                       || IsParameterCall(call);
            case VBS.ParenthesizedExpressionSyntax p:
                return IsParameter(p.Expression);
            case VBS.IdentifierNameSyntax variable:
                string name = variable.Identifier.ValueText;
                var scope = (SyntaxNode?)target.FirstAncestorOrSelf<VBS.TypeBlockSyntax>() ?? target.SyntaxTree.GetRoot();
                foreach (var p in scope.DescendantNodes().OfType<VBS.ParameterSyntax>())
                    if (Is(p.Identifier.Identifier, name) && p.AsClause?.Type is { } type && IsParameterType(type.ToString()))
                        return true;
                foreach (var d in scope.DescendantNodes().OfType<VBS.VariableDeclaratorSyntax>())
                {
                    if (!d.Names.Any(n => Is(n.Identifier, name)))
                        continue;
                    if (d.AsClause is VBS.SimpleAsClauseSyntax simple && IsParameterType(simple.Type.ToString())
                        || d.AsClause is VBS.AsNewClauseSyntax { NewExpression: VBS.ObjectCreationExpressionSyntax created } && IsParameterType(created.Type.ToString()))
                        return true;
                    if (d.Initializer?.Value is VBS.InvocationExpressionSyntax call && IsParameterCall(call)
                        || d.Initializer?.Value is VBS.ObjectCreationExpressionSyntax creation && IsParameterType(creation.Type.ToString()))
                        return true;
                }
                return false;
            default:
                return false;
        }
    }

    private static bool IsParameterCall(VBS.InvocationExpressionSyntax call) => call.Expression is VBS.MemberAccessExpressionSyntax m
        && (Is(m.Name, "CreateParameter")
            || (Is(m.Name, "Add") || Is(m.Name, "AddWithValue")) && m.Expression is VBS.MemberAccessExpressionSyntax inner && Is(inner.Name, "Parameters"));
}
