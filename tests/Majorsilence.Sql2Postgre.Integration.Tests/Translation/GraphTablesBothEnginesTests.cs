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
/// WP 4.31: graph tables. The database is read from SQL Server's catalog, migrated with its data,
/// and the same statements run on both: the ids SQL Server made are copied, MATCH reads the same
/// rows, new rows are numbered on from the copied ones, ids given by hand are checked and written
/// in SQL Server's form, and edge constraints refuse and cascade as SQL Server's do.
/// </summary>
[Category("Containers")]
public class GraphTablesBothEnginesTests
{
    private const string Script = """
        CREATE TABLE dbo.Person (ID int NOT NULL PRIMARY KEY, Name nvarchar(50) NULL) AS NODE;
        CREATE TABLE dbo.City (ID int NOT NULL PRIMARY KEY, Name nvarchar(50) NULL) AS NODE;
        CREATE TABLE dbo.Friend (Since int NULL, CONSTRAINT EC_Friend CONNECTION (dbo.Person TO dbo.Person) ON DELETE CASCADE) AS EDGE;
        CREATE TABLE dbo.Likes (Rating int NULL, CONSTRAINT EC_Likes CONNECTION (dbo.Person TO dbo.City, dbo.Person TO dbo.Person)) AS EDGE;
        CREATE TABLE dbo.LivesIn AS EDGE;
        GO
        CREATE INDEX IX_Likes ON dbo.Likes ($from_id, $to_id);
        GO
        INSERT dbo.Person VALUES (1, N'Ann'), (2, N'Bob'), (3, N'Cy'), (4, N'Di'), (5, N'Ed');
        INSERT dbo.City VALUES (10, N'Oslo'), (11, N'Lima'), (12, N'Pune');
        -- A deleted node leaves a gap in the numbers; the highest is kept.
        DELETE dbo.Person WHERE ID = 4;
        INSERT dbo.Friend ($from_id, $to_id, Since)
        SELECT a.$node_id, b.$node_id, 2000 + a.ID * 10 + b.ID FROM dbo.Person AS a, dbo.Person AS b WHERE a.ID < b.ID;
        INSERT dbo.Likes VALUES ((SELECT $node_id FROM dbo.Person WHERE ID = 1), (SELECT $node_id FROM dbo.City WHERE ID = 10), 5);
        INSERT dbo.Likes VALUES ((SELECT $node_id FROM dbo.Person WHERE ID = 2), (SELECT $node_id FROM dbo.City WHERE ID = 10), 3);
        INSERT dbo.Likes VALUES ((SELECT $node_id FROM dbo.Person WHERE ID = 3), (SELECT $node_id FROM dbo.Person WHERE ID = 1), 4);
        INSERT dbo.LivesIn SELECT p.$node_id, c.$node_id FROM dbo.Person AS p, dbo.City AS c WHERE c.ID = 10 + p.ID % 2;
        GO
        CREATE VIEW dbo.Friendships AS
        SELECT a.Name AS Person, b.Name AS Friend, f.Since
        FROM dbo.Person AS a, dbo.Friend AS f, dbo.Person AS b
        WHERE MATCH(a-(f)->b);
        GO
        CREATE PROCEDURE dbo.AddPerson @ID int, @Name nvarchar(50) AS
        BEGIN
            INSERT dbo.Person (ID, Name) VALUES (@ID, @Name);
            SELECT $node_id AS NodeId, GRAPH_ID_FROM_NODE_ID($node_id) AS GraphId FROM dbo.Person WHERE ID = @ID;
        END;
        GO
        CREATE PROCEDURE dbo.Befriend @From int, @To int, @Since int AS
        BEGIN
            INSERT dbo.Friend VALUES ((SELECT $node_id FROM dbo.Person WHERE ID = @From), (SELECT $node_id FROM dbo.Person WHERE ID = @To), @Since);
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
        _source = await SqlServerDatabase.CreateAsync(Script, "graph");
        var db = (await SqlServerCatalogReader.ReadAsync(_source.ConnectionString)).Database;
        Assert.That(db.Tables.Where(t => t.Graph is not null).Select(t => $"{t.Name.Name} {t.Graph!.Kind} {t.Graph.Constraints.Count}"),
            Is.EquivalentTo(new[] { "Person Node 0", "City Node 0", "Friend Edge 1", "Likes Edge 1", "LivesIn Edge 0" }));
        _model = SemanticModel.Build(db);
        _target = await PostgresDatabase.CreateAsync("graph");
        var schema = SchemaConverter.Convert(db, Options);
        Assert.That(schema.Objects.Where(o => o.Status == ObjectStatus.Manual).Select(o => o.Source.ToString()), Is.Empty);
        var before = await PgApplier.ApplyAsync(schema.Objects.Where(o => o.Phase <= Phase.Tables), _target.ConnectionString);
        Assert.That(before.Failed, Is.Zero, Failures(before));
        Assert.That((await DataCopier.CopyAsync(db, Options, _source.ConnectionString, _target.ConnectionString)).Succeeded, Is.True);
        var after = await PgApplier.ApplyAsync(schema.Objects.Where(o => o.Phase > Phase.Tables), _target.ConnectionString);
        Assert.That(after.Failed, Is.Zero, Failures(after));
        var verify = await DataVerifier.VerifyAsync(db, Options, _source.ConnectionString, _target.ConnectionString, VerifyMode.Checksum);
        Assert.That(verify.Tables.Where(t => !t.Passed).Select(t => t.ToString()), Is.Empty, "every table verifies");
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

    [TestCase("SELECT $node_id AS NodeId, ID, Name FROM dbo.Person ORDER BY ID")]
    [TestCase("SELECT $edge_id AS EdgeId, $from_id AS FromId, $to_id AS ToId, Since FROM dbo.Friend ORDER BY Since")]
    [TestCase("SELECT e.$from_id AS FromId, e.$to_id AS ToId FROM dbo.LivesIn AS e ORDER BY GRAPH_ID_FROM_EDGE_ID(e.$edge_id)")]
    [TestCase("SELECT * FROM dbo.Friendships ORDER BY Since")]
    [TestCase("SELECT a.Name, c.Name AS FriendOfFriend FROM dbo.Person AS a, dbo.Friend AS f1, dbo.Person AS b, dbo.Friend AS f2, dbo.Person AS c WHERE MATCH(a-(f1)->b-(f2)->c) ORDER BY 1, 2")]
    [TestCase("SELECT c.Name AS City, p.Name AS Person, l.Rating FROM dbo.City AS c, dbo.Likes AS l, dbo.Person AS p WHERE MATCH(c<-(l)-p) ORDER BY 1, 2")]
    [TestCase("SELECT a.Name, b.Name AS Other FROM dbo.Person AS a, dbo.Friend AS f, dbo.Person AS b, dbo.Likes AS l, dbo.City AS c WHERE MATCH(a-(f)->b AND a-(l)->c) ORDER BY 1, 2")]
    [TestCase("SELECT p.Name, c.Name AS City FROM dbo.Person AS p, dbo.LivesIn AS e, dbo.City AS c WHERE MATCH(p-(e)->c) AND c.ID = 11 ORDER BY 1")]
    [TestCase("SELECT ID, GRAPH_ID_FROM_NODE_ID($node_id) AS GraphId, NODE_ID_FROM_PARTS(OBJECT_ID_FROM_NODE_ID($node_id), 7) AS Seven, EDGE_ID_FROM_PARTS(OBJECT_ID_FROM_NODE_ID($node_id), 7) AS NotAnEdge FROM dbo.City ORDER BY ID")]
    [TestCase("SELECT GRAPH_ID_FROM_NODE_ID(N'{\"type\":\"node\",\"schema\":\"dbo\",\"table\":\"Nope\",\"id\":1}') AS Missing, GRAPH_ID_FROM_NODE_ID(N'garbage') AS Garbage, OBJECT_ID_FROM_EDGE_ID(N'{\"type\":\"node\",\"schema\":\"dbo\",\"table\":\"City\",\"id\":1}') AS WrongKind")]
    public Task TheSameResult(string tsql) => Same(tsql);

    /// <summary>A new node is numbered after the highest copied one, on both.</summary>
    [Test]
    public async Task ANewNodeContinuesTheNumbers()
    {
        await BothRun("EXEC dbo.AddPerson 20, N'Flo'");
        await Same("SELECT $node_id AS NodeId, GRAPH_ID_FROM_NODE_ID($node_id) AS GraphId FROM dbo.Person WHERE ID = 20");
    }

    /// <summary>An id given by hand is checked and written in SQL Server's form (keys in any order, names in any case); the numbers continue after it.</summary>
    [Test]
    public async Task AnIdGivenByHandIsKeptInSqlServersForm()
    {
        await BothRun("""
            INSERT dbo.City ($node_id, ID, Name) VALUES (N'{"id":50,"table":"city","schema":"DBO","type":"node"}', 50, N'Kiev');
            INSERT dbo.City (ID, Name) VALUES (51, N'Riga');
            """);
        await Same("SELECT $node_id AS NodeId, ID FROM dbo.City WHERE ID >= 50 ORDER BY ID");
    }

    [TestCase("INSERT dbo.City ($node_id, ID, Name) VALUES (N'{\"type\":\"node\",\"schema\":\"dbo\",\"table\":\"Person\",\"id\":60}', 60, N'Wrong table')", TestName = "AnIdOfAnotherTableIsRefused")]
    [TestCase("INSERT dbo.LivesIn VALUES (N'{\"type\":\"node\",\"schema\":\"dbo\",\"table\":\"Person\",\"id\":1,\"x\":2}', (SELECT $node_id FROM dbo.City WHERE ID = 10))", TestName = "AnEdgeEndThatIsNotANodeIdIsRefused")]
    [TestCase("INSERT dbo.Friend VALUES ((SELECT $node_id FROM dbo.Person WHERE ID = 1), (SELECT $node_id FROM dbo.City WHERE ID = 10), 1)", TestName = "AnEdgeConstraintRefusesTheWrongNodeTable")]
    [TestCase("INSERT dbo.Friend VALUES (N'{\"type\":\"node\",\"schema\":\"dbo\",\"table\":\"Person\",\"id\":99}', (SELECT $node_id FROM dbo.Person WHERE ID = 1), 1)", TestName = "AnEdgeConstraintRefusesANodeThatIsNotThere")]
    [TestCase("DELETE dbo.City WHERE ID = 10", TestName = "NoActionRefusesToDeleteANodeWithEdges")]
    public async Task BothRefuse(string tsql)
    {
        string pg = Pg(tsql);
        await Assert.ThatAsync(() => BothEngines.RunSqlServerAsync(tsql, connectionString: _source.ConnectionString), Throws.InstanceOf<SqlException>());
        await Assert.ThatAsync(() => BothEngines.RunPostgresAsync(pg, connectionString: _target.ConnectionString), Throws.InstanceOf<PostgresException>());
    }

    /// <summary>An edge end SQL Server reads as a node id is written in its form: what MATCH joins on.</summary>
    [Test]
    public async Task AnEdgeEndIsWrittenInSqlServersForm()
    {
        await BothRun("""
            INSERT dbo.Likes VALUES (N'{ "table" : "PERSON", "id" : 2, "type" : "node", "schema" : "dbo" }', (SELECT $node_id FROM dbo.City WHERE ID = 12), 9);
            """);
        await Same("SELECT l.$from_id AS FromId, p.Name, c.Name AS City FROM dbo.Person AS p, dbo.Likes AS l, dbo.City AS c WHERE MATCH(p-(l)->c) AND l.Rating = 9");
    }

    /// <summary>ON DELETE CASCADE: deleting a node deletes its edges of that constraint; other edge tables keep theirs.</summary>
    [Test]
    public async Task CascadeDeletesTheNodesEdges()
    {
        await BothRun("""
            EXEC dbo.AddPerson 30, N'Gil';
            EXEC dbo.Befriend 30, 1, 3001;
            EXEC dbo.Befriend 2, 30, 3002;
            INSERT dbo.LivesIn VALUES ((SELECT $node_id FROM dbo.Person WHERE ID = 30), (SELECT $node_id FROM dbo.City WHERE ID = 11));
            DELETE dbo.Person WHERE ID = 30;
            """);
        // LivesIn has no edge constraint: its edge from the deleted node stays, as in SQL Server.
        await Same("""
            SELECT (SELECT COUNT(*) FROM dbo.Friend WHERE Since IN (3001, 3002)) AS Friends,
                   (SELECT COUNT(*) FROM dbo.LivesIn AS e WHERE NOT EXISTS (SELECT 1 FROM dbo.Person AS p WHERE p.$node_id = e.$from_id)) AS Dangling
            """);
    }

    private async Task BothRun(string tsql)
    {
        string pg = Pg(tsql);
        await BothEngines.RunSqlServerAsync(tsql, connectionString: _source.ConnectionString);
        await BothEngines.RunPostgresAsync(pg, connectionString: _target.ConnectionString);
    }

    private string Pg(string tsql)
    {
        var translation = CommandTranslator.Translate(tsql, _model, Options);
        Assert.That(translation.Diagnostics.Where(d => d.Severity == Severity.Error), Is.Empty, translation.Sql);
        return translation.Sql;
    }

    private Task Same(string tsql) =>
        BothEngines.AssertSameResultAsync(tsql, Pg(tsql), null, null, _source.ConnectionString, _target.ConnectionString);
}
