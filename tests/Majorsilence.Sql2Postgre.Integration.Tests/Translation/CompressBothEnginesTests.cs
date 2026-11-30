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
/// WP 4.26: COMPRESS, DECOMPRESS and the conversions between strings and their bytes. Data SQL
/// Server compressed (stored, fixed and dynamic blocks) is migrated and read through the
/// converted views; rows the converted procedure compresses are read back by SQL Server; cut-off
/// and corrupt input end the same way on both.
/// </summary>
[Category("Containers")]
public class CompressBothEnginesTests
{
    private const string Script = """
        CREATE TABLE dbo.Reading (Id int NOT NULL CONSTRAINT PK_Reading PRIMARY KEY, IsCompressed bit NOT NULL,
            FullData nvarchar(max) NULL, CompressedData varbinary(max) NULL, Note varchar(50) NULL, Code char(4) NULL,
            Packed AS COMPRESS(Note));
        GO
        INSERT dbo.Reading (Id, IsCompressed, FullData, CompressedData, Note, Code) VALUES
            (1, 0, N'plain', NULL, 'abc', 'x'),
            (2, 1, NULL, COMPRESS(N'{"type":"Feature","temp":3.25,"rego":"WWI-001-A"}'), 'é€ café', 'é'),
            (3, 1, NULL, COMPRESS(N''), '', ''),
            (4, 1, NULL, COMPRESS(N'Smörgåsbord 中文 😀 and back\slash'), 'back\slash \x41', 'a\b'),
            (5, 1, NULL, NULL, NULL, NULL);
        -- Long enough for dynamic Huffman codes, and incompressible enough for a stored block.
        INSERT dbo.Reading (Id, IsCompressed, CompressedData)
            SELECT 6, 1, COMPRESS(REPLICATE(CAST(N'{"temp":3.25,"sensor":1,"rego":"WWI-001-A"} ' AS nvarchar(max)), 500));
        INSERT dbo.Reading (Id, IsCompressed, CompressedData)
            SELECT 7, 1, COMPRESS((SELECT STRING_AGG(CONVERT(nvarchar(max), HASHBYTES('SHA2_256', CAST(object_id AS varbinary(4)) + CAST(column_id AS varbinary(4))), 2), N'') FROM sys.all_columns WHERE column_id < 3));
        GO
        CREATE VIEW dbo.Readings AS
        SELECT Id, CASE WHEN IsCompressed <> 0 THEN CAST(DECOMPRESS(CompressedData) AS nvarchar(max)) ELSE FullData END AS FullData
        FROM dbo.Reading;
        GO
        CREATE VIEW dbo.Casts AS
        SELECT Id, CAST(FullData AS varbinary(max)) AS u, CONVERT(varbinary(8), Note) AS v, CAST(Code AS binary(6)) AS b,
            CAST(CAST(Note AS varbinary(50)) AS varchar(50)) AS s, CONVERT(nvarchar(20), CAST(CAST(Note AS nvarchar(50)) AS varbinary(100))) AS n,
            SUBSTRING(CompressedData, 1, 3) AS head, DECOMPRESS(Packed) AS unpacked,
            CONCAT(Code, 0x4344) AS c, ISNULL(CAST(NULL AS nvarchar(5)), 0x41004200) AS i
        FROM dbo.Reading;
        GO
        CREATE PROCEDURE dbo.Record @Id int, @Data nvarchar(max), @Note varchar(50) AS
        BEGIN
            INSERT dbo.Reading (Id, IsCompressed, CompressedData, Note) VALUES (@Id, 1, COMPRESS(@Data), @Note);
            DECLARE @Back nvarchar(max) = DECOMPRESS((SELECT CompressedData FROM dbo.Reading WHERE Id = @Id));
            UPDATE dbo.Reading SET FullData = @Back WHERE Id = @Id;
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
        _source = await SqlServerDatabase.CreateAsync(Script, "compress");
        var db = (await SqlServerCatalogReader.ReadAsync(_source.ConnectionString)).Database;
        _model = SemanticModel.Build(db);
        _target = await PostgresDatabase.CreateAsync("compress");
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
    public Task DataSqlServerCompressedReadsTheSame() => Same("SELECT Id, FullData FROM dbo.Readings ORDER BY Id");

    [Test]
    public Task ConversionsGiveTheSameBytesAndStrings() => Same("SELECT * FROM dbo.Casts ORDER BY Id");

    [TestCase("SELECT DECOMPRESS(0x) AS d")]
    [TestCase("SELECT DECOMPRESS(0x1F8B) AS d")]
    [TestCase("SELECT DECOMPRESS(SUBSTRING(CompressedData, 1, 20)) AS d FROM dbo.Reading WHERE Id = 6")]
    [TestCase("SELECT DECOMPRESS(SUBSTRING(CompressedData, 1, DATALENGTH(CompressedData) - 8) + 0x00000000) AS d FROM dbo.Reading WHERE Id = 2")]
    [TestCase("SELECT DECOMPRESS(CompressedData + 0x0000) AS d FROM dbo.Reading WHERE Id = 2")]
    [TestCase("SELECT CAST(0x610062 AS nvarchar(10)) AS odd, CAST(0x3DD800DE AS nvarchar(10)) AS pair, CAST(0xE980 AS varchar(10)) AS cp")]
    public Task TheSameResult(string tsql) => Same(tsql);

    [TestCase("SELECT DECOMPRESS(0x010203) AS d")]
    [TestCase("SELECT DECOMPRESS(0x1F8B0800000000000400070000000000) AS d")]
    [TestCase("SELECT DECOMPRESS(SUBSTRING(CompressedData, 1, DATALENGTH(CompressedData) - 8) + 0x0000000000000000) AS d FROM dbo.Reading WHERE Id = 2")]
    public async Task CorruptInputFailsOnBoth(string tsql)
    {
        await using (var conn = new SqlConnection(_source.ConnectionString))
        {
            await conn.OpenAsync();
            await Assert.ThatAsync(() => new SqlCommand(tsql, conn).ExecuteScalarAsync(), Throws.TypeOf<SqlException>().With.Property("Number").EqualTo(9826));
        }
        await using (var conn = new NpgsqlConnection(_target.ConnectionString))
        {
            await conn.OpenAsync();
            await Assert.ThatAsync(() => new NpgsqlCommand(Pg(tsql), conn).ExecuteScalarAsync(), Throws.TypeOf<PostgresException>().With.Property("SqlState").EqualTo(PostgresErrorCodes.DataCorrupted));
        }
    }

    [Test]
    public async Task WhatTheConvertedProcedureCompressesSqlServerReads()
    {
        const string record = "EXEC dbo.Record @Id = 100, @Data = N'new Smörgåsbord 😀 \\x', @Note = 'é€ \\n'";
        const string empty = "EXEC dbo.Record @Id = 101, @Data = NULL, @Note = NULL";
        await using (var conn = new SqlConnection(_source.ConnectionString))
        {
            await conn.OpenAsync();
            await new SqlCommand(record, conn).ExecuteNonQueryAsync();
            await new SqlCommand(empty, conn).ExecuteNonQueryAsync();
        }
        byte[] compressed;
        await using (var conn = new NpgsqlConnection(_target.ConnectionString))
        {
            await conn.OpenAsync();
            await new NpgsqlCommand(Pg(record), conn).ExecuteNonQueryAsync();
            await new NpgsqlCommand(Pg(empty), conn).ExecuteNonQueryAsync();
            // A large value, in more than one stored block.
            compressed = (byte[])(await new NpgsqlCommand("SELECT mssql_compat.compress(mssql_compat.to_utf16le(repeat('large ', 30000)))", conn).ExecuteScalarAsync())!;
        }
        await Same("SELECT Id, FullData FROM dbo.Readings WHERE Id >= 100 ORDER BY Id");
        await Same("SELECT Id, unpacked, v FROM dbo.Casts WHERE Id = 100");

        await using (var conn = new SqlConnection(_source.ConnectionString))
        {
            await conn.OpenAsync();
            var read = new SqlCommand("SELECT CAST(DECOMPRESS(@c) AS nvarchar(max))", conn);
            read.Parameters.AddWithValue("@c", compressed);
            Assert.That(await read.ExecuteScalarAsync(), Is.EqualTo(string.Concat(Enumerable.Repeat("large ", 30000))));
        }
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
