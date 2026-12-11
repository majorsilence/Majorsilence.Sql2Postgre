using System.Globalization;
using Majorsilence.Sql2Postgre.Data;
using Majorsilence.Sql2Postgre.Integration.Tests.Infrastructure;
using Majorsilence.Sql2Postgre.Model;
using Majorsilence.Sql2Postgre.Postgres;
using Majorsilence.Sql2Postgre.SqlServer;
using Majorsilence.Sql2Postgre.Translation.Semantics;

namespace Majorsilence.Sql2Postgre.Integration.Tests.Translation;

/// <summary>
/// SQL Server 2025's json and vector types (WP 4.37): a database on SQL Server 2025 with both,
/// read from the catalog, converted for PostgreSQL with pgvector, copied and verified by checksum,
/// then queries and routines over them compared row for row. A json value is compared as its
/// document (key order and spacing differ, S2P1109); numbers to 1e-6 (SQL Server computes vector
/// distances in float32, pgvector in double).
/// </summary>
[Category("Containers")]
public class SqlServer2025BothEnginesTests
{
    private const string Script = """
        CREATE TABLE dbo.Doc (
            Id int NOT NULL PRIMARY KEY,
            Body json NULL,
            Embedding vector(3) NULL,
            Title nvarchar(40) NOT NULL);
        GO
        INSERT INTO dbo.Doc VALUES
            (1, '{"name": "apple", "tags": ["fruit", "red"], "price": 1.50, "stock": {"kg": 12}}', '[1, 0, 0]', N'apple'),
            (2, '{"name": "pear", "tags": [], "price": 2, "big": 1e3, "u": "é"}', '[0.5, 0.5, 0.70710678]', N'pear'),
            (3, '[1, 2, {"a": null}]', '[-1, 2.5, 3]', N'array'),
            (4, NULL, NULL, N'empty');
        GO
        CREATE JSON INDEX IX_Doc_Body ON dbo.Doc (Body) FOR ('$.name', '$.stock.kg');
        GO
        CREATE PROCEDURE dbo.Put @id int, @body json, @v vector(3), @title nvarchar(40) AS
        BEGIN
            DECLARE @copy json = @body;
            INSERT INTO dbo.Doc (Id, Body, Embedding, Title) VALUES (@id, @copy, @v, @title);
            SELECT Id, JSON_VALUE(Body, '$.name') AS Name, VECTOR_DISTANCE('euclidean', Embedding, @v) AS Self
            FROM dbo.Doc WHERE Id = @id;
        END;
        GO
        CREATE PROCEDURE dbo.Nearest @v vector(3) AS
            SELECT TOP 2 Id, VECTOR_DISTANCE('cosine', Embedding, @v) AS Distance
            FROM dbo.Doc WHERE Embedding IS NOT NULL
            ORDER BY Distance, Id;
        GO
        CREATE PROCEDURE dbo.Append @s varchar(20) AS
        BEGIN
            SET @s ||= '+';
            UPDATE dbo.Doc SET Title ||= N'!' WHERE Id = 4;
            SELECT @s AS s, Title FROM dbo.Doc WHERE Id = 4;
        END;
        GO
        """;

    private static readonly ConversionOptions Options = new()
    {
        TargetVersion = Engines.TargetVersion,
        Extensions = new HashSet<string> { PermittedExtensions.Vector },
    };

    private SqlServerDatabase _source = null!;
    private PostgresDatabase _target = null!;
    private SemanticModel _model = null!;
    private SourceDatabase _db = null!;

    [OneTimeSetUp]
    public async Task Migrate()
    {
        _source = await SqlServerDatabase.CreateAsync(Script, "sql2025", await Engines.SqlServer2025Async());
        _db = (await SqlServerCatalogReader.ReadAsync(_source.ConnectionString)).Database;
        _model = SemanticModel.Build(_db);
        _target = await PostgresDatabase.CreateAsync("sql2025", await Engines.PgVectorAsync());
        var schema = SchemaConverter.Convert(_db, Options);
        Assert.That(schema.Objects.Select(o => $"{o.Source} {o.Status}"), Has.None.EndsWith(" Manual"),
            string.Join("\n", schema.Objects.SelectMany(o => o.Diagnostics).Select(d => d.ToString())));
        var before = await PgApplier.ApplyAsync(schema.Objects.Where(o => o.Phase <= Phase.Tables), _target.ConnectionString);
        Assert.That(before.Failed, Is.Zero, string.Join("\n", before.Outcomes.Where(o => o.Status == ApplyStatus.Failed).Select(o => $"{o.TargetName}: {o.Message}")));
        var copy = await DataCopier.CopyAsync(_db, Options, _source.ConnectionString, _target.ConnectionString);
        Assert.That(copy.Succeeded, Is.True, string.Join("\n", copy.Tables.Where(t => t.Error is not null).Select(t => $"{t.Table}: {t.Error}")));
        // The helpers the built-in cases use (PRODUCT, BASE64_DECODE): a schema converts only the ones it uses.
        await using (var conn = new Npgsql.NpgsqlConnection(_target.ConnectionString))
        {
            await conn.OpenAsync();
            await new Npgsql.NpgsqlCommand("CREATE SCHEMA IF NOT EXISTS mssql_compat;\n"
                + string.Concat(Majorsilence.Sql2Postgre.Compat.CompatScripts.CoreNames.Select(n => Majorsilence.Sql2Postgre.Compat.CompatScripts.Create(n, "mssql_compat") + "\n")), conn).ExecuteNonQueryAsync();
        }
        var after = await PgApplier.ApplyAsync(schema.Objects.Where(o => o.Phase > Phase.Tables), _target.ConnectionString);
        Assert.That(after.Failed, Is.Zero, string.Join("\n", after.Outcomes.Where(o => o.Status == ApplyStatus.Failed).Select(o => $"{o.TargetName}: {o.Message}")));
        var verify = await DataVerifier.VerifyAsync(_db, Options, _source.ConnectionString, _target.ConnectionString, VerifyMode.Checksum);
        Assert.That(verify.Passed, Is.True, string.Join("\n", verify.Tables.Where(t => !t.Passed)
            .Select(t => $"{t.Table}: {t.SourceRows}/{t.TargetRows} rows, checksum {t.ChecksumMatches}; {string.Join("; ", t.Diagnostics.Select(d => d.Message))}")));
    }

    [OneTimeTearDown]
    public async Task Drop()
    {
        if (_source is not null)
            await _source.DisposeAsync();
        if (_target is not null)
            await _target.DisposeAsync();
    }

    [Test]
    public void TheJsonIndexIsAGinIndex()
    {
        var index = _db.Tables.Single(t => t.Name.Name == "Doc").Indexes.Single(i => i.Name == "IX_Doc_Body");
        Assert.That((index.Type, index.Keys.Single().Name), Is.EqualTo(("json", "Body")));
    }

    [Test]
    public void TheCatalogReadsBothTypes()
    {
        var columns = _db.Tables.Single(t => t.Name.Name == "Doc").Columns.ToDictionary(c => c.Name, c => c.Type.ToString());
        Assert.That(columns["Body"], Is.EqualTo("json"));
        Assert.That(columns["Embedding"], Is.EqualTo("vector(3)"));
    }

    [TestCase("SELECT Id, Body FROM dbo.Doc ORDER BY Id")]
    [TestCase("SELECT Id, JSON_VALUE(Body, '$.name') AS Name, JSON_QUERY(Body, '$.tags') AS Tags, JSON_VALUE(Body, '$.stock.kg') AS Kg, ISJSON(CAST(Body AS nvarchar(max))) AS Ok FROM dbo.Doc ORDER BY Id")]
    [TestCase("SELECT Id, VECTOR_DISTANCE('cosine', Embedding, CAST('[1, 0, 0]' AS vector(3))) AS c, VECTOR_DISTANCE('euclidean', Embedding, CAST('[1, 0, 0]' AS vector(3))) AS e, VECTOR_DISTANCE('dot', Embedding, CAST('[1, 2, 3]' AS vector(3))) AS d FROM dbo.Doc ORDER BY Id")]
    [TestCase("SELECT JSON_VALUE(CAST('{\"a\": {\"b\": [10, 20]}}' AS json), '$.a.b[1]') AS b, JSON_QUERY(CAST('{\"a\": {\"b\": [10, 20]}}' AS json), '$.a') AS a")]
    [TestCase("EXEC dbo.Nearest '[0.9, 0.1, 0]'")]
    [TestCase("EXEC dbo.Append 'x'")]
    // || and SUBSTRING's optional length
    [TestCase("SELECT N'a' || N'b' AS ab, 'n=' || 5 AS n, NULL || 'x' AS nul, 0x0102 || 0x03 AS bytes, CAST('2024-01-02' AS date) || ' x' AS d, Title || N'?' AS t FROM dbo.Doc ORDER BY Id")]
    [TestCase("SELECT SUBSTRING('abcdef', 3) AS tail, SUBSTRING('abc', 0) AS whole, SUBSTRING('abc', -2) AS neg, SUBSTRING('abc', 9) AS past, SUBSTRING(0x010203, 2) AS bytes, SUBSTRING(Title, 2) AS t FROM dbo.Doc ORDER BY Id")]
    // UNISTR, BASE64
    [TestCase("SELECT UNISTR(N'caf\\00E9 \\+01F600 \\D83D\\DE00 \\\\') AS u, UNISTR(N'x$0041$$', N'$') AS custom")]
    [TestCase("SELECT BASE64_ENCODE(0xFBFF01) AS b, BASE64_ENCODE(0xFBFF01, 1) AS url, BASE64_ENCODE(CAST(REPLICATE(CAST('a' AS varchar(max)), 100) AS varbinary(max))) AS long, BASE64_DECODE('-_8') AS raw, BASE64_DECODE('YWJj') AS abc")]
    // PRODUCT
    [TestCase("SELECT PRODUCT(x) AS p, PRODUCT(DISTINCT x) AS pd, PRODUCT(CAST(x AS decimal(5, 2))) AS pdec, PRODUCT(CAST(x AS float)) AS pf, PRODUCT(CAST(x AS bigint)) AS pb FROM (VALUES (2), (3), (3), (NULL)) AS t (x)")]
    [TestCase("SELECT x, PRODUCT(x) OVER (ORDER BY x ROWS UNBOUNDED PRECEDING) AS running, PRODUCT(CAST(x AS decimal(4, 1))) OVER () AS whole FROM (VALUES (1), (2), (3)) AS t (x) ORDER BY x")]
    [TestCase("SELECT PRODUCT(x) AS none FROM (VALUES (1)) AS t (x) WHERE x > 5")]
    // regular expressions
    [TestCase("SELECT REGEXP_COUNT('a1b22c333', '[0-9]') AS n, REGEXP_COUNT('a1b22c333', '[0-9]', 4) AS from4, REGEXP_SUBSTR('a1b22c333', '[0-9]+') AS first, REGEXP_SUBSTR('a1b22c333', '[0-9]+', 1, 2) AS second, REGEXP_SUBSTR('abc', 'z') AS none")]
    [TestCase("SELECT REGEXP_INSTR('a1b22c333', '[0-9]+', 1, 2) AS at, REGEXP_INSTR('a1b22c333', '[0-9]+', 1, 2, 1) AS after, REGEXP_INSTR('abc', 'z') AS none, REGEXP_SUBSTR('key=val', '(\\w+)=(\\w+)', 1, 1, '', 2) AS grp")]
    [TestCase("SELECT REGEXP_REPLACE('a1b2c3', '[0-9]', 'X') AS all_, REGEXP_REPLACE('a1b2c3', '[0-9]', '&') AS amp, REGEXP_REPLACE('a1b2c3', '([0-9])', '<\\1\\0>') AS refs, REGEXP_REPLACE('a1b2c3', '[0-9]', 'X', 1, 1) AS first, REGEXP_REPLACE('abc', 'x*', '-') AS empty")]
    [TestCase("SELECT REGEXP_REPLACE('the cat scattered', '\\bcat\\b', 'dog') AS word, REGEXP_REPLACE('Hello', 'h', 'J', 1, 0, 'i') AS ci, REGEXP_COUNT('a' + CHAR(10) + 'b', 'a.b') AS dot, REGEXP_COUNT('a' + CHAR(10) + 'b', 'a.b', 1, 's') AS dotall, REGEXP_COUNT('a' + CHAR(10) + 'b', '[^x]') AS negated")]
    [TestCase("SELECT Id FROM dbo.Doc WHERE REGEXP_LIKE(Title, '^[a-p]') AND NOT REGEXP_LIKE(Title, 'R', 'c') ORDER BY Id")]
    [TestCase("SELECT CASE WHEN REGEXP_LIKE('a' + CHAR(10) + 'b', '^b$', 'm') THEN 1 ELSE 0 END AS m, CASE WHEN REGEXP_LIKE('a' + CHAR(10) + 'b', '^b$') THEN 1 ELSE 0 END AS plain, CASE WHEN REGEXP_LIKE('ABC', '(?i)abc') THEN 1 ELSE 0 END AS inline, CASE WHEN REGEXP_LIKE('x9', '[[:alpha:]][[:digit:]]\\z') THEN 1 ELSE 0 END AS posix")]
    [TestCase("SELECT value, ordinal FROM REGEXP_SPLIT_TO_TABLE('a,b,,c', ',') AS t ORDER BY ordinal")]
    [TestCase("SELECT value, ordinal FROM REGEXP_SPLIT_TO_TABLE(',a,', ',') AS t ORDER BY ordinal")]
    [TestCase("SELECT value, ordinal FROM REGEXP_SPLIT_TO_TABLE('abc', '') AS t ORDER BY ordinal")]
    [TestCase("SELECT * FROM REGEXP_MATCHES('a1b22', '([a-z])([0-9]+)') AS m ORDER BY match_id")]
    [TestCase("SELECT * FROM REGEXP_MATCHES('a1b22', '[0-9]+') AS m ORDER BY match_id")]
    [TestCase("SELECT * FROM REGEXP_MATCHES('ab', '(x)?b') AS m ORDER BY match_id")]
    [TestCase("SELECT d.Id, m.match_id, m.match_value FROM dbo.Doc AS d CROSS APPLY REGEXP_MATCHES(d.Title, '[aeiou]', 'i') AS m ORDER BY d.Id, m.match_id")]
    // JSON constructors
    [TestCase("SELECT JSON_OBJECT('a': 1, 'b': NULL, 'c': N'x', 'd': CAST(1.50 AS decimal(5, 2))) AS keeps_null, JSON_OBJECT('a': 1, 'b': NULL ABSENT ON NULL) AS absent, JSON_OBJECT() AS empty_object, JSON_ARRAY(1, NULL, 'x') AS absent_default, JSON_ARRAY(1, NULL NULL ON NULL) AS keeps, JSON_ARRAY() AS empty_array")]
    [TestCase("SELECT JSON_OBJECT('inner': JSON_OBJECT('x': 1), 'arr': JSON_ARRAY(1, 2), 'q': JSON_QUERY('{\"y\":[1,2]}', '$.y')) AS nested, JSON_QUERY('{\"a\":[{\"b\":1},{\"b\":2}]}', '$.a[*].b' WITH ARRAY WRAPPER) AS wrapped")]
    [TestCase("SELECT g, JSON_OBJECTAGG(k : v) AS obj, JSON_OBJECTAGG(k : v ABSENT ON NULL) AS obj_absent, JSON_ARRAYAGG(v ORDER BY k DESC) AS arr, JSON_ARRAYAGG(v ORDER BY k DESC NULL ON NULL) AS arr_nulls FROM (VALUES (1, 'a', 1), (1, 'b', NULL), (2, 'c', 3)) AS t (g, k, v) GROUP BY g ORDER BY g")]
    [TestCase("SELECT JSON_ARRAYAGG(Title ORDER BY Id) AS titles, JSON_OBJECTAGG(Title : Id) AS ids FROM dbo.Doc")]
    // fuzzy matching (SQL Server refuses SQL_ collations, the test server's default)
    [TestCase("SELECT EDIT_DISTANCE(N'kitten' COLLATE Latin1_General_CS_AS, N'sitting') AS k, EDIT_DISTANCE(N'ab' COLLATE Latin1_General_CS_AS, N'ba') AS swap, EDIT_DISTANCE(N'ca' COLLATE Latin1_General_CS_AS, N'abc') AS osa, EDIT_DISTANCE(N'' COLLATE Latin1_General_CS_AS, N'abc') AS empty, EDIT_DISTANCE(N'AB' COLLATE Latin1_General_CS_AS, N'ab') AS cs, EDIT_DISTANCE(N'AB' COLLATE Latin1_General_CI_AS, N'ab') AS ci")]
    [TestCase("SELECT EDIT_DISTANCE(N'abcdef' COLLATE Latin1_General_CS_AS, N'uvwxyz', 2) AS capped, EDIT_DISTANCE(N'abc' COLLATE Latin1_General_CS_AS, N'abc', 0) AS zero, EDIT_DISTANCE(N'x' COLLATE Latin1_General_CS_AS, N'y', -1) AS unlimited, EDIT_DISTANCE(N'abc' COLLATE Latin1_General_CS_AS, N'abc', NULL) AS nul, EDIT_DISTANCE(NULL, N'a' COLLATE Latin1_General_CS_AS) AS nul2")]
    [TestCase("SELECT EDIT_DISTANCE_SIMILARITY(N'kitten' COLLATE Latin1_General_CS_AS, N'sitting') AS k, EDIT_DISTANCE_SIMILARITY(N'' COLLATE Latin1_General_CS_AS, N'') AS both_empty, EDIT_DISTANCE_SIMILARITY(N'abc' COLLATE Latin1_General_CS_AS, N'') AS one_empty, EDIT_DISTANCE_SIMILARITY(N'ab' COLLATE Latin1_General_CS_AS, N'abc') AS rounded")]
    [TestCase("SELECT JARO_WINKLER_DISTANCE(N'martha' COLLATE Latin1_General_CS_AS, N'marhta') AS d1, JARO_WINKLER_SIMILARITY(N'martha' COLLATE Latin1_General_CS_AS, N'marhta') AS s1, JARO_WINKLER_DISTANCE(N'dixon' COLLATE Latin1_General_CS_AS, N'dicksonx') AS d2, JARO_WINKLER_SIMILARITY(N'crate' COLLATE Latin1_General_CS_AS, N'trace') AS s3, JARO_WINKLER_DISTANCE(N'' COLLATE Latin1_General_CS_AS, N'') AS empty, JARO_WINKLER_DISTANCE(N'abc' COLLATE Latin1_General_CS_AS, N'') AS one, JARO_WINKLER_DISTANCE(N'abcdefgh' COLLATE Latin1_General_CS_AS, N'abcdxfgh') AS prefix4, JARO_WINKLER_DISTANCE(N'ab' COLLATE Latin1_General_CI_AS, N'AB') AS ci")]
    // vector functions
    [TestCase("SELECT Id, VECTOR_NORM(Embedding, 'norm2') AS n2, VECTOR_NORM(Embedding, 'norm1') AS n1, VECTOR_NORM(Embedding, 'norminf') AS ninf, VECTORPROPERTY(Embedding, 'Dimensions') AS dims, VECTORPROPERTY(Embedding, 'BaseType') AS base FROM dbo.Doc WHERE Embedding IS NOT NULL ORDER BY Id")]
    [TestCase("SELECT Id, VECTOR_NORM(VECTOR_NORMALIZE(Embedding, 'norm2'), 'norm2') AS u2, VECTOR_NORM(VECTOR_NORMALIZE(Embedding, 'norm1'), 'norm1') AS u1, VECTOR_NORM(VECTOR_NORMALIZE(Embedding, 'norminf'), 'norminf') AS uinf, VECTOR_DISTANCE('euclidean', VECTOR_NORMALIZE(Embedding, 'norm1'), CAST('[1, 0, 0]' AS vector(3))) AS d1 FROM dbo.Doc WHERE Embedding IS NOT NULL ORDER BY Id")]
    [TestCase("EXEC dbo.Put 9, '{\"name\": \"plum\", \"n\": [1]}', '[0, 0, 1]', N'plum'")]
    public async Task SameResults(string tsql)
    {
        var translation = ScriptTranslator.Translate(tsql, _model, Options);
        Assert.That(translation.Diagnostics.Where(d => d.Severity == Severity.Error), Is.Empty, translation.Sql);
        var expected = await BothEngines.RunSqlServerAsync(tsql, connectionString: _source.ConnectionString);
        var actual = await BothEngines.RunPostgresAsync(translation.Sql, connectionString: _target.ConnectionString);
        Assert.That(actual.Rows, Has.Count.EqualTo(expected.Rows.Count), translation.Sql);
        for (int r = 0; r < expected.Rows.Count; r++)
            for (int col = 0; col < expected.Rows[r].Count; col++)
                Assert.That(Same(actual.Rows[r][col], expected.Rows[r][col]), Is.True,
                    $"row {r}, column {expected.Columns[col]}: PostgreSQL {actual.Rows[r][col]}, SQL Server {expected.Rows[r][col]}\n{translation.Sql}");
    }

    /// <summary>REGEXP_REPLACE with a start or an occurrence other than all or the first: PostgreSQL 16's regexp_replace, reported before 16.</summary>
    [Test]
    public async Task RegexpReplaceFromAPositionOrOneOccurrence()
    {
        const string tsql = "SELECT REGEXP_REPLACE('a1b2c3', '[0-9]', 'X', 3) AS from3, REGEXP_REPLACE('a1b2c3', '[0-9]', 'X', 1, 2) AS second, REGEXP_REPLACE('a1b2c3', '[0-9]', 'X', 2, 1) AS first_from2";
        var translation = ScriptTranslator.Translate(tsql, _model, Options);
        if (Engines.TargetVersion < 16)
        {
            Assert.That(translation.Diagnostics.Select(d => d.Code), Does.Contain(DiagnosticCodes.RegexDialect), translation.Sql);
            return;
        }
        Assert.That(translation.Diagnostics.Where(d => d.Severity == Severity.Error), Is.Empty, translation.Sql);
        var expected = await BothEngines.RunSqlServerAsync(tsql, connectionString: _source.ConnectionString);
        var actual = await BothEngines.RunPostgresAsync(translation.Sql, connectionString: _target.ConnectionString);
        Assert.That(actual.Rows, Is.EqualTo(expected.Rows), translation.Sql);
    }

    /// <summary>The same value, the same JSON document, or two numbers within 1e-6 relative.</summary>
    private static bool Same(string actual, string expected)
    {
        if (actual == expected || Json(actual) is { } a1 && a1 == Json(expected))
            return true;
        if (!double.TryParse(actual, NumberStyles.Float, CultureInfo.InvariantCulture, out double a)
            || !double.TryParse(expected, NumberStyles.Float, CultureInfo.InvariantCulture, out double e))
            return false;
        // SQL Server computes VECTOR_DISTANCE in float32 and pgvector in double: they agree to float32's precision.
        return Math.Abs(a - e) <= Math.Max(1e-6, 1e-6 * Math.Max(Math.Abs(a), Math.Abs(e)));
    }

    /// <summary>The value as a canonical JSON document (keys ordered, no spacing), or null when it is not one.</summary>
    private static string? Json(string value)
    {
        if (!value.StartsWith('{') && !value.StartsWith('['))
            return null;
        try
        {
            return CanonicalValue.CanonicalJson(value);
        }
        catch (System.Text.Json.JsonException)
        {
            return null;
        }
    }
}
