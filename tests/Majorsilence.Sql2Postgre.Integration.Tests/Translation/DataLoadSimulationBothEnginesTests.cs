using Majorsilence.Sql2Postgre.Data;
using Majorsilence.Sql2Postgre.Integration.Tests.Infrastructure;
using Majorsilence.Sql2Postgre.Model;
using Majorsilence.Sql2Postgre.Postgres;
using Majorsilence.Sql2Postgre.SqlServer;
using Majorsilence.Sql2Postgre.Translation.Semantics;
using Microsoft.Data.SqlClient;
using Npgsql;

namespace Majorsilence.Sql2Postgre.Integration.Tests.Translation;

/// <summary>
/// WP 4.28: what WideWorldImporters' data-load simulation needed. sys.syslanguages lists SQL
/// Server's languages; without PostGIS a point's Lat, Long, STX and STY are read from the WKB the
/// column holds.
/// </summary>
[Category("Containers")]
public class DataLoadSimulationBothEnginesTests
{
    private const string Script = """
        CREATE TABLE dbo.Place (Id int NOT NULL CONSTRAINT PK_Place PRIMARY KEY, Location geography NULL, Shape geometry NULL);
        GO
        INSERT dbo.Place (Id, Location, Shape) VALUES
            (1, geography::Point(47.6062095, -122.3320708, 4326), geometry::Point(1.5, -2.25, 0)),
            (2, geography::Point(-33.8688197, 151.2092955, 4326), geometry::Point(0, -0.0, 0)),
            (3, geography::STGeomFromText('POINT(-0.1275 51.507222 12 3)', 4326), geometry::Point(1e300, -1e-300, 0)),
            (4, geography::STGeomFromText('POINT EMPTY', 4326), geometry::STGeomFromText('POINT EMPTY', 0)),
            (5, geography::STGeomFromText('LINESTRING(1 2, 3 4)', 4326), geometry::STGeomFromText('POLYGON((0 0, 1 0, 1 1, 0 0))', 0)),
            (6, NULL, geometry::Point(4.9e-324, 2.2250738585072014e-308, 0)),
            (7, geography::Point(90, 180, 4326), geometry::Point(123456789.123456789, -0.1, 0));
        GO
        CREATE VIEW dbo.Points AS
        SELECT Id, Location.Lat AS Lat, Location.Long AS Long, Shape.STX AS X, Shape.STY AS Y FROM dbo.Place;
        GO
        CREATE PROCEDURE dbo.PickLanguage @Language nvarchar(128) OUTPUT AS
        BEGIN
            SET @Language = (SELECT TOP(1) alias FROM sys.syslanguages
                             WHERE alias NOT LIKE N'%English%' AND alias NOT LIKE N'%Brazil%' ORDER BY NEWID());
            IF @Language LIKE N'%Chinese%' SET @Language = N'Chinese';
        END;
        GO
        CREATE TABLE dbo.Line (LineId int NOT NULL PRIMARY KEY, StockItemID int NOT NULL, Picked int NULL);
        INSERT dbo.Line VALUES (1, 1, 4), (2, 1, 6), (3, 2, 3), (4, 3, NULL);
        GO
        CREATE PROCEDURE dbo.Allocate AS
        BEGIN
            DECLARE @Allocated TABLE (StockItemID int PRIMARY KEY, Quantity int);
            -- A CTE named like the table variable, in front of an INSERT.
            WITH Allocated AS (SELECT StockItemID, SUM(Picked) AS Total FROM dbo.Line GROUP BY StockItemID)
            INSERT @Allocated (StockItemID, Quantity) SELECT a.StockItemID, a.Total FROM Allocated AS a;
            -- A compound assignment whose source has a column of the same name.
            MERGE @Allocated AS t
            USING (VALUES (1, 5), (9, 7)) AS s (StockItemID, Quantity)
            ON t.StockItemID = s.StockItemID
            WHEN MATCHED THEN UPDATE SET t.Quantity += s.Quantity
            WHEN NOT MATCHED THEN INSERT (StockItemID, Quantity) VALUES (s.StockItemID, s.Quantity);
            SELECT StockItemID, Quantity FROM @Allocated ORDER BY StockItemID;
        END;
        GO
        """;

    private static readonly ConversionOptions Options = new() { TargetVersion = Engines.TargetVersion, Extensions = new HashSet<string>() };
    private SqlServerDatabase _source = null!;
    private PostgresDatabase _target = null!;
    private SemanticModel _model = null!;

    [OneTimeSetUp]
    public async Task Migrate()
    {
        _source = await SqlServerDatabase.CreateAsync(Script, "dataload");
        var db = (await SqlServerCatalogReader.ReadAsync(_source.ConnectionString)).Database;
        _model = SemanticModel.Build(db);
        _target = await PostgresDatabase.CreateAsync("dataload");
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
    public Task PointPropertiesReadTheSameFromWkb() => Same("SELECT * FROM dbo.Points ORDER BY Id");

    [TestCase("SELECT * FROM sys.syslanguages ORDER BY langid")]
    [TestCase("SELECT alias, lcid FROM sys.syslanguages WHERE alias NOT LIKE N'%English%' AND alias NOT LIKE N'%Brazil%' AND dateformat = 'ymd' ORDER BY langid")]
    [TestCase("SELECT COUNT(*) AS n, MAX(langid) AS m, SUM(CASE WHEN alias LIKE N'%Chinese%' THEN 1 ELSE 0 END) AS chinese FROM sys.syslanguages")]
    [TestCase("SELECT p.Id FROM dbo.Place AS p WHERE p.[Location].Lat BETWEEN 40 AND 60 AND p.[Location].Long < 0 ORDER BY p.Id")]
    public Task TheSameResult(string tsql) => Same(tsql);

    [Test]
    public async Task TheConvertedProcedurePicksALanguageThatIsNotEnglish()
    {
        var aliases = new HashSet<string>(["Chinese"]);
        await using (var conn = new SqlConnection(_source.ConnectionString))
        {
            await conn.OpenAsync();
            await using var r = await new SqlCommand("SELECT alias FROM sys.syslanguages WHERE alias NOT LIKE N'%English%' AND alias NOT LIKE N'%Brazil%' AND alias NOT LIKE N'%Chinese%'", conn).ExecuteReaderAsync();
            while (await r.ReadAsync())
                aliases.Add(r.GetString(0));
        }
        var picked = new HashSet<string>();
        await using (var conn = new NpgsqlConnection(_target.ConnectionString))
        {
            await conn.OpenAsync();
            for (int i = 0; i < 200; i++)
                picked.Add((string)(await new NpgsqlCommand("CALL public.picklanguage(NULL)", conn).ExecuteScalarAsync())!);
        }
        Assert.That(picked, Is.SubsetOf(aliases));
        Assert.That(picked, Has.Count.GreaterThan(10), "the pick is random");
    }

    [Test]
    public Task ACteInFrontOfAnInsertAndACompoundAssignmentInAMerge() => Same("EXEC dbo.Allocate");

    private string Pg(string tsql)
    {
        var translation = CommandTranslator.Translate(tsql, _model, Options);
        Assert.That(translation.Diagnostics.Where(d => d.Severity == Severity.Error), Is.Empty, translation.Sql);
        return translation.Sql;
    }

    private Task Same(string tsql) =>
        BothEngines.AssertSameResultAsync(tsql, Pg(tsql), null, null, _source.ConnectionString, _target.ConnectionString);
}
