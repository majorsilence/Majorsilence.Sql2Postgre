using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.Text;
using CSS = Microsoft.CodeAnalysis.CSharp.Syntax;
using VBS = Microsoft.CodeAnalysis.VisualBasic.Syntax;

namespace Majorsilence.Sql2Postgre.CodeConversion.Rules;

/// <summary>
/// A table-valued parameter (<c>SqlDbType.Structured</c>), WP A.8: where the parameter's value is
/// set, and its <c>TypeName</c>. The value is wrapped in <c>PostgresTableValue.From(…)</c>, which
/// writes the rows as the text of the converted routine's composite array; <c>TypeName</c> is
/// removed (NpgsqlParameter has none, and the routine's parameter gives the type).
/// </summary>
internal static class TableValuedParameters
{
    /// <summary>What was found for one Structured parameter.</summary>
    /// <param name="Values">The expressions that set its value.</param>
    /// <param name="TypeNames">The <c>TypeName</c> settings: the span to remove and the name given.</param>
    public sealed record Site(IReadOnlyList<SyntaxNode> Values, IReadOnlyList<(TextSpan Span, string Name)> TypeNames);

    public static Site CSharp(CSS.MemberAccessExpressionSyntax structured, SourceText text)
    {
        var values = new List<SyntaxNode>();
        var typeNames = new List<(TextSpan, string)>();
        var scope = (SyntaxNode?)structured.FirstAncestorOrSelf<CSS.BlockSyntax>() ?? structured.SyntaxTree.GetRoot();
        string? variable = null;

        void Creation(CSS.BaseObjectCreationExpressionSyntax creation)
        {
            // new SqlParameter(name, value): the value constructor.
            if (creation.ArgumentList?.Arguments is [_, var second, ..] && !second.Expression.ToString().Contains("SqlDbType", StringComparison.Ordinal))
                values.Add(second.Expression);
            foreach (var a in creation.Initializer?.Expressions.OfType<CSS.AssignmentExpressionSyntax>() ?? [])
            {
                if (a.Left is CSS.IdentifierNameSyntax { Identifier.ValueText: "Value" })
                    values.Add(a.Right);
                else if (a.Left is CSS.IdentifierNameSyntax { Identifier.ValueText: "TypeName" })
                    typeNames.Add((InitializerElement(creation.Initializer!.Expressions, a), Name(a.Right)));
            }
            variable ??= Variable(creation);
        }

        void Invocation(CSS.InvocationExpressionSyntax call)
        {
            if (call.Expression is CSS.MemberAccessExpressionSyntax { Name.Identifier.ValueText: "AddWithValue" } && call.ArgumentList.Arguments.Count > 1)
                values.Add(call.ArgumentList.Arguments[1].Expression);
            // Parameters.Add(…, Structured).Value = x, and .TypeName = "…".
            if (call.Parent is CSS.MemberAccessExpressionSyntax { Name.Identifier.ValueText: var member } m
                && m.Parent is CSS.AssignmentExpressionSyntax assigned && assigned.Left == m)
            {
                if (member == "Value")
                    values.Add(assigned.Right);
                else if (member == "TypeName" && assigned.Parent is CSS.ExpressionStatementSyntax statement)
                    typeNames.Add((Line(statement, text), Name(assigned.Right)));
            }
            variable ??= Variable(call);
        }

        switch (structured.Parent)
        {
            case CSS.ArgumentSyntax { Parent.Parent: CSS.BaseObjectCreationExpressionSyntax creation }:
                Creation(creation);
                break;
            case CSS.ArgumentSyntax { Parent.Parent: CSS.InvocationExpressionSyntax call }:
                Invocation(call);
                break;
            case CSS.AssignmentExpressionSyntax { Parent: CSS.InitializerExpressionSyntax { Parent: CSS.BaseObjectCreationExpressionSyntax creation } } a when a.Right == structured:
                Creation(creation);
                break;
            case CSS.AssignmentExpressionSyntax { Left: CSS.MemberAccessExpressionSyntax { Expression: var target } } a when a.Right == structured:
                if (target is CSS.IdentifierNameSyntax v)
                {
                    variable = v.Identifier.ValueText;
                    // The parameter as it was created: AddWithValue(name, value) or new SqlParameter(name, value).
                    var initial = scope.DescendantNodes().OfType<CSS.VariableDeclaratorSyntax>().FirstOrDefault(d => d.Identifier.ValueText == variable)?.Initializer?.Value;
                    if (initial is CSS.InvocationExpressionSyntax call)
                        Invocation(call);
                    else if (initial is CSS.BaseObjectCreationExpressionSyntax creation)
                        Creation(creation);
                }
                else if (target is CSS.InvocationExpressionSyntax call)
                    Invocation(call);
                break;
        }

        if (variable is not null)
            foreach (var a in scope.DescendantNodes().OfType<CSS.AssignmentExpressionSyntax>())
            {
                if (a.Left is not CSS.MemberAccessExpressionSyntax { Expression: CSS.IdentifierNameSyntax v, Name.Identifier.ValueText: var member } || v.Identifier.ValueText != variable)
                    continue;
                if (member == "Value")
                    values.Add(a.Right);
                else if (member == "TypeName" && a.Parent is CSS.ExpressionStatementSyntax statement)
                    typeNames.Add((Line(statement, text), Name(a.Right)));
            }
        return new Site(values.DistinctBy(v => v.SpanStart).ToList(), typeNames.Distinct().ToList());
    }

    public static Site VisualBasic(VBS.MemberAccessExpressionSyntax structured, SourceText text)
    {
        var values = new List<SyntaxNode>();
        var typeNames = new List<(TextSpan, string)>();
        var scope = (SyntaxNode?)structured.FirstAncestorOrSelf<VBS.MethodBlockBaseSyntax>() ?? structured.SyntaxTree.GetRoot();
        string? variable = null;
        static bool Is(string name, string expected) => name.Equals(expected, StringComparison.OrdinalIgnoreCase);

        void Creation(VBS.ObjectCreationExpressionSyntax creation)
        {
            if (creation.ArgumentList?.Arguments is [_, VBS.SimpleArgumentSyntax second, ..] && !second.Expression.ToString().Contains("SqlDbType", StringComparison.OrdinalIgnoreCase))
                values.Add(second.Expression);
            if (creation.Initializer is VBS.ObjectMemberInitializerSyntax initializer)
                foreach (var f in initializer.Initializers.OfType<VBS.NamedFieldInitializerSyntax>())
                {
                    if (Is(f.Name.Identifier.ValueText, "Value"))
                        values.Add(f.Expression);
                    else if (Is(f.Name.Identifier.ValueText, "TypeName"))
                        typeNames.Add((InitializerElement(initializer.Initializers, f), Name(f.Expression)));
                }
            variable ??= Variable(creation);
        }

        void Invocation(VBS.InvocationExpressionSyntax call)
        {
            if (call.Expression is VBS.MemberAccessExpressionSyntax { Name.Identifier.ValueText: var method } && Is(method, "AddWithValue")
                && call.ArgumentList?.Arguments is [_, VBS.SimpleArgumentSyntax value, ..])
                values.Add(value.Expression);
            if (call.Parent is VBS.MemberAccessExpressionSyntax { Name.Identifier.ValueText: var member } m
                && m.Parent is VBS.AssignmentStatementSyntax assigned && assigned.Left == m)
            {
                if (Is(member, "Value"))
                    values.Add(assigned.Right);
                else if (Is(member, "TypeName"))
                    typeNames.Add((Line(assigned, text), Name(assigned.Right)));
            }
            variable ??= Variable(call);
        }

        switch (structured.Parent)
        {
            case VBS.SimpleArgumentSyntax { Parent.Parent: VBS.ObjectCreationExpressionSyntax creation }:
                Creation(creation);
                break;
            case VBS.SimpleArgumentSyntax { Parent.Parent: VBS.InvocationExpressionSyntax call }:
                Invocation(call);
                break;
            case VBS.NamedFieldInitializerSyntax { Parent.Parent: VBS.ObjectCreationExpressionSyntax creation }:
                Creation(creation);
                break;
            case VBS.AssignmentStatementSyntax { Left: VBS.MemberAccessExpressionSyntax { Expression: var target } } a when a.Right == structured:
                if (target is VBS.IdentifierNameSyntax v)
                {
                    variable = v.Identifier.ValueText;
                    var declarator = scope.DescendantNodes().OfType<VBS.VariableDeclaratorSyntax>()
                        .FirstOrDefault(d => d.Names.Any(n => Is(n.Identifier.ValueText, variable)));
                    var initial = declarator?.Initializer?.Value ?? (declarator?.AsClause as VBS.AsNewClauseSyntax)?.NewExpression;
                    if (initial is VBS.InvocationExpressionSyntax call)
                        Invocation(call);
                    else if (initial is VBS.ObjectCreationExpressionSyntax creation)
                        Creation(creation);
                }
                else if (target is VBS.InvocationExpressionSyntax call)
                    Invocation(call);
                break;
        }

        if (variable is not null)
            foreach (var a in scope.DescendantNodes().OfType<VBS.AssignmentStatementSyntax>())
            {
                if (a.Left is not VBS.MemberAccessExpressionSyntax { Expression: VBS.IdentifierNameSyntax v, Name.Identifier.ValueText: var member } || !Is(v.Identifier.ValueText, variable))
                    continue;
                if (Is(member, "Value"))
                    values.Add(a.Right);
                else if (Is(member, "TypeName"))
                    typeNames.Add((Line(a, text), Name(a.Right)));
            }
        return new Site(values.DistinctBy(v => v.SpanStart).ToList(), typeNames.Distinct().ToList());
    }

    /// <summary>The variable a parameter is assigned to: <c>var p = …</c>, <c>p = …</c>.</summary>
    private static string? Variable(CSS.ExpressionSyntax created) => created.Parent switch
    {
        CSS.EqualsValueClauseSyntax { Parent: CSS.VariableDeclaratorSyntax d } => d.Identifier.ValueText,
        CSS.AssignmentExpressionSyntax { Left: CSS.IdentifierNameSyntax v } a when a.Right == created => v.Identifier.ValueText,
        _ => null,
    };

    private static string? Variable(VBS.ExpressionSyntax created) => created.Parent switch
    {
        VBS.EqualsValueSyntax { Parent: VBS.VariableDeclaratorSyntax d } => d.Names.FirstOrDefault()?.Identifier.ValueText,
        VBS.AsNewClauseSyntax { Parent: VBS.VariableDeclaratorSyntax d } => d.Names.FirstOrDefault()?.Identifier.ValueText,
        VBS.AssignmentStatementSyntax { Left: VBS.IdentifierNameSyntax v } a when a.Right == created => v.Identifier.ValueText,
        _ => null,
    };

    /// <summary>The name a TypeName setting gives (its literal), for the report.</summary>
    private static string Name(SyntaxNode value) => value switch
    {
        CSS.LiteralExpressionSyntax l => l.Token.ValueText,
        VBS.LiteralExpressionSyntax l => l.Token.ValueText,
        _ => value.ToString(),
    };

    /// <summary>An initializer element with the separator that goes with it (the one after it, else the one before).</summary>
    private static TextSpan InitializerElement<T>(SeparatedSyntaxList<T> list, T element) where T : SyntaxNode
    {
        int i = list.IndexOf(element);
        if (i < list.Count - 1)
            return TextSpan.FromBounds(element.SpanStart, list[i + 1].SpanStart);
        if (i > 0)
            return TextSpan.FromBounds(list.GetSeparator(i - 1).SpanStart, element.Span.End);
        return element.Span;
    }

    /// <summary>A statement's whole line, when it is alone on it (its indentation and line break go too), else the statement.</summary>
    private static TextSpan Line(SyntaxNode statement, SourceText text)
    {
        var line = text.Lines.GetLineFromPosition(statement.SpanStart);
        bool alone = string.IsNullOrWhiteSpace(text.ToString(TextSpan.FromBounds(line.Start, statement.SpanStart)))
                     && string.IsNullOrWhiteSpace(text.ToString(TextSpan.FromBounds(statement.Span.End, text.Lines.GetLineFromPosition(statement.Span.End).End)));
        return alone ? TextSpan.FromBounds(line.Start, text.Lines.GetLineFromPosition(statement.Span.End).EndIncludingLineBreak) : statement.Span;
    }
}
