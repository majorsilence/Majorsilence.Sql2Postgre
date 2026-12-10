using Majorsilence.Sql2Postgre.CodeConversion;
using Majorsilence.Sql2Postgre.Data;
using Majorsilence.Sql2Postgre.Integration.Tests.Infrastructure;
using Majorsilence.Sql2Postgre.Model;
using Majorsilence.Sql2Postgre.Postgres;
using Majorsilence.Sql2Postgre.SqlServer;
using Majorsilence.Sql2Postgre.Translation.Semantics;

namespace Majorsilence.Sql2Postgre.Integration.Tests.CodeConversion;

/// <summary>
/// WP A.11: SQL Server's EF.Functions methods after migrating the database and converting the
/// code. The DateDiff… methods, IsDate, IsNumeric and DateFromParts become PostgresEfFunctions
/// methods EF maps to mssql_compat helpers and make_date, registered in OnModelCreating; the
/// helpers the code needs (sql2pg-compat.sql) are created. The program prints the same on both
/// engines: every DateDiff unit across year, week, day and smaller boundaries, NULL ends, DateOnly
/// arguments, IsDate and IsNumeric on dates, currency and NULL, in Select and in Where (C#), and
/// a VB.NET program with DateDiffDay, IsNumeric and IsDate in Where.
/// </summary>
[Category("Containers")]
public class EfFunctionsBothEnginesTests
{
    private const string Schema = """
        CREATE TABLE dbo.Event (EventId int NOT NULL PRIMARY KEY, StartsAt datetime2(3) NOT NULL, EndsAt datetime2(3) NULL, Code nvarchar(20) NULL, Day date NULL);
        GO
        INSERT INTO dbo.Event (EventId, StartsAt, EndsAt, Code, Day) VALUES
            (1, '2024-12-31T23:59:59.500', '2025-01-01T00:00:00.250', N'2024-02-30', '2024-12-31'),
            (2, '2024-01-15T10:30:00', '2024-03-01T09:15:00', N'2024-02-29', '2024-03-01'),
            (3, '2024-06-01T00:00:00', NULL, NULL, NULL),
            (4, '2024-06-01T23:59:59.999', '2024-06-02T00:00:00', N'$1,000', NULL);
        GO
        """;

    private const string Program = """
        using System;
        using System.Globalization;
        using System.Linq;
        using System.Text;
        using Microsoft.EntityFrameworkCore;

        public sealed class Event
        {
            public int EventId { get; set; }
            public DateTime StartsAt { get; set; }
            public DateTime? EndsAt { get; set; }
            public string? Code { get; set; }
            public DateOnly? Day { get; set; }
        }

        public sealed class EventContext(string connectionString) : DbContext
        {
            public DbSet<Event> Events => Set<Event>();

            protected override void OnConfiguring(DbContextOptionsBuilder options) => options.UseSqlServer(connectionString);

            protected override void OnModelCreating(ModelBuilder modelBuilder) =>
                modelBuilder.Entity<Event>().ToTable("Event", "dbo");
        }

        public static class Sample
        {
            private static string Show(object? value) => value switch
            {
                null => "null",
                DateTime d => d.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture),
                _ => Convert.ToString(value, CultureInfo.InvariantCulture)!,
            };

            public static string Run(string connectionString)
            {
                var output = new StringBuilder();
                using var db = new EventContext(connectionString);
                var rows = db.Events.OrderBy(e => e.EventId).Select(e => new
                {
                    e.EventId,
                    Year = EF.Functions.DateDiffYear(e.StartsAt, e.EndsAt),
                    Month = EF.Functions.DateDiffMonth(e.StartsAt, e.EndsAt),
                    Week = EF.Functions.DateDiffWeek(e.StartsAt, e.EndsAt),
                    Day = EF.Functions.DateDiffDay(e.StartsAt, e.EndsAt),
                    Hour = EF.Functions.DateDiffHour(e.StartsAt, e.EndsAt),
                    Minute = EF.Functions.DateDiffMinute(e.StartsAt, e.EndsAt),
                    Second = EF.Functions.DateDiffSecond(e.StartsAt, e.EndsAt),
                    Days = EF.Functions.DateDiffDay(e.Day, new DateOnly(2025, 1, 1)),
                    IsDate = EF.Functions.IsDate(e.Code!),
                    IsNumeric = EF.Functions.IsNumeric(e.Code!),
                    FirstOfMonth = EF.Functions.DateFromParts(e.StartsAt.Year, e.StartsAt.Month, 1),
                }).ToList();
                foreach (var r in rows)
                    output.Append(string.Join(",", new object?[] { r.EventId, r.Year, r.Month, r.Week, r.Day, r.Hour, r.Minute, r.Second, r.Days, r.IsDate, r.IsNumeric, r.FirstOfMonth }.Select(Show))).Append(';');

                // Millisecond and microsecond counts overflow int over longer spans, on SQL Server too.
                foreach (var r in db.Events.Where(e => e.EventId == 1 || e.EventId == 4).OrderBy(e => e.EventId)
                             .Select(e => new { Ms = EF.Functions.DateDiffMillisecond(e.StartsAt, e.EndsAt), Us = EF.Functions.DateDiffMicrosecond(e.StartsAt, e.EndsAt) }))
                    output.Append(Show(r.Ms)).Append('/').Append(Show(r.Us)).Append(';');

                output.Append("year ").Append(db.Events.Count(e => EF.Functions.DateDiffYear(e.StartsAt, e.EndsAt) == 1)).Append(';');
                output.Append("numeric ").Append(db.Events.Count(e => EF.Functions.IsNumeric(e.Code!))).Append(';');
                output.Append("not dates ").Append(db.Events.Count(e => !EF.Functions.IsDate(e.Code!))).Append(';');
                output.Append("from June ").Append(db.Events.Count(e => e.StartsAt >= EF.Functions.DateFromParts(2024, 6, 1))).Append(';');
                return output.ToString();
            }
        }
        """;

    private const string VisualBasic = """
        Imports System
        Imports System.Linq
        Imports Microsoft.EntityFrameworkCore

        Public Class EventRow
            Public Property EventId As Integer
            Public Property StartsAt As DateTime
            Public Property EndsAt As DateTime?
            Public Property Code As String
            Public Property Day As DateOnly?
        End Class

        Public Class EventContext
            Inherits DbContext

            Private ReadOnly _connectionString As String

            Public Sub New(connectionString As String)
                _connectionString = connectionString
            End Sub

            Public ReadOnly Property Events As DbSet(Of EventRow)
                Get
                    Return [Set](Of EventRow)()
                End Get
            End Property

            Protected Overrides Sub OnConfiguring(options As DbContextOptionsBuilder)
                options.UseSqlServer(_connectionString)
            End Sub

            Protected Overrides Sub OnModelCreating(modelBuilder As ModelBuilder)
                modelBuilder.Entity(Of EventRow)().ToTable("Event", "dbo").HasKey(Function(e) e.EventId)
            End Sub
        End Class

        Public Module Sample
            Public Function Run(connectionString As String) As String
                Using db As New EventContext(connectionString)
                    Dim days = db.Events.Count(Function(e) EF.Functions.DateDiffDay(e.StartsAt, e.EndsAt.Value) >= 1)
                    Dim numeric = db.Events.Count(Function(e) EF.Functions.IsNumeric(e.Code))
                    Dim notDates = db.Events.Count(Function(e) Not EF.Functions.IsDate(e.Code))
                    Return "days " & days & ";numeric " & numeric & ";not dates " & notDates & ";"
                End Using
            End Function
        End Module
        """;

    private const string Expected =
        "1,1,1,0,1,1,1,1,1,False,False,2024-12-01;"
        + "2,0,2,6,46,1103,66165,3969900,306,True,False,2024-01-01;"
        + "3,null,null,null,null,null,null,null,null,False,False,2024-06-01;"
        + "4,0,0,1,1,1,1,1,null,False,True,2024-06-01;"
        + "750/750000;1/1000;year 1;numeric 1;not dates 3;from June 3;";

    [TestCase(Program, "Sample.cs", Expected)]
    [TestCase(VisualBasic, "Sample.vb", "days 3;numeric 1;not dates 3;")]
    public async Task SameOutputAfterConvertingDatabaseAndCode(string program, string file, string expected)
    {
        var options = new ConversionOptions { TargetVersion = Engines.TargetVersion, Extensions = new HashSet<string>() };
        await using var source = await SqlServerDatabase.CreateAsync(Schema, "effunctions");
        await using var target = await PostgresDatabase.CreateAsync("effunctions");
        var db = (await SqlServerCatalogReader.ReadAsync(source.ConnectionString)).Database;
        var schema = SchemaConverter.Convert(db, options);
        await PgApplier.ApplyAsync(schema.Objects.Where(o => o.Phase <= Phase.Tables), target.ConnectionString);
        Assert.That((await DataCopier.CopyAsync(db, options, source.ConnectionString, target.ConnectionString)).Succeeded, Is.True);
        Assert.That((await PgApplier.ApplyAsync(schema.Objects.Where(o => o.Phase > Phase.Tables), target.ConnectionString)).Failed, Is.Zero);

        var converted = new CodeConverter(new CodeConversionOptions(options, SemanticModel.Build(db))).ConvertFile(file, program);
        Assert.Multiple(() =>
        {
            Assert.That(converted.Diagnostics.Where(d => d.Severity == Severity.Error), Is.Empty, string.Join("\n", converted.Diagnostics));
            Assert.That(converted.NewText, Does.Not.Contain("EF.Functions").And.Contain("PostgresEfFunctions.Register(modelBuilder)"), converted.NewText);
            Assert.That(converted.Helpers, Is.EqualTo(new[] { CodeHelpers.EfFunctions }));
            Assert.That(converted.CompatFunctions, Is.EqualTo(new[] { "datediff", "isdate", "isnumeric" }));
        });
        // What sql2pg-compat.sql holds: the helpers the code calls.
        var compat = await PgApplier.ApplyAsync(SchemaConverter.CompatObjects(converted.CompatFunctions, options), target.ConnectionString);
        Assert.That(compat.Failed, Is.Zero, string.Join("\n", compat.Outcomes.Where(o => o.Status == ApplyStatus.Failed).Select(o => $"{o.TargetName}: {o.Message}")));

        var references = new[]
        {
            typeof(Microsoft.EntityFrameworkCore.DbContext).Assembly,
            typeof(Microsoft.EntityFrameworkCore.RelationalDatabaseFacadeExtensions).Assembly,
            typeof(Microsoft.EntityFrameworkCore.SqlServerDbContextOptionsExtensions).Assembly,
            typeof(Microsoft.EntityFrameworkCore.NpgsqlDbContextOptionsBuilderExtensions).Assembly,
        };
        string language = file.EndsWith(".vb", StringComparison.Ordinal) ? "VB" : "C#";
        string before = SampleProgram.Run(program, language, source.ConnectionString, references);
        string after = SampleProgram.Run([converted.NewText, CodeHelpers.Source(CodeHelpers.EfFunctions, language)], language, target.ConnectionString, references);
        Assert.Multiple(() =>
        {
            Assert.That(before, Is.EqualTo(expected));
            Assert.That(after, Is.EqualTo(before), converted.NewText);
        });
    }
}
