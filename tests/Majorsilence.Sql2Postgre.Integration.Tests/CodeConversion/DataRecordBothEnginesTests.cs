using Majorsilence.Sql2Postgre.CodeConversion;
using Majorsilence.Sql2Postgre.Data;
using Majorsilence.Sql2Postgre.Integration.Tests.Infrastructure;
using Majorsilence.Sql2Postgre.Model;
using Majorsilence.Sql2Postgre.Postgres;
using Majorsilence.Sql2Postgre.SqlServer;
using Majorsilence.Sql2Postgre.Translation.Semantics;

namespace Majorsilence.Sql2Postgre.Integration.Tests.CodeConversion;

/// <summary>
/// WP A.13: table-valued parameters built from <c>IEnumerable&lt;SqlDataRecord&gt;</c>, in C# and VB.NET.
/// The database is migrated and the code converted (SqlDataRecord and SqlMetaData become
/// PostgresDataRecord and PostgresMetaData, the rows go to the routine as text). The program prints
/// the same before conversion on SQL Server and after it on PostgreSQL: one record filled again for
/// each row with every kind of setter, NULLs, a quoted string, passed to a procedure, to a function
/// in a text command, and through Dapper's AsTableValuedParameter.
/// </summary>
[Category("Containers")]
public class DataRecordBothEnginesTests
{
    private const string Schema = """
        CREATE TYPE dbo.ItemList AS TABLE (Ref int NOT NULL, Name nvarchar(50) NULL, Price decimal(10, 2) NULL, AddedOn date NULL, Flag bit NULL,
            Code uniqueidentifier NULL, Data varbinary(10) NULL, Ratio float NULL);
        GO
        CREATE TYPE dbo.IdList AS TABLE (Id int NOT NULL);
        GO
        CREATE TABLE dbo.Item (Id int IDENTITY(1, 1) NOT NULL PRIMARY KEY, Ref int NOT NULL, Name nvarchar(50) NULL, Price decimal(10, 2) NULL,
            AddedOn date NULL, Flag bit NULL, Code uniqueidentifier NULL, Data varbinary(10) NULL, Ratio float NULL);
        GO
        CREATE PROCEDURE dbo.AddItems @Items dbo.ItemList READONLY AS
        BEGIN
            SET NOCOUNT ON;
            INSERT INTO dbo.Item (Ref, Name, Price, AddedOn, Flag, Code, Data, Ratio)
            SELECT Ref, Name, Price, AddedOn, Flag, Code, Data, Ratio FROM @Items;
        END;
        GO
        CREATE FUNCTION dbo.ItemsFor(@Ids dbo.IdList READONLY) RETURNS TABLE AS
        RETURN SELECT i.Ref, i.Name FROM dbo.Item AS i JOIN @Ids AS x ON x.Id = i.Ref;
        GO
        """;

    private const string CSharp = """
        using System;
        using System.Collections.Generic;
        using System.Data;
        using System.Data.SqlTypes;
        using System.Globalization;
        using System.Linq;
        using System.Text;
        using Dapper;
        using Microsoft.Data.SqlClient;
        using Microsoft.Data.SqlClient.Server;

        public static class Sample
        {
            private static IEnumerable<SqlDataRecord> Items()
            {
                var record = new SqlDataRecord(
                    new SqlMetaData("Ref", SqlDbType.Int), new SqlMetaData("Name", SqlDbType.NVarChar, 50), new SqlMetaData("Price", SqlDbType.Decimal, 10, 2),
                    new SqlMetaData("AddedOn", SqlDbType.Date), new SqlMetaData("Flag", SqlDbType.Bit), new SqlMetaData("Code", SqlDbType.UniqueIdentifier),
                    new SqlMetaData("Data", SqlDbType.VarBinary, 10), new SqlMetaData("Ratio", SqlDbType.Float));

                record.SetInt32(0, 1);
                record.SetString(1, "He said \"hi\", (twice) {ok}");
                record.SetDecimal(2, 2.50m);
                record.SetDateTime(3, new DateTime(2024, 2, 29));
                record.SetBoolean(4, true);
                record.SetGuid(5, new Guid("6f9619ff-8b86-d011-b42d-00c04fc964ff"));
                record.SetBytes(6, 0, new byte[] { 0x00, 0xFF, 0x5C, 0x22 }, 0, 4);
                record.SetDouble(7, 0.1);
                yield return record;

                // The same record again: everything not set is NULL again only where it is set so.
                record.SetInt32(0, 2);
                record.SetDBNull(1);
                record.SetDBNull(2);
                record.SetDBNull(3);
                record.SetDBNull(4);
                record.SetDBNull(5);
                record.SetDBNull(6);
                record.SetDBNull(7);
                yield return record;

                record.SetValues(3, "", -0.01m, new DateTime(1999, 12, 31), false, DBNull.Value, new byte[0], -1.5e300);
                yield return record;

                record.SetSqlInt32(0, new SqlInt32(4));
                record.SetSqlString(1, new SqlString("C:\\temp\\ é€ 'x'"));
                record.SetSqlDecimal(2, SqlDecimal.Null);
                record.SetSqlBoolean(4, SqlBoolean.Null);
                record.SetSqlGuid(5, SqlGuid.Null);
                record.SetSqlBinary(6, new SqlBinary(new byte[] { 1 }));
                record.SetSqlDouble(7, new SqlDouble(2.5));
                record.SetDateTime(3, new DateTime(2000, 1, 1));
                yield return record;
            }

            private static IEnumerable<SqlDataRecord> Ids(params int[] ids)
            {
                var record = new SqlDataRecord(new SqlMetaData("Id", SqlDbType.Int));
                foreach (int id in ids)
                {
                    record.SetInt32(0, id);
                    yield return record;
                }
            }

            public static string Run(string connectionString)
            {
                var output = new StringBuilder();
                using var connection = new SqlConnection(connectionString);
                connection.Open();
                using (var add = new SqlCommand("dbo.AddItems", connection) { CommandType = CommandType.StoredProcedure })
                {
                    add.Parameters.Add(new SqlParameter("@Items", SqlDbType.Structured) { TypeName = "dbo.ItemList", Value = Items() });
                    add.ExecuteNonQuery();
                }

                using (var select = new SqlCommand("SELECT Ref, Name FROM dbo.ItemsFor(@Ids) ORDER BY Ref", connection))
                {
                    var ids = select.Parameters.Add("@Ids", SqlDbType.Structured);
                    ids.TypeName = "dbo.IdList";
                    ids.Value = Ids(1, 4);
                    using var rows = select.ExecuteReader();
                    while (rows.Read())
                        output.Append("for ").Append(rows.GetInt32(0)).Append('=').Append(rows.GetString(1)).Append(';');
                }

                output.Append("dapper ").Append(connection.QuerySingle<int>("SELECT COUNT(*) FROM dbo.ItemsFor(@Ids)", new { Ids = Ids(2, 3, 9).AsTableValuedParameter("dbo.IdList") })).Append(';');

                using (var select = new SqlCommand("SELECT Ref, Name, Price, AddedOn, Flag, Code, Data, Ratio FROM dbo.Item ORDER BY Ref", connection))
                using (var rows = select.ExecuteReader())
                    while (rows.Read())
                    {
                        output.Append(rows.GetInt32(0)).Append('|');
                        output.Append(rows.IsDBNull(1) ? "null" : "[" + rows.GetString(1) + "]").Append('|');
                        output.Append(rows.IsDBNull(2) ? "null" : rows.GetDecimal(2).ToString(CultureInfo.InvariantCulture)).Append('|');
                        output.Append(rows.IsDBNull(3) ? "null" : rows.GetDateTime(3).ToString("yyyy-MM-dd", CultureInfo.InvariantCulture)).Append('|');
                        output.Append(rows.IsDBNull(4) ? "null" : rows.GetBoolean(4).ToString()).Append('|');
                        output.Append(rows.IsDBNull(5) ? "null" : rows.GetGuid(5).ToString()).Append('|');
                        output.Append(rows.IsDBNull(6) ? "null" : Convert.ToHexString((byte[])rows.GetValue(6))).Append('|');
                        output.Append(rows.IsDBNull(7) ? "null" : rows.GetDouble(7).ToString("R", CultureInfo.InvariantCulture)).Append(';');
                    }
                return output.ToString();
            }
        }
        """;

    private const string VisualBasic = """
        Imports System
        Imports System.Collections.Generic
        Imports System.Data
        Imports Microsoft.Data.SqlClient
        Imports Microsoft.Data.SqlClient.Server

        Public Module Sample
            Private Iterator Function Ids(ParamArray values As Integer()) As IEnumerable(Of SqlDataRecord)
                Dim record As New SqlDataRecord(New SqlMetaData("Id", SqlDbType.Int))
                For Each value In values
                    record.SetInt32(0, value)
                    Yield record
                Next
            End Function

            Public Function Run(connectionString As String) As String
                Using connection As New SqlConnection(connectionString)
                    connection.Open()
                    Using select_ As New SqlCommand("SELECT COUNT(*) FROM dbo.ItemsFor(@Ids)", connection)
                        Dim parameter = select_.Parameters.Add("@Ids", SqlDbType.Structured)
                        parameter.TypeName = "dbo.IdList"
                        parameter.Value = Ids(7, 8)
                        Return "count " & select_.ExecuteScalar().ToString() & ";"
                    End Using
                End Using
            End Function
        End Module
        """;

    /// <summary>SqlClient refuses an empty sequence of records; the converted class sends an empty table.</summary>
    private const string Empty = """
        using System.Collections.Generic;
        using System.Data;
        using Microsoft.Data.SqlClient;
        using Microsoft.Data.SqlClient.Server;

        public static class Sample
        {
            public static string Run(string connectionString)
            {
                using var connection = new SqlConnection(connectionString);
                connection.Open();
                using var select = new SqlCommand("SELECT COUNT(*) FROM dbo.ItemsFor(@Ids)", connection);
                var ids = select.Parameters.Add("@Ids", SqlDbType.Structured);
                ids.TypeName = "dbo.IdList";
                ids.Value = new List<SqlDataRecord>();
                return "count " + select.ExecuteScalar() + ";";
            }
        }
        """;

    private const string Expected = "for 1=He said \"hi\", (twice) {ok};for 4=C:\\temp\\ é€ 'x';dapper 2;"
        + "1|[He said \"hi\", (twice) {ok}]|2.50|2024-02-29|True|6f9619ff-8b86-d011-b42d-00c04fc964ff|00FF5C22|0.1;"
        + "2|null|null|null|null|null|null|null;"
        + "3|[]|-0.01|1999-12-31|False|null||-1.5E+300;"
        + "4|[C:\\temp\\ é€ 'x']|null|2000-01-01|null|null|01|2.5;";

    [TestCase(CSharp, "Sample.cs", Expected, Expected)]
    [TestCase(VisualBasic, "Sample.vb", "count 0;", "count 0;")]
    [TestCase(Empty, "Sample.cs", "threw ArgumentException: There are no records in the SqlDataRecord enumeration. To send a table-valued parameter with no rows, use a null reference for the value instead.", "count 0;")]
    public async Task SameOutputAfterConvertingDatabaseAndCode(string program, string file, string expectedBefore, string expectedAfter)
    {
        var options = new ConversionOptions { TargetVersion = Engines.TargetVersion, Extensions = new HashSet<string>() };
        await using var source = await SqlServerDatabase.CreateAsync(Schema, "datarecord");
        await using var target = await PostgresDatabase.CreateAsync("datarecord");
        var db = (await SqlServerCatalogReader.ReadAsync(source.ConnectionString)).Database;
        var schema = SchemaConverter.Convert(db, options);
        await PgApplier.ApplyAsync(schema.Objects.Where(o => o.Phase <= Phase.Tables), target.ConnectionString);
        Assert.That((await DataCopier.CopyAsync(db, options, source.ConnectionString, target.ConnectionString)).Succeeded, Is.True);
        var after = await PgApplier.ApplyAsync(schema.Objects.Where(o => o.Phase > Phase.Tables), target.ConnectionString);
        Assert.That(after.Failed, Is.Zero, string.Join("\n", after.Outcomes.Where(o => o.Status == ApplyStatus.Failed).Select(o => $"{o.TargetName}: {o.Message}")));

        var converted = new CodeConverter(new CodeConversionOptions(options, SemanticModel.Build(db))).ConvertFile(file, program);
        Assert.That(converted.Diagnostics.Where(d => d.Severity == Severity.Error), Is.Empty, string.Join("\n", converted.Diagnostics));
        Assert.That(converted.NewText, Does.Not.Contain("SqlClient").And.Not.Contain("SqlDataRecord").And.Not.Contain("SqlMetaData"), converted.NewText);
        Assert.That(converted.Helpers, Does.Contain(CodeHelpers.DataRecord));

        string language = file.EndsWith(".vb", StringComparison.Ordinal) ? "VB" : "C#";
        var references = new[] { typeof(Dapper.SqlMapper).Assembly };
        string before = SampleProgram.Run(program, language, source.ConnectionString, references);
        string afterRun = SampleProgram.Run([converted.NewText, .. converted.Helpers.Select(h => CodeHelpers.Source(h, language))], language, target.ConnectionString, references);
        Assert.Multiple(() =>
        {
            Assert.That(before, Is.EqualTo(expectedBefore));
            Assert.That(afterRun, Is.EqualTo(expectedAfter), converted.NewText);
        });
    }
}
