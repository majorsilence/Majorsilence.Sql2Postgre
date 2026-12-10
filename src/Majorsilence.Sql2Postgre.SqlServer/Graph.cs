using System.Text.RegularExpressions;
using Majorsilence.Sql2Postgre.Model;

namespace Majorsilence.Sql2Postgre.SqlServer;

/// <summary>
/// A graph table as sys.columns lists it: SQL Server adds its own columns, each named with a
/// GUID suffix (<c>$node_id_88AE…</c>). The hidden ones hold the parts (<c>graph_id_…</c>, and an
/// edge's <c>from_obj_id_…</c>, <c>from_id_…</c>, <c>to_obj_id_…</c>, <c>to_id_…</c>); the
/// visible ones are the pseudo-columns T-SQL names <c>$node_id</c>, <c>$edge_id</c>,
/// <c>$from_id</c> and <c>$to_id</c>. The model keeps the pseudo-columns only, by those names.
/// </summary>
internal static partial class Graph
{
    [GeneratedRegex(@"^(?<part>graph_id|\$node_id|\$edge_id|from_obj_id|from_id|\$from_id|to_obj_id|to_id|\$to_id)_[0-9A-F]{32}$")]
    private static partial Regex Internal();

    /// <summary>The graph column a sys.columns name is, by its part (<c>$node_id</c>, <c>graph_id</c>…); null for a column of the user's.</summary>
    private static string? Part(string column) => Internal().Match(column) is { Success: true } m ? m.Groups["part"].Value : null;

    /// <summary>A node table has a <c>$node_id_…</c> column, an edge table an <c>$edge_id_…</c> one; null for any other table.</summary>
    public static GraphKind? KindOf(IEnumerable<string> columns)
    {
        var parts = columns.Select(Part).ToHashSet();
        return parts.Contains("$edge_id") ? GraphKind.Edge : parts.Contains("$node_id") ? GraphKind.Node : null;
    }

    /// <summary>The pseudo-column a part belongs to (an edge's from_obj_id and from_id are its $from_id), or null for graph_id.</summary>
    private static GraphColumn? PseudoColumn(string part) => part switch
    {
        "$node_id" => GraphColumn.NodeId,
        "$edge_id" => GraphColumn.EdgeId,
        "$from_id" or "from_obj_id" or "from_id" => GraphColumn.FromId,
        "$to_id" or "to_obj_id" or "to_id" => GraphColumn.ToId,
        _ => null,
    };

    /// <summary>The user's columns and the pseudo-columns, in table order; the hidden parts are left out.</summary>
    public static List<Column> Columns(IEnumerable<Column> columns) =>
        columns.Select(c => Part(c.Name) is not { } part ? c
                : part.StartsWith('$') ? GraphColumns.Column(PseudoColumn(part)!.Value, c.Ordinal) : null)
            .OfType<Column>().ToList();

    /// <summary>An index or key column by the pseudo-column it is part of; the two parts of one ($from_id's object and id) become one key.</summary>
    public static List<IndexColumn> Keys(IEnumerable<IndexColumn> keys) =>
        keys.Select(k => Part(k.Name) is { } part && PseudoColumn(part) is { } pseudo ? k with { Name = GraphColumns.Name(pseudo) } : k)
            .DistinctBy(k => k.Name, StringComparer.OrdinalIgnoreCase).ToList();

    /// <summary>
    /// The table's indexes with graph columns named as pseudo-columns. SQL Server's own unique
    /// index on graph_id (GRAPH_UNIQUE_INDEX_…) is left out: the converted table has its own.
    /// </summary>
    public static List<TableIndex> Indexes(IEnumerable<TableIndex> indexes) =>
        indexes.Where(i => !i.Keys.All(k => Part(k.Name) == "graph_id"))
            .Select(i => i with
            {
                Keys = Keys(i.Keys),
                Included = i.Included.Select(c => Part(c) is { } part && PseudoColumn(part) is { } pseudo ? GraphColumns.Name(pseudo) : c)
                    .Distinct(StringComparer.OrdinalIgnoreCase).ToList(),
            }).ToList();
}
