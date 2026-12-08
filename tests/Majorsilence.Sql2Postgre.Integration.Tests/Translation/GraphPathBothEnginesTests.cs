using Majorsilence.Sql2Postgre.Data;
using Majorsilence.Sql2Postgre.Integration.Tests.Infrastructure;
using Majorsilence.Sql2Postgre.Model;
using Majorsilence.Sql2Postgre.Postgres;
using Majorsilence.Sql2Postgre.SqlServer;
using Majorsilence.Sql2Postgre.Translation.Semantics;

namespace Majorsilence.Sql2Postgre.Integration.Tests.Translation;

/// <summary>
/// WP 4.36: SHORTEST_PATH finds the same paths on both engines. Friend has one shortest path
/// between any two people (with a cycle, a self-loop, a NULL weight and a person nothing reaches);
/// Likes has two to Eve, so only what both paths share is compared there.
/// </summary>
[Category("Containers")]
public class GraphPathBothEnginesTests
{
    private const string Script = """
        CREATE TABLE dbo.Person (ID int NOT NULL PRIMARY KEY, Name nvarchar(20) NOT NULL, Age int NOT NULL) AS NODE;
        CREATE TABLE dbo.City (ID int NOT NULL PRIMARY KEY, Name nvarchar(20) NOT NULL) AS NODE;
        CREATE TABLE dbo.Friend (Weight int NULL) AS EDGE;
        CREATE TABLE dbo.Likes AS EDGE;
        CREATE TABLE dbo.LivesIn AS EDGE;
        GO
        INSERT dbo.Person VALUES (1, N'Ann', 10), (2, N'Bob', 20), (3, N'Cat', 30), (4, N'Dan', 40), (5, N'Eve', 50), (6, N'Gus', 60), (7, N'Hal', 70);
        INSERT dbo.City VALUES (1, N'York'), (2, N'Rome');
        INSERT dbo.Friend ($from_id, $to_id, Weight)
        SELECT a.$node_id, b.$node_id, v.w FROM (VALUES (1, 2, 1), (2, 3, 2), (3, 1, 3), (1, 4, 4), (3, 5, NULL), (5, 5, 7), (2, 7, 8)) AS v(f, t, w)
        JOIN dbo.Person AS a ON a.ID = v.f JOIN dbo.Person AS b ON b.ID = v.t;
        INSERT dbo.Likes ($from_id, $to_id)
        SELECT a.$node_id, b.$node_id FROM (VALUES (1, 2), (1, 4), (2, 5), (4, 5)) AS v(f, t)
        JOIN dbo.Person AS a ON a.ID = v.f JOIN dbo.Person AS b ON b.ID = v.t;
        INSERT dbo.LivesIn ($from_id, $to_id)
        SELECT p.$node_id, c.$node_id FROM (VALUES (2, 1), (3, 2), (5, 1)) AS v(p, c)
        JOIN dbo.Person AS p ON p.ID = v.p JOIN dbo.City AS c ON c.ID = v.c;
        GO
        CREATE VIEW dbo.Reachable AS
            SELECT p1.Name AS FromName, LAST_VALUE(p2.Name) WITHIN GROUP (GRAPH PATH) AS ToName, COUNT(p2.Name) WITHIN GROUP (GRAPH PATH) AS Steps
            FROM dbo.Person AS p1, dbo.Friend FOR PATH AS f, dbo.Person FOR PATH AS p2
            WHERE MATCH(SHORTEST_PATH(p1(-(f)->p2)+));
        GO
        CREATE PROCEDURE dbo.PathTo @from nvarchar(20), @to nvarchar(20) AS
        BEGIN
            SELECT q.Path FROM (
                SELECT STRING_AGG(p2.Name, N'>') WITHIN GROUP (GRAPH PATH) AS Path, LAST_VALUE(p2.Name) WITHIN GROUP (GRAPH PATH) AS Reached
                FROM dbo.Person AS p1, dbo.Friend FOR PATH AS f, dbo.Person FOR PATH AS p2
                WHERE MATCH(SHORTEST_PATH(p1(-(f)->p2)+)) AND p1.Name = @from) AS q
            WHERE q.Reached = @to;
        END;
        GO
        """;

    private const string FromFriends = "FROM dbo.Person AS p1, dbo.Friend FOR PATH AS f, dbo.Person FOR PATH AS p2 ";

    private static readonly ConversionOptions Options = new() { TargetVersion = Engines.TargetVersion, Extensions = new HashSet<string>() };
    private SqlServerDatabase _source = null!;
    private PostgresDatabase _target = null!;
    private SemanticModel _model = null!;

    [OneTimeSetUp]
    public async Task Migrate()
    {
        _source = await SqlServerDatabase.CreateAsync(Script, "graphpath");
        var db = (await SqlServerCatalogReader.ReadAsync(_source.ConnectionString)).Database;
        _model = SemanticModel.Build(db);
        _target = await PostgresDatabase.CreateAsync("graphpath");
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

    // Every pair, and every aggregate.
    [TestCase("SELECT p1.Name, LAST_VALUE(p2.Name) WITHIN GROUP (GRAPH PATH) AS Reached, STRING_AGG(p2.Name, '>') WITHIN GROUP (GRAPH PATH) AS Path, "
              + "COUNT(p2.Name) WITHIN GROUP (GRAPH PATH) AS Steps " + FromFriends + "WHERE MATCH(SHORTEST_PATH(p1(-(f)->p2)+)) ORDER BY 1, 2")]
    [TestCase("SELECT p1.Name, LAST_VALUE(p2.Name) WITHIN GROUP (GRAPH PATH) AS Reached, SUM(f.Weight) WITHIN GROUP (GRAPH PATH) AS Total, AVG(f.Weight) WITHIN GROUP (GRAPH PATH) AS Mean, "
              + "COUNT(f.Weight) WITHIN GROUP (GRAPH PATH) AS Weights, MIN(p2.Age) WITHIN GROUP (GRAPH PATH) AS Youngest, MAX(p2.Age) WITHIN GROUP (GRAPH PATH) AS Oldest, "
              + "LAST_VALUE(f.Weight) WITHIN GROUP (GRAPH PATH) AS LastWeight, STRING_AGG(CAST(f.Weight AS varchar(5)), ',') WITHIN GROUP (GRAPH PATH) AS Ws "
              + FromFriends + "WHERE MATCH(SHORTEST_PATH(p1(-(f)->p2)+)) ORDER BY 1, 2")]
    // Limits, both pattern forms, both arrow directions.
    [TestCase("SELECT p1.Name, STRING_AGG(p2.Name, '>') WITHIN GROUP (GRAPH PATH) AS Path " + FromFriends + "WHERE MATCH(SHORTEST_PATH(p1(-(f)->p2){1,2})) AND p1.Name = 'Ann' ORDER BY 2")]
    [TestCase("SELECT p1.Name, STRING_AGG(p2.Name, '>') WITHIN GROUP (GRAPH PATH) AS Path " + FromFriends + "WHERE MATCH(SHORTEST_PATH((p2-(f)->)+p1)) AND p1.Name = 'Cat' ORDER BY 2")]
    [TestCase("SELECT p1.Name, STRING_AGG(p2.Name, '>') WITHIN GROUP (GRAPH PATH) AS Path " + FromFriends + "WHERE MATCH(SHORTEST_PATH(p1(<-(f)-p2)+)) AND p1.Name = 'Ann' ORDER BY 2")]
    [TestCase("SELECT p1.Name, STRING_AGG(p2.Name, '>') WITHIN GROUP (GRAPH PATH) AS Path " + FromFriends + "WHERE MATCH(SHORTEST_PATH((p2<-(f)-)+p1)) AND p1.Name = 'Cat' ORDER BY 2")]
    // LAST_NODE in a following hop, and a pattern before the search.
    [TestCase("SELECT p1.Name, STRING_AGG(p2.Name, '>') WITHIN GROUP (GRAPH PATH) AS Path, c.Name AS City FROM dbo.Person AS p1, dbo.Friend FOR PATH AS f, dbo.Person FOR PATH AS p2, "
              + "dbo.LivesIn AS l, dbo.City AS c WHERE MATCH(SHORTEST_PATH(p1(-(f)->p2)+) AND LAST_NODE(p2)-(l)->c) AND p1.Name = 'Ann' ORDER BY 2")]
    [TestCase("SELECT p1.Name, STRING_AGG(p2.Name, '>') WITHIN GROUP (GRAPH PATH) AS Path FROM dbo.City AS c, dbo.LivesIn AS l, dbo.Person AS p1, dbo.Friend FOR PATH AS f, "
              + "dbo.Person FOR PATH AS p2 WHERE MATCH(p1-(l)->c AND SHORTEST_PATH(p1(-(f)->p2)+)) AND c.Name = 'Rome' ORDER BY 2")]
    // Two searches that meet.
    [TestCase("SELECT a.Name, b.Name AS Other, STRING_AGG(p2.Name, '>') WITHIN GROUP (GRAPH PATH) AS Mine, STRING_AGG(p3.Name, '>') WITHIN GROUP (GRAPH PATH) AS Theirs "
              + "FROM dbo.Person AS a, dbo.Friend FOR PATH AS f, dbo.Person FOR PATH AS p2, dbo.Person AS b, dbo.Friend FOR PATH AS f2, dbo.Person FOR PATH AS p3 "
              + "WHERE MATCH(SHORTEST_PATH(a(-(f)->p2)+) AND SHORTEST_PATH(b(-(f2)->p3)+) AND LAST_NODE(p2) = LAST_NODE(p3)) AND a.Name = 'Ann' AND b.Name = 'Eve' ORDER BY 3")]
    // Several hops in the repeated group: friend, their city, someone who lives there.
    [TestCase("SELECT p1.Name, STRING_AGG(p2.Name, '>') WITHIN GROUP (GRAPH PATH) AS Friends, STRING_AGG(c.Name, '>') WITHIN GROUP (GRAPH PATH) AS Cities, "
              + "LAST_VALUE(p3.Name) WITHIN GROUP (GRAPH PATH) AS Reached FROM dbo.Person AS p1, dbo.Friend FOR PATH AS f, dbo.Person FOR PATH AS p2, dbo.LivesIn FOR PATH AS l, "
              + "dbo.City FOR PATH AS c, dbo.LivesIn FOR PATH AS l2, dbo.Person FOR PATH AS p3 WHERE MATCH(SHORTEST_PATH(p1(-(f)->p2-(l)->c<-(l2)-p3)+)) AND p1.Name = 'Ann' ORDER BY 4")]
    // A search from where another ends.
    [TestCase("SELECT a.Name, STRING_AGG(p2.Name, '>') WITHIN GROUP (GRAPH PATH) AS Head, STRING_AGG(p3.Name, '>') WITHIN GROUP (GRAPH PATH) AS Tail "
              + "FROM dbo.Person AS a, dbo.Friend FOR PATH AS f, dbo.Person FOR PATH AS p2, dbo.Friend FOR PATH AS f2, dbo.Person FOR PATH AS p3 "
              + "WHERE MATCH(SHORTEST_PATH(a(-(f)->p2){1,2}) AND SHORTEST_PATH(LAST_NODE(p2)(-(f2)->p3){1,2})) AND a.Name = 'Ann' ORDER BY 2, 3")]
    // Ties: two paths to Eve, so only the end and the length.
    [TestCase("SELECT p1.Name, LAST_VALUE(p2.Name) WITHIN GROUP (GRAPH PATH) AS Reached, COUNT(p2.Name) WITHIN GROUP (GRAPH PATH) AS Steps "
              + "FROM dbo.Person AS p1, dbo.Likes FOR PATH AS f, dbo.Person FOR PATH AS p2 WHERE MATCH(SHORTEST_PATH(p1(-(f)->p2)+)) ORDER BY 1, 2")]
    // Around the search: counting its rows, filtering, TOP.
    [TestCase("SELECT COUNT(*) AS Paths " + FromFriends + "WHERE MATCH(SHORTEST_PATH(p1(-(f)->p2)+))")]
    [TestCase("SELECT TOP (3) p1.Name, STRING_AGG(p2.Name, '>') WITHIN GROUP (GRAPH PATH) AS Path " + FromFriends + "WHERE MATCH(SHORTEST_PATH(p1(-(f)->p2)+)) AND p1.Age < 30 ORDER BY p1.Name, Path")]
    [TestCase("SELECT FromName, ToName, Steps FROM dbo.Reachable ORDER BY 1, 2")]
    [TestCase("EXEC dbo.PathTo N'Ann', N'Eve'")]
    [TestCase("EXEC dbo.PathTo N'Gus', N'Eve'")]
    public async Task SameResult(string tsql)
    {
        var translation = CommandTranslator.Translate(tsql, _model, Options);
        Assert.That(translation.Diagnostics.Where(d => d.Severity == Severity.Error), Is.Empty, translation.Sql);
        var rows = (await BothEngines.RunSqlServerAsync(tsql, connectionString: _source.ConnectionString)).Rows;
        Assert.That(rows.Count == 0, Is.EqualTo(tsql.Contains("N'Gus'", StringComparison.Ordinal)), "every case but Gus's returns rows, so agreement is not two empty results");
        await BothEngines.AssertSameResultAsync(tsql, translation.Sql, null, null, _source.ConnectionString, _target.ConnectionString);
    }
}
