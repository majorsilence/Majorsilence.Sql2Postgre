namespace Majorsilence.Sql2Postgre.Model;

/// <summary>A schema-qualified SQL Server name, as SQL Server spells it (not yet mapped).</summary>
public sealed record ObjectName(string Schema, string Name)
{
    public override string ToString() => $"{Schema}.{Name}";
}

public enum ObjectKind { Schema, Table, View, Function, Procedure, Trigger, Sequence, UserType, Index, Constraint, Synonym, Extension, Collation, Job }

/// <summary>A SQL Server column, parameter or expression type.</summary>
/// <param name="Name">Base type name in lower case: <c>nvarchar</c>, <c>decimal</c>, <c>datetime2</c>…</param>
/// <param name="Length">Characters for character types, bytes for binary types; <c>-1</c> is <c>max</c>.</param>
/// <param name="UserTypeName">The alias type a column was declared with, when it was.</param>
public sealed record SqlServerType(string Name, int? Length = null, int? Precision = null, int? Scale = null,
    string? UserTypeName = null, string? Collation = null)
{
    public bool IsMax => Length == -1;

    public override string ToString()
    {
        if (Length is int n && Name is "char" or "varchar" or "nchar" or "nvarchar" or "binary" or "varbinary")
            return $"{Name}({(n == -1 ? "max" : n.ToString(System.Globalization.CultureInfo.InvariantCulture))})";
        if (Precision is int p && Name is "decimal" or "numeric")
            return $"{Name}({p},{Scale ?? 0})";
        if (Scale is int s && Name is "datetime2" or "time" or "datetimeoffset")
            return $"{Name}({s})";
        if (Length is int d && Name == "vector")
            return Precision == 16 ? $"vector({d}, float16)" : $"vector({d})";
        return Name;
    }
}

public sealed record IdentitySpec(long Seed, long Increment);

public sealed record ComputedSpec(string Expression, bool IsPersisted);

/// <param name="Features">HIDDEN, masking or Always Encrypted, which PostgreSQL columns do not have.</param>
public sealed record Column(
    string Name, int Ordinal, SqlServerType Type, bool IsNullable,
    IdentitySpec? Identity = null, string? DefaultExpression = null, string? DefaultConstraintName = null,
    ComputedSpec? Computed = null, bool IsRowGuidCol = false, bool IsSparse = false, ColumnFeatures? Features = null);

/// <summary>Column properties of SQL Server that a PostgreSQL column does not have.</summary>
/// <param name="Hidden">HIDDEN: a period column that <c>SELECT *</c> leaves out.</param>
/// <param name="MaskingFunction">Dynamic data masking: <c>default()</c>, <c>email()</c>, <c>partial(…)</c>, <c>random(…)</c>.</param>
/// <param name="Encryption">Always Encrypted: <c>DETERMINISTIC</c> or <c>RANDOMIZED</c>.</param>
/// <param name="XmlSchemaCollection">Typed xml: the XML schema collection the values are validated against (<c>DOCUMENT dbo.Orders</c> when DOCUMENT).</param>
/// <param name="Graph">A graph table's pseudo-column: <c>$node_id</c>, <c>$edge_id</c>, <c>$from_id</c> or <c>$to_id</c>.</param>
public sealed record ColumnFeatures(bool Hidden = false, string? MaskingFunction = null, string? Encryption = null, string? XmlSchemaCollection = null,
    GraphColumn? Graph = null)
{
    /// <summary>The features, or null when the column has none.</summary>
    public static ColumnFeatures? Of(bool hidden, string? maskingFunction, string? encryption, string? xmlSchemaCollection = null) =>
        hidden || maskingFunction is not null || encryption is not null || xmlSchemaCollection is not null
            ? new(hidden, maskingFunction, encryption, xmlSchemaCollection) : null;
}

/// <summary>
/// The pseudo-columns of a graph table (SQL Server 2017+). Each holds a JSON id SQL Server makes
/// from the table's schema and name and a number: <c>{"type":"node","schema":"dbo","table":"Person","id":0}</c>.
/// A node table has <c>$node_id</c>; an edge table <c>$edge_id</c> and the <c>$from_id</c> and
/// <c>$to_id</c> of the nodes it joins.
/// </summary>
public enum GraphColumn { NodeId, EdgeId, FromId, ToId }

public static class GraphColumns
{
    /// <summary>The pseudo-column's name, as T-SQL writes it.</summary>
    public static string Name(GraphColumn column) => column switch
    {
        GraphColumn.NodeId => "$node_id",
        GraphColumn.EdgeId => "$edge_id",
        GraphColumn.FromId => "$from_id",
        _ => "$to_id",
    };

    /// <summary>Whether a name is one of the four pseudo-columns (any case).</summary>
    public static bool IsPseudoColumn(string name) =>
        name.ToLowerInvariant() is "$node_id" or "$edge_id" or "$from_id" or "$to_id";

    /// <summary>The pseudo-column of that name (any case), or null.</summary>
    public static GraphColumn? Of(string name) => name.ToLowerInvariant() switch
    {
        "$node_id" => GraphColumn.NodeId,
        "$edge_id" => GraphColumn.EdgeId,
        "$from_id" => GraphColumn.FromId,
        "$to_id" => GraphColumn.ToId,
        _ => null,
    };

    /// <summary>A graph table's pseudo-column, as the model lists it: <c>nvarchar(1000)</c>, NOT NULL.</summary>
    public static Column Column(GraphColumn column, int ordinal) =>
        new(Name(column), ordinal, new SqlServerType("nvarchar", 1000), false, Features: new ColumnFeatures(Graph: column));
}

public enum GraphKind { Node, Edge }

/// <summary>A node or edge table (<c>CREATE TABLE … AS NODE | AS EDGE</c>).</summary>
/// <param name="Constraints">An edge table's edge constraints (SQL Server 2019+).</param>
public sealed record GraphTable(GraphKind Kind, IReadOnlyList<EdgeConstraint> Constraints)
{
    public bool IsEdge => Kind == GraphKind.Edge;
}

/// <summary>
/// <c>CONSTRAINT name CONNECTION (a TO b, …) [ON DELETE CASCADE]</c>: an edge must join a node of
/// one of the pairs, and deleting a node deletes its edges (CASCADE) or fails while it has any.
/// </summary>
/// <param name="Name">The constraint name, or null when SQL Server generated it.</param>
public sealed record EdgeConstraint(string? Name, IReadOnlyList<EdgeConnection> Connections, ReferentialAction OnDelete = ReferentialAction.NoAction);

public sealed record EdgeConnection(ObjectName From, ObjectName To);

public sealed record IndexColumn(string Name, bool Descending = false);

/// <param name="Name">The constraint name, or null when SQL Server generated it (<c>PK__…</c>).</param>
public sealed record PrimaryKey(string? Name, IReadOnlyList<IndexColumn> Columns, bool IsClustered);

/// <param name="Name">The constraint name, or null when SQL Server generated it.</param>
public sealed record UniqueConstraint(string? Name, IReadOnlyList<IndexColumn> Columns);

public enum ReferentialAction { NoAction, Cascade, SetNull, SetDefault }

/// <param name="Name">The constraint name, or null when SQL Server generated it (<c>FK__…</c>).</param>
public sealed record ForeignKey(string? Name, IReadOnlyList<string> Columns, ObjectName Referenced,
    IReadOnlyList<string> ReferencedColumns, ReferentialAction OnDelete = ReferentialAction.NoAction,
    ReferentialAction OnUpdate = ReferentialAction.NoAction, bool IsDisabled = false, bool IsNotTrusted = false);

/// <param name="Name">The constraint name, or null when SQL Server generated it (<c>CK__…</c>).</param>
public sealed record CheckConstraint(string? Name, string Expression, bool IsDisabled = false, bool IsNotTrusted = false);

/// <summary>
/// An index that is not the table's primary key or a unique constraint. Named <c>TableIndex</c>
/// rather than the plan's <c>Index</c> so it never collides with <see cref="System.Index"/>,
/// which implicit usings bring into every file.
/// </summary>
/// <param name="Type"><c>rowstore</c>, <c>columnstore</c>, <c>xml</c>, <c>spatial</c> or <c>fulltext</c>.</param>
/// <param name="FullText">A full-text index's key, languages and stoplist.</param>
public sealed record TableIndex(string Name, IReadOnlyList<IndexColumn> Keys, IReadOnlyList<string> Included,
    bool IsUnique, bool IsClustered, string? FilterExpression, string Type = "rowstore", FullTextIndex? FullText = null);

/// <summary>
/// What a full-text index (<c>CREATE FULLTEXT INDEX ON t (cols) KEY INDEX ix</c>) has beyond its
/// columns, which are the index's <see cref="TableIndex.Keys"/>.
/// </summary>
/// <param name="KeyColumn">The single column of the KEY INDEX, which CONTAINSTABLE returns as KEY; null when unknown.</param>
/// <param name="Columns">Each indexed column with its language and type column.</param>
/// <param name="StopList"><c>SYSTEM</c> (the default), <c>OFF</c>, or the name of a stoplist of the database's own.</param>
/// <param name="KeyIndex">The KEY INDEX's name; null when unknown.</param>
/// <param name="Catalog">The full-text catalog the index is in; null for the default catalog (or when unknown).</param>
/// <param name="ChangeTracking"><c>AUTO</c> (the default), <c>MANUAL</c> or <c>OFF</c>, as sys.fulltext_indexes describes it.</param>
public sealed record FullTextIndex(string? KeyColumn, IReadOnlyList<FullTextColumn> Columns, string StopList = FullTextIndex.SystemStopList,
    string? KeyIndex = null, string? Catalog = null, string ChangeTracking = "AUTO")
{
    public const string SystemStopList = "SYSTEM";
    public const string NoStopList = "OFF";
}

/// <summary>A full-text catalog (<c>CREATE FULLTEXT CATALOG name [AS DEFAULT]</c>), which holds full-text indexes in SQL Server.</summary>
public sealed record FullTextCatalog(string Name, bool IsDefault);

/// <param name="Language">The column's word-breaker language (an LCID: 1033 is English); null when not given (the server default).</param>
/// <param name="TypeColumn">For a varbinary/image column, the column holding each document's file extension.</param>
public sealed record FullTextColumn(string Name, int? Language = null, string? TypeColumn = null);

/// <summary>
/// A table's <c>PERIOD FOR SYSTEM_TIME</c>: the row start and end columns SQL Server sets, and
/// the history table old rows go to while <c>SYSTEM_VERSIONING = ON</c> (null while it is off).
/// </summary>
/// <param name="Retention">HISTORY_RETENTION_PERIOD (<c>6 MONTHS</c>), or null when the history is kept for good.</param>
public sealed record SystemTimePeriod(string StartColumn, string EndColumn, ObjectName? HistoryTable, string? Retention = null);

/// <param name="Period">The table's system-time period, when it has one.</param>
/// <param name="Graph">Whether the table is a node or edge table, and an edge table's constraints.</param>
public sealed record Table(ObjectName Name, IReadOnlyList<Column> Columns,
    PrimaryKey? PrimaryKey, IReadOnlyList<UniqueConstraint> Uniques,
    IReadOnlyList<ForeignKey> ForeignKeys, IReadOnlyList<CheckConstraint> Checks,
    IReadOnlyList<TableIndex> Indexes, long? ApproximateRowCount = null, SystemTimePeriod? Period = null, GraphTable? Graph = null);

/// <param name="CurrentValue">The last value the sequence handed out; null when it has never been used.</param>
public sealed record Sequence(ObjectName Name, SqlServerType Type, long Start, long Increment,
    long? Min, long? Max, bool Cycle, long? CurrentValue = null);

/// <summary>An alias type (<c>CREATE TYPE … FROM</c>) or a table type (<c>CREATE TYPE … AS TABLE</c>).</summary>
public sealed record UserType(ObjectName Name, SqlServerType BaseType, bool IsNullable, bool IsTableType,
    IReadOnlyList<Column> TableColumns);

/// <summary>A view, function, procedure or trigger, with its full <c>CREATE</c> text.</summary>
/// <param name="Definition">The text from <c>sys.sql_modules</c>; empty for an encrypted module.</param>
/// <param name="ParentTable">The table or view a trigger is on.</param>
/// <param name="IsIndexed">A view with a (unique clustered) index: SQL Server stores its rows.</param>
public sealed record Module(ObjectName Name, ObjectKind Kind, string Definition, ObjectName? ParentTable = null, bool IsIndexed = false);

/// <summary>
/// <paramref name="From"/> references <paramref name="To"/>. A record rather than the plan's
/// tuple so it serializes to JSON (System.Text.Json ignores tuple fields).
/// </summary>
public sealed record ObjectDependency(ObjectName From, ObjectName To);

/// <param name="AgentJobs">SQL Server Agent jobs with T-SQL steps in this database, read from msdb when asked for.</param>
/// <param name="XmlSchemaCollections">The XML schema collections typed xml is validated against.</param>
/// <param name="FullTextCatalogs">The full-text catalogs (sys.fulltext_catalogs).</param>
public sealed record SourceDatabase(string Name, string DefaultCollation, int CompatibilityLevel,
    IReadOnlyList<string> Schemas, IReadOnlyList<Table> Tables, IReadOnlyList<Sequence> Sequences,
    IReadOnlyList<UserType> UserTypes, IReadOnlyList<Module> Modules,
    IReadOnlyList<ObjectDependency> Dependencies, IReadOnlyList<AgentJob>? AgentJobs = null,
    IReadOnlyList<XmlSchemaCollection>? XmlSchemaCollections = null, IReadOnlyList<FullTextCatalog>? FullTextCatalogs = null);

/// <summary>
/// An XML schema collection (<c>CREATE XML SCHEMA COLLECTION</c>): its XML Schema documents, one
/// <c>xsd:schema</c> element after another as <c>XML_SCHEMA_NAMESPACE</c> returns them. PostgreSQL
/// has no typed xml; the converter reads the element types from it (xml <c>modify()</c>).
/// </summary>
public sealed record XmlSchemaCollection(ObjectName Name, string Schemas);

/// <summary>
/// A SQL Server Agent job (msdb.dbo.sysjobs) with its steps and schedules. Its T-SQL steps in this
/// database are converted as the procedure <see cref="Procedure"/>; the schedules become pg_cron jobs.
/// </summary>
public sealed record AgentJob(string Name, string? Description, bool Enabled, IReadOnlyList<AgentJobStep> Steps, IReadOnlyList<AgentSchedule> Schedules)
{
    /// <summary>The schema the jobs' procedures are put in.</summary>
    public const string Schema = "sql2pg_agent";

    public ObjectName Procedure => new(Schema, Name);
}

/// <summary>A job step (msdb.dbo.sysjobsteps). Actions: 1 quit with success, 2 quit with failure, 3 go to the next step, 4 go to step n.</summary>
public sealed record AgentJobStep(int Id, string Name, string Subsystem, string Command, string? DatabaseName,
    int OnSuccessAction, int OnSuccessStepId, int OnFailAction, int OnFailStepId)
{
    /// <summary>Whether the step is T-SQL run in the given database, which the converter converts.</summary>
    public bool IsTsqlIn(string database) =>
        Subsystem.Equals("TSQL", StringComparison.OrdinalIgnoreCase)
        && (DatabaseName is null || DatabaseName.Equals(database, StringComparison.OrdinalIgnoreCase));
}

/// <summary>A job schedule (msdb.dbo.sysschedules), in SQL Server's encoding of the freq_* columns; times are HHMMSS integers.</summary>
public sealed record AgentSchedule(string Name, bool Enabled, int FreqType, int FreqInterval, int FreqSubdayType, int FreqSubdayInterval,
    int FreqRelativeInterval, int FreqRecurrenceFactor, int ActiveStartTime, int ActiveEndTime);
