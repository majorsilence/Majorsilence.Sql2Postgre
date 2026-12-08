using Majorsilence.Sql2Postgre.Translation.PgAst;
using Microsoft.SqlServer.TransactSql.ScriptDom;

namespace Majorsilence.Sql2Postgre.Translation.Sql;

/// <summary>One hop of a search's repeated group: the edge and node table aliases, and whether the edge runs from the node before to this one.</summary>
public sealed record GraphPathHop(string Edge, string Node, bool Forward);

/// <summary>
/// One <c>SHORTEST_PATH</c> of a query (WP 4.36), which becomes a LATERAL recursive query: what it
/// follows, and the values the query's <c>WITHIN GROUP (GRAPH PATH)</c> aggregates need along the
/// path, which the search collects into arrays.
/// </summary>
public sealed class GraphPathSearch
{
    public const string End = "path_end";
    public const string Depth = "path_depth";
    private readonly Dictionary<string, string> _columns = new(StringComparer.Ordinal);

    public required GraphMatchRecursivePredicate Pattern { get; init; }

    /// <summary>The PostgreSQL alias of the search's subquery.</summary>
    public required string Alias { get; init; }

    /// <summary>The node the search starts at (its T-SQL alias; <c>LAST_NODE</c> of another search's end when <see cref="StartsAtLastNode"/>).</summary>
    public required string Start { get; init; }

    public required bool StartsAtLastNode { get; init; }

    /// <summary>The repeated group, from the start outward; the last node is where each repetition ends.</summary>
    public required IReadOnlyList<GraphPathHop> Hops { get; init; }

    /// <summary>The most repetitions (<c>{1,n}</c>); null for <c>+</c>.</summary>
    public required int? Most { get; init; }

    public string EndNode => Hops[^1].Node;

    /// <summary>The values collected along the path: the array column, the value of one repetition and its PostgreSQL type (null: as it is).</summary>
    public List<(string Column, PgExpr Value, string? Type)> Collected { get; } = [];

    /// <summary>The array column for a value; <paramref name="key"/> says which, so two aggregates of the same value share it.</summary>
    public string Collect(string key, PgExpr value, string? type)
    {
        if (!_columns.TryGetValue(key, out var column))
        {
            _columns[key] = column = $"path_v{_columns.Count + 1}";
            Collected.Add((column, value, type));
        }
        return column;
    }

    public bool Has(string alias) =>
        Hops.Any(h => h.Edge.Equals(alias, StringComparison.OrdinalIgnoreCase) || h.Node.Equals(alias, StringComparison.OrdinalIgnoreCase));
}

/// <summary>The searches of one query.</summary>
public sealed record GraphPaths(IReadOnlyList<GraphPathSearch> Searches)
{
    /// <summary>The search a FOR PATH table belongs to.</summary>
    public GraphPathSearch? Of(string alias) => Searches.FirstOrDefault(s => s.Has(alias));

    /// <summary>The search whose last node is <paramref name="alias"/>, for <c>LAST_NODE(alias)</c>.</summary>
    public GraphPathSearch? EndingAt(string alias) => Searches.FirstOrDefault(s => s.EndNode.Equals(alias, StringComparison.OrdinalIgnoreCase));

    public bool Contains(GraphMatchRecursivePredicate pattern) => Searches.Any(s => ReferenceEquals(s.Pattern, pattern));
}
