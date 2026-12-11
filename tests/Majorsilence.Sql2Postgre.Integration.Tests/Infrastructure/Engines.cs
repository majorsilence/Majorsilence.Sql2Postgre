using DotNet.Testcontainers.Builders;
using Testcontainers.MsSql;
using Testcontainers.PostgreSql;

namespace Majorsilence.Sql2Postgre.Integration.Tests.Infrastructure;

/// <summary>
/// One SQL Server and one PostgreSQL container for the whole test run, started on first use and
/// stopped when the run ends. PostgreSQL's version comes from <c>SQL2PG_PG_VERSION</c> (default
/// 18). Without a reachable Docker engine every test that needs them is ignored, not failed.
/// </summary>
public static class Engines
{
    public const string SqlServerImage = "mcr.microsoft.com/mssql/server:2022-latest";

    /// <summary>SQL Server 2025, for the tests of what it adds (WP 4.37); 2022 stays the default source.</summary>
    public const string SqlServer2025Image = "mcr.microsoft.com/mssql/server:2025-latest";

    /// <summary>
    /// SQL Server sizes its memory from what the machine has, and memory-optimized tables grow
    /// with no limit. Unlimited, WideWorldImporters' data-load simulation filled Docker Desktop's
    /// VM, which stopped (with every container in it) and took the test host down. Capped, SQL
    /// Server stays inside it (the simulation peaks at about 1.7 GB).
    /// </summary>
    public const string SqlServerMemoryLimitMb = "3072";

    private static MsSqlBuilder SqlServerBuilder(string image) =>
        new MsSqlBuilder(image).WithEnvironment("MSSQL_MEMORY_LIMIT_MB", SqlServerMemoryLimitMb);

    public static string PostgresVersion =>
        Environment.GetEnvironmentVariable("SQL2PG_PG_VERSION") is { Length: > 0 } v ? v : "18";

    /// <summary>
    /// <see cref="PostgresVersion"/> as the converter's <c>TargetVersion</c>: every container test
    /// converts for the PostgreSQL it runs on.
    /// </summary>
    public static int TargetVersion => int.Parse(PostgresVersion, System.Globalization.CultureInfo.InvariantCulture);

    private static readonly Lazy<Task<State>> Started = new(StartAsync, LazyThreadSafetyMode.ExecutionAndPublication);

    private sealed record State(MsSqlContainer? SqlServer, PostgreSqlContainer? Postgres, string? Unavailable);

    /// <summary>SQL Server connection string (database <c>master</c>); ignores the test without Docker.</summary>
    public static async Task<string> SqlServerAsync() => (await RequireAsync()).SqlServer!.GetConnectionString();

    /// <summary>The SQL Server container itself (to copy backup files into it); ignores the test without Docker.</summary>
    public static async Task<MsSqlContainer> SqlServerContainerAsync() => (await RequireAsync()).SqlServer!;

    private static readonly Lazy<Task<(MsSqlContainer? Container, string? Unavailable)>> FullText =
        new(StartFullTextAsync, LazyThreadSafetyMode.ExecutionAndPublication);

    /// <summary>
    /// A second SQL Server, with Full-Text Search installed (the stock image has none), built from
    /// <c>Infrastructure/mssql-fts/Dockerfile</c> on first use; ignores the test without Docker.
    /// </summary>
    public static async Task<string> SqlServerFullTextAsync()
    {
        var (container, unavailable) = await FullText.Value;
        if (unavailable is not null)
            Assert.Ignore($"Docker is not available: {unavailable}");
        return container!.GetConnectionString();
    }

    private static async Task<(MsSqlContainer?, string?)> StartFullTextAsync()
    {
        try
        {
            string image = await BuildAsync("mssql-fts", "sql2pg-mssql-fts:2022", new Dictionary<string, string>());
            var container = SqlServerBuilder(image).Build();
            await container.StartAsync();
            return (container, null);
        }
        catch (Exception ex) when (ex is DockerUnavailableException or DotNet.Testcontainers.Images.ImageBuildFailedException)
        {
            return (null, ex.Message);
        }
    }

    private static readonly Lazy<Task<(PostgreSqlContainer? Container, string? Unavailable)>> PostGis =
        new(StartPostGisAsync, LazyThreadSafetyMode.ExecutionAndPublication);

    /// <summary>
    /// The PostGIS image for <see cref="PostgresVersion"/> (<c>postgis/postgis:18-3.6</c>), or null
    /// for a version postgis/postgis has no image of yet (19), which is built instead.
    /// </summary>
    public static string? PostGisImage => int.TryParse(PostgresVersion, out int v) && v >= 19 ? null : $"postgis/postgis:{PostgresVersion}-3.6";

    /// <summary>This file's folder, where the Dockerfiles are (the corpus tests link the file).</summary>
    private static string Infrastructure([System.Runtime.CompilerServices.CallerFilePath] string path = "") => Path.GetDirectoryName(path)!;

    /// <summary>
    /// A second PostgreSQL, with PostGIS available (the stock image has none), started on first use;
    /// ignores the test without Docker.
    /// </summary>
    public static async Task<string> PostGisAsync()
    {
        var (container, unavailable) = await PostGis.Value;
        if (unavailable is not null)
            Assert.Ignore($"Docker is not available: {unavailable}");
        return container!.GetConnectionString();
    }

    private static async Task<(PostgreSqlContainer?, string?)> StartPostGisAsync()
    {
        try
        {
            string image = PostGisImage ?? await BuildAsync("postgres-postgis", $"sql2pg-postgis:{PostgresVersion}");
            var container = new PostgreSqlBuilder(image).Build();
            await container.StartAsync();
            return (container, null);
        }
        catch (Exception ex) when (ex is DockerUnavailableException or DotNet.Testcontainers.Images.ImageBuildFailedException)
        {
            return (null, ex.Message);
        }
    }

    /// <summary>The label that records which Dockerfile folder and build arguments an image was built from.</summary>
    private const string BuiltFromLabel = "sql2pg.built-from";

    /// <summary>Builds the image of <c>Infrastructure/{folder}/Dockerfile</c> for <see cref="PostgresVersion"/>.</summary>
    private static Task<string> BuildAsync(string folder, string name) =>
        BuildAsync(folder, name, new Dictionary<string, string> { ["PG_VERSION"] = PostgresVersion });

    /// <summary>
    /// The image of <c>Infrastructure/{folder}/Dockerfile</c>, built only when there is none of that
    /// name built from the same files and arguments (a hash of them is its <see cref="BuiltFromLabel"/>
    /// label). A rebuild replaces the old image, so runs leave no untagged images behind; the
    /// image is kept between runs.
    /// </summary>
    /// <remarks>
    /// A lock file makes test processes build one image at a time. <c>dotnet test</c> runs the
    /// net10.0 and net11.0 builds at once, and Testcontainers checks for the image, pulls the base
    /// images, then deletes any image of that name and builds: a second process that checked
    /// before the first tagged its image deleted it under the first ("No such image").
    /// </remarks>
    private static async Task<string> BuildAsync(string folder, string name, IReadOnlyDictionary<string, string> arguments)
    {
        await using var buildLock = await ImageLockAsync(name);
        string directory = Path.Combine(Infrastructure(), folder);
        string hash = BuiltFrom(directory, arguments);
        var builder = new ImageFromDockerfileBuilder()
            .WithDockerfileDirectory(directory)
            .WithName(name)
            .WithLabel(BuiltFromLabel, hash)
            .WithImageBuildPolicy(existing => existing?.Config?.Labels is not { } labels
                || !labels.TryGetValue(BuiltFromLabel, out string? built) || built != hash)
            .WithDeleteIfExists(true)
            .WithCleanUp(false);
        foreach (var (key, value) in arguments)
            builder = builder.WithBuildArgument(key, value);
        var image = builder.Build();
        await image.CreateAsync();
        return image.FullName;
    }

    /// <summary>
    /// An exclusive lock, across processes, on building the image <paramref name="name"/>: a file
    /// in the temporary folder opened with no sharing, waited for while another process holds it.
    /// </summary>
    private static async Task<FileStream> ImageLockAsync(string name)
    {
        string file = Path.Combine(Path.GetTempPath(), "sql2pg-image-" + string.Concat(name.Select(c => char.IsAsciiLetterOrDigit(c) ? c : '-')) + ".lock");
        var deadline = DateTime.UtcNow.AddMinutes(30);
        while (true)
        {
            try
            {
                return new FileStream(file, FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None);
            }
            catch (IOException) when (DateTime.UtcNow < deadline)
            {
                await Task.Delay(TimeSpan.FromSeconds(1));
            }
        }
    }

    /// <summary>A hash of the folder's files (names and contents) and the build arguments.</summary>
    private static string BuiltFrom(string directory, IReadOnlyDictionary<string, string> arguments)
    {
        using var sha = System.Security.Cryptography.SHA256.Create();
        var text = new System.Text.StringBuilder();
        foreach (string file in Directory.EnumerateFiles(directory, "*", SearchOption.AllDirectories).Order(StringComparer.Ordinal))
            text.Append(Path.GetRelativePath(directory, file).Replace('\\', '/')).Append('\n')
                .Append(File.ReadAllText(file).ReplaceLineEndings("\n")).Append('\n');
        foreach (var (key, value) in arguments.OrderBy(a => a.Key, StringComparer.Ordinal))
            text.Append(key).Append('=').Append(value).Append('\n');
        return Convert.ToHexString(sha.ComputeHash(System.Text.Encoding.UTF8.GetBytes(text.ToString())))[..16].ToLowerInvariant();
    }

    private static readonly Lazy<Task<(MsSqlContainer? Container, string? Unavailable)>> SqlServer2025 =
        new(StartSqlServer2025Async, LazyThreadSafetyMode.ExecutionAndPublication);

    /// <summary>
    /// A second SQL Server, 2025 (<see cref="SqlServer2025Image"/>), started on first use, with a
    /// 2 GB memory cap (the tests of 2025's types and functions need little, and CI runs two test
    /// processes at once); ignores the test without Docker.
    /// </summary>
    public static async Task<string> SqlServer2025Async()
    {
        var (container, unavailable) = await SqlServer2025.Value;
        if (unavailable is not null)
            Assert.Ignore($"SQL Server 2025 is not available: {unavailable}");
        return container!.GetConnectionString();
    }

    private static async Task<(MsSqlContainer?, string?)> StartSqlServer2025Async()
    {
        try
        {
            var container = new MsSqlBuilder(SqlServer2025Image).WithEnvironment("MSSQL_MEMORY_LIMIT_MB", "2048").Build();
            await container.StartAsync();
            return (container, null);
        }
        catch (DockerUnavailableException ex)
        {
            return (null, ex.Message);
        }
    }

    private static readonly Lazy<Task<(PostgreSqlContainer? Container, string? Unavailable)>> PgVector =
        new(StartPgVectorAsync, LazyThreadSafetyMode.ExecutionAndPublication);

    /// <summary>
    /// A PostgreSQL with pgvector available (the stock image has none), built from
    /// <c>Infrastructure/postgres-pgvector/Dockerfile</c> on first use; ignores the test without
    /// Docker, or when the image cannot be built.
    /// </summary>
    public static async Task<string> PgVectorAsync()
    {
        var (container, unavailable) = await PgVector.Value;
        if (unavailable is not null)
            Assert.Ignore($"PostgreSQL with pgvector is not available: {unavailable}");
        return container!.GetConnectionString();
    }

    private static async Task<(PostgreSqlContainer?, string?)> StartPgVectorAsync()
    {
        try
        {
            string image = await BuildAsync("postgres-pgvector", $"sql2pg-postgres-pgvector:{PostgresVersion}");
            var container = new PostgreSqlBuilder(image).Build();
            await container.StartAsync();
            return (container, null);
        }
        catch (Exception ex) when (ex is DockerUnavailableException or DotNet.Testcontainers.Images.ImageBuildFailedException)
        {
            return (null, ex.Message);
        }
    }

    private static readonly Lazy<Task<(PostgreSqlContainer? Container, string? Unavailable)>> PgCron =
        new(StartPgCronAsync, LazyThreadSafetyMode.ExecutionAndPublication);

    /// <summary>The database pg_cron runs its jobs in on the pg_cron server (cron.database_name).</summary>
    public const string PgCronDatabase = "agentjobs";

    /// <summary>
    /// A PostgreSQL with pg_cron loaded, built from <c>Infrastructure/postgres-cron/Dockerfile</c>
    /// on first use; ignores the test without Docker, or when the image cannot be built.
    /// </summary>
    public static async Task<string> PgCronAsync()
    {
        var (container, unavailable) = await PgCron.Value;
        if (unavailable is not null)
            Assert.Ignore($"PostgreSQL with pg_cron is not available: {unavailable}");
        return container!.GetConnectionString();
    }

    private static async Task<(PostgreSqlContainer?, string?)> StartPgCronAsync()
    {
        try
        {
            string image = await BuildAsync("postgres-cron", $"sql2pg-postgres-cron:{PostgresVersion}");
            var container = new PostgreSqlBuilder(image)
                .WithCommand("-c", "shared_preload_libraries=pg_cron", "-c", $"cron.database_name={PgCronDatabase}")
                .Build();
            await container.StartAsync();
            return (container, null);
        }
        catch (Exception ex) when (ex is DockerUnavailableException or DotNet.Testcontainers.Images.ImageBuildFailedException)
        {
            return (null, ex.Message);
        }
    }

    private static readonly Lazy<Task<(PostgreSqlContainer? Container, string? Unavailable)>> PgAudit =
        new(StartPgAuditAsync, LazyThreadSafetyMode.ExecutionAndPublication);

    /// <summary>
    /// A PostgreSQL with pgaudit loaded, built from <c>Infrastructure/postgres-pgaudit/Dockerfile</c>
    /// on first use; ignores the test without Docker, or when the image cannot be built. The
    /// container is returned so a test can read its log, where pgaudit writes.
    /// </summary>
    public static async Task<PostgreSqlContainer> PgAuditAsync()
    {
        var (container, unavailable) = await PgAudit.Value;
        if (unavailable is not null)
            Assert.Ignore($"PostgreSQL with pgaudit is not available: {unavailable}");
        return container!;
    }

    private static async Task<(PostgreSqlContainer?, string?)> StartPgAuditAsync()
    {
        try
        {
            string image = await BuildAsync("postgres-pgaudit", $"sql2pg-postgres-pgaudit:{PostgresVersion}");
            var container = new PostgreSqlBuilder(image)
                .WithCommand("-c", "shared_preload_libraries=pgaudit")
                .Build();
            await container.StartAsync();
            return (container, null);
        }
        catch (Exception ex) when (ex is DockerUnavailableException or DotNet.Testcontainers.Images.ImageBuildFailedException)
        {
            return (null, ex.Message);
        }
    }

    /// <summary>PostgreSQL connection string; ignores the test without Docker.</summary>
    public static async Task<string> PostgresAsync() => (await RequireAsync()).Postgres!.GetConnectionString();

    private static async Task<State> RequireAsync()
    {
        var state = await Started.Value;
        if (state.Unavailable is not null)
            Assert.Ignore($"Docker is not available: {state.Unavailable}");
        return state;
    }

    private static async Task<State> StartAsync()
    {
        MsSqlContainer? sql = null;
        PostgreSqlContainer? pg = null;
        try
        {
            sql = SqlServerBuilder(SqlServerImage).Build();
            pg = new PostgreSqlBuilder($"postgres:{PostgresVersion}").Build();
            await Task.WhenAll(sql.StartAsync(), pg.StartAsync());
            return new State(sql, pg, null);
        }
        catch (DockerUnavailableException ex)
        {
            return new State(null, null, ex.Message);
        }
    }

    internal static async Task StopAsync()
    {
        if (FullText.IsValueCreated && (await FullText.Value).Container is { } fullText)
            await fullText.DisposeAsync();
        if (PostGis.IsValueCreated && (await PostGis.Value).Container is { } postGis)
            await postGis.DisposeAsync();
        if (PgCron.IsValueCreated && (await PgCron.Value).Container is { } pgCron)
            await pgCron.DisposeAsync();
        if (PgAudit.IsValueCreated && (await PgAudit.Value).Container is { } pgAudit)
            await pgAudit.DisposeAsync();
        if (SqlServer2025.IsValueCreated && (await SqlServer2025.Value).Container is { } sql2025)
            await sql2025.DisposeAsync();
        if (PgVector.IsValueCreated && (await PgVector.Value).Container is { } pgVector)
            await pgVector.DisposeAsync();
        if (!Started.IsValueCreated)
            return;
        var state = await Started.Value;
        if (state.SqlServer is not null)
            await state.SqlServer.DisposeAsync();
        if (state.Postgres is not null)
            await state.Postgres.DisposeAsync();
    }
}
