using Majorsilence.Sql2Postgre.Model;
using Majorsilence.Sql2Postgre.Translation.Names;
using Majorsilence.Sql2Postgre.Translation.PgAst;
using Majorsilence.Sql2Postgre.Translation.Semantics;

namespace Majorsilence.Sql2Postgre.Translation.Schema;

/// <summary>
/// Graph tables (<c>AS NODE</c>, <c>AS EDGE</c>). PostgreSQL has none; the converted table keeps
/// SQL Server's pseudo-columns as <c>text</c> columns of the same names (<c>$node_id</c>;
/// <c>$edge_id</c>, <c>$from_id</c>, <c>$to_id</c>) holding the same JSON ids, so <c>MATCH</c>
/// becomes joins on them and the data copy keeps SQL Server's ids. The <c>graph</c> helper's row
/// trigger numbers new rows from a sequence of the table's own, checks ids given explicitly and
/// writes <c>$from_id</c> and <c>$to_id</c> in SQL Server's form; a unique index stands for SQL
/// Server's on the id. An edge constraint is a trigger on the edge table and one on each node
/// table it names.
/// </summary>
public sealed partial class SchemaTranslator
{
    /// <summary>The trigger (on a node or edge table) that fills and checks the ids.</summary>
    public static string GraphTrigger(string table) => table + "_graph";

    /// <summary>The sequence a graph table's id numbers come from.</summary>
    private PgName GraphSequence(Table t) => _names.Relation(new ObjectName(t.Name.Schema, t.Name.Name + "_graph_id_seq"));

    private PgName CompatFunction(string name) => new(_options.CompatSchemaName, name);

    private static string GraphKindName(GraphTable graph) => graph.IsEdge ? "edge" : "node";

    /// <summary>A pseudo-column: <c>text NOT NULL</c>, filled by the graph trigger.</summary>
    private PgColumnDef GraphColumnDef(Table t, Column c) => new(_names.Column(t.Name, c.Name), "text", NotNull: true);

    /// <summary>
    /// What a graph table's CREATE TABLE needs around it: its sequence first; then its entry in
    /// the helper's registry and its row trigger. Without the compat schema only the columns are
    /// made (reported): nothing fills the ids.
    /// </summary>
    private (List<PgStatement> Before, List<PgStatement> After) GraphStatements(Table t, PgName table, List<Diagnostic> diagnostics)
    {
        if (t.Graph is not { } graph)
            return ([], []);
        string kind = GraphKindName(graph);
        if (!_options.UseCompatSchema)
        {
            diagnostics.Add(new Diagnostic(DiagnosticCodes.GraphTable, Severity.Warning, t.Name,
                $"{t.Name} is a {kind} table: its ids need the mssql_compat graph helper, and the compat schema is disabled, so the {(graph.IsEdge ? "$edge_id" : "$node_id")} column must be filled by hand."));
            return ([], []);
        }
        var sequence = GraphSequence(t);
        diagnostics.Add(new Diagnostic(DiagnosticCodes.GraphTable, Severity.Info, t.Name,
            $"{t.Name} is a {kind} table: its {(graph.IsEdge ? "$edge_id, $from_id and $to_id are" : "$node_id is a")} text column{(graph.IsEdge ? "s" : "")} holding SQL Server's JSON ids, "
            + $"numbered from {sequence.Qualified} by the trigger {GraphTrigger(t.Name.Name)}; MATCH joins on them."));
        return (
            [new PgCreateSequence(sequence, "bigint", 0, 1, 0, null, false)],
            [
                new PgQueryStatement(new PgSelect
                {
                    Targets = [new PgTarget(new PgFunctionCall(CompatFunction("graph_register").Qualified,
                        [PgLiteral.String(kind), PgLiteral.String(t.Name.Schema), PgLiteral.String(t.Name.Name),
                         PgLiteral.String(table.Schema), PgLiteral.String(table.Name)]))],
                }),
                new PgCreateTrigger(_names.Trigger(t.Name, GraphTrigger(t.Name.Name)), table, "BEFORE", "INSERT OR UPDATE", CompatFunction("graph_row"))
                {
                    ForEachRow = true,
                    Arguments = [kind, t.Name.Schema, t.Name.Name, sequence.Qualified],
                },
            ]);
    }

    /// <summary>
    /// The unique index on a graph table's id (SQL Server's GRAPH_UNIQUE_INDEX on graph_id), and
    /// each edge constraint's triggers.
    /// </summary>
    private IEnumerable<TranslatedObject> Graph(Table t)
    {
        if (t.Graph is not { } graph || !_options.UseCompatSchema)
            yield break;
        var table = _names.Relation(t.Name);
        string id = graph.IsEdge ? "$edge_id" : "$node_id";
        string index = _names.Index(t.Name, $"GRAPH_UNIQUE_INDEX_{t.Name.Name}");
        yield return new TranslatedObject(new ObjectName(t.Name.Schema, index), ObjectKind.Index,
            $"{NameMapper.Quote(table.Schema)}.{NameMapper.Quote(index)}", Phase.Indexes,
            [new PgCreateIndex(index, table, [new PgIndexKey(_names.Column(t.Name, id))], [], Unique: true)], [], [t.Name]);

        int n = 0;
        foreach (var constraint in graph.Constraints)
        {
            n++;
            string name = constraint.Name ?? $"EC_{t.Name.Name}_{n}";
            var diagnostics = new List<Diagnostic>();
            var dependsOn = new List<ObjectName> { t.Name };
            var arguments = new List<string> { name, t.Name.ToString() };
            foreach (var connection in constraint.Connections)
            {
                var from = _names.Relation(connection.From);
                var to = _names.Relation(connection.To);
                arguments.AddRange([from.Schema, from.Name, to.Schema, to.Name]);
                dependsOn.Add(connection.From);
                dependsOn.Add(connection.To);
            }
            if (constraint.OnDelete is not (ReferentialAction.Cascade or ReferentialAction.NoAction))
                diagnostics.Add(new Diagnostic(DiagnosticCodes.GraphTable, Severity.Warning, t.Name,
                    $"Edge constraint {name} has ON DELETE {constraint.OnDelete}, which SQL Server does not allow; it is converted as NO ACTION."));
            string action = constraint.OnDelete == ReferentialAction.Cascade ? "CASCADE" : "NO ACTION";
            var statements = new List<PgStatement>
            {
                new PgCreateTrigger(_names.Trigger(t.Name, name), table, "AFTER", "INSERT", CompatFunction("graph_edge_check"))
                {
                    ForEachRow = true,
                    Arguments = arguments,
                },
            };
            foreach (var node in constraint.Connections.SelectMany(c => new[] { c.From, c.To }).Distinct(ObjectNameComparer.Instance))
                statements.Add(new PgCreateTrigger(_names.Trigger(node, $"{name}_{t.Name.Name}"), _names.Relation(node), "BEFORE", "DELETE", CompatFunction("graph_node_delete"))
                {
                    ForEachRow = true,
                    Arguments = [name, table.Schema, table.Name, t.Name.ToString(), action],
                });
            diagnostics.Add(new Diagnostic(DiagnosticCodes.GraphTable, Severity.Info, t.Name,
                $"Edge constraint {name} is a trigger on {t.Name} that checks each new edge joins nodes of "
                + string.Join(" or ", constraint.Connections.Select(c => $"{c.From} to {c.To}"))
                + $", and one on each of those node tables that {(action == "CASCADE" ? "deletes a deleted node's edges" : "refuses to delete a node with edges")}."));
            yield return new TranslatedObject(new ObjectName(t.Name.Schema, name), ObjectKind.Constraint,
                $"{table.Qualified}.{NameMapper.Quote(_names.Trigger(t.Name, name))}", Phase.Triggers, statements, diagnostics, dependsOn)
            { CompatFunctions = ["graph"] };
        }
    }
}
