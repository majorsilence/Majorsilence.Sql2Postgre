using Majorsilence.Sql2Postgre.Model;
using Majorsilence.Sql2Postgre.Translation.Names;
using Majorsilence.Sql2Postgre.Translation.PgAst;
using Microsoft.SqlServer.TransactSql.ScriptDom;
using Pseudo = Majorsilence.Sql2Postgre.Model.GraphColumn;

namespace Majorsilence.Sql2Postgre.Translation.Sql;

/// <summary>
/// <c>SHORTEST_PATH</c> (WP 4.36). SQL Server finds, from each start row, one shortest path to every
/// node it can reach (the start too, when a cycle returns to it). Each search is a LATERAL
/// recursive query beside the start table: a breadth-first search whose rows carry the nodes
/// already reached, so a node is reached once, by one path. Its tables are the pattern's
/// <c>FOR PATH</c> ones, which leave the query's own FROM.
/// </summary>
public sealed partial class QueryTranslator
{
    private const string Walk = "graph_walk";
    private const string Visited = "path_visited";
    private const string Rank = "path_rank";
    private const string Step = "path_step";

    /// <summary>The searches of a query's WHERE clause, or null when it has none.</summary>
    private GraphPaths? PathSearches(QuerySpecification spec, ExpressionContext c)
    {
        var patterns = RecursivePatterns(spec.WhereClause?.SearchCondition).ToList();
        if (patterns.Count == 0)
            return null;
        var searches = new List<GraphPathSearch>();
        foreach (var pattern in patterns)
        {
            if (pattern.Function != GraphMatchRecursivePredicateKind.ShortestPath)
                throw ExpressionTranslator.Untranslatable(pattern, "this graph search", DiagnosticCodes.GraphMatchUnsupported);
            var hops = pattern.Expression.Select(e => e switch
            {
                // a(-(e)->b)+: each hop names its edge and the node it reaches.
                GraphMatchCompositeExpression h when pattern.AnchorOnLeft && h.RightNode is { } node => new GraphPathHop(h.Edge.Value, node.Node.Value, h.ArrowOnRight),
                // (b-(e)->)+a: written towards the start, so the arrow is the other way from here.
                GraphMatchCompositeExpression h when !pattern.AnchorOnLeft && h.LeftNode is { } node => new GraphPathHop(h.Edge.Value, node.Node.Value, !h.ArrowOnRight),
                _ => throw ExpressionTranslator.Untranslatable(pattern, "this SHORTEST_PATH pattern", DiagnosticCodes.GraphMatchUnsupported),
            }).ToList();
            if (!pattern.AnchorOnLeft)
                hops.Reverse();
            var quantifier = pattern.RecursiveQuantifier;
            searches.Add(new GraphPathSearch
            {
                Pattern = pattern,
                Alias = _names.Alias(hops[^1].Node + "_path"),
                Start = pattern.OuterNodeExpression.Node.Value,
                StartsAtLastNode = pattern.OuterNodeExpression.UsesLastNode,
                Hops = hops,
                Most = quantifier.IsPlusSign ? null
                    : quantifier is { LowerLimit.Value: "1", UpperLimit.Value: var most } && int.TryParse(most, out int n) ? n
                    : throw ExpressionTranslator.Untranslatable(pattern, "this repetition (SQL Server takes + or {1,n})", DiagnosticCodes.GraphMatchUnsupported),
            });
        }
        if (spec.SelectElements.Any(e => e is SelectStarExpression { Qualifier: null }))
            throw ExpressionTranslator.Untranslatable(spec, "SELECT * with SHORTEST_PATH", DiagnosticCodes.GraphMatchUnsupported);
        c.Report(DiagnosticCodes.GraphShortestPath, Severity.Info,
            "SHORTEST_PATH is a breadth-first search in a recursive query. Where several paths to a node are equally short, "
            + "the one it follows (and so the aggregates along it) can differ from SQL Server's, which does not say which it takes either.");
        return new GraphPaths(searches);
    }

    private static IEnumerable<GraphMatchRecursivePredicate> RecursivePatterns(BooleanExpression? e) => e switch
    {
        GraphMatchPredicate match => RecursivePatterns(match.Expression),
        BooleanParenthesisExpression p => RecursivePatterns(p.Expression),
        BooleanBinaryExpression b => RecursivePatterns(b.FirstExpression).Concat(RecursivePatterns(b.SecondExpression)),
        GraphMatchRecursivePredicate r => [r],
        _ => [],
    };

    /// <summary>The WHERE clause without the TRUE each search's own pattern leaves in it.</summary>
    private static PgExpr? WithoutTrue(PgExpr? e) => e switch
    {
        null => null,
        PgLiteral l when l == PgLiteral.True => null,
        PgBinary { Operator: "AND" } b => (WithoutTrue(b.Left), WithoutTrue(b.Right)) switch
        {
            (null, var right) => right,
            (var left, null) => left,
            var (left, right) => b with { Left = left, Right = right },
        },
        _ => e,
    };

    /// <summary>A search as the LATERAL recursive query it is, collecting what its aggregates asked for.</summary>
    private PgFromItem PathSearch(GraphPathSearch search, QuerySpecification spec, GraphPaths paths, ExpressionContext c)
    {
        var inside = c.InsidePath();
        var forPath = spec.FromClause.TableReferences.OfType<NamedTableReference>().Where(n => n.ForPath)
            .ToDictionary(n => n.Alias?.Value ?? n.SchemaObject.BaseIdentifier.Value, StringComparer.OrdinalIgnoreCase);
        var tables = search.Hops.SelectMany(h => new[] { h.Edge, h.Node })
            .Select(alias => NamedTable(forPath.GetValueOrDefault(alias)
                ?? throw ExpressionTranslator.Untranslatable(search.Pattern, $"SHORTEST_PATH over {alias}, which is not a FOR PATH table of this query", DiagnosticCodes.GraphMatchUnsupported), inside))
            .ToList();

        PgExpr start = search.StartsAtLastNode
            ? new PgColumnRef(GraphPathSearch.End, (paths.Searches.TakeWhile(s => s != search).FirstOrDefault(s => s.EndNode.Equals(search.Start, StringComparison.OrdinalIgnoreCase))
                ?? throw ExpressionTranslator.Untranslatable(search.Pattern, $"LAST_NODE({search.Start}), which no earlier SHORTEST_PATH ends at", DiagnosticCodes.GraphMatchUnsupported)).Alias)
            : _x.GraphColumn(search.Start, Pseudo.NodeId, search.Pattern, c);

        PgExpr Node(string alias) => _x.GraphColumn(alias, Pseudo.NodeId, search.Pattern, inside);
        var end = Node(search.EndNode);
        PgExpr Follows(PgExpr from)
        {
            PgExpr? all = null;
            var current = from;
            foreach (var hop in search.Hops)
            {
                var near = _x.GraphColumn(hop.Edge, hop.Forward ? Pseudo.FromId : Pseudo.ToId, search.Pattern, inside);
                var far = _x.GraphColumn(hop.Edge, hop.Forward ? Pseudo.ToId : Pseudo.FromId, search.Pattern, inside);
                var joined = new PgBinary("AND", new PgBinary("=", near, current), new PgBinary("=", far, Node(hop.Node)));
                all = all is null ? joined : new PgBinary("AND", all, joined);
                current = Node(hop.Node);
            }
            return all!;
        }

        PgExpr Walked(string column) => new PgColumnRef(column, Walk);
        PgExpr Found(string column) => new PgColumnRef(column, Step);
        PgExpr Element((string Column, PgExpr Value, string? Type) v) => v.Type is null ? v.Value : new PgCast(v.Value, v.Type);
        var rank = new PgTarget(new PgFunctionCall("row_number", []) { Over = new PgWindow([end], [], null) }, Rank);
        var reached = new PgFunctionCall("array_agg", [Found(GraphPathSearch.End)]) { Over = new PgWindow([], [], null) };

        // One row for each node a repetition reaches: the first of the paths that reach it.
        PgSelect OnePerNode(PgSelect candidates, PgExpr visited) => new()
        {
            Targets =
            [
                new PgTarget(Found(GraphPathSearch.End)), new PgTarget(Found(GraphPathSearch.Depth)), new PgTarget(visited, Visited),
                .. search.Collected.Select(v => new PgTarget(Found(v.Column))),
            ],
            From = [new PgSubqueryRef(candidates, Step, [])],
            Where = new PgBinary("=", Found(Rank), new PgLiteral("1")),
        };

        var first = OnePerNode(new PgSelect
        {
            Targets =
            [
                new PgTarget(end, GraphPathSearch.End), new PgTarget(new PgLiteral("1"), GraphPathSearch.Depth),
                .. search.Collected.Select(v => new PgTarget(new PgTemplate("ARRAY[{0}]", [Element(v)]), v.Column)),
                rank,
            ],
            From = tables,
            Where = Follows(start),
        }, reached);

        PgExpr further = new PgBinary("AND", Follows(Walked(GraphPathSearch.End)), new PgTemplate("{0} <> ALL ({1})", [end, Walked(Visited)]));
        if (search.Most is { } most)
            further = new PgBinary("AND", further, new PgBinary("<", Walked(GraphPathSearch.Depth), new PgLiteral(most.ToString(System.Globalization.CultureInfo.InvariantCulture))));
        var next = OnePerNode(new PgSelect
        {
            Targets =
            [
                new PgTarget(end, GraphPathSearch.End),
                new PgTarget(new PgBinary("+", Walked(GraphPathSearch.Depth), new PgLiteral("1")), GraphPathSearch.Depth),
                new PgTarget(Walked(Visited)),
                .. search.Collected.Select(v => new PgTarget(new PgBinary("||", Walked(v.Column), Element(v)), v.Column)),
                rank,
            ],
            From = [new PgTableRef(new PgName("", Walk)), .. tables],
            Where = further,
        }, new PgBinary("||", Found(Visited), reached));

        var query = new PgSelect
        {
            With = [new PgCte(Walk, [], new PgSetOperation("UNION ALL", first, next))],
            Recursive = true,
            Targets =
            [
                new PgTarget(new PgColumnRef(GraphPathSearch.End)), new PgTarget(new PgColumnRef(GraphPathSearch.Depth)),
                .. search.Collected.Select(v => new PgTarget(new PgColumnRef(v.Column))),
            ],
            From = [new PgTableRef(new PgName("", Walk))],
        };
        return new PgSubqueryRef(query, search.Alias, [], Lateral: true);
    }
}
