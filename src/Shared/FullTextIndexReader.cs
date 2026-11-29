using System.Text;
using Majorsilence.Sql2Postgre.Model;
using Microsoft.SqlServer.TransactSql.ScriptDom;

namespace Majorsilence.Sql2Postgre.Shared;

/// <summary>
/// A <c>CREATE FULLTEXT INDEX</c> statement as the model's full-text index, named as the catalog
/// reader names it (<c>fulltext_&lt;table&gt;</c>). Compiled into the script reader and the
/// translator (full-text DDL in routines), as <see cref="ColumnFeatureReader"/> is.
/// </summary>
internal static class FullTextIndexReader
{
    public static string IndexName(ObjectName table) => $"fulltext_{table.Name}";

    /// <summary>
    /// The index. Its key is the KEY INDEX's single column (the primary key's when the name is not
    /// one of the table's); <paramref name="warn"/> hears of a language SQL Server does not list.
    /// </summary>
    public static TableIndex Read(CreateFullTextIndexStatement ft, ObjectName table, PrimaryKey? primaryKey,
        IEnumerable<UniqueConstraint> uniques, IEnumerable<TableIndex> indexes, Action<string>? warn = null)
    {
        string keyIndex = ft.KeyIndexName.Value;
        bool Named(string? name) => string.Equals(name, keyIndex, StringComparison.OrdinalIgnoreCase);
        var keys = Named(primaryKey?.Name) ? primaryKey!.Columns
            : uniques.FirstOrDefault(u => Named(u.Name))?.Columns
            ?? indexes.FirstOrDefault(i => Named(i.Name))?.Keys
            ?? primaryKey?.Columns;
        var columns = new List<FullTextColumn>();
        foreach (var c in ft.FullTextIndexColumns)
        {
            int? language = null;
            if (c.LanguageTerm is { } term)
            {
                string written = term.Identifier?.Value ?? Text(term.ValueExpression);
                language = FullTextLanguages.Parse(written);
                if (language is null)
                    warn?.Invoke($"The full-text language {written} of {table}.{c.Name.Value} is not one SQL Server lists; the column is indexed as English.");
            }
            columns.Add(new FullTextColumn(c.Name.Value, language, c.TypeColumn?.Value));
        }
        var stopList = ft.Options.OfType<StopListFullTextIndexOption>().FirstOrDefault() switch
        {
            null => FullTextIndex.SystemStopList,
            { IsOff: true } => FullTextIndex.NoStopList,
            { StopListName: { } name } => name.Value,
            _ => FullTextIndex.SystemStopList,
        };
        string changeTracking = ft.Options.OfType<ChangeTrackingFullTextIndexOption>().FirstOrDefault()?.Value switch
        {
            ChangeTrackingOption.Manual => "MANUAL",
            ChangeTrackingOption.Off or ChangeTrackingOption.OffNoPopulation => "OFF",
            _ => "AUTO",
        };
        return new TableIndex(IndexName(table), columns.Select(c => new IndexColumn(c.Name)).ToList(), [], false, false, null,
            "fulltext", new FullTextIndex(keys is [var key] ? key.Name : null, columns, stopList, keyIndex,
                ft.CatalogAndFileGroup?.CatalogName?.Value, changeTracking));
    }

    private static string Text(TSqlFragment? fragment)
    {
        if (fragment?.ScriptTokenStream is null)
            return "";
        var sb = new StringBuilder();
        for (int i = fragment.FirstTokenIndex; i <= fragment.LastTokenIndex; i++)
            sb.Append(fragment.ScriptTokenStream[i].Text);
        return sb.ToString();
    }
}
