using Majorsilence.Sql2Postgre.CodeConversion;
using Majorsilence.Sql2Postgre.Data;
using Majorsilence.Sql2Postgre.Integration.Tests.Infrastructure;
using Majorsilence.Sql2Postgre.Model;
using Majorsilence.Sql2Postgre.Postgres;
using Majorsilence.Sql2Postgre.SqlServer;
using Majorsilence.Sql2Postgre.Translation.Semantics;

namespace Majorsilence.Sql2Postgre.Integration.Tests.CodeConversion;

/// <summary>
/// WP A.8: table-valued parameters from application code, in C# and VB.NET. The database is
/// migrated (the table types become composite types, the parameters arrays of them) and the code
/// converted (Structured → NpgsqlDbType.Unknown, the value wrapped in PostgresTableValue.From).
/// The program runs before conversion on SQL Server and after it on PostgreSQL and prints the
/// same: rows of many types (NULLs, empty strings, quotes, backslashes, commas and braces, dates,
/// decimals, bytes) passed to a procedure in a DataTable, an empty table, a data reader passed
/// on, a table-valued function read with a table type argument, and a deleted row, refused by both.
/// </summary>
[Category("Containers")]
public class TableValuedParameterCodeBothEnginesTests
{
    private const string Schema = """
        CREATE TYPE dbo.ItemList AS TABLE (Ref int NOT NULL, Name nvarchar(50) NULL, Price decimal(10, 2) NULL, AddedOn date NULL,
            At datetime2(3) NULL, Flag bit NULL, Code uniqueidentifier NULL, Data varbinary(10) NULL, Ratio float NULL);
        GO
        CREATE TYPE dbo.IdList AS TABLE (Id int NOT NULL);
        GO
        CREATE TABLE dbo.Item (Id int IDENTITY(1, 1) NOT NULL PRIMARY KEY, Ref int NOT NULL, Name nvarchar(50) NULL, Price decimal(10, 2) NULL,
            AddedOn date NULL, At datetime2(3) NULL, Flag bit NULL, Code uniqueidentifier NULL, Data varbinary(10) NULL, Ratio float NULL);
        GO
        CREATE PROCEDURE dbo.AddItems @Items dbo.ItemList READONLY AS
        BEGIN
            SET NOCOUNT ON;
            INSERT INTO dbo.Item (Ref, Name, Price, AddedOn, At, Flag, Code, Data, Ratio)
            SELECT Ref, Name, Price, AddedOn, At, Flag, Code, Data, Ratio FROM @Items ORDER BY Ref;
        END;
        GO
        CREATE PROCEDURE dbo.CountIds @Ids dbo.IdList READONLY, @Count int OUTPUT AS
        BEGIN
            SET NOCOUNT ON;
            SET @Count = (SELECT COUNT(*) FROM @Ids);
        END;
        GO
        CREATE FUNCTION dbo.ItemsFor(@Ids dbo.IdList READONLY) RETURNS TABLE AS
        RETURN SELECT i.Ref, i.Name FROM dbo.Item AS i JOIN @Ids AS x ON x.Id = i.Ref;
        GO
        """;

    private const string CSharp = """
        using System;
        using System.Data;
        using System.Globalization;
        using System.Text;
        using Microsoft.Data.SqlClient;

        public static class Sample
        {
            public static string Run(string connectionString)
            {
                var output = new StringBuilder();
                var items = new DataTable();
                items.Columns.Add("Ref", typeof(int));
                items.Columns.Add("Name", typeof(string));
                items.Columns.Add("Price", typeof(decimal));
                items.Columns.Add("AddedOn", typeof(DateTime));
                items.Columns.Add("At", typeof(DateTime));
                items.Columns.Add("Flag", typeof(bool));
                items.Columns.Add("Code", typeof(Guid));
                items.Columns.Add("Data", typeof(byte[]));
                items.Columns.Add("Ratio", typeof(double));
                items.Rows.Add(1, "He said \"hi\", (twice) {ok}", 2.50m, new DateTime(2024, 2, 29), new DateTime(2024, 1, 2, 3, 4, 5, 678), true,
                    new Guid("6f9619ff-8b86-d011-b42d-00c04fc964ff"), new byte[] { 0x00, 0xFF, 0x5C, 0x22 }, 0.1);
                items.Rows.Add(2, "", DBNull.Value, DBNull.Value, DBNull.Value, false, DBNull.Value, new byte[0], -1.5e300);
                items.Rows.Add(3, "C:\\temp\\ é€ 'x'", -0.01m, new DateTime(1999, 12, 31), new DateTime(2000, 1, 1), DBNull.Value, DBNull.Value, DBNull.Value, DBNull.Value);

                using var connection = new SqlConnection(connectionString);
                connection.Open();
                using (var add = new SqlCommand("dbo.AddItems", connection) { CommandType = CommandType.StoredProcedure })
                {
                    add.Parameters.Add(new SqlParameter("@Items", SqlDbType.Structured) { TypeName = "dbo.ItemList", Value = items });
                    add.ExecuteNonQuery();
                }

                var empty = new DataTable();
                empty.Columns.Add("Id", typeof(int));
                using (var count = new SqlCommand("dbo.CountIds", connection) { CommandType = CommandType.StoredProcedure })
                {
                    var ids = count.Parameters.AddWithValue("@Ids", empty);
                    ids.SqlDbType = SqlDbType.Structured;
                    ids.TypeName = "dbo.IdList";
                    var result = count.Parameters.Add("@Count", SqlDbType.Int);
                    result.Direction = ParameterDirection.Output;
                    count.ExecuteNonQuery();
                    output.Append("empty ").Append(result.Value).Append(';');
                }

                using (var source = new SqlConnection(connectionString))
                {
                    source.Open();
                    using var refs = new SqlCommand("SELECT Ref FROM dbo.Item WHERE Ref > 1", source);
                    using var reader = refs.ExecuteReader();
                    using var count = new SqlCommand("dbo.CountIds", connection) { CommandType = CommandType.StoredProcedure };
                    var ids = new SqlParameter("@Ids", SqlDbType.Structured);
                    ids.Value = reader;
                    count.Parameters.Add(ids);
                    count.Parameters.Add("@Count", SqlDbType.Int).Direction = ParameterDirection.Output;
                    count.ExecuteNonQuery();
                    output.Append("reader ").Append(count.Parameters["@Count"].Value).Append(';');
                }

                var wanted = new DataTable();
                wanted.Columns.Add("Id", typeof(int));
                wanted.Rows.Add(1);
                wanted.Rows.Add(3);
                using (var select = new SqlCommand("SELECT Ref, Name FROM dbo.ItemsFor(@Ids) ORDER BY Ref", connection))
                {
                    // A text command: SQL Server needs the type name here.
                    var wantedIds = select.Parameters.Add("@Ids", SqlDbType.Structured);
                    wantedIds.TypeName = "dbo.IdList";
                    wantedIds.Value = wanted;
                    using var rows = select.ExecuteReader();
                    while (rows.Read())
                        output.Append("for ").Append(rows.GetInt32(0)).Append('=').Append(rows.GetString(1)).Append(';');
                }

                using (var select = new SqlCommand("SELECT Ref, Name, Price, AddedOn, At, Flag, Code, Data, Ratio FROM dbo.Item ORDER BY Ref", connection))
                using (var rows = select.ExecuteReader())
                    while (rows.Read())
                    {
                        output.Append(rows.GetInt32(0)).Append('|');
                        output.Append(rows.IsDBNull(1) ? "null" : "[" + rows.GetString(1) + "]").Append('|');
                        output.Append(rows.IsDBNull(2) ? "null" : rows.GetDecimal(2).ToString(CultureInfo.InvariantCulture)).Append('|');
                        output.Append(rows.IsDBNull(3) ? "null" : rows.GetDateTime(3).ToString("yyyy-MM-dd", CultureInfo.InvariantCulture)).Append('|');
                        output.Append(rows.IsDBNull(4) ? "null" : rows.GetDateTime(4).ToString("yyyy-MM-dd HH:mm:ss.fff", CultureInfo.InvariantCulture)).Append('|');
                        output.Append(rows.IsDBNull(5) ? "null" : rows.GetBoolean(5).ToString()).Append('|');
                        output.Append(rows.IsDBNull(6) ? "null" : rows.GetGuid(6).ToString()).Append('|');
                        output.Append(rows.IsDBNull(7) ? "null" : Convert.ToHexString((byte[])rows.GetValue(7))).Append('|');
                        output.Append(rows.IsDBNull(8) ? "null" : rows.GetDouble(8).ToString("R", CultureInfo.InvariantCulture)).Append(';');
                    }
                return output.ToString();
            }
        }
        """;

    private const string VisualBasic = """
        Imports System
        Imports System.Data
        Imports System.Text
        Imports Microsoft.Data.SqlClient

        Public Module Sample
            Public Function Run(connectionString As String) As String
                Dim output As New StringBuilder()
                Dim ids As New DataTable()
                ids.Columns.Add("Id", GetType(Integer))
                ids.Rows.Add(5)
                ids.Rows.Add(6)
                ids.Rows.Add(7)
                Using connection As New SqlConnection(connectionString)
                    connection.Open()
                    Using count As New SqlCommand("dbo.CountIds", connection) With {.CommandType = CommandType.StoredProcedure}
                        count.Parameters.Add(New SqlParameter("@Ids", SqlDbType.Structured) With {.TypeName = "dbo.IdList", .Value = ids})
                        Dim result = count.Parameters.Add("@Count", SqlDbType.Int)
                        result.Direction = ParameterDirection.Output
                        count.ExecuteNonQuery()
                        output.Append("count ").Append(result.Value).Append(";"c)
                    End Using
                End Using
                Return output.ToString()
            End Function
        End Module
        """;

    /// <summary>A DataTable with a deleted row: SqlClient throws, and so does PostgresTableValue.From.</summary>
    private const string Deleted = """
        using System.Data;
        using Microsoft.Data.SqlClient;

        public static class Sample
        {
            public static string Run(string connectionString)
            {
                var ids = new DataTable();
                ids.Columns.Add("Id", typeof(int));
                ids.Rows.Add(1);
                ids.Rows.Add(2);
                ids.AcceptChanges();
                ids.Rows[1].Delete();
                using var connection = new SqlConnection(connectionString);
                connection.Open();
                using var count = new SqlCommand("dbo.CountIds", connection) { CommandType = CommandType.StoredProcedure };
                count.Parameters.Add(new SqlParameter("@Ids", SqlDbType.Structured) { Value = ids });
                count.Parameters.Add("@Count", SqlDbType.Int).Direction = ParameterDirection.Output;
                count.ExecuteNonQuery();
                return "count " + count.Parameters["@Count"].Value;
            }
        }
        """;

    private const string Expected = "empty 0;reader 2;for 1=He said \"hi\", (twice) {ok};for 3=C:\\temp\\ é€ 'x';"
        + "1|[He said \"hi\", (twice) {ok}]|2.50|2024-02-29|2024-01-02 03:04:05.678|True|6f9619ff-8b86-d011-b42d-00c04fc964ff|00FF5C22|0.1;"
        + "2|[]|null|null|null|False|null||-1.5E+300;"
        + "3|[C:\\temp\\ é€ 'x']|-0.01|1999-12-31|2000-01-01 00:00:00.000|null|null|null|null;";

    [TestCase(CSharp, "Sample.cs", Expected)]
    [TestCase(VisualBasic, "Sample.vb", "count 3;")]
    [TestCase(Deleted, "Sample.cs", "threw DeletedRowInaccessibleException: Deleted row information cannot be accessed through the row.")]
    public async Task SameOutputAfterConvertingDatabaseAndCode(string program, string file, string expected)
    {
        var options = new ConversionOptions { TargetVersion = Engines.TargetVersion, Extensions = new HashSet<string>() };
        await using var source = await SqlServerDatabase.CreateAsync(Schema, "tvpcode");
        await using var target = await PostgresDatabase.CreateAsync("tvpcode");
        var db = (await SqlServerCatalogReader.ReadAsync(source.ConnectionString)).Database;
        var schema = SchemaConverter.Convert(db, options);
        await PgApplier.ApplyAsync(schema.Objects.Where(o => o.Phase <= Phase.Tables), target.ConnectionString);
        Assert.That((await DataCopier.CopyAsync(db, options, source.ConnectionString, target.ConnectionString)).Succeeded, Is.True);
        var after = await PgApplier.ApplyAsync(schema.Objects.Where(o => o.Phase > Phase.Tables), target.ConnectionString);
        Assert.That(after.Failed, Is.Zero, string.Join("\n", after.Outcomes.Where(o => o.Status == ApplyStatus.Failed).Select(o => $"{o.TargetName}: {o.Message}")));

        var converted = new CodeConverter(new CodeConversionOptions(options, SemanticModel.Build(db))).ConvertFile(file, program);
        Assert.That(converted.Diagnostics.Where(d => d.Severity == Severity.Error), Is.Empty, string.Join("\n", converted.Diagnostics));
        Assert.That(converted.NewText, Does.Not.Contain("SqlClient").And.Not.Contain("TypeName"), converted.NewText);
        Assert.That(converted.Helpers, Is.EqualTo(new[] { CodeHelpers.TableValue }));

        string language = file.EndsWith(".vb", StringComparison.Ordinal) ? "VB" : "C#";
        string before = SampleProgram.Run(program, language, source.ConnectionString);
        string afterRun = SampleProgram.Run([converted.NewText, CodeHelpers.Source(CodeHelpers.TableValue, language)], language, target.ConnectionString);
        Assert.Multiple(() =>
        {
            Assert.That(before, Is.EqualTo(expected));
            Assert.That(afterRun, Is.EqualTo(before), converted.NewText);
        });
    }
}
