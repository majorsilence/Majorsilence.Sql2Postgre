using Majorsilence.Sql2Postgre.CodeConversion;
using Majorsilence.Sql2Postgre.Data;
using Majorsilence.Sql2Postgre.Integration.Tests.Infrastructure;
using Majorsilence.Sql2Postgre.Model;
using Majorsilence.Sql2Postgre.Postgres;
using Majorsilence.Sql2Postgre.SqlServer;
using Majorsilence.Sql2Postgre.Translation.Semantics;
using Npgsql;

namespace Majorsilence.Sql2Postgre.Integration.Tests.CodeConversion;

/// <summary>
/// WP A.17 and A.18: SqlClient's json and vector types in application code, in C# and VB.NET. The
/// program writes SqlJson and SqlVector values (typed parameters, AddWithValue, their Nulls), reads
/// the json back with GetSqlJson and GetSqlValue and the vectors with GetSqlVector and GetSqlValue,
/// and checks them with VECTOR_DISTANCE and VECTORPROPERTY, with a vector parameter cast in the
/// SQL and without. It runs before conversion on SQL Server 2025 and after it on PostgreSQL with
/// pgvector, where the converted code reads and writes vectors through the Pgvector package.
/// </summary>
[Category("Containers")]
public class JsonVectorCodeBothEnginesTests
{
    private const string Schema = """
        CREATE TABLE dbo.Doc (Id int NOT NULL PRIMARY KEY, Body json NULL, Embedding vector(3) NULL);
        GO
        """;

    private const string CSharp = """
        using System;
        using System.Data;
        using System.Data.SqlTypes;
        using System.Globalization;
        using System.Text;
        using System.Text.Json;
        using Microsoft.Data;
        using Microsoft.Data.SqlClient;
        using Microsoft.Data.SqlTypes;

        public static class Sample
        {
            public static string Run(string connectionString)
            {
                CultureInfo.CurrentCulture = CultureInfo.InvariantCulture;
                var output = new StringBuilder();
                using var connection = new SqlConnection(connectionString);
                connection.Open();

                const string Insert = "INSERT INTO dbo.Doc (Id, Body, Embedding) VALUES (@Id, @Body, @Embedding)";
                using (var insert = new SqlCommand(Insert, connection))
                {
                    insert.Parameters.AddWithValue("@Id", 1);
                    insert.Parameters.Add(new SqlParameter("@Body", SqlDbTypeExtensions.Json) { Value = new SqlJson("{\"a\":[1,2,{\"b\":null}]}") });
                    insert.Parameters.Add(new SqlParameter("@Embedding", SqlDbType.Vector) { Value = new SqlVector<float>(new float[] { 1f, 2.5f, -3f }) });
                    insert.ExecuteNonQuery();
                }
                using (var insert = new SqlCommand(Insert, connection))
                {
                    insert.Parameters.AddWithValue("@Id", 2);
                    insert.Parameters.AddWithValue("@Body", new SqlJson(JsonDocument.Parse("[\"x\", 1.5, true]")));
                    insert.Parameters.AddWithValue("@Embedding", new SqlVector<float>(new float[] { 4f, 6.5f, -3f }));
                    insert.ExecuteNonQuery();
                }
                using (var insert = new SqlCommand(Insert, connection))
                {
                    insert.Parameters.AddWithValue("@Id", 3);
                    insert.Parameters.Add("@Body", SqlDbTypeExtensions.Json).Value = SqlJson.Null;
                    insert.Parameters.Add("@Embedding", SqlDbTypeExtensions.Vector).Value = SqlVector<float>.CreateNull(3);
                    insert.ExecuteNonQuery();
                }

                using (var select = new SqlCommand("SELECT Id, Body, VECTOR_DISTANCE('euclidean', Embedding, CAST('[1,2.5,-3]' AS vector(3))), VECTORPROPERTY(Embedding, 'Dimensions') FROM dbo.Doc ORDER BY Id", connection))
                using (var r = select.ExecuteReader())
                    while (r.Read())
                    {
                        SqlJson body = r.GetSqlJson(1);
                        object value = r.GetSqlValue(1);
                        output.Append(r.GetInt32(0)).Append('|').Append(body.IsNull ? "Null" : Compact(body.Value)).Append('|')
                            .Append(body.ToString() is null ? "null" : "text").Append('|').Append(((INullable)value).IsNull).Append('|')
                            .Append(r.IsDBNull(2) ? "Null" : r.GetDouble(2).ToString("R", CultureInfo.InvariantCulture)).Append('|')
                            .Append(r.IsDBNull(3) ? "Null" : Convert.ToInt32(r.GetValue(3), CultureInfo.InvariantCulture).ToString(CultureInfo.InvariantCulture)).Append(';');
                    }

                using (var near = new SqlCommand("SELECT Id FROM dbo.Doc WHERE VECTOR_DISTANCE('euclidean', Embedding, CAST(@Query AS vector(3))) < 1 ORDER BY Id", connection))
                {
                    near.Parameters.Add(new SqlParameter("@Query", SqlDbType.Vector) { Value = new SqlVector<float>(new float[] { 4f, 6f, -3f }) });
                    output.Append("near ").Append(near.ExecuteScalar()).Append(';');
                }
                using (var near = new SqlCommand("SELECT Id FROM dbo.Doc WHERE VECTOR_DISTANCE('euclidean', Embedding, @Query) < 1 ORDER BY Id", connection))
                {
                    near.Parameters.Add("@Query", SqlDbTypeExtensions.Vector).Value = new SqlVector<float>(new float[] { 1f, 2f, -3f });
                    output.Append("near without cast ").Append(near.ExecuteScalar()).Append(';');
                }
                using (var near = new SqlCommand("SELECT COUNT(*) FROM dbo.Doc WHERE VECTOR_DISTANCE('cosine', Embedding, @Query) < 0.01", connection))
                {
                    near.Parameters.AddWithValue("@Query", new SqlVector<float>(new float[] { 2f, 5f, -6f }));
                    output.Append("parallel ").Append(near.ExecuteScalar()).Append(';');
                }
                using (var near = new SqlCommand("SELECT COUNT(*) FROM dbo.Doc WHERE VECTOR_DISTANCE('euclidean', Embedding, @Query) < 1", connection))
                {
                    var query = new SqlParameter { ParameterName = "@Query" };
                    query.SqlDbType = SqlDbType.Vector;
                    query.Value = new SqlVector<float>(new float[] { 4f, 6.5f, -2.5f });
                    near.Parameters.Add(query);
                    output.Append("set type ").Append(near.ExecuteScalar()).Append(';');
                }

                using (var select = new SqlCommand("SELECT Id, Embedding FROM dbo.Doc ORDER BY Id", connection))
                using (var r = select.ExecuteReader())
                    while (r.Read())
                    {
                        SqlVector<float> vector = r.GetSqlVector<float>(1);
                        object value = r.GetSqlValue(1);
                        output.Append('v').Append(r.GetInt32(0)).Append(' ')
                            .Append(vector.IsNull ? "Null" : string.Join(",", vector.Memory.ToArray()) + " " + vector.Length).Append(' ')
                            .Append(value is SqlVector<float> sqlValue ? (sqlValue.IsNull ? "Null" : string.Join(",", sqlValue.Memory.ToArray())) : value.GetType().Name).Append(';');
                    }

                var empty = SqlVector<float>.CreateNull(3);
                output.Append("null vector ").Append(empty.IsNull).Append(' ').Append(empty.Length).Append(' ').Append(SqlVector<float>.Null is null).Append(';');
                try
                {
                    _ = new SqlJson("{bad");
                }
                catch (JsonException)
                {
                    output.Append("bad json;");
                }
                try
                {
                    _ = SqlJson.Null.Value;
                }
                catch (SqlNullValueException)
                {
                    output.Append("null value;");
                }
                return output.ToString();
            }

            // jsonb writes its own spacing; key order is the same here (one key).
            private static string Compact(string json) => JsonSerializer.Serialize(JsonDocument.Parse(json).RootElement);
        }
        """;

    private const string VisualBasic = """
        Imports System
        Imports System.Data
        Imports System.Text
        Imports Microsoft.Data
        Imports Microsoft.Data.SqlClient
        Imports Microsoft.Data.SqlTypes

        Public Module Sample
            Public Function Run(connectionString As String) As String
                Dim output As New StringBuilder()
                Using connection As New SqlConnection(connectionString)
                    connection.Open()
                    Using insert As New SqlCommand("INSERT INTO dbo.Doc (Id, Body, Embedding) VALUES (@Id, @Body, @Embedding)", connection)
                        insert.Parameters.AddWithValue("@Id", 1)
                        insert.Parameters.Add(New SqlParameter("@Body", SqlDbTypeExtensions.Json) With {.Value = New SqlJson("[1]")})
                        insert.Parameters.Add(New SqlParameter("@Embedding", SqlDbType.Vector) With {.Value = New SqlVector(Of Single)(New Single() {1, 2, 2})})
                        insert.ExecuteNonQuery()
                    End Using
                    Using read As New SqlCommand("SELECT Body, VECTOR_NORM(Embedding, 'norm2') FROM dbo.Doc", connection)
                        Using reader = read.ExecuteReader()
                            While reader.Read()
                                Dim body As SqlJson = reader.GetSqlJson(0)
                                output.Append(body.Value).Append("|").Append(reader.GetDouble(1)).Append(";")
                            End While
                        End Using
                    End Using
                    Using near As New SqlCommand("SELECT COUNT(*) FROM dbo.Doc WHERE VECTOR_DISTANCE('euclidean', Embedding, @Query) < 1", connection)
                        near.Parameters.Add("@Query", SqlDbType.Vector).Value = New SqlVector(Of Single)(New Single() {1, 2, 2.5F})
                        output.Append(near.ExecuteScalar()).Append(";")
                    End Using
                    Using read As New SqlCommand("SELECT Embedding FROM dbo.Doc", connection)
                        Using reader = read.ExecuteReader()
                            While reader.Read()
                                Dim vector = reader.GetSqlVector(Of Single)(0)
                                output.Append(String.Join(",", vector.Memory.ToArray())).Append("|").Append(vector.Length).Append(";")
                            End While
                        End Using
                    End Using
                End Using
                Dim empty = SqlVector(Of Single).CreateNull(2)
                output.Append(empty.IsNull).Append(" ").Append(empty.Length)
                Return output.ToString()
            End Function
        End Module
        """;

    private const string Expected =
        "1|{\"a\":[1,2,{\"b\":null}]}|text|False|0|3;"
        + "2|[\"x\",1.5,true]|text|False|5|3;"
        + "3|Null|null|True|Null|Null;"
        + "near 2;near without cast 1;parallel 1;set type 1;"
        + "v1 1,2.5,-3 3 1,2.5,-3;v2 4,6.5,-3 3 4,6.5,-3;v3 Null Null;"
        + "null vector True 3 True;bad json;null value;";

    [TestCase(CSharp, "Sample.cs", Expected)]
    [TestCase(VisualBasic, "Sample.vb", "[1]|3;1;1,2,2|3;True 2")]
    public async Task SameOutputAfterConvertingDatabaseAndCode(string program, string file, string expected)
    {
        var options = new ConversionOptions { TargetVersion = Engines.TargetVersion, Extensions = new HashSet<string> { PermittedExtensions.Vector } };
        await using var source = await SqlServerDatabase.CreateAsync(Schema, "jsonvector", await Engines.SqlServer2025Async());
        await using var target = await PostgresDatabase.CreateAsync("jsonvector", await Engines.PgVectorAsync());
        var db = (await SqlServerCatalogReader.ReadAsync(source.ConnectionString)).Database;
        var schema = SchemaConverter.Convert(db, options);
        var applied = await PgApplier.ApplyAsync(schema.Objects, target.ConnectionString);
        Assert.That(applied.Failed, Is.Zero, string.Join("\n", applied.Outcomes.Where(o => o.Status == ApplyStatus.Failed).Select(o => $"{o.TargetName}: {o.Message}")));

        var converted = new CodeConverter(new CodeConversionOptions(options, SemanticModel.Build(db))).ConvertFile(file, program);
        Assert.That(converted.Diagnostics.Where(d => d.Severity == Severity.Error), Is.Empty, string.Join("\n", converted.Diagnostics));
        Assert.That(converted.NewText, Does.Not.Contain("SqlClient").And.Not.Contain("Microsoft.Data").And.Contain("PostgresSqlJson"), converted.NewText);
        Assert.That(converted.Helpers, Does.Contain(CodeHelpers.SqlTypes).And.Contain(CodeHelpers.SqlVector));

        string language = file.EndsWith(".vb", StringComparison.Ordinal) ? "VB" : "C#";
        string before = SampleProgram.Run(program, language, source.ConnectionString);
        // Npgsql keeps a data source per connection string, made at its first Open with the type
        // mappings registered by then: the schema was applied over target.ConnectionString before
        // the converted program registered pgvector's plugin, as an application's own process would not.
        string sample = new NpgsqlConnectionStringBuilder(target.ConnectionString) { ApplicationName = "sample_" + language }.ConnectionString;
        string afterRun;
        try
        {
            afterRun = SampleProgram.Run([converted.NewText, .. converted.Helpers.Select(h => CodeHelpers.Source(h, language))], language, sample, typeof(Pgvector.Vector).Assembly);
        }
        finally
        {
            // The registration is global to the process: take it away so that each language's program registers it itself.
#pragma warning disable CS0618
            NpgsqlConnection.GlobalTypeMapper.Reset();
#pragma warning restore CS0618
        }
        Assert.Multiple(() =>
        {
            Assert.That(before, Is.EqualTo(expected));
            Assert.That(afterRun, Is.EqualTo(before), converted.NewText);
        });
    }
}
