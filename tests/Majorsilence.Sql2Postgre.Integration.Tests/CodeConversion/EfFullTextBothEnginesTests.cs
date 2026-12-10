using Majorsilence.Sql2Postgre.CodeConversion;
using Majorsilence.Sql2Postgre.Data;
using Majorsilence.Sql2Postgre.Integration.Tests.Infrastructure;
using Majorsilence.Sql2Postgre.Integration.Tests.Translation;
using Majorsilence.Sql2Postgre.Model;
using Majorsilence.Sql2Postgre.Postgres;
using Majorsilence.Sql2Postgre.SqlServer;
using Majorsilence.Sql2Postgre.Translation.Semantics;
using Npgsql;

namespace Majorsilence.Sql2Postgre.Integration.Tests.CodeConversion;

/// <summary>
/// WP A.16: EF.Functions.Contains and FreeText find the same rows on both engines once converted,
/// and PostgreSQL's search uses the GIN index the full-text index became. The program ends with the
/// SQL EF writes for one search, which the test explains on PostgreSQL.
/// </summary>
[Category("Containers")]
public class EfFullTextBothEnginesTests
{
    private const string Schema = """
        CREATE TABLE dbo.Doc (Id int NOT NULL CONSTRAINT PK_Doc PRIMARY KEY, Title nvarchar(200) NULL, Body nvarchar(max) NULL);
        GO
        INSERT INTO dbo.Doc VALUES
            (1, N'Red apple', N'The quick brown fox jumps over the lazy dog'),
            (2, N'Green pear', N'Running runners ran quickly to the mountain bike race'),
            (3, N'Apple pie', N'Baking an apple pie with cinnamon and sugar'),
            (4, N'Blue', N'apple banana'),
            (5, NULL, N'mountainous terrain and bikes'),
            (6, N'fox', N'brown dogs are lazy; the fox is quick');
        GO
        CREATE FULLTEXT CATALOG DocCatalog AS DEFAULT;
        GO
        CREATE FULLTEXT INDEX ON dbo.Doc (Title LANGUAGE 1033, Body LANGUAGE 1033) KEY INDEX PK_Doc WITH CHANGE_TRACKING AUTO;
        GO
        """;

    private const string CSharp = """
        using System;
        using System.Collections.Generic;
        using System.Linq;
        using System.Text;
        using Microsoft.EntityFrameworkCore;

        public sealed class Doc
        {
            public int Id { get; set; }
            public string? Title { get; set; }
            public string? Body { get; set; }
        }

        public sealed class DocContext(string connectionString) : DbContext
        {
            public DbSet<Doc> Docs => Set<Doc>();

            protected override void OnConfiguring(DbContextOptionsBuilder options) => options.UseSqlServer(connectionString);

            protected override void OnModelCreating(ModelBuilder modelBuilder) =>
                modelBuilder.Entity<Doc>().ToTable("Doc", "dbo");
        }

        public static class Sample
        {
            private static string Ids(IQueryable<Doc> docs) => string.Join(",", docs.OrderBy(d => d.Id).Select(d => d.Id).ToList());

            public static string Run(string connectionString)
            {
                using var db = new DocContext(connectionString);
                var output = new StringBuilder();
                string words = "jumping dogs";
                string condition = "\"mountain*\"";
                output.Append(Ids(db.Docs.Where(d => EF.Functions.Contains(d.Body, "apple")))).Append(';');
                output.Append(Ids(db.Docs.Where(d => EF.Functions.Contains(d.Body, condition)))).Append(';');
                output.Append(Ids(db.Docs.Where(d => EF.Functions.Contains(d.Title, "apple OR fox", 1033)))).Append(';');
                output.Append(Ids(db.Docs.Where(d => EF.Functions.FreeText(d.Body, words)))).Append(';');
                output.Append(Ids(db.Docs.Where(d => !EF.Functions.Contains(d.Body, "apple") && d.Id < 5))).Append(';');
                output.Append(Ids(db.Docs.Where(d => EF.Functions.Contains(EF.Property<string>(d, "Title"), "\"apple pie\"")))).Append(';');
                output.Append("\n--sql--\n").Append(db.Docs.Where(d => EF.Functions.Contains(d.Body, "apple")).ToQueryString());
                return output.ToString();
            }
        }
        """;

    private const string VisualBasic = """"
        Imports System
        Imports System.Linq
        Imports System.Text
        Imports Microsoft.EntityFrameworkCore

        Public Class Doc
            Public Property Id As Integer
            Public Property Title As String
            Public Property Body As String
        End Class

        Public Class DocContext
            Inherits DbContext

            Private ReadOnly _connectionString As String

            Public Sub New(connectionString As String)
                _connectionString = connectionString
            End Sub

            Public ReadOnly Property Docs As DbSet(Of Doc)
                Get
                    Return [Set](Of Doc)()
                End Get
            End Property

            Protected Overrides Sub OnConfiguring(options As DbContextOptionsBuilder)
                options.UseSqlServer(_connectionString)
            End Sub

            Protected Overrides Sub OnModelCreating(modelBuilder As ModelBuilder)
                modelBuilder.Entity(Of Doc)().ToTable("Doc", "dbo")
            End Sub
        End Class

        Public Module Sample
            Private Function Ids(docs As IQueryable(Of Doc)) As String
                Return String.Join(",", docs.OrderBy(Function(d) d.Id).Select(Function(d) d.Id).ToList())
            End Function

            Public Function Run(connectionString As String) As String
                Using db = New DocContext(connectionString)
                    Dim output = New StringBuilder()
                    Dim words = "jumping dogs"
                    Dim condition = """mountain*"""
                    output.Append(Ids(db.Docs.Where(Function(d) EF.Functions.Contains(d.Body, "apple")))).Append(";"c)
                    output.Append(Ids(db.Docs.Where(Function(d) EF.Functions.Contains(d.Body, condition)))).Append(";"c)
                    output.Append(Ids(db.Docs.Where(Function(d) EF.Functions.Contains(d.Title, "apple OR fox", 1033)))).Append(";"c)
                    output.Append(Ids(db.Docs.Where(Function(d) EF.Functions.FreeText(d.Body, words)))).Append(";"c)
                    output.Append(Ids(db.Docs.Where(Function(d) Not EF.Functions.Contains(d.Body, "apple") AndAlso d.Id < 5))).Append(";"c)
                    output.Append(Ids(db.Docs.Where(Function(d) EF.Functions.Contains(EF.Property(Of String)(d, "Title"), """apple pie""")))).Append(";"c)
                    output.Append(Convert.ToChar(10)).Append("--sql--").Append(Convert.ToChar(10)).Append(db.Docs.Where(Function(d) EF.Functions.Contains(d.Body, "apple")).ToQueryString())
                    Return output.ToString()
                End Using
            End Function
        End Module
        """";

    private const string Expected = "3,4;2,5;1,3,6;1,6;1,2;3;";

    [TestCase("C#")]
    [TestCase("VB")]
    public async Task SameOutputAfterConvertingDatabaseAndCode(string language)
    {
        string program = language == "VB" ? VisualBasic : CSharp;
        var options = new ConversionOptions { TargetVersion = Engines.TargetVersion, Extensions = new HashSet<string>() };
        await using var source = await SqlServerDatabase.CreateAsync(Schema, "effulltext", await Engines.SqlServerFullTextAsync());
        await FullTextBothEnginesTests.PopulatedAsync(source.ConnectionString, "dbo.Doc", 6);
        await using var target = await PostgresDatabase.CreateAsync("effulltext");
        var db = (await SqlServerCatalogReader.ReadAsync(source.ConnectionString)).Database;
        var schema = SchemaConverter.Convert(db, options);
        await PgApplier.ApplyAsync(schema.Objects.Where(o => o.Phase <= Phase.Tables), target.ConnectionString);
        Assert.That((await DataCopier.CopyAsync(db, options, source.ConnectionString, target.ConnectionString)).Succeeded, Is.True);
        Assert.That((await PgApplier.ApplyAsync(schema.Objects.Where(o => o.Phase > Phase.Tables), target.ConnectionString)).Failed, Is.Zero);

        var converted = new CodeConverter(new CodeConversionOptions(options, SemanticModel.Build(db))).ConvertFile(language == "VB" ? "Sample.vb" : "Sample.cs", program);
        Assert.Multiple(() =>
        {
            Assert.That(converted.Diagnostics.Where(d => d.Severity == Severity.Error), Is.Empty, string.Join("\n", converted.Diagnostics));
            Assert.That(converted.NewText, Does.Not.Contain("EF.Functions.Contains").And.Not.Contain("EF.Functions.FreeText"), converted.NewText);
            Assert.That(converted.CompatFunctions, Is.EqualTo(new[] { "contains_query", "freetext_query" }));
        });
        var compat = await PgApplier.ApplyAsync(SchemaConverter.CompatObjects(converted.CompatFunctions, options), target.ConnectionString);
        Assert.That(compat.Failed, Is.Zero, string.Join("\n", compat.Outcomes.Where(o => o.Status == ApplyStatus.Failed).Select(o => $"{o.TargetName}: {o.Message}")));

        var references = new[]
        {
            typeof(Microsoft.EntityFrameworkCore.DbContext).Assembly,
            typeof(Microsoft.EntityFrameworkCore.RelationalDatabaseFacadeExtensions).Assembly,
            typeof(Microsoft.EntityFrameworkCore.SqlServerDbContextOptionsExtensions).Assembly,
            typeof(Microsoft.EntityFrameworkCore.NpgsqlDbContextOptionsBuilderExtensions).Assembly,
        };
        // The VB program does not run on SQL Server: a VB lambda passes Convert(d.Body, Object), which
        // EF Core's SQL Server provider refuses for Contains and FreeText. Its converted form is held
        // to what the C# program finds there.
        if (language == "C#")
        {
            string before = SampleProgram.Run(program, language, source.ConnectionString, references);
            Assert.That(before.Split('\n')[0], Is.EqualTo(Expected), before);
        }
        string after = SampleProgram.Run([converted.NewText, CodeHelpers.Source(CodeHelpers.EfFunctions, language)], language, target.ConnectionString, references);
        Assert.That(after.Split('\n')[0], Is.EqualTo(Expected), after + "\n" + converted.NewText);

        string sql = after[(after.IndexOf("--sql--", StringComparison.Ordinal) + "--sql--".Length)..];
        await using var conn = new NpgsqlConnection(target.ConnectionString);
        await conn.OpenAsync();
        await using var cmd = new NpgsqlCommand("SET enable_seqscan = off; EXPLAIN " + sql, conn);
        var plan = new List<string>();
        await using (var reader = await cmd.ExecuteReaderAsync())
            while (await reader.ReadAsync())
                plan.Add(reader.GetString(0));
        Assert.That(string.Join("\n", plan), Does.Contain("Bitmap Index Scan"), sql);
    }
}
