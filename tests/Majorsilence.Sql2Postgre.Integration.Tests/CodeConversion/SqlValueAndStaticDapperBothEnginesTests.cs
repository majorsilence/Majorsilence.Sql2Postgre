using Majorsilence.Sql2Postgre.CodeConversion;
using Majorsilence.Sql2Postgre.Data;
using Majorsilence.Sql2Postgre.Integration.Tests.Infrastructure;
using Majorsilence.Sql2Postgre.Model;
using Majorsilence.Sql2Postgre.Postgres;
using Majorsilence.Sql2Postgre.SqlServer;
using Majorsilence.Sql2Postgre.Translation.Semantics;

namespace Majorsilence.Sql2Postgre.Integration.Tests.CodeConversion;

/// <summary>
/// WP A.14: <c>parameter.SqlValue</c> read from the output parameters of a procedure
/// (PostgresSqlTypes.SqlValue), and Dapper's static <c>SqlMapper.AsTableValuedParameter(rows, type)</c>
/// (PostgresDapperTableValue.From). The program prints the same before conversion on SQL Server and
/// after it on PostgreSQL.
/// </summary>
[Category("Containers")]
public class SqlValueAndStaticDapperBothEnginesTests
{
    private const string Schema = """
        CREATE TYPE dbo.IdList AS TABLE (Id int NOT NULL);
        GO
        CREATE TABLE dbo.Item (Ref int NOT NULL, Name nvarchar(50) NULL);
        GO
        INSERT INTO dbo.Item (Ref, Name) VALUES (1, N'a'), (2, N'b'), (3, N'c');
        GO
        CREATE FUNCTION dbo.ItemsFor(@Ids dbo.IdList READONLY) RETURNS TABLE AS
        RETURN SELECT i.Ref, i.Name FROM dbo.Item AS i JOIN @Ids AS x ON x.Id = i.Ref;
        GO
        CREATE PROCEDURE dbo.Describe @Min int, @Count int OUTPUT, @Name nvarchar(50) OUTPUT, @Price decimal(10, 2) OUTPUT, @Nothing int OUTPUT,
            @At datetime OUTPUT, @Flag bit OUTPUT, @Code uniqueidentifier OUTPUT AS
        BEGIN
            SET NOCOUNT ON;
            SELECT @Count = COUNT(*) FROM dbo.Item WHERE Ref >= @Min;
            SET @Name = N'Zoë';
            SET @Price = 12.50;
            SET @Nothing = NULL;
            SET @At = '2024-03-04T05:06:07.250';
            SET @Flag = 1;
            SET @Code = '6F9619FF-8B86-D011-B42D-00C04FC964FF';
        END;
        GO
        """;

    private const string Program = """
        using System;
        using System.Data;
        using System.Data.SqlTypes;
        using System.Globalization;
        using System.Text;
        using Dapper;
        using Microsoft.Data.SqlClient;

        public static class Sample
        {
            private static string Show(object value) => value switch
            {
                SqlDateTime d when !d.IsNull => "SqlDateTime " + d.Value.ToString("yyyy-MM-dd HH:mm:ss.fff", CultureInfo.InvariantCulture),
                INullable n when n.IsNull => value.GetType().Name + ".Null",
                _ => value.GetType().Name + " " + value,
            };

            public static string Run(string connectionString)
            {
                var output = new StringBuilder();
                using var connection = new SqlConnection(connectionString);
                connection.Open();
                using (var command = new SqlCommand("dbo.Describe", connection) { CommandType = CommandType.StoredProcedure })
                {
                    command.Parameters.AddWithValue("@Min", 2);
                    var count = command.Parameters.Add("@Count", SqlDbType.Int);
                    var name = command.Parameters.Add("@Name", SqlDbType.NVarChar, 50);
                    var price = command.Parameters.Add(new SqlParameter("@Price", SqlDbType.Decimal) { Precision = 10, Scale = 2 });
                    var nothing = command.Parameters.Add("@Nothing", SqlDbType.Int);
                    var at = command.Parameters.Add("@At", SqlDbType.DateTime);
                    var flag = command.Parameters.Add("@Flag", SqlDbType.Bit);
                    var code = command.Parameters.Add("@Code", SqlDbType.UniqueIdentifier);
                    foreach (var p in new[] { count, name, price, nothing, at, flag, code })
                        p.Direction = ParameterDirection.Output;
                    command.ExecuteNonQuery();
                    foreach (var p in new[] { count, name, price, nothing, at, flag, code })
                        output.Append(Show(p.SqlValue)).Append(';');
                    output.Append(Show(command.Parameters["@Count"].SqlValue)).Append(';');
                }

                var ids = new DataTable();
                ids.Columns.Add("Id", typeof(int));
                ids.Rows.Add(1);
                ids.Rows.Add(3);
                ids.Rows.Add(9);
                output.Append("static ").Append(connection.QuerySingle<int>("SELECT COUNT(*) FROM dbo.ItemsFor(@Ids)", new { Ids = SqlMapper.AsTableValuedParameter(ids, "dbo.IdList") })).Append(';');
                output.Append("qualified ").Append(connection.QuerySingle<int>("SELECT COUNT(*) FROM dbo.ItemsFor(@Ids)", new { Ids = Dapper.SqlMapper.AsTableValuedParameter(ids, "dbo.IdList") })).Append(';');
                return output.ToString();
            }
        }
        """;

    private const string Expected =
        "SqlInt32 2;SqlString Zoë;SqlDecimal 12.50;SqlInt32.Null;SqlDateTime 2024-03-04 05:06:07.250;SqlBoolean True;SqlGuid 6f9619ff-8b86-d011-b42d-00c04fc964ff;SqlInt32 2;"
        + "static 2;qualified 2;";

    [Test]
    public async Task SameOutputAfterConvertingDatabaseAndCode()
    {
        var options = new ConversionOptions { TargetVersion = Engines.TargetVersion, Extensions = new HashSet<string>() };
        await using var source = await SqlServerDatabase.CreateAsync(Schema, "sqlvalue");
        await using var target = await PostgresDatabase.CreateAsync("sqlvalue");
        var db = (await SqlServerCatalogReader.ReadAsync(source.ConnectionString)).Database;
        var schema = SchemaConverter.Convert(db, options);
        await PgApplier.ApplyAsync(schema.Objects.Where(o => o.Phase <= Phase.Tables), target.ConnectionString);
        Assert.That((await DataCopier.CopyAsync(db, options, source.ConnectionString, target.ConnectionString)).Succeeded, Is.True);
        var after = await PgApplier.ApplyAsync(schema.Objects.Where(o => o.Phase > Phase.Tables), target.ConnectionString);
        Assert.That(after.Failed, Is.Zero, string.Join("\n", after.Outcomes.Where(o => o.Status == ApplyStatus.Failed).Select(o => $"{o.TargetName}: {o.Message}")));

        var converted = new CodeConverter(new CodeConversionOptions(options, SemanticModel.Build(db))).ConvertFile("Sample.cs", Program);
        Assert.Multiple(() =>
        {
            Assert.That(converted.Diagnostics.Where(d => d.Severity == Severity.Error), Is.Empty, string.Join("\n", converted.Diagnostics));
            Assert.That(converted.NewText, Does.Not.Contain("SqlClient").And.Not.Contain("AsTableValuedParameter").And.Contain("PostgresSqlTypes.SqlValue(p)"), converted.NewText);
            Assert.That(converted.Helpers, Is.EquivalentTo(new[] { CodeHelpers.SqlTypes, CodeHelpers.TableValue, CodeHelpers.DapperTableValue }));
        });

        var references = new[] { typeof(Dapper.SqlMapper).Assembly };
        string before = SampleProgram.Run(Program, "C#", source.ConnectionString, references);
        string afterRun = SampleProgram.Run([converted.NewText, .. converted.Helpers.Select(h => CodeHelpers.Source(h, "C#"))], "C#", target.ConnectionString, references);
        Assert.Multiple(() =>
        {
            Assert.That(before, Is.EqualTo(Expected));
            Assert.That(afterRun, Is.EqualTo(before), converted.NewText);
        });
    }
}
