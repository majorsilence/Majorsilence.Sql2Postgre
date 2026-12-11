using Majorsilence.Sql2Postgre.Model;

namespace Majorsilence.Sql2Postgre.CodeConversion.Rules;

/// <summary>What SqlClient names become in Npgsql, and what has no counterpart.</summary>
internal static class AdoNetMap
{
    public static readonly string[] SqlClientNamespaces = ["Microsoft.Data.SqlClient", "System.Data.SqlClient"];

    public static bool IsSqlClient(string? ns) => ns is not null && SqlClientNamespaces.Contains(ns, StringComparer.Ordinal);

    /// <summary>
    /// Namespaces whose types the converter's own classes replace, so their imports go: SqlDataRecord
    /// and SqlMetaData's (WP A.13), and SqlJson and SqlVector's (WP A.17).
    /// </summary>
    public static readonly string[] ServerNamespaces = ["Microsoft.Data.SqlClient.Server", "Microsoft.SqlServer.Server", "Microsoft.Data.SqlTypes"];

    /// <summary>SqlDbTypeExtensions' namespace (its Json and Vector): removed from files that use SqlClient.</summary>
    public const string DataNamespace = "Microsoft.Data";

    /// <summary>
    /// SqlClient's own SqlTypes (Microsoft.Data.SqlTypes): classes of the same shape the converter
    /// adds to the project (<see cref="CodeHelpers.SqlTypes"/>, WP A.17).
    /// </summary>
    public static readonly Dictionary<string, string> SqlTypesTypes = new(StringComparer.Ordinal)
    {
        ["SqlJson"] = "PostgresSqlJson",
        ["SqlVector"] = "PostgresSqlVector",
    };

    public static bool IsServer(string? ns) => ns is not null && ServerNamespaces.Contains(ns, StringComparer.OrdinalIgnoreCase);

    /// <summary>SqlClient types and their Npgsql counterparts.</summary>
    public static readonly Dictionary<string, string> Types = new(StringComparer.Ordinal)
    {
        ["SqlConnection"] = "NpgsqlConnection",
        ["SqlCommand"] = "NpgsqlCommand",
        ["SqlDataReader"] = "NpgsqlDataReader",
        ["SqlParameter"] = "NpgsqlParameter",
        ["SqlParameterCollection"] = "NpgsqlParameterCollection",
        ["SqlTransaction"] = "NpgsqlTransaction",
        ["SqlDataAdapter"] = "NpgsqlDataAdapter",
        ["SqlCommandBuilder"] = "NpgsqlCommandBuilder",
        ["SqlConnectionStringBuilder"] = "NpgsqlConnectionStringBuilder",
        ["SqlClientFactory"] = "NpgsqlFactory",
        ["SqlBatch"] = "NpgsqlBatch",
        ["SqlBatchCommand"] = "NpgsqlBatchCommand",
        // NpgsqlException is the base of PostgresException: like SqlException it covers network errors too.
        ["SqlException"] = "NpgsqlException",
    };

    /// <summary>
    /// SqlBulkCopy and its companion types: PostgresBulkCopy and its companions, which the converter
    /// adds to the project (<see cref="CodeHelpers.BulkCopy"/>) over Npgsql's binary COPY.
    /// </summary>
    public static readonly Dictionary<string, string> BulkCopyTypes = new(StringComparer.Ordinal)
    {
        ["SqlBulkCopy"] = "PostgresBulkCopy",
        ["SqlBulkCopyOptions"] = "PostgresBulkCopyOptions",
        ["SqlBulkCopyColumnMapping"] = "PostgresBulkCopyColumnMapping",
        ["SqlBulkCopyColumnMappingCollection"] = "PostgresBulkCopyColumnMappingCollection",
        ["SqlRowsCopiedEventArgs"] = "PostgresRowsCopiedEventArgs",
        ["SqlRowsCopiedEventHandler"] = "PostgresRowsCopiedEventHandler",
    };

    /// <summary>
    /// SqlDataRecord and SqlMetaData, which build the rows of a table-valued parameter: the classes
    /// of the same shape the converter adds to the project (<see cref="CodeHelpers.DataRecord"/>).
    /// </summary>
    public static readonly Dictionary<string, string> RecordTypes = new(StringComparer.Ordinal)
    {
        ["SqlDataRecord"] = "PostgresDataRecord",
        ["SqlMetaData"] = "PostgresMetaData",
    };

    /// <summary>SqlClient types with no Npgsql counterpart of the same shape, and why.</summary>
    public static readonly Dictionary<string, (string Code, string Why)> Unsupported = new(StringComparer.Ordinal)
    {
        ["SqlDependency"] = (DiagnosticCodes.SqlClientOnly, "SqlDependency (query notifications) has no Npgsql equivalent: use LISTEN/NOTIFY with a trigger that calls pg_notify."),
        ["SqlCredential"] = (DiagnosticCodes.SqlClientOnly, "SqlCredential has no Npgsql equivalent: put Username and Password in the connection string, or use a password provider."),
        ["SqlInfoMessageEventArgs"] = (DiagnosticCodes.SqlClientOnly, "PRINT/RAISERROR messages arrive through NpgsqlConnection.Notice (NoticeEventArgs.Notice), not InfoMessage."),
        ["SqlInfoMessageEventHandler"] = (DiagnosticCodes.SqlClientOnly, "PRINT/RAISERROR messages arrive through NpgsqlConnection.Notice (NoticeEventArgs.Notice), not InfoMessage."),
        ["SqlError"] = (DiagnosticCodes.SqlExceptionMember, "SqlError (one of SqlException.Errors) has no Npgsql counterpart: PostgresException carries one error with its SqlState, Detail and Hint."),
        ["SqlErrorCollection"] = (DiagnosticCodes.SqlExceptionMember, "SqlException.Errors has no Npgsql counterpart: PostgresException carries one error."),
        ["SqlAuthenticationMethod"] = (DiagnosticCodes.SqlClientOnly, "Azure AD / Entra authentication methods have no Npgsql enum: configure authentication in the connection string or a password provider."),
    };

    /// <summary>Members of SqlClient objects with no Npgsql counterpart.</summary>
    public static readonly Dictionary<string, string> UnsupportedMembers = new(StringComparer.Ordinal)
    {
        ["ExecuteXmlReader"] = "ExecuteXmlReader has no Npgsql counterpart: select the xml column and read it as a string.",
        ["ExecuteXmlReaderAsync"] = "ExecuteXmlReaderAsync has no Npgsql counterpart: select the xml column and read it as a string.",
        ["InfoMessage"] = "PRINT/RAISERROR messages arrive through NpgsqlConnection.Notice (NoticeEventArgs.Notice), not InfoMessage.",
        ["RetrieveStatistics"] = "Connection statistics have no Npgsql counterpart (Npgsql reports metrics through System.Diagnostics.Metrics).",
        ["StatisticsEnabled"] = "Connection statistics have no Npgsql counterpart (Npgsql reports metrics through System.Diagnostics.Metrics).",
        ["FireInfoMessageEventOnUserErrors"] = "FireInfoMessageEventOnUserErrors has no Npgsql counterpart.",
        ["AccessToken"] = "AccessToken has no Npgsql counterpart: use a password provider (NpgsqlDataSourceBuilder.UsePeriodicPasswordProvider).",
    };

    /// <summary>SqlDbType members and the NpgsqlDbType for the PostgreSQL type the schema converter maps the SQL Server type to.</summary>
    public static readonly Dictionary<string, string?> DbTypes = new(StringComparer.Ordinal)
    {
        ["BigInt"] = "Bigint",
        ["Binary"] = "Bytea",
        ["Bit"] = "Boolean",
        ["Char"] = "Char",
        ["Date"] = "Date",
        ["DateTime"] = "Timestamp",
        ["DateTime2"] = "Timestamp",
        ["DateTimeOffset"] = "TimestampTz",
        ["Decimal"] = "Numeric",
        ["Float"] = "Double",
        ["Image"] = "Bytea",
        ["Int"] = "Integer",
        ["Money"] = "Numeric",
        ["NChar"] = "Char",
        ["NText"] = "Text",
        ["NVarChar"] = "Varchar",
        ["Real"] = "Real",
        ["SmallDateTime"] = "Timestamp",
        ["SmallInt"] = "Smallint",
        ["SmallMoney"] = "Numeric",
        ["Text"] = "Text",
        ["Time"] = "Time",
        ["Timestamp"] = "Bytea",
        ["TinyInt"] = "Smallint",
        ["UniqueIdentifier"] = "Uuid",
        ["VarBinary"] = "Bytea",
        ["VarChar"] = "Varchar",
        ["Variant"] = "Text",
        ["Xml"] = "Xml",
        ["Json"] = "Jsonb",
        // A vector is sent as real[], which pgvector assigns to a vector column (DbTypeMember).
        ["Vector"] = null,
        ["Structured"] = null,
        ["Udt"] = null,
    };

    /// <summary>SQL Server error numbers and the SQLSTATEs of the same errors in PostgreSQL.</summary>
    public static readonly Dictionary<int, string[]> ErrorNumbers = new()
    {
        [2627] = ["23505"], // unique or primary key constraint
        [2601] = ["23505"], // unique index
        [547] = ["23503", "23514"], // foreign key or check constraint
        [515] = ["23502"], // NULL into NOT NULL
        [1205] = ["40P01"], // deadlock victim
        [8152] = ["22001"], // string or binary data would be truncated
        [2628] = ["22001"],
        [8134] = ["22012"], // divide by zero
        [8115] = ["22003"], // arithmetic overflow
        [245] = ["22P02"], // conversion failed
        [50000] = ["P0001"], // RAISERROR / THROW with a message
    };

    /// <summary>SqlDataReader's System.Data.SqlTypes getters, which PostgresSqlTypes gives any data reader (WP A.9).</summary>
    public static readonly string[] SqlTypesGetters =
    [
        "GetSqlString", "GetSqlInt16", "GetSqlInt32", "GetSqlInt64", "GetSqlByte", "GetSqlBoolean", "GetSqlDecimal", "GetSqlDouble", "GetSqlSingle",
        "GetSqlMoney", "GetSqlDateTime", "GetSqlGuid", "GetSqlBinary", "GetSqlBytes", "GetSqlChars", "GetSqlXml", "GetSqlValue", "GetSqlValues",
        "GetSqlJson",
    ];

    /// <summary>The SqlException members other than Message, and why each has no direct counterpart.</summary>
    public static readonly Dictionary<string, string> ExceptionMembers = new(StringComparer.Ordinal)
    {
        ["Number"] = "SqlException.Number is a SQL Server error number; NpgsqlException.SqlState is a five-character SQLSTATE",
        ["Errors"] = "SqlException.Errors has no counterpart: PostgresException carries one error",
        ["Class"] = "SqlException.Class (severity) has no counterpart: PostgresException.Severity is ERROR, FATAL or PANIC",
        ["LineNumber"] = "SqlException.LineNumber has no counterpart: PostgresException.Line is the server source line, not yours",
        ["Procedure"] = "SqlException.Procedure has no counterpart: PostgresException.Routine names the server's C function; PL/pgSQL context is in Where",
        ["Server"] = "SqlException.Server has no counterpart",
        ["State"] = "SqlException.State has no counterpart",
    };
}
