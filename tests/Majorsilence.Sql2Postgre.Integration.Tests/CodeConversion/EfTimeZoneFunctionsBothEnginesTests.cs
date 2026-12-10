using Majorsilence.Sql2Postgre.CodeConversion;
using Majorsilence.Sql2Postgre.Data;
using Majorsilence.Sql2Postgre.Integration.Tests.Infrastructure;
using Majorsilence.Sql2Postgre.Model;
using Majorsilence.Sql2Postgre.Postgres;
using Majorsilence.Sql2Postgre.SqlServer;
using Majorsilence.Sql2Postgre.Translation.Semantics;

namespace Majorsilence.Sql2Postgre.Integration.Tests.CodeConversion;

/// <summary>
/// WP A.15: EF.Functions.AtTimeZone and DateTimeOffsetFromParts give the same instants on both
/// engines once converted (PostgresEfFunctions, the time_zone and datetimeoffsetfromparts compat
/// helpers), including a time that happens twice. The offsets differ: PostgreSQL's are zero.
/// </summary>
[Category("Containers")]
public class EfTimeZoneFunctionsBothEnginesTests
{
    private const string Schema = """
        CREATE TABLE dbo.Item (ItemId int NOT NULL PRIMARY KEY, At datetime2(3) NOT NULL);
        GO
        INSERT INTO dbo.Item (ItemId, At) VALUES (1, '2024-03-04T05:06:07.250'), (2, '2024-07-01T12:00:00'), (3, '2024-11-03T01:30:00');
        GO
        """;

    private const string Program = """
        using System;
        using System.Globalization;
        using System.Linq;
        using System.Text;
        using Microsoft.EntityFrameworkCore;

        public sealed class Item
        {
            public int ItemId { get; set; }
            public DateTime At { get; set; }
        }

        public sealed class ItemContext(string connectionString) : DbContext
        {
            public DbSet<Item> Items => Set<Item>();

            protected override void OnConfiguring(DbContextOptionsBuilder options) => options.UseSqlServer(connectionString);

            protected override void OnModelCreating(ModelBuilder modelBuilder) =>
                modelBuilder.Entity<Item>().ToTable("Item", "dbo");
        }

        public static class Sample
        {
            private static string Utc(DateTimeOffset value) => value.UtcDateTime.ToString("yyyy-MM-dd HH:mm:ss.fff", CultureInfo.InvariantCulture);

            public static string Run(string connectionString)
            {
                var output = new StringBuilder();
                using var db = new ItemContext(connectionString);
                var rows = db.Items.OrderBy(i => i.ItemId).Select(i => new
                {
                    i.ItemId,
                    Pacific = EF.Functions.AtTimeZone(i.At, "Pacific Standard Time"),
                    Twice = EF.Functions.AtTimeZone(EF.Functions.AtTimeZone(i.At, "UTC"), "Central Standard Time"),
                    Built = EF.Functions.DateTimeOffsetFromParts(i.At.Year, i.At.Month, i.At.Day, 12, 30, 0, 0, 5, 30, 0),
                }).ToList();
                foreach (var r in rows)
                    output.Append(r.ItemId).Append('|').Append(Utc(r.Pacific)).Append('|').Append(Utc(r.Twice)).Append('|').Append(Utc(r.Built)).Append(';');
                var before = new DateTimeOffset(2024, 7, 1, 10, 0, 0, TimeSpan.Zero);
                output.Append("before ").Append(db.Items.Count(i => EF.Functions.AtTimeZone(i.At, "W. Europe Standard Time") <= before)).Append(';');
                return output.ToString();
            }
        }
        """;

    private const string Expected =
        "1|2024-03-04 13:06:07.250|2024-03-04 05:06:07.250|2024-03-04 07:00:00.000;"
        + "2|2024-07-01 19:00:00.000|2024-07-01 12:00:00.000|2024-07-01 07:00:00.000;"
        + "3|2024-11-03 08:30:00.000|2024-11-03 01:30:00.000|2024-11-03 07:00:00.000;"
        + "before 2;";

    [Test]
    public async Task SameOutputAfterConvertingDatabaseAndCode()
    {
        var options = new ConversionOptions { TargetVersion = Engines.TargetVersion, Extensions = new HashSet<string>() };
        await using var source = await SqlServerDatabase.CreateAsync(Schema, "eftimezone");
        await using var target = await PostgresDatabase.CreateAsync("eftimezone");
        var db = (await SqlServerCatalogReader.ReadAsync(source.ConnectionString)).Database;
        var schema = SchemaConverter.Convert(db, options);
        await PgApplier.ApplyAsync(schema.Objects.Where(o => o.Phase <= Phase.Tables), target.ConnectionString);
        Assert.That((await DataCopier.CopyAsync(db, options, source.ConnectionString, target.ConnectionString)).Succeeded, Is.True);
        Assert.That((await PgApplier.ApplyAsync(schema.Objects.Where(o => o.Phase > Phase.Tables), target.ConnectionString)).Failed, Is.Zero);

        var converted = new CodeConverter(new CodeConversionOptions(options, SemanticModel.Build(db))).ConvertFile("Sample.cs", Program);
        Assert.Multiple(() =>
        {
            Assert.That(converted.Diagnostics.Where(d => d.Severity == Severity.Error), Is.Empty, string.Join("\n", converted.Diagnostics));
            Assert.That(converted.NewText, Does.Not.Contain("EF.Functions"), converted.NewText);
            Assert.That(converted.CompatFunctions, Is.EqualTo(new[] { "datetimeoffsetfromparts", "time_zone" }));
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
        string before = SampleProgram.Run(Program, "C#", source.ConnectionString, references);
        string after = SampleProgram.Run([converted.NewText, CodeHelpers.Source(CodeHelpers.EfFunctions, "C#")], "C#", target.ConnectionString, references);
        Assert.Multiple(() =>
        {
            Assert.That(before, Is.EqualTo(Expected));
            Assert.That(after, Is.EqualTo(before), converted.NewText);
        });
    }
}
