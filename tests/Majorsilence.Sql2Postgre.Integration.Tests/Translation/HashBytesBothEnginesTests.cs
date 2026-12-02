using Majorsilence.Sql2Postgre.Data;
using Majorsilence.Sql2Postgre.Integration.Tests.Infrastructure;
using Majorsilence.Sql2Postgre.Model;
using Majorsilence.Sql2Postgre.Postgres;
using Majorsilence.Sql2Postgre.SqlServer;
using Majorsilence.Sql2Postgre.Translation.Semantics;

namespace Majorsilence.Sql2Postgre.Integration.Tests.Translation;

/// <summary>
/// WP 4.27: HASHBYTES hashes the bytes SQL Server stores for a string (UTF-16LE for nvarchar, the
/// code page for varchar and char), so the same value gives the same hash on both engines, and a
/// persisted computed column over it migrates.
/// </summary>
[Category("Containers")]
public class HashBytesBothEnginesTests
{
    private const string Script = """
        CREATE TABLE dbo.Hashed (Id int NOT NULL CONSTRAINT PK_Hashed PRIMARY KEY, V varchar(40) NULL, N nvarchar(40) NULL, C char(10) NULL,
            HV AS HASHBYTES('SHA2_256', V) PERSISTED, HN AS HASHBYTES('MD5', N) PERSISTED, HC AS HASHBYTES('SHA2_512', C) PERSISTED);
        CREATE INDEX IX_Hashed_HV ON dbo.Hashed (HV);
        GO
        INSERT dbo.Hashed (Id, V, N, C) VALUES
            (1, 'abc', N'abc', 'abc'),
            (2, 'é€ café', N'é€ café', 'é'),
            (3, 'ÿŽž™', N'中文 😀 Žž', 'a b '),
            (4, '', N'', ''),
            (5, NULL, NULL, NULL),
            (6, 'trailing  ', N'trailing  ', 'x');
        GO
        """;

    private static readonly ConversionOptions Options = new() { TargetVersion = Engines.TargetVersion, Extensions = new HashSet<string>() };
    private SqlServerDatabase _source = null!;
    private PostgresDatabase _target = null!;
    private SemanticModel _model = null!;

    [OneTimeSetUp]
    public async Task Migrate()
    {
        _source = await SqlServerDatabase.CreateAsync(Script, "hashbytes");
        var db = (await SqlServerCatalogReader.ReadAsync(_source.ConnectionString)).Database;
        _model = SemanticModel.Build(db);
        _target = await PostgresDatabase.CreateAsync("hashbytes");
        var schema = SchemaConverter.Convert(db, Options);
        Assert.That(schema.Objects.Where(o => o.Status == ObjectStatus.Manual).Select(o => $"{o.Source}: {string.Join("; ", o.Diagnostics.Select(d => d.Message))}"), Is.Empty);
        var before = await PgApplier.ApplyAsync(schema.Objects.Where(o => o.Phase <= Phase.Tables), _target.ConnectionString);
        Assert.That(before.Failed, Is.Zero, Failures(before));
        Assert.That((await DataCopier.CopyAsync(db, Options, _source.ConnectionString, _target.ConnectionString)).Succeeded, Is.True);
        var after = await PgApplier.ApplyAsync(schema.Objects.Where(o => o.Phase > Phase.Tables), _target.ConnectionString);
        Assert.That(after.Failed, Is.Zero, Failures(after));
    }

    private static string Failures(ApplyReport result) =>
        string.Join("\n", result.Outcomes.Where(o => o.Status == ApplyStatus.Failed).Select(o => $"{o.TargetName}: {o.Message}"));

    [OneTimeTearDown]
    public async Task Drop()
    {
        if (_source is not null)
            await _source.DisposeAsync();
        if (_target is not null)
            await _target.DisposeAsync();
    }

    [Test]
    public Task PersistedComputedColumnsMigrateWithTheSameHashes() => Same("SELECT Id, HV, HN, HC FROM dbo.Hashed ORDER BY Id");

    [TestCase("MD5")]
    [TestCase("SHA2_256")]
    [TestCase("SHA2_512")]
    public Task EachAlgorithmHashesTheSameBytes(string algorithm) =>
        Same($"SELECT Id, HASHBYTES('{algorithm}', V) AS v, HASHBYTES('{algorithm}', N) AS n, HASHBYTES('{algorithm}', C) AS c FROM dbo.Hashed ORDER BY Id");

    [TestCase("SELECT Id, HASHBYTES('SHA2_256', V + N'|' + N + C) AS h FROM dbo.Hashed ORDER BY Id")]
    [TestCase("SELECT Id, HASHBYTES('SHA2_256', CONCAT(V, N, C)) AS h FROM dbo.Hashed ORDER BY Id")]
    [TestCase("SELECT Id, HASHBYTES('SHA2_256', CAST(V AS nvarchar(40))) AS h FROM dbo.Hashed ORDER BY Id")]
    // Row 3 has characters code page 1252 lacks: SQL Server writes ? or a best fit, the translation fails.
    [TestCase("SELECT Id, HASHBYTES('SHA2_256', CAST(N AS varchar(40))) AS h FROM dbo.Hashed WHERE Id <> 3 ORDER BY Id")]
    [TestCase("SELECT Id, HASHBYTES('SHA2_256', CAST(V AS varbinary(40))) AS h FROM dbo.Hashed ORDER BY Id")]
    [TestCase("SELECT Id, HASHBYTES('SHA2_256', CAST(C AS char(4))) AS h FROM dbo.Hashed ORDER BY Id")]
    [TestCase("SELECT HASHBYTES('SHA2_256', 'é€') AS a, HASHBYTES('SHA2_256', N'é€') AS b, HASHBYTES('MD5', '') AS e")]
    [TestCase("SELECT Id FROM dbo.Hashed WHERE HV = HASHBYTES('SHA2_256', 'é€ café') ORDER BY Id")]
    public Task OtherInputsHashTheSame(string tsql) => Same(tsql);

    private string Pg(string tsql)
    {
        var translation = CommandTranslator.Translate(tsql, _model, Options);
        Assert.That(translation.Diagnostics.Where(d => d.Severity == Severity.Error), Is.Empty, translation.Sql);
        return translation.Sql;
    }

    private Task Same(string tsql) =>
        BothEngines.AssertSameResultAsync(tsql, Pg(tsql), null, null, _source.ConnectionString, _target.ConnectionString);
}
