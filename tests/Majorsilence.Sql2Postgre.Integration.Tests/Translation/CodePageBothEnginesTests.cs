using Majorsilence.Sql2Postgre.Compat;
using Majorsilence.Sql2Postgre.Data;
using Majorsilence.Sql2Postgre.Integration.Tests.Infrastructure;
using Majorsilence.Sql2Postgre.Model;
using Majorsilence.Sql2Postgre.Postgres;
using Majorsilence.Sql2Postgre.SqlServer;
using Majorsilence.Sql2Postgre.Translation.Semantics;

namespace Majorsilence.Sql2Postgre.Integration.Tests.Translation;

/// <summary>
/// WP 4.35: a conversion of a Unicode value to varchar writes a character code page 1252 lacks as
/// SQL Server does (its best fit, or ?), in queries, computed columns and functions.
/// </summary>
[Category("Containers")]
public class CodePageBothEnginesTests
{
    private const string Script = """
        CREATE FUNCTION dbo.Plain(@s nvarchar(40)) RETURNS varchar(40) WITH SCHEMABINDING
        AS BEGIN RETURN CAST(@s AS varchar(40)) END;
        GO
        CREATE TABLE dbo.Name (Id int NOT NULL CONSTRAINT PK_Name PRIMARY KEY, N nvarchar(40) NULL,
            A AS CAST(N AS varchar(40)) PERSISTED, B AS CONVERT(varchar(5), N), P AS dbo.Plain(N) PERSISTED);
        CREATE INDEX IX_Name_A ON dbo.Name (A);
        GO
        CREATE PROCEDURE dbo.Shortened @n nvarchar(40) AS DECLARE @v varchar(4) = @n; SELECT @v AS v;
        GO
        INSERT dbo.Name (Id, N) VALUES
            (1, N'plain'),
            (2, N'é€ café Žž™'),
            (3, N'Łódź π ≤ ＡＢＣ Ā'),
            (4, N'中文 😀 a😀b'),
            (5, N''),
            (6, NULL),
            (7, N'Lodz');
        GO
        """;

    private static readonly ConversionOptions Options = new() { TargetVersion = Engines.TargetVersion, Extensions = new HashSet<string>() };
    private SqlServerDatabase _source = null!;
    private PostgresDatabase _target = null!;
    private SemanticModel _model = null!;

    [OneTimeSetUp]
    public async Task Migrate()
    {
        _source = await SqlServerDatabase.CreateAsync(Script, "codepage");
        var db = (await SqlServerCatalogReader.ReadAsync(_source.ConnectionString)).Database;
        _model = SemanticModel.Build(db);
        _target = await PostgresDatabase.CreateAsync("codepage");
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

    /// <summary>Every character of the Basic Multilingual Plane, as the code point each engine stores for it.</summary>
    [Test]
    public async Task EveryCharacterIsWrittenAsSqlServerWritesIt()
    {
        var expected = await BothEngines.RunSqlServerAsync("""
            WITH n AS (SELECT TOP (65535) CAST(ROW_NUMBER() OVER (ORDER BY (SELECT 1)) AS int) AS i FROM sys.all_objects AS a CROSS JOIN sys.all_objects AS b)
            SELECT i, UNICODE(CAST(CAST(NCHAR(i) AS varchar(4)) AS nvarchar(4))) AS written FROM n WHERE i NOT BETWEEN 55296 AND 57343 ORDER BY i
            """);
        var actual = await BothEngines.RunPostgresAsync(
            "SELECT i, ascii(mssql_compat.best_fit_1252(chr(i))) AS written FROM generate_series(1, 65535) AS i WHERE i NOT BETWEEN 55296 AND 57343 ORDER BY i",
            "CREATE SCHEMA mssql_compat;\n" + CompatScripts.Create("string_bytes", "mssql_compat"));
        Assert.That(actual.Rows, Has.Count.EqualTo(63487));
        var differences = expected.Rows.Zip(actual.Rows).Where(p => p.First[1] != p.Second[1])
            .Select(p => $"U+{int.Parse(p.First[0], System.Globalization.CultureInfo.InvariantCulture):X4}: SQL Server {p.First[1]}, PostgreSQL {p.Second[1]}").ToList();
        Assert.That(differences, Is.Empty, string.Join("\n", differences.Take(20)));
    }

    [TestCase("SELECT Id, A, B, P FROM dbo.Name ORDER BY Id")]
    [TestCase("SELECT Id, CAST(N AS varchar(40)) AS a, CONVERT(varchar(3), N) AS b, CONVERT(char(8), N) AS c, TRY_CAST(N AS varchar(40)) AS d FROM dbo.Name ORDER BY Id")]
    [TestCase("SELECT Id, CONVERT(varchar(40), N, 0) AS a, dbo.Plain(N) AS b, CAST(N AS nvarchar(40)) AS c FROM dbo.Name ORDER BY Id")]
    [TestCase("SELECT Id, CAST(CAST(N AS varchar(40)) AS varbinary(40)) AS a, HASHBYTES('SHA2_256', CAST(N AS varchar(40))) AS b FROM dbo.Name ORDER BY Id")]
    [TestCase("SELECT Id FROM dbo.Name WHERE CAST(N AS varchar(40)) = 'Lodz' ORDER BY Id")]
    [TestCase("SELECT CAST(N'Łódź 😀' AS varchar(20)) AS a")]
    [TestCase("EXEC dbo.Shortened N'Łódź π'")]
    public async Task SameResult(string tsql)
    {
        var translation = CommandTranslator.Translate(tsql, _model, Options);
        Assert.That(translation.Diagnostics.Where(d => d.Severity == Severity.Error), Is.Empty, translation.Sql);
        await BothEngines.AssertSameResultAsync(tsql, translation.Sql, null, null, _source.ConnectionString, _target.ConnectionString);
    }
}
