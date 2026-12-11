namespace Majorsilence.Sql2Postgre.CodeConversion;

/// <summary>
/// Classes the converter adds to a converted project when the code uses something Npgsql has no
/// class of the same shape for: <see cref="BulkCopy"/> (PostgresBulkCopy, for SqlBulkCopy),
/// <see cref="TableValue"/> (PostgresTableValue, for SqlDbType.Structured),
/// <see cref="DapperTableValue"/> (PostgresDapperTableValue, for Dapper's table-valued parameters),
/// <see cref="EfFunctions"/> (PostgresEfFunctions, for SQL Server's EF.Functions methods),
/// <see cref="DataRecord"/> (PostgresDataRecord, for SqlDataRecord) and
/// <see cref="SqlTypes"/> (PostgresSqlTypes, for SqlDataReader's SqlTypes getters), and
/// <see cref="SqlVector"/> (PostgresSqlTypes' part that reads and writes vectors through the Pgvector
/// package). The
/// source, in C# or VB, is written once into the project's folder (the folder of the
/// .csproj/.vbproj above the file, else the input's root).
/// </summary>
public static class CodeHelpers
{
    /// <summary>PostgresBulkCopy and its companion types, over Npgsql's binary COPY.</summary>
    public const string BulkCopy = "PostgresBulkCopy";

    /// <summary>PostgresTableValue: the rows of a table-valued parameter as the text of a composite array (WP A.8).</summary>
    public const string TableValue = "PostgresTableValue";

    /// <summary>PostgresDapperTableValue: Dapper's table-valued parameters as a parameter that adds itself (WP A.10); needs <see cref="TableValue"/>.</summary>
    public const string DapperTableValue = "PostgresDapperTableValue";

    /// <summary>PostgresDataRecord and PostgresMetaData: SqlDataRecord and SqlMetaData for table-valued parameters (WP A.13).</summary>
    public const string DataRecord = "PostgresDataRecord";

    /// <summary>PostgresEfFunctions: SQL Server's EF.Functions methods mapped to SQL functions (WP A.11).</summary>
    public const string EfFunctions = "PostgresEfFunctions";

    /// <summary>The script <c>sql2pg code</c> writes at the output's root with the mssql_compat helpers the converted code needs.</summary>
    public const string CompatScript = "sql2pg-compat.sql";

    /// <summary>PostgresSqlTypes: SqlDataReader's GetSql… getters for any data reader, and SqlTypes parameter values (WP A.9).</summary>
    public const string SqlTypes = "PostgresSqlTypes";

    /// <summary>
    /// PostgresSqlVector: the part of PostgresSqlTypes (a partial class) that reads and writes
    /// pgvector's vectors through the Pgvector package's Npgsql plugin, and registers the plugin
    /// (WP A.18). Always added with <see cref="SqlTypes"/>; its project gets <see cref="ProjectFiles.Pgvector"/>.
    /// </summary>
    public const string SqlVector = "PostgresSqlVector";

    /// <summary>PostgresVectorConverter: EF Core entities' PostgresSqlVector properties as pgvector's Vector (WP A.19).</summary>
    public const string EfVector = "PostgresEfVector";

    /// <summary>PostgresSqlTypes' part that gives Dapper a type handler for PostgresSqlVector (WP A.19).</summary>
    public const string DapperVector = "PostgresDapperVector";

    private const string Prefix = "Majorsilence.Sql2Postgre.CodeConversion.Helpers.";

    /// <summary>The file a helper is written to in a project of that language (C# or VB).</summary>
    public static string FileName(string helper, string language) => helper + (language == "VB" ? ".vb" : ".cs");

    /// <summary>The helper's source in that language.</summary>
    public static string Source(string helper, string language)
    {
        string resource = Prefix + FileName(helper, language) + ".txt";
        using var stream = typeof(CodeHelpers).Assembly.GetManifestResourceStream(resource)
                           ?? throw new ArgumentException($"There is no helper {helper} for {language}.", nameof(helper));
        using var reader = new StreamReader(stream);
        return reader.ReadToEnd().Replace("\r\n", "\n");
    }

    /// <summary>
    /// The folder, relative to the input root, a file's helpers go to: the nearest folder above it
    /// with a .csproj or .vbproj, else the root ("").
    /// </summary>
    public static string ProjectFolder(string root, string relativePath)
    {
        string? dir = Path.GetDirectoryName(relativePath);
        while (!string.IsNullOrEmpty(dir))
        {
            string full = Path.Combine(root, dir);
            if (Directory.Exists(full) && Directory.EnumerateFiles(full).Any(f => f.EndsWith(".csproj", StringComparison.OrdinalIgnoreCase) || f.EndsWith(".vbproj", StringComparison.OrdinalIgnoreCase)))
                return dir;
            dir = Path.GetDirectoryName(dir);
        }
        return "";
    }
}
