using Majorsilence.Sql2Postgre.Model;
using Majorsilence.Sql2Postgre.Translation.PgAst;
using Majorsilence.Sql2Postgre.Translation.Semantics;
using Microsoft.SqlServer.TransactSql.ScriptDom;
using Pseudo = Majorsilence.Sql2Postgre.Model.GraphColumn;

namespace Majorsilence.Sql2Postgre.Translation.Sql;

/// <summary>
/// Graph queries (WP 4.31). A node or edge table keeps SQL Server's pseudo-columns as columns of
/// the same names (<c>$node_id</c>, <c>$edge_id</c>, <c>$from_id</c>, <c>$to_id</c>), holding the
/// same JSON ids, so a pseudo-column is that column and <c>MATCH</c> is equality on them: each
/// hop <c>a-(e)->b</c> is <c>e.$from_id = a.$node_id AND e.$to_id = b.$node_id</c> (<c>a&lt;-(e)-b</c>
/// the other way round), as SQL Server joins them.
/// </summary>
public sealed partial class ExpressionTranslator
{
    private static Pseudo? GraphPseudoColumn(ColumnType type) => type switch
    {
        ColumnType.PseudoColumnGraphNodeId => Pseudo.NodeId,
        ColumnType.PseudoColumnGraphEdgeId => Pseudo.EdgeId,
        ColumnType.PseudoColumnGraphFromId => Pseudo.FromId,
        ColumnType.PseudoColumnGraphToId => Pseudo.ToId,
        _ => null,
    };

    /// <summary>A column's name as a column list writes it: <c>$from_id</c> for that pseudo-column, else its last part.</summary>
    public static string ColumnName(ColumnReferenceExpression col) =>
        GraphPseudoColumn(col.ColumnType) is { } graph ? GraphColumns.Name(graph) : col.MultiPartIdentifier.Identifiers[^1].Value;

    /// <summary><c>[alias.]$node_id</c> and the others: the graph table's column of that name.</summary>
    private PgExpr GraphPseudo(ColumnReferenceExpression col, Pseudo graph, ExpressionContext c)
    {
        var parts = (col.MultiPartIdentifier?.Identifiers.Select(i => i.Value) ?? []).Append(GraphColumns.Name(graph)).ToList();
        return GraphReference(parts, col, c, qualify: c.QualifyColumns && parts.Count >= 2);
    }

    private PgColumnRef GraphReference(List<string> parts, TSqlFragment source, ExpressionContext c, bool qualify)
    {
        if (c.Scope.ResolveColumn(parts) is not { } resolved)
            throw Untranslatable(source, $"{string.Join('.', parts)} (not a column of a node or edge table this query reads)");
        return new PgColumnRef(TargetColumn(resolved.Binding, resolved.Column.Name), qualify ? AliasFor(resolved.Binding) : null);
    }

    /// <summary>A node or edge table's pseudo-column, qualified by the table's alias.</summary>
    public PgColumnRef GraphColumn(string table, Pseudo column, TSqlFragment source, ExpressionContext c) =>
        GraphReference([table, GraphColumns.Name(column)], source, c, qualify: true);

    /// <summary>The body of <c>MATCH(…)</c>: hops joined by AND.</summary>
    private PgExpr GraphMatch(BooleanExpression e, ExpressionContext c) => e switch
    {
        BooleanParenthesisExpression p => GraphMatch(p.Expression, c),
        BooleanBinaryExpression { BinaryExpressionType: BooleanBinaryExpressionType.And } b =>
            new PgBinary("AND", GraphMatch(b.FirstExpression, c), GraphMatch(b.SecondExpression, c)),
        GraphMatchExpression hop => Hop(hop.LeftNode, hop.Edge, hop.RightNode, hop.ArrowOnRight, false, false, hop, c),
        GraphMatchCompositeExpression hop => Hop(hop.LeftNode.Node, hop.Edge, hop.RightNode.Node, hop.ArrowOnRight,
            hop.LeftNode.UsesLastNode, hop.RightNode.UsesLastNode, hop, c),
        // A search is a subquery of its own (QueryTranslator.PathSearch): nothing is left to test here.
        GraphMatchRecursivePredicate search when c.Paths?.Contains(search) == true => PgLiteral.True,
        GraphMatchRecursivePredicate => throw Untranslatable(e, "SHORTEST_PATH outside a SELECT's WHERE", DiagnosticCodes.GraphMatchUnsupported),
        GraphMatchLastNodePredicate meet => new PgBinary("=", LastNode(meet.LeftExpression, c), LastNode(meet.RightExpression, c)),
        _ => throw Untranslatable(e, "this MATCH pattern", DiagnosticCodes.GraphMatchUnsupported),
    };

    /// <summary>
    /// One hop: the edge's <c>$from_id</c> is the node the arrow leaves, its <c>$to_id</c> the
    /// node it points to. A node written <c>LAST_NODE(n)</c> is where the search ending at n got to.
    /// </summary>
    private PgExpr Hop(Identifier left, Identifier edge, Identifier right, bool arrowOnRight, bool leftIsLast, bool rightIsLast, TSqlFragment source, ExpressionContext c)
    {
        var (from, fromIsLast, to, toIsLast) = arrowOnRight ? (left, leftIsLast, right, rightIsLast) : (right, rightIsLast, left, leftIsLast);
        PgExpr Node(Identifier node, bool last) => last ? LastNode(node, source, c) : GraphColumn(node.Value, Pseudo.NodeId, source, c);
        PgExpr Edge(Pseudo end) => GraphColumn(edge.Value, end, source, c);
        return new PgBinary("AND",
            new PgBinary("=", Edge(Pseudo.FromId), Node(from, fromIsLast)),
            new PgBinary("=", Edge(Pseudo.ToId), Node(to, toIsLast)));
    }

    private PgExpr LastNode(GraphMatchNodeExpression node, ExpressionContext c) =>
        node.UsesLastNode ? LastNode(node.Node, node, c)
            : throw Untranslatable(node, "this MATCH comparison (SQL Server compares LAST_NODE with LAST_NODE)", DiagnosticCodes.GraphMatchUnsupported);

    private PgColumnRef LastNode(Identifier node, TSqlFragment source, ExpressionContext c) =>
        c.Paths?.EndingAt(node.Value) is { } search ? new PgColumnRef(GraphPathSearch.End, search.Alias)
            : throw Untranslatable(source, $"LAST_NODE({node.Value}), which is not the last node of a SHORTEST_PATH here", DiagnosticCodes.GraphMatchUnsupported);

    /// <summary>
    /// <c>aggregate(x) WITHIN GROUP (GRAPH PATH)</c> (WP 4.36): the search collects x along the path,
    /// and the aggregate runs over that array; <c>LAST_VALUE</c> is its last element.
    /// </summary>
    private PgExpr PathAggregate(FunctionCall f, string name, ExpressionContext c)
    {
        if (c.Paths is not { } paths || f.Parameters.Count == 0
            || name is not ("STRING_AGG" or "LAST_VALUE" or "SUM" or "COUNT" or "COUNT_BIG" or "AVG" or "MIN" or "MAX")
            || f.UniqueRowFilter == UniqueRowFilter.Distinct || f.OverClause is not null)
            throw Untranslatable(f, $"{name} … WITHIN GROUP (GRAPH PATH) here", DiagnosticCodes.GraphMatchUnsupported);
        var argument = f.Parameters[0];
        var tables = new PathTables(paths, c.Scope);
        argument.Accept(tables);
        if (tables.Searches.Count != 1)
            throw Untranslatable(f, $"{name} … WITHIN GROUP (GRAPH PATH) of a value that is not of one SHORTEST_PATH's tables", DiagnosticCodes.GraphMatchUnsupported);
        var search = tables.Searches.Single();

        bool concatenates = name == "STRING_AGG";
        var inside = c.InsidePath();
        var value = concatenates ? PaddedText(argument, inside) : Scalar(argument, inside);
        string? type = concatenates ? "text" : TypeOf(argument, c) is { } t ? ElementType(t) : null;
        string column = search.Collect($"{(concatenates ? "text" : "value")}:{Text(argument)}", value, type);
        var array = new PgColumnRef(column, search.Alias);
        if (name == "LAST_VALUE")
            return new PgTemplate("{0}[{1}]", [array, new PgColumnRef(GraphPathSearch.Depth, search.Alias)]);

        var element = new PgColumnRef("v", "u");
        var aggregate = concatenates
            ? new PgFunctionCall("string_agg", [element, Scalar(f.Parameters[1], c)]) { OrderBy = [new PgSortKey(new PgColumnRef("i", "u"))] }
            : Aggregate(f, name, c, [element]);
        return new PgSubquery(new PgSelect
        {
            Targets = [new PgTarget(aggregate)],
            From = [new PgFunctionRef("unnest", [array], "u", concatenates ? ["v", "i"] : ["v"]) { WithOrdinality = concatenates }],
        });
    }

    /// <summary>The type of one element of a collected array, without a length or precision, which would not survive the recursion.</summary>
    private string ElementType(SqlServerType type)
    {
        string pg = System.Text.RegularExpressions.Regex.Replace(types.Map(type with { UserTypeName = null }).PgType, @"\([^)]*\)", "");
        return pg is "char" or "character" ? "bpchar" : pg;
    }

    /// <summary>The searches whose FOR PATH tables an expression reads.</summary>
    private sealed class PathTables(GraphPaths paths, Scope scope) : TSqlFragmentVisitor
    {
        public HashSet<GraphPathSearch> Searches { get; } = [];

        public override void Visit(ColumnReferenceExpression node)
        {
            var parts = (node.MultiPartIdentifier?.Identifiers.Select(i => i.Value) ?? []).ToList();
            if (GraphPseudoColumn(node.ColumnType) is { } graph)
                parts.Add(GraphColumns.Name(graph));
            if (parts.Count > 0 && scope.ResolveColumn(parts) is { } resolved && paths.Of(resolved.Binding.Alias) is { } search)
                Searches.Add(search);
        }
    }
}
