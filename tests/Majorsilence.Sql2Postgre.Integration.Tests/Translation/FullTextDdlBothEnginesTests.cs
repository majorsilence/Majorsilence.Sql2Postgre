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
/// WP 4.25, WideWorldImporters' Configuration_ApplyFullTextIndexing pattern on the full-text SQL
/// Server and PostgreSQL: a procedure creates the catalog and full-text indexes when
/// sys.fulltext_catalogs and sys.fulltext_indexes say they are missing (in dynamic SQL and in its
/// body; one indexes a computed column that is not persisted, as People.OtherLanguages), then
/// replaces a search procedure with a full-text one through dynamic SQL. The catalog
/// views agree before and after, a second run changes nothing, the new search finds the same rows,
/// and the DDL fails where SQL Server's does.
/// </summary>
[Category("Containers")]
public class FullTextDdlBothEnginesTests
{
    private const string Script = """
        CREATE SCHEMA Website;
        GO
        CREATE TABLE dbo.People (PersonID int NOT NULL CONSTRAINT PK_People PRIMARY KEY, FullName nvarchar(50) NOT NULL, SearchName nvarchar(100) NOT NULL,
            NameStart AS (SUBSTRING(SearchName, 1, 3)));
        GO
        CREATE TABLE dbo.Customers (CustomerID int NOT NULL CONSTRAINT PK_Customers PRIMARY KEY NONCLUSTERED, CustomerName nvarchar(100) NOT NULL,
            CONSTRAINT UQ_Customers_CustomerName UNIQUE CLUSTERED (CustomerName));
        GO
        INSERT INTO dbo.People VALUES (1, N'Ann Smith', N'Ann Smith'), (2, N'Bob Jones', N'Bob Jones'), (3, N'Cy Smith', N'Cy Smith Cyrus'), (4, N'Di Lane', N'Di Lane');
        INSERT INTO dbo.Customers VALUES (1, N'Tailspin Toys'), (2, N'Wingtip Toys'), (3, N'Contoso');
        GO
        CREATE PROCEDURE Website.SearchForPeople @SearchText nvarchar(1000), @MaximumRowsToReturn int AS
        BEGIN
            SELECT TOP(@MaximumRowsToReturn) p.PersonID, p.FullName FROM dbo.People AS p
            WHERE p.SearchName LIKE N'%' + @SearchText + N'%' ORDER BY p.FullName FOR JSON AUTO, ROOT(N'People');
        END;
        GO
        CREATE PROCEDURE dbo.ApplyFullTextIndexing AS
        BEGIN
            DECLARE @SQL nvarchar(max) = N'';
            IF NOT EXISTS (SELECT 1 FROM sys.fulltext_catalogs WHERE name = N'FTCatalog')
            BEGIN
                SET @SQL = N'CREATE FULLTEXT CATALOG FTCatalog AS DEFAULT;';
                EXECUTE (@SQL);
            END;
            IF NOT EXISTS (SELECT 1 FROM sys.fulltext_indexes AS fti WHERE fti.object_id = OBJECT_ID(N'dbo.People'))
            BEGIN
                SET @SQL = N'
        CREATE FULLTEXT INDEX
        ON dbo.People (SearchName, NameStart)
        KEY INDEX PK_People
        WITH CHANGE_TRACKING AUTO;';
                EXECUTE (@SQL);
            END;
            IF NOT EXISTS (SELECT 1 FROM sys.fulltext_indexes AS fti WHERE fti.object_id = OBJECT_ID(N'dbo.Customers'))
                CREATE FULLTEXT INDEX ON dbo.Customers (CustomerName) KEY INDEX PK_Customers WITH CHANGE_TRACKING OFF;
            SET @SQL = N'DROP PROCEDURE IF EXISTS Website.SearchForPeople;';
            EXECUTE (@SQL);
            SET @SQL = N'
        CREATE PROCEDURE Website.SearchForPeople
        @SearchText nvarchar(1000),
        @MaximumRowsToReturn int
        AS
        BEGIN
            SELECT p.PersonID, p.FullName
            FROM dbo.People AS p
            INNER JOIN FREETEXTTABLE(dbo.People, SearchName, @SearchText, @MaximumRowsToReturn) AS ft
            ON p.PersonID = ft.[KEY]
            ORDER BY p.FullName
            FOR JSON AUTO, ROOT(N''People'');
        END;';
            EXECUTE (@SQL);
        END;
        GO
        CREATE PROCEDURE dbo.CreateCatalogAgain AS
            CREATE FULLTEXT CATALOG FTCatalog;
        GO
        CREATE PROCEDURE dbo.DropCustomersIndex AS
            DROP FULLTEXT INDEX ON dbo.Customers;
        GO
        CREATE PROCEDURE dbo.DropCatalog AS
            DROP FULLTEXT CATALOG FTCatalog;
        GO
        CREATE PROCEDURE dbo.DropMissingCatalog AS
            DROP FULLTEXT CATALOG Missing;
        GO
        """;

    private static readonly ConversionOptions Options = new() { TargetVersion = Engines.TargetVersion, Extensions = new HashSet<string>() };
    private SqlServerDatabase _source = null!;
    private PostgresDatabase _target = null!;
    private SemanticModel _model = null!;

    [OneTimeSetUp]
    public async Task Migrate()
    {
        _source = await SqlServerDatabase.CreateAsync(Script, "fulltextddl", await Engines.SqlServerFullTextAsync());
        var db = (await SqlServerCatalogReader.ReadAsync(_source.ConnectionString)).Database;
        _model = SemanticModel.Build(db);
        _target = await PostgresDatabase.CreateAsync("fulltextddl");
        var schema = SchemaConverter.Convert(db, Options);
        Assert.That(schema.Objects.Where(o => o.Status == ObjectStatus.Manual).Select(o => $"{o.Source}: {string.Join("; ", o.Diagnostics.Select(d => d.Message))}"), Is.Empty);
        var before = await PgApplier.ApplyAsync(schema.Objects.Where(o => o.Phase <= Phase.Tables), _target.ConnectionString);
        Assert.That(before.Failed, Is.Zero);
        Assert.That((await DataCopier.CopyAsync(db, Options, _source.ConnectionString, _target.ConnectionString)).Succeeded, Is.True);
        var after = await PgApplier.ApplyAsync(schema.Objects.Where(o => o.Phase > Phase.Tables), _target.ConnectionString);
        Assert.That(after.Failed, Is.Zero, string.Join("\n", after.Outcomes.Where(o => o.Status == ApplyStatus.Failed).Select(o => $"{o.TargetName}: {o.Message}")));
    }

    [OneTimeTearDown]
    public async Task Drop()
    {
        if (_source is not null)
            await _source.DisposeAsync();
        if (_target is not null)
            await _target.DisposeAsync();
    }

    private const string Catalogs = "SELECT name, is_default FROM sys.fulltext_catalogs ORDER BY name";

    private const string Indexes = """
        SELECT OBJECT_NAME(f.object_id) AS table_name, i.name AS key_index, c.name AS catalog_name, f.change_tracking_state, f.change_tracking_state_desc, f.is_enabled
        FROM sys.fulltext_indexes AS f
        JOIN sys.indexes AS i ON i.object_id = f.object_id AND i.index_id = f.unique_index_id
        JOIN sys.fulltext_catalogs AS c ON c.fulltext_catalog_id = f.fulltext_catalog_id
        ORDER BY table_name
        """;

    [Test]
    public async Task TheProcedureGivesTheSameCatalogAndSearches()
    {
        await Same(Catalogs);
        await Same(Indexes);

        Assert.That(await Run("EXEC dbo.ApplyFullTextIndexing"), Is.EqualTo(("ok", "ok")));
        await PopulatedAsync("dbo.People", 4);
        await Same(Catalogs);
        await Same(Indexes);
        await using (var conn = new SqlConnection(_source.ConnectionString))
        {
            await conn.OpenAsync();
            Assert.That(await new SqlCommand("SELECT COUNT(*) FROM sys.fulltext_indexes", conn).ExecuteScalarAsync(), Is.EqualTo(2));
        }
        Assert.That(await Run("EXEC dbo.ApplyFullTextIndexing"), Is.EqualTo(("ok", "ok")), "a second run creates nothing");
        await Same(Indexes);

        // FOR JSON: compared as JSON (PostgreSQL's json_build_object spaces it differently).
        await Same("EXEC Website.SearchForPeople @SearchText = N'smith', @MaximumRowsToReturn = 10", json: true);
        await Same("EXEC Website.SearchForPeople @SearchText = N'lane', @MaximumRowsToReturn = 10", json: true);

        Assert.That(await Run("EXEC dbo.CreateCatalogAgain"), Is.EqualTo(("failed", "failed")), "the catalog exists");
        Assert.That(await Run("EXEC dbo.DropCatalog"), Is.EqualTo(("failed", "failed")), "the catalog holds an index");
        Assert.That(await Run("EXEC dbo.DropMissingCatalog"), Is.EqualTo(("failed", "failed")), "there is no such catalog");
        Assert.That(await Run("EXEC dbo.DropCustomersIndex"), Is.EqualTo(("ok", "ok")));
        Assert.That(await Run("EXEC dbo.DropCustomersIndex"), Is.EqualTo(("failed", "failed")), "the index is gone");
        await Same(Indexes);
    }

    private string Pg(string tsql)
    {
        var translation = CommandTranslator.Translate(tsql, _model, Options);
        Assert.That(translation.Diagnostics.Where(d => d.Severity == Severity.Error), Is.Empty, translation.Sql);
        return translation.Sql;
    }

    private Task Same(string tsql, bool json = false) =>
        BothEngines.AssertSameResultAsync(tsql, Pg(tsql), null, null, _source.ConnectionString, _target.ConnectionString, json);

    private async Task<(string SqlServer, string Postgres)> Run(string tsql)
    {
        string sqlServer = "ok", postgres = "ok";
        await using (var conn = new SqlConnection(_source.ConnectionString))
        {
            await conn.OpenAsync();
            try
            {
                await new SqlCommand(tsql, conn).ExecuteNonQueryAsync();
            }
            catch (SqlException)
            {
                sqlServer = "failed";
            }
        }
        await using (var conn = new NpgsqlConnection(_target.ConnectionString))
        {
            await conn.OpenAsync();
            try
            {
                await new NpgsqlCommand(Pg(tsql), conn).ExecuteNonQueryAsync();
            }
            catch (PostgresException)
            {
                postgres = "failed";
            }
        }
        return (sqlServer, postgres);
    }

    private async Task PopulatedAsync(string table, int rows)
    {
        await using var conn = new SqlConnection(_source.ConnectionString);
        await conn.OpenAsync();
        string sql = $"""
            SELECT CASE WHEN OBJECTPROPERTYEX(OBJECT_ID('{table}'), 'TableFulltextPopulateStatus') = 0
                AND OBJECTPROPERTYEX(OBJECT_ID('{table}'), 'TableFulltextItemCount') = {rows} THEN 1 ELSE 0 END
            """;
        for (int attempt = 0; attempt < 120; attempt++)
        {
            if ((int)(await new SqlCommand(sql, conn).ExecuteScalarAsync())! == 1)
                return;
            await Task.Delay(500);
        }
        Assert.Fail($"The full-text index on {table} was not populated.");
    }
}
