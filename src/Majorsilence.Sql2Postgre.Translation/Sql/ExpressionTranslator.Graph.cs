using Majorsilence.Sql2Postgre.Model;
using Majorsilence.Sql2Postgre.Translation.PgAst;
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

    /// <summary>The body of <c>MATCH(…)</c>: hops joined by AND.</summary>
    private PgExpr GraphMatch(BooleanExpression e, ExpressionContext c) => e switch
    {
        BooleanParenthesisExpression p => GraphMatch(p.Expression, c),
        BooleanBinaryExpression { BinaryExpressionType: BooleanBinaryExpressionType.And } b =>
            new PgBinary("AND", GraphMatch(b.FirstExpression, c), GraphMatch(b.SecondExpression, c)),
        GraphMatchExpression hop => Hop(hop.LeftNode, hop.Edge, hop.RightNode, hop.ArrowOnRight, false, hop, c),
        GraphMatchCompositeExpression hop => Hop(hop.LeftNode.Node, hop.Edge, hop.RightNode.Node, hop.ArrowOnRight,
            hop.LeftNode.UsesLastNode || hop.RightNode.UsesLastNode, hop, c),
        _ => throw Untranslatable(e, "this MATCH pattern", DiagnosticCodes.GraphMatchUnsupported),
    };

    /// <summary>
    /// One hop: the edge's <c>$from_id</c> is the node the arrow leaves, its <c>$to_id</c> the
    /// node it points to.
    /// </summary>
    private PgExpr Hop(Identifier left, Identifier edge, Identifier right, bool arrowOnRight, bool lastNode, TSqlFragment source, ExpressionContext c)
    {
        if (lastNode)
            throw Untranslatable(source, "LAST_NODE (it belongs to SHORTEST_PATH, which PostgreSQL has no equivalent for)", DiagnosticCodes.GraphMatchUnsupported);
        var (from, to) = arrowOnRight ? (left, right) : (right, left);
        PgExpr Node(Identifier node) => GraphReference([node.Value, GraphColumns.Name(Pseudo.NodeId)], source, c, qualify: true);
        PgExpr Edge(Pseudo end) => GraphReference([edge.Value, GraphColumns.Name(end)], source, c, qualify: true);
        return new PgBinary("AND",
            new PgBinary("=", Edge(Pseudo.FromId), Node(from)),
            new PgBinary("=", Edge(Pseudo.ToId), Node(to)));
    }
}
