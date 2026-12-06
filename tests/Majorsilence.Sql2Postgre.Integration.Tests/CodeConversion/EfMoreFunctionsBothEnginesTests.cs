using Majorsilence.Sql2Postgre.CodeConversion;
using Majorsilence.Sql2Postgre.Data;
using Majorsilence.Sql2Postgre.Integration.Tests.Infrastructure;
using Majorsilence.Sql2Postgre.Model;
using Majorsilence.Sql2Postgre.Postgres;
using Majorsilence.Sql2Postgre.SqlServer;
using Majorsilence.Sql2Postgre.Translation.Semantics;

namespace Majorsilence.Sql2Postgre.Integration.Tests.CodeConversion;

/// <summary>
/// WP A.12: DateTimeFromParts, DateTime2FromParts, SmallDateTimeFromParts, TimeFromParts,
/// DataLength (a string with a character outside the Basic Multilingual Plane, a byte array, NULL)
/// and DateDiffNanosecond from EF Core, and DATEDIFF(nanosecond, …) from T-SQL in SqlQueryRaw,
/// give the same results on both engines once the compat helpers (sql2pg-compat.sql) exist.
/// </summary>
[Category("Containers")]
public class EfMoreFunctionsBothEnginesTests
{
    private const string Schema = """
        CREATE TABLE dbo.Item (ItemId int NOT NULL PRIMARY KEY, Name nvarchar(50) NULL, Data varbinary(20) NULL, At datetime2(3) NOT NULL, Until datetime2(3) NOT NULL);
        GO
        INSERT INTO dbo.Item (ItemId, Name, Data, At, Until) VALUES
            (1, N'a' + NCHAR(55357) + NCHAR(56832) + N'b', 0x010203, '2024-03-04T05:06:07.250', '2024-03-04T05:06:07.500'),
            (2, NULL, NULL, '2024-03-04T05:06:07.000', '2024-03-04T05:06:07.001'),
            (3, N'', 0x, '2024-12-31T23:59:59.999', '2025-01-01T00:00:00.000');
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
            public string? Name { get; set; }
            public byte[]? Data { get; set; }
            public DateTime At { get; set; }
            public DateTime Until { get; set; }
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
            public static string Run(string connectionString)
            {
                var output = new StringBuilder();
                using var db = new ItemContext(connectionString);
                var rows = db.Items.OrderBy(i => i.ItemId).Select(i => new
                {
                    i.ItemId,
                    Built = EF.Functions.DateTimeFromParts(i.At.Year, i.At.Month, i.At.Day, 3, 4, 5, 670),
                    Built2 = EF.Functions.DateTime2FromParts(i.At.Year, i.At.Month, i.At.Day, 3, 4, 5, 123, 3),
                    Small = EF.Functions.SmallDateTimeFromParts(i.At.Year, i.At.Month, i.At.Day, 3, 4),
                    Clock = EF.Functions.TimeFromParts(i.At.Month, 2, 3, 456, 3),
                    NameLength = EF.Functions.DataLength(i.Name),
                    DataLength = EF.Functions.DataLength(i.Data),
                    Nanoseconds = EF.Functions.DateDiffNanosecond(i.At, i.Until),
                }).ToList();
                foreach (var r in rows)
                    output.Append(r.ItemId).Append('|')
                        .Append(r.Built.ToString("yyyy-MM-dd HH:mm:ss.fff", CultureInfo.InvariantCulture)).Append('|')
                        .Append(r.Built2.ToString("yyyy-MM-dd HH:mm:ss.fff", CultureInfo.InvariantCulture)).Append('|')
                        .Append(r.Small.ToString("yyyy-MM-dd HH:mm:ss", CultureInfo.InvariantCulture)).Append('|')
                        .Append(r.Clock.ToString("c", CultureInfo.InvariantCulture)).Append('|')
                        .Append(r.NameLength?.ToString() ?? "null").Append('|').Append(r.DataLength?.ToString() ?? "null").Append('|')
                        .Append(r.Nanoseconds).Append(';');
                output.Append("long names ").Append(db.Items.Count(i => EF.Functions.DataLength(i.Name) > 4)).Append(';');
                output.Append("raw ").Append(string.Join(",", db.Database.SqlQueryRaw<int>("SELECT DATEDIFF(nanosecond, At, Until) AS Value FROM dbo.Item ORDER BY ItemId").ToList())).Append(';');
                return output.ToString();
            }
        }
        """;

    private const string Expected =
        "1|2024-03-04 03:04:05.670|2024-03-04 03:04:05.123|2024-03-04 03:04:00|03:02:03.4560000|8|3|250000000;"
        + "2|2024-03-04 03:04:05.670|2024-03-04 03:04:05.123|2024-03-04 03:04:00|03:02:03.4560000|null|null|1000000;"
        + "3|2024-12-31 03:04:05.670|2024-12-31 03:04:05.123|2024-12-31 03:04:00|12:02:03.4560000|0|0|1000000;"
        + "long names 1;raw 250000000,1000000,1000000;";

    [Test]
    public async Task SameOutputAfterConvertingDatabaseAndCode()
    {
        var options = new ConversionOptions { TargetVersion = Engines.TargetVersion, Extensions = new HashSet<string>() };
        await using var source = await SqlServerDatabase.CreateAsync(Schema, "efmore");
        await using var target = await PostgresDatabase.CreateAsync("efmore");
        var db = (await SqlServerCatalogReader.ReadAsync(source.ConnectionString)).Database;
        var schema = SchemaConverter.Convert(db, options);
        await PgApplier.ApplyAsync(schema.Objects.Where(o => o.Phase <= Phase.Tables), target.ConnectionString);
        Assert.That((await DataCopier.CopyAsync(db, options, source.ConnectionString, target.ConnectionString)).Succeeded, Is.True);
        Assert.That((await PgApplier.ApplyAsync(schema.Objects.Where(o => o.Phase > Phase.Tables), target.ConnectionString)).Failed, Is.Zero);

        var converted = new CodeConverter(new CodeConversionOptions(options, SemanticModel.Build(db))).ConvertFile("Sample.cs", Program);
        Assert.Multiple(() =>
        {
            Assert.That(converted.Diagnostics.Where(d => d.Severity == Severity.Error), Is.Empty, string.Join("\n", converted.Diagnostics));
            Assert.That(converted.NewText, Does.Not.Contain("EF.Functions").And.Contain("PostgresEfFunctions.Register(modelBuilder);"), converted.NewText);
            Assert.That(converted.CompatFunctions, Is.EquivalentTo(new[] { "datalength_nvarchar", "datediff", "datetime2fromparts", "datetimefromparts", "smalldatetimefromparts", "timefromparts" }));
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
