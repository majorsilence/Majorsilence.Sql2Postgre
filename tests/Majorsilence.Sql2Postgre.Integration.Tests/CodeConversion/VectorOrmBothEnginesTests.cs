using Majorsilence.Sql2Postgre.CodeConversion;
using Majorsilence.Sql2Postgre.Integration.Tests.Infrastructure;
using Majorsilence.Sql2Postgre.Model;
using Majorsilence.Sql2Postgre.Postgres;
using Majorsilence.Sql2Postgre.SqlServer;
using Majorsilence.Sql2Postgre.Translation.Semantics;
using Npgsql;

namespace Majorsilence.Sql2Postgre.Integration.Tests.CodeConversion;

/// <summary>
/// WP A.19: vectors in EF Core and Dapper, and GetFieldValue for SqlVector and SqlJson, in C# and
/// VB.NET. The program saves entities with SqlVector properties, queries them with
/// EF.Functions.VectorDistance (each metric, a column on either side, query syntax), reads them back
/// with EF Core and Dapper and with GetFieldValue. It runs before conversion on SQL Server 2025 and
/// after it on PostgreSQL with pgvector, through Pgvector.EntityFrameworkCore.
/// </summary>
[Category("Containers")]
public class VectorOrmBothEnginesTests
{
    private const string Schema = """
        CREATE TABLE dbo.Doc (Id int NOT NULL CONSTRAINT PK_Doc PRIMARY KEY, Embedding vector(3) NULL, Body json NULL);
        GO
        """;

    private const string CSharp = """
        using System;
        using System.ComponentModel.DataAnnotations.Schema;
        using System.Globalization;
        using System.Linq;
        using System.Text;
        using Dapper;
        using Microsoft.Data.SqlClient;
        using Microsoft.Data.SqlTypes;
        using Microsoft.EntityFrameworkCore;

        public class Doc
        {
            public int Id { get; set; }
            [Column(TypeName = "vector(3)")]
            public SqlVector<float>? Embedding { get; set; }
        }

        public class DocContext : DbContext
        {
            public DocContext(DbContextOptions<DocContext> options) : base(options) { }

            public DbSet<Doc> Doc => Set<Doc>();

            protected override void OnModelCreating(ModelBuilder modelBuilder)
            {
                modelBuilder.Entity<Doc>().ToTable("Doc").Property(d => d.Id).ValueGeneratedNever();
            }
        }

        public static class Sample
        {
            public static string Run(string connectionString)
            {
                CultureInfo.CurrentCulture = CultureInfo.InvariantCulture;
                var output = new StringBuilder();
                var options = new DbContextOptionsBuilder<DocContext>().UseSqlServer(connectionString, o => o.CommandTimeout(30)).Options;
                var query = new SqlVector<float>(new float[] { 1, 0.1f, 0 });
                using (var db = new DocContext(options))
                {
                    db.Doc.Add(new Doc { Id = 1, Embedding = new SqlVector<float>(new float[] { 1, 0, 0 }) });
                    db.Doc.Add(new Doc { Id = 2, Embedding = new SqlVector<float>(new float[] { 0, 1, 0 }) });
                    db.Doc.Add(new Doc { Id = 3 });
                    db.SaveChanges();
                }
                using (var db = new DocContext(options))
                {
                    var distances = db.Doc.Where(d => d.Embedding != null).OrderBy(d => d.Id)
                        .Select(d => new
                        {
                            Cosine = EF.Functions.VectorDistance("cosine", d.Embedding!.Value, query),
                            Euclidean = EF.Functions.VectorDistance("euclidean", query, d.Embedding!.Value),
                            Dot = EF.Functions.VectorDistance("dot", d.Embedding!.Value, new SqlVector<float>(new float[] { 1, 2, 3 })),
                        })
                        .ToList();
                    foreach (var d in distances)
                        output.Append($"{d.Cosine:F4} {d.Euclidean:F4} {d.Dot:F4};");
                    int nearest = (from d in db.Doc
                                   where d.Embedding != null
                                   orderby EF.Functions.VectorDistance("cosine", d.Embedding.Value, query)
                                   select d.Id).First();
                    output.Append($"|{nearest}|");
                    output.Append(string.Join(" ", db.Doc.AsNoTracking().OrderBy(d => d.Id).ToList()
                        .Select(d => d.Embedding is { } v ? string.Join(",", v.Memory.ToArray()) : "null")));
                }
                using var connection = new SqlConnection(connectionString);
                connection.Open();
                output.Append('|');
                foreach (var doc in connection.Query<Doc>("SELECT Id, Embedding FROM dbo.Doc ORDER BY Id"))
                    output.Append($"{doc.Id}:{(doc.Embedding is { } v ? v.Length : 0)} ");
                using (var update = new SqlCommand("UPDATE dbo.Doc SET Body = '[1]' WHERE Id = 1", connection))
                    update.ExecuteNonQuery();
                using var command = new SqlCommand("SELECT Embedding, Body FROM dbo.Doc WHERE Id = 1", connection);
                using var reader = command.ExecuteReader();
                reader.Read();
                var read = reader.GetFieldValue<SqlVector<float>>(0);
                var body = reader.GetFieldValue<SqlJson>(1);
                output.Append($"|{read.Length} {body.Value}");
                return output.ToString();
            }
        }
        """;

    private const string VisualBasic = """
        Imports System
        Imports System.ComponentModel.DataAnnotations.Schema
        Imports System.Globalization
        Imports System.Linq
        Imports System.Text
        Imports Dapper
        Imports Microsoft.Data.SqlClient
        Imports Microsoft.Data.SqlTypes
        Imports Microsoft.EntityFrameworkCore

        Public Class Doc
            Public Property Id As Integer
            <Column(TypeName:="vector(3)")>
            Public Property Embedding As SqlVector(Of Single)?
        End Class

        Public Class DocContext
            Inherits DbContext

            Public Sub New(options As DbContextOptions(Of DocContext))
                MyBase.New(options)
            End Sub

            Public Property Doc As DbSet(Of Doc)

            Protected Overrides Sub OnModelCreating(modelBuilder As ModelBuilder)
                modelBuilder.Entity(Of Doc)().ToTable("Doc").Property(Function(d) d.Id).ValueGeneratedNever()
            End Sub
        End Class

        Public Module Sample
            Public Function Run(connectionString As String) As String
                CultureInfo.CurrentCulture = CultureInfo.InvariantCulture
                Dim output = New StringBuilder()
                Dim options = New DbContextOptionsBuilder(Of DocContext)().UseSqlServer(connectionString, Function(o) o.CommandTimeout(30)).Options
                Dim query = New SqlVector(Of Single)(New Single() {1, 0.1F, 0})
                Using db = New DocContext(options)
                    db.Doc.Add(New Doc With {.Id = 1, .Embedding = New SqlVector(Of Single)(New Single() {1, 0, 0})})
                    db.Doc.Add(New Doc With {.Id = 2, .Embedding = New SqlVector(Of Single)(New Single() {0, 1, 0})})
                    db.Doc.Add(New Doc With {.Id = 3})
                    db.SaveChanges()
                End Using
                Using db = New DocContext(options)
                    Dim distances = db.Doc.Where(Function(d) d.Embedding IsNot Nothing).OrderBy(Function(d) d.Id).
                        Select(Function(d) New With {
                            .Cosine = EF.Functions.VectorDistance("cosine", d.Embedding.Value, query),
                            .Euclidean = EF.Functions.VectorDistance("euclidean", query, d.Embedding.Value),
                            .Dot = EF.Functions.VectorDistance("dot", d.Embedding.Value, New SqlVector(Of Single)(New Single() {1, 2, 3}))}).
                        ToList()
                    For Each d In distances
                        output.Append($"{d.Cosine:F4} {d.Euclidean:F4} {d.Dot:F4};")
                    Next
                    Dim nearest = (From d In db.Doc
                                   Where d.Embedding IsNot Nothing
                                   Order By EF.Functions.VectorDistance("cosine", d.Embedding.Value, query)
                                   Select d.Id).First()
                    output.Append($"|{nearest}|")
                    output.Append(String.Join(" ", db.Doc.AsNoTracking().OrderBy(Function(d) d.Id).ToList().
                        Select(Function(d) If(d.Embedding.HasValue, String.Join(",", d.Embedding.Value.Memory.ToArray()), "null"))))
                End Using
                Using connection = New SqlConnection(connectionString)
                    connection.Open()
                    output.Append("|"c)
                    For Each doc In connection.Query(Of Doc)("SELECT Id, Embedding FROM dbo.Doc ORDER BY Id")
                        output.Append($"{doc.Id}:{If(doc.Embedding.HasValue, doc.Embedding.Value.Length, 0)} ")
                    Next
                    Using update = New SqlCommand("UPDATE dbo.Doc SET Body = '[1]' WHERE Id = 1", connection)
                        update.ExecuteNonQuery()
                    End Using
                    Using command = New SqlCommand("SELECT Embedding, Body FROM dbo.Doc WHERE Id = 1", connection)
                        Using reader = command.ExecuteReader()
                            reader.Read()
                            Dim read = reader.GetFieldValue(Of SqlVector(Of Single))(0)
                            Dim body = reader.GetFieldValue(Of SqlJson)(1)
                            output.Append($"|{read.Length} {body.Value}")
                        End Using
                    End Using
                End Using
                Return output.ToString()
            End Function
        End Module
        """;

    [TestCase(CSharp, "Sample.cs")]
    [TestCase(VisualBasic, "Sample.vb")]
    public async Task SameOutputAfterConvertingDatabaseAndCode(string program, string file)
    {
        var options = new ConversionOptions { TargetVersion = Engines.TargetVersion, Extensions = new HashSet<string> { PermittedExtensions.Vector } };
        await using var source = await SqlServerDatabase.CreateAsync(Schema, "vectororm", await Engines.SqlServer2025Async());
        await using var target = await PostgresDatabase.CreateAsync("vectororm", await Engines.PgVectorAsync());
        var db = (await SqlServerCatalogReader.ReadAsync(source.ConnectionString)).Database;
        var schema = SchemaConverter.Convert(db, options);
        var applied = await PgApplier.ApplyAsync(schema.Objects, target.ConnectionString);
        Assert.That(applied.Failed, Is.Zero, string.Join("\n", applied.Outcomes.Where(o => o.Status == ApplyStatus.Failed).Select(o => $"{o.TargetName}: {o.Message}")));

        var converted = new CodeConverter(new CodeConversionOptions(options, SemanticModel.Build(db))).ConvertFile(file, program);
        Assert.That(converted.Diagnostics.Where(d => d.Severity == Severity.Error), Is.Empty, string.Join("\n", converted.Diagnostics));
        Assert.That(converted.NewText, Does.Not.Contain("SqlClient").And.Not.Contain("Microsoft.Data").And.Not.Contain("VectorDistance").And.Not.Contain("GetFieldValue"), converted.NewText);
        Assert.That(converted.Helpers, Is.EqualTo(new[] { CodeHelpers.DapperVector, CodeHelpers.EfVector, CodeHelpers.SqlTypes, CodeHelpers.SqlVector }));

        var references = new[]
        {
            typeof(Microsoft.EntityFrameworkCore.DbContext).Assembly,
            typeof(Microsoft.EntityFrameworkCore.RelationalDatabaseFacadeExtensions).Assembly,
            typeof(Microsoft.EntityFrameworkCore.SqlServerDbContextOptionsExtensions).Assembly,
            typeof(Microsoft.EntityFrameworkCore.NpgsqlDbContextOptionsBuilderExtensions).Assembly,
            typeof(Dapper.SqlMapper).Assembly,
            typeof(Pgvector.Vector).Assembly,
            typeof(Pgvector.EntityFrameworkCore.VectorTypeMapping).Assembly,
        };
        string language = file.EndsWith(".vb", StringComparison.Ordinal) ? "VB" : "C#";
        string before = SampleProgram.Run(program, language, source.ConnectionString, references);
        // A connection string of its own: the schema was applied over target.ConnectionString before
        // the converted program registered pgvector's plugin (see JsonVectorCodeBothEnginesTests).
        string sample = new NpgsqlConnectionStringBuilder(target.ConnectionString) { ApplicationName = "orm_" + language }.ConnectionString;
        string after;
        try
        {
            after = SampleProgram.Run([converted.NewText, .. converted.Helpers.Select(h => CodeHelpers.Source(h, language))], language, sample, references);
        }
        finally
        {
#pragma warning disable CS0618
            NpgsqlConnection.GlobalTypeMapper.Reset();
#pragma warning restore CS0618
        }
        Assert.Multiple(() =>
        {
            Assert.That(before, Does.Contain("|1|1,0,0 0,1,0 null|1:3 2:3 3:0 |3 [1]"));
            Assert.That(after, Is.EqualTo(before), converted.NewText);
        });
    }
}
