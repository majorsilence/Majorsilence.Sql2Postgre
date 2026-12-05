using Majorsilence.Sql2Postgre.CodeConversion;
using Majorsilence.Sql2Postgre.Data;
using Majorsilence.Sql2Postgre.Integration.Tests.Infrastructure;
using Majorsilence.Sql2Postgre.Model;
using Majorsilence.Sql2Postgre.Postgres;
using Majorsilence.Sql2Postgre.SqlServer;
using Majorsilence.Sql2Postgre.Translation.Semantics;

namespace Majorsilence.Sql2Postgre.Integration.Tests.CodeConversion;

/// <summary>
/// WP A.10: Dapper's table-valued parameters, in C# and VB.NET. The database is migrated and the
/// code converted (<c>AsTableValuedParameter</c> and DataTables passed as values become
/// PostgresDapperTableValue.From). The program runs before conversion on SQL Server and after it
/// on PostgreSQL and prints the same: rows passed to a procedure with AsTableValuedParameter, as a
/// DataTable in an anonymous object, with AsTableValuedParameter in DynamicParameters, and to a
/// table-valued function in a text query.
/// </summary>
[Category("Containers")]
public class DapperTableValuedParameterBothEnginesTests
{
    private const string Schema = """
        CREATE TYPE dbo.ItemList AS TABLE (Ref int NOT NULL, Name nvarchar(50) NULL);
        GO
        CREATE TYPE dbo.IdList AS TABLE (Id int NOT NULL);
        GO
        CREATE TABLE dbo.Item (Id int IDENTITY(1, 1) NOT NULL PRIMARY KEY, Ref int NOT NULL, Name nvarchar(50) NULL);
        GO
        CREATE PROCEDURE dbo.AddItems @Items dbo.ItemList READONLY AS
        BEGIN
            SET NOCOUNT ON;
            INSERT INTO dbo.Item (Ref, Name) SELECT Ref, Name FROM @Items;
        END;
        GO
        CREATE FUNCTION dbo.ItemsFor(@Ids dbo.IdList READONLY) RETURNS TABLE AS
        RETURN SELECT i.Ref, i.Name FROM dbo.Item AS i JOIN @Ids AS x ON x.Id = i.Ref;
        GO
        """;

    private const string CSharp = """
        using System.Data;
        using System.Linq;
        using System.Text;
        using Dapper;
        using Microsoft.Data.SqlClient;

        public static class Sample
        {
            private static DataTable Items(params (int Ref, string? Name)[] rows)
            {
                var table = new DataTable();
                table.Columns.Add("Ref", typeof(int));
                table.Columns.Add("Name", typeof(string));
                foreach (var (r, n) in rows)
                    table.Rows.Add(r, (object?)n ?? System.DBNull.Value);
                return table;
            }

            public static string Run(string connectionString)
            {
                var output = new StringBuilder();
                using var connection = new SqlConnection(connectionString);
                connection.Open();

                DataTable first = Items((1, "a \"quoted\", (x)"), (2, null));
                connection.Execute("dbo.AddItems", new { Items = first.AsTableValuedParameter("dbo.ItemList") }, commandType: CommandType.StoredProcedure);

                DataTable second = Items((3, "c"));
                connection.Execute("dbo.AddItems", new { Items = second }, commandType: CommandType.StoredProcedure);

                DataTable third = Items((4, ""));
                var parameters = new DynamicParameters();
                parameters.Add("Items", third.AsTableValuedParameter("dbo.ItemList"));
                // The call in another block than the parameters (WP A.4 looks in the whole method).
                if (third.Rows.Count > 0)
                {
                    connection.Execute("dbo.AddItems", parameters, commandType: CommandType.StoredProcedure);
                }

                var ids = new DataTable();
                ids.Columns.Add("Id", typeof(int));
                ids.Rows.Add(1);
                ids.Rows.Add(3);
                ids.Rows.Add(9);
                output.Append("for ").Append(connection.QuerySingle<int>("SELECT COUNT(*) FROM dbo.ItemsFor(@Ids)", new { Ids = ids.AsTableValuedParameter("dbo.IdList") })).Append(';');

                foreach (var (r, n) in connection.Query<(int, string?)>("SELECT Ref, Name FROM dbo.Item ORDER BY Ref"))
                    output.Append(r).Append('=').Append(n ?? "null").Append(';');
                return output.ToString();
            }
        }
        """;

    private const string VisualBasic = """
        Imports System
        Imports System.Data
        Imports Dapper
        Imports Microsoft.Data.SqlClient

        Public Module Sample
            Public Function Run(connectionString As String) As String
                Dim items As New DataTable()
                items.Columns.Add("Ref", GetType(Integer))
                items.Columns.Add("Name", GetType(String))
                items.Rows.Add(5, "vb")
                items.Rows.Add(6, DBNull.Value)
                Using connection As New SqlConnection(connectionString)
                    connection.Open()
                    connection.Execute("dbo.AddItems", New With {.Items = items.AsTableValuedParameter("dbo.ItemList")}, commandType:=CommandType.StoredProcedure)
                    Return "count " & connection.QuerySingle(Of Integer)("SELECT COUNT(*) FROM dbo.Item").ToString() & ";"
                End Using
            End Function
        End Module
        """;

    [TestCase(CSharp, "Sample.cs", "for 2;1=a \"quoted\", (x);2=null;3=c;4=;")]
    [TestCase(VisualBasic, "Sample.vb", "count 2;")]
    public async Task SameOutputAfterConvertingDatabaseAndCode(string program, string file, string expected)
    {
        var options = new ConversionOptions { TargetVersion = Engines.TargetVersion, Extensions = new HashSet<string>() };
        await using var source = await SqlServerDatabase.CreateAsync(Schema, "dappertvp");
        await using var target = await PostgresDatabase.CreateAsync("dappertvp");
        var db = (await SqlServerCatalogReader.ReadAsync(source.ConnectionString)).Database;
        var schema = SchemaConverter.Convert(db, options);
        await PgApplier.ApplyAsync(schema.Objects.Where(o => o.Phase <= Phase.Tables), target.ConnectionString);
        Assert.That((await DataCopier.CopyAsync(db, options, source.ConnectionString, target.ConnectionString)).Succeeded, Is.True);
        var after = await PgApplier.ApplyAsync(schema.Objects.Where(o => o.Phase > Phase.Tables), target.ConnectionString);
        Assert.That(after.Failed, Is.Zero, string.Join("\n", after.Outcomes.Where(o => o.Status == ApplyStatus.Failed).Select(o => $"{o.TargetName}: {o.Message}")));

        var converted = new CodeConverter(new CodeConversionOptions(options, SemanticModel.Build(db))).ConvertFile(file, program);
        Assert.That(converted.Diagnostics.Where(d => d.Severity == Severity.Error), Is.Empty, string.Join("\n", converted.Diagnostics));
        Assert.That(converted.NewText, Does.Not.Contain("SqlClient").And.Not.Contain("AsTableValuedParameter"), converted.NewText);
        Assert.That(converted.Helpers, Is.EquivalentTo(new[] { CodeHelpers.TableValue, CodeHelpers.DapperTableValue }));

        string language = file.EndsWith(".vb", StringComparison.Ordinal) ? "VB" : "C#";
        var references = new[] { typeof(Dapper.SqlMapper).Assembly };
        string before = SampleProgram.Run(program, language, source.ConnectionString, references);
        string afterRun = SampleProgram.Run([converted.NewText, .. converted.Helpers.Select(h => CodeHelpers.Source(h, language))], language, target.ConnectionString, references);
        Assert.Multiple(() =>
        {
            Assert.That(before, Is.EqualTo(expected));
            Assert.That(afterRun, Is.EqualTo(before), converted.NewText);
        });
    }
}
