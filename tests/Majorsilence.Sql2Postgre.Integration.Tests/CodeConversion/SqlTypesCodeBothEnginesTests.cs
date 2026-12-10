using Majorsilence.Sql2Postgre.CodeConversion;
using Majorsilence.Sql2Postgre.Data;
using Majorsilence.Sql2Postgre.Integration.Tests.Infrastructure;
using Majorsilence.Sql2Postgre.Model;
using Majorsilence.Sql2Postgre.Postgres;
using Majorsilence.Sql2Postgre.SqlServer;
using Majorsilence.Sql2Postgre.Translation.Semantics;

namespace Majorsilence.Sql2Postgre.Integration.Tests.CodeConversion;

/// <summary>
/// WP A.9: System.Data.SqlTypes in application code, in C# and VB.NET. The database is migrated
/// and the code converted (the GetSql… calls stay, served by PostgresSqlTypes' extension methods;
/// parameter values go through PostgresSqlTypes.Value). The program runs before conversion on SQL
/// Server and after it on PostgreSQL and prints the same: SqlTypes values and Nulls written as
/// parameters (AddWithValue, typed, SqlValue), read back with each getter, GetSqlValue(s), and a
/// DataTable of SqlTypes passed to a table-valued parameter and to a bulk copy.
/// </summary>
[Category("Containers")]
public class SqlTypesCodeBothEnginesTests
{
    private const string Schema = """
        CREATE TABLE dbo.Person (Id int NOT NULL PRIMARY KEY, Name nvarchar(50) NULL, Small smallint NULL, Age int NULL, Big bigint NULL,
            Tiny tinyint NULL, Flag bit NULL, Amount decimal(10, 2) NULL, Cash money NULL, Ratio float NULL, Single real NULL,
            Born datetime NULL, Moment smalldatetime NULL, Exact datetime2(7) NULL, Day date NULL, Clock time(3) NULL, Code uniqueidentifier NULL,
            Data varbinary(20) NULL, Doc xml NULL);
        GO
        CREATE TABLE dbo.Named (Id int IDENTITY(1, 1) NOT NULL PRIMARY KEY, Name nvarchar(50) NULL, Age int NULL);
        GO
        CREATE TYPE dbo.NameList AS TABLE (Name nvarchar(50) NULL, Age int NULL);
        GO
        CREATE PROCEDURE dbo.AddNames @Names dbo.NameList READONLY AS
        BEGIN
            SET NOCOUNT ON;
            INSERT INTO dbo.Named (Name, Age) SELECT Name, Age FROM @Names;
        END;
        GO
        """;

    private const string CSharp = """
        using System;
        using System.Data;
        using System.Data.SqlTypes;
        using System.Globalization;
        using System.IO;
        using System.Text;
        using System.Xml;
        using Microsoft.Data.SqlClient;

        public static class Sample
        {
            public static string Run(string connectionString)
            {
                CultureInfo.CurrentCulture = CultureInfo.InvariantCulture;
                var output = new StringBuilder();
                using var connection = new SqlConnection(connectionString);
                connection.Open();

                const string Insert = "INSERT INTO dbo.Person (Id, Name, Small, Age, Big, Tiny, Flag, Amount, Cash, Ratio, Single, Born, Moment, Exact, Day, Code, Data, Doc, Clock) "
                    + "VALUES (@Id, @Name, @Small, @Age, @Big, @Tiny, @Flag, @Amount, @Cash, @Ratio, @Single, @Born, @Moment, @Exact, @Day, @Code, @Data, @Doc, @Clock)";
                SqlString name = new SqlString("Zoë \"Z\"");
                foreach (bool nulls in new[] { false, true })
                    using (var insert = new SqlCommand(Insert, connection))
                    {
                        insert.Parameters.AddWithValue("@Id", nulls ? 2 : 1);
                        insert.Parameters.AddWithValue("@Name", nulls ? SqlString.Null : name);
                        insert.Parameters.AddWithValue("@Small", nulls ? SqlInt16.Null : new SqlInt16(-7));
                        insert.Parameters.Add("@Age", SqlDbType.Int).Value = nulls ? SqlInt32.Null : new SqlInt32(42);
                        insert.Parameters.AddWithValue("@Big", nulls ? SqlInt64.Null : new SqlInt64(9000000000L));
                        insert.Parameters.AddWithValue("@Tiny", nulls ? SqlByte.Null : new SqlByte(200));
                        insert.Parameters.AddWithValue("@Flag", nulls ? SqlBoolean.Null : SqlBoolean.True);
                        insert.Parameters.AddWithValue("@Amount", nulls ? SqlDecimal.Null : new SqlDecimal(12.5m));
                        insert.Parameters.AddWithValue("@Cash", nulls ? SqlMoney.Null : new SqlMoney(1234.5678m));
                        insert.Parameters.AddWithValue("@Ratio", nulls ? SqlDouble.Null : new SqlDouble(0.1));
                        insert.Parameters.AddWithValue("@Single", nulls ? SqlSingle.Null : new SqlSingle(1.5f));
                        insert.Parameters.AddWithValue("@Born", nulls ? SqlDateTime.Null : new SqlDateTime(2024, 1, 2, 3, 4, 5, 670.0));
                        var moment = new SqlParameter("@Moment", SqlDbType.SmallDateTime);
                        moment.SqlValue = nulls ? SqlDateTime.Null : new SqlDateTime(2024, 1, 2, 3, 4, 0);
                        insert.Parameters.Add(moment);
                        insert.Parameters.Add("@Exact", SqlDbType.DateTime2).Value = nulls ? DBNull.Value : new DateTime(2024, 1, 2, 3, 4, 5, 123);
                        insert.Parameters.Add("@Day", SqlDbType.Date).Value = nulls ? DBNull.Value : new DateTime(2024, 2, 29);
                        insert.Parameters.AddWithValue("@Code", nulls ? SqlGuid.Null : new SqlGuid("6f9619ff-8b86-d011-b42d-00c04fc964ff"));
                        insert.Parameters.Add(new SqlParameter("@Data", nulls ? SqlBinary.Null : new SqlBinary(new byte[] { 0x00, 0xFF, 0x5C })));
                        insert.Parameters.Add(new SqlParameter("@Doc", SqlDbType.Xml) { Value = nulls ? SqlXml.Null : new SqlXml(XmlReader.Create(new StringReader("<a b=\"1\">x</a>"))) });
                        insert.Parameters.Add("@Clock", SqlDbType.Time).Value = nulls ? DBNull.Value : new TimeSpan(0, 13, 14, 15, 160);
                        insert.ExecuteNonQuery();
                    }
                using (var insert = new SqlCommand("INSERT INTO dbo.Person (Id, Name, Age, Data) VALUES (3, @Name, @Age, @Data)", connection))
                {
                    insert.Parameters.AddWithValue("@Name", new SqlChars("chars".ToCharArray()));
                    insert.Parameters.Add(new SqlParameter { ParameterName = "@Age", SqlDbType = SqlDbType.Int, SqlValue = SqlInt32.Null });
                    insert.Parameters.AddWithValue("@Data", new SqlBytes(new byte[] { 1, 2 }));
                    insert.ExecuteNonQuery();
                }

                using (var select = new SqlCommand("SELECT Id, Name, Small, Age, Big, Tiny, Flag, Amount, Cash, Ratio, Single, Born, Moment, Exact, Day, Code, Data, Doc, Clock FROM dbo.Person ORDER BY Id", connection))
                using (var r = select.ExecuteReader())
                    while (r.Read())
                    {
                        output.Append(r.GetSqlInt32(0)).Append('|').Append(r.GetSqlString(1)).Append('|').Append(r.GetSqlInt16(2)).Append('|')
                            .Append(r.GetSqlInt32(3)).Append('|').Append(r.GetSqlInt64(4)).Append('|').Append(r.GetSqlByte(5)).Append('|')
                            .Append(r.GetSqlBoolean(6)).Append('|').Append(r.GetSqlDecimal(7)).Append('|').Append(r.GetSqlMoney(8)).Append('|')
                            .Append(r.GetSqlDouble(9)).Append('|').Append(r.GetSqlSingle(10)).Append('|').Append(Show(r.GetSqlDateTime(11))).Append('|')
                            .Append(Show(r.GetSqlDateTime(12))).Append('|').Append(r.GetSqlGuid(15)).Append('|').Append(Show(r.GetSqlBinary(16))).Append('|')
                            .Append(r.GetSqlBytes(16).IsNull ? "Null" : Convert.ToHexString(r.GetSqlBytes(16).Value)).Append('|')
                            .Append(r.GetSqlChars(1).IsNull ? "Null" : new string(r.GetSqlChars(1).Value)).Append('|')
                            .Append(r.GetSqlXml(17).IsNull ? "Null" : r.GetSqlXml(17).Value).Append(';');
                        // GetSqlValue: the types agree except a converted tinyint and money (SqlInt16 and SqlDecimal).
                        foreach (int i in new[] { 1, 2, 3, 4, 6, 7, 9, 10, 11, 12, 13, 14, 15, 16, 17, 18 })
                            output.Append(i).Append(':').Append(Show(r.GetSqlValue(i))).Append(' ');
                        var values = new object[3];
                        output.Append("values ").Append(r.GetSqlValues(values)).Append(' ').Append(Show(values[0])).Append(',').Append(Show(values[1])).Append(';');
                    }

                var names = new DataTable();
                names.Columns.Add("Name", typeof(SqlString));
                names.Columns.Add("Age", typeof(SqlInt32));
                names.Rows.Add(new SqlString("tvp \"quoted\""), new SqlInt32(5));
                names.Rows.Add(SqlString.Null, SqlInt32.Null);
                using (var add = new SqlCommand("dbo.AddNames", connection) { CommandType = CommandType.StoredProcedure })
                {
                    add.Parameters.Add(new SqlParameter("@Names", SqlDbType.Structured) { TypeName = "dbo.NameList", Value = names });
                    add.ExecuteNonQuery();
                }
                using (var bulk = new SqlBulkCopy(connection) { DestinationTableName = "dbo.Named" })
                {
                    bulk.ColumnMappings.Add("Name", "Name");
                    bulk.ColumnMappings.Add("Age", "Age");
                    bulk.WriteToServer(names);
                }
                // The table-valued insert has no order: sort what was read.
                var named = new System.Collections.Generic.List<string>();
                using (var select = new SqlCommand("SELECT Name, Age FROM dbo.Named", connection))
                using (var r = select.ExecuteReader())
                    while (r.Read())
                        named.Add(r.GetSqlString(0).ToString() + "/" + r.GetSqlInt32(1).ToString() + ";");
                named.Sort(StringComparer.Ordinal);
                output.Append(string.Concat(named));
                return output.ToString();
            }

            private static string Show(object value) => value switch
            {
                INullable n when n.IsNull => value.GetType().Name + ".Null",
                DBNull => "DBNull",
                SqlDateTime d => "SqlDateTime " + d.Value.ToString("yyyy-MM-dd HH:mm:ss.fff", CultureInfo.InvariantCulture),
                DateTime d => "DateTime " + d.ToString("yyyy-MM-dd HH:mm:ss.fff", CultureInfo.InvariantCulture),
                SqlBinary b => "SqlBinary " + Convert.ToHexString(b.Value),
                SqlXml x => "SqlXml " + x.Value,
                _ => value.GetType().Name + " " + Convert.ToString(value, CultureInfo.InvariantCulture),
            };
        }
        """;

    private const string VisualBasic = """
        Imports System
        Imports System.Data
        Imports System.Data.SqlTypes
        Imports System.Text
        Imports Microsoft.Data.SqlClient

        Public Module Sample
            Public Function Run(connectionString As String) As String
                Dim output As New StringBuilder()
                Using connection As New SqlConnection(connectionString)
                    connection.Open()
                    Using insert As New SqlCommand("INSERT INTO dbo.Person (Id, Name, Age, Flag) VALUES (@Id, @Name, @Age, @Flag)", connection)
                        insert.Parameters.AddWithValue("@Id", 1)
                        insert.Parameters.AddWithValue("@Name", New SqlString("vb"))
                        Dim age As New SqlParameter("@Age", SqlDbType.Int)
                        age.SqlValue = SqlInt32.Null
                        insert.Parameters.Add(age)
                        insert.Parameters.Add("@Flag", SqlDbType.Bit).Value = SqlBoolean.False
                        insert.ExecuteNonQuery()
                    End Using
                    Using read As New SqlCommand("SELECT Name, Age, Flag FROM dbo.Person", connection)
                        Using reader = read.ExecuteReader()
                            While reader.Read()
                                Dim name As SqlString = reader.GetSqlString(0)
                                Dim values(2) As Object
                                reader.GetSqlValues(values)
                                output.Append(name.Value).Append("|").Append(reader.GetSqlInt32(1).IsNull).Append("|").Append(values(2).GetType().Name).Append("|").Append(values(2)).Append(";")
                            End While
                        End Using
                    End Using
                End Using
                Return output.ToString()
            End Function
        End Module
        """;

    private const string Expected =
        "1|Zoë \"Z\"|-7|42|9000000000|200|True|12.50|1234.5678|0.1|1.5|SqlDateTime 2024-01-02 03:04:05.670|SqlDateTime 2024-01-02 03:04:00.000|6f9619ff-8b86-d011-b42d-00c04fc964ff|SqlBinary 00FF5C|00FF5C|Zoë \"Z\"|<a b=\"1\">x</a>;"
        + "1:SqlString Zoë \"Z\" 2:SqlInt16 -7 3:SqlInt32 42 4:SqlInt64 9000000000 6:SqlBoolean True 7:SqlDecimal 12.50 9:SqlDouble 0.1 10:SqlSingle 1.5 "
        + "11:SqlDateTime 2024-01-02 03:04:05.670 12:SqlDateTime 2024-01-02 03:04:00.000 13:DateTime 2024-01-02 03:04:05.123 14:DateTime 2024-02-29 00:00:00.000 "
        + "15:SqlGuid 6f9619ff-8b86-d011-b42d-00c04fc964ff 16:SqlBinary 00FF5C 17:SqlXml <a b=\"1\">x</a> 18:TimeSpan 13:14:15.1600000 values 3 SqlInt32 1,SqlString Zoë \"Z\";"
        + "2|Null|Null|Null|Null|Null|Null|Null|Null|Null|Null|SqlDateTime.Null|SqlDateTime.Null|Null|SqlBinary.Null|Null|Null|Null;"
        + "1:SqlString.Null 2:SqlInt16.Null 3:SqlInt32.Null 4:SqlInt64.Null 6:SqlBoolean.Null 7:SqlDecimal.Null 9:SqlDouble.Null 10:SqlSingle.Null "
        + "11:SqlDateTime.Null 12:SqlDateTime.Null 13:DBNull 14:DBNull 15:SqlGuid.Null 16:SqlBinary.Null 17:SqlXml.Null 18:DBNull values 3 SqlInt32 2,SqlString.Null;"
        + "3|chars|Null|Null|Null|Null|Null|Null|Null|Null|Null|SqlDateTime.Null|SqlDateTime.Null|Null|SqlBinary 0102|0102|chars|Null;"
        + "1:SqlString chars 2:SqlInt16.Null 3:SqlInt32.Null 4:SqlInt64.Null 6:SqlBoolean.Null 7:SqlDecimal.Null 9:SqlDouble.Null 10:SqlSingle.Null "
        + "11:SqlDateTime.Null 12:SqlDateTime.Null 13:DBNull 14:DBNull 15:SqlGuid.Null 16:SqlBinary 0102 17:SqlXml.Null 18:DBNull values 3 SqlInt32 3,SqlString chars;"
        + "Null/Null;Null/Null;tvp \"quoted\"/5;tvp \"quoted\"/5;";

    [TestCase(CSharp, "Sample.cs", Expected)]
    [TestCase(VisualBasic, "Sample.vb", "vb|True|SqlBoolean|False;")]
    public async Task SameOutputAfterConvertingDatabaseAndCode(string program, string file, string expected)
    {
        var options = new ConversionOptions { TargetVersion = Engines.TargetVersion, Extensions = new HashSet<string>() };
        await using var source = await SqlServerDatabase.CreateAsync(Schema, "sqltypes");
        await using var target = await PostgresDatabase.CreateAsync("sqltypes");
        var db = (await SqlServerCatalogReader.ReadAsync(source.ConnectionString)).Database;
        var schema = SchemaConverter.Convert(db, options);
        await PgApplier.ApplyAsync(schema.Objects.Where(o => o.Phase <= Phase.Tables), target.ConnectionString);
        Assert.That((await DataCopier.CopyAsync(db, options, source.ConnectionString, target.ConnectionString)).Succeeded, Is.True);
        var after = await PgApplier.ApplyAsync(schema.Objects.Where(o => o.Phase > Phase.Tables), target.ConnectionString);
        Assert.That(after.Failed, Is.Zero, string.Join("\n", after.Outcomes.Where(o => o.Status == ApplyStatus.Failed).Select(o => $"{o.TargetName}: {o.Message}")));

        var converted = new CodeConverter(new CodeConversionOptions(options, SemanticModel.Build(db))).ConvertFile(file, program);
        Assert.That(converted.Diagnostics.Where(d => d.Severity == Severity.Error), Is.Empty, string.Join("\n", converted.Diagnostics));
        Assert.That(converted.NewText, Does.Not.Contain("SqlClient").And.Contain("PostgresSqlTypes.Value("), converted.NewText);
        Assert.That(converted.Helpers, Does.Contain(CodeHelpers.SqlTypes));

        string language = file.EndsWith(".vb", StringComparison.Ordinal) ? "VB" : "C#";
        string before = SampleProgram.Run(program, language, source.ConnectionString);
        string afterRun = SampleProgram.Run([converted.NewText, .. converted.Helpers.Select(h => CodeHelpers.Source(h, language))], language, target.ConnectionString);
        Assert.Multiple(() =>
        {
            Assert.That(before, Is.EqualTo(expected));
            Assert.That(afterRun, Is.EqualTo(before), converted.NewText);
        });
    }
}
