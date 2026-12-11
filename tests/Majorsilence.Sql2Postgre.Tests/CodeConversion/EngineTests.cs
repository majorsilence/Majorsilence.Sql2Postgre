using Majorsilence.Sql2Postgre.Cli;
using Majorsilence.Sql2Postgre.CodeConversion;
using Majorsilence.Sql2Postgre.Model;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.Text;

namespace Majorsilence.Sql2Postgre.Tests.CodeConversion;

public class EngineTests
{
    private static CodeEdit E(int start, int length, string text) => new(new TextSpan(start, length), text, "test");

    [Test]
    public void EditsApplyToTheOriginalPositions()
    {
        Assert.Multiple(() =>
        {
            Assert.That(EditEngine.Apply("abcdef", [E(4, 2, "XY"), E(0, 1, "123")]), Is.EqualTo("123bcdXY"));
            Assert.That(EditEngine.Apply("abc", []), Is.EqualTo("abc"));
            // Touching edits and two inserts at one point (kept in the order given).
            Assert.That(EditEngine.Apply("abcd", [E(0, 2, "X"), E(2, 2, "Y")]), Is.EqualTo("XY"));
            Assert.That(EditEngine.Apply("ab", [E(1, 0, "1"), E(1, 0, "2")]), Is.EqualTo("a12b"));
        });
    }

    [Test]
    public void OverlappingEditsAreRefused()
    {
        Assert.Throws<OverlappingEditsException>(() => EditEngine.Apply("abcdef", [E(0, 3, "X"), E(2, 2, "Y")]));
        Assert.Throws<OverlappingEditsException>(() => EditEngine.Apply("abcdef", [E(1, 2, "X"), E(1, 2, "Y")]));
    }

    [TestCase("plain")]
    [TestCase("with \"quotes\" and \\ backslash")]
    [TestCase("two\nlines")]
    [TestCase("tab\tand \u0001 control")]
    public void CSharpLiteralsRoundTrip(string value)
    {
        string literal = CodeLanguages.CSharp.StringLiteral(value);
        var tree = CodeLanguages.CSharp.Parse($"class C {{ string s = {literal}; }}", "c.cs");
        var node = tree.GetRoot().DescendantNodes().First(n => CodeLanguages.CSharp.StringValue(n) is not null);
        Assert.That(CodeLanguages.CSharp.StringValue(node), Is.EqualTo(value), literal);
    }

    [TestCase("plain")]
    [TestCase("with \"quotes\"")]
    [TestCase("two\nlines")]
    public void VisualBasicLiteralsRoundTrip(string value)
    {
        string literal = CodeLanguages.VisualBasic.StringLiteral(value);
        var tree = CodeLanguages.VisualBasic.Parse($"Module M\n    Dim s As String = {literal}\nEnd Module\n", "m.vb");
        var node = tree.GetRoot().DescendantNodes().First(n => CodeLanguages.VisualBasic.StringValue(n) is not null);
        Assert.That(CodeLanguages.VisualBasic.StringValue(node), Is.EqualTo(value), literal);
    }

    [Test]
    public void CSharpLiteralsKeepTheirForm()
    {
        string source = "class C {\n    string a = @\"x\";\n    string b = \"\"\"\n        SELECT 1\n        \"\"\";\n    string c = \"\"\"one line\"\"\";\n}";
        var literals = CodeLanguages.CSharp.Parse(source, "c.cs").GetRoot().DescendantNodes()
            .Where(n => CodeLanguages.CSharp.StringValue(n) is not null).ToList();
        Assert.Multiple(() =>
        {
            Assert.That(CodeLanguages.CSharp.StringLiteral("say \"hi\"", literals[0]), Is.EqualTo("@\"say \"\"hi\"\"\""));
            Assert.That(CodeLanguages.CSharp.StringLiteral("SELECT 2\nFROM t", literals[1]), Is.EqualTo("\"\"\"\n        SELECT 2\n        FROM t\n        \"\"\""));
            Assert.That(CodeLanguages.CSharp.StringLiteral("two", literals[2]), Is.EqualTo("\"\"\"two\"\"\""));
            Assert.That(CodeLanguages.CSharp.StringLiteral("has \"\"\" inside", literals[2]), Is.EqualTo("\"\"\"\"has \"\"\" inside\"\"\"\""));
        });
    }

    [Test]
    public void ImportsAreRead()
    {
        var cs = CodeLanguages.CSharp.Parse("using System;\nusing Microsoft.Data.SqlClient;\nusing X = System.Text;\nclass C {}", "c.cs");
        var vb = CodeLanguages.VisualBasic.Parse("Imports System.Data.SqlClient\nModule M\nEnd Module\n", "m.vb");
        Assert.Multiple(() =>
        {
            Assert.That(CodeLanguages.CSharp.Imports(cs.GetRoot()), Is.EqualTo(new[] { "System", "Microsoft.Data.SqlClient" }));
            Assert.That(CodeLanguages.VisualBasic.Imports(vb.GetRoot()), Is.EqualTo(new[] { "System.Data.SqlClient" }));
        });
    }

    [Test]
    public void AFileNoRuleTouchesComesBackByteForByte()
    {
        string text = "// comment\r\nusing System;\r\n\r\nclass C\r\n{\r\n    void M() { }   \r\n}\r\n";
        var result = new CodeConverter(new CodeConversionOptions(new ConversionOptions())).ConvertFile("C.cs", text);
        Assert.Multiple(() =>
        {
            Assert.That(result.NewText, Is.EqualTo(text));
            Assert.That(result.Changed, Is.False);
            Assert.That(result.Status, Is.EqualTo(ObjectStatus.Converted));
        });
    }

    [Test]
    public void OverlappingRulesLeaveTheFileAndReportABug()
    {
        var rule = new Overlapping();
        var result = new CodeConverter(new CodeConversionOptions(new ConversionOptions()), [rule]).ConvertFile("C.cs", "class C { }");
        Assert.Multiple(() =>
        {
            Assert.That(result.NewText, Is.EqualTo("class C { }"));
            Assert.That(result.Diagnostics.Single().Code, Is.EqualTo(DiagnosticCodes.InternalError));
        });
    }

    private sealed class Overlapping : ICodeRule
    {
        public void Apply(CodeContext context)
        {
            context.Edit(new TextSpan(0, 5), "x", "one");
            context.Edit(new TextSpan(2, 5), "y", "two");
        }
    }

    [Test]
    public void InputsAreFoundFromAFolderAProjectAndASolution()
    {
        string dir = Path.Combine(TestContext.CurrentContext.WorkDirectory, $"code-{Guid.NewGuid():N}");
        Directory.CreateDirectory(Path.Combine(dir, "App", "obj"));
        Directory.CreateDirectory(Path.Combine(dir, "Lib"));
        File.WriteAllText(Path.Combine(dir, "App", "App.csproj"), "<Project Sdk=\"Microsoft.NET.Sdk\" />");
        File.WriteAllText(Path.Combine(dir, "App", "Program.cs"), "class P {}");
        File.WriteAllText(Path.Combine(dir, "App", "obj", "Generated.cs"), "class G {}");
        File.WriteAllText(Path.Combine(dir, "Lib", "Lib.vbproj"), "<Project Sdk=\"Microsoft.NET.Sdk\" />");
        File.WriteAllText(Path.Combine(dir, "Lib", "Data.vb"), "Module M\nEnd Module\n");
        File.WriteAllText(Path.Combine(dir, "All.slnx"), "<Solution><Project Path=\"App/App.csproj\" /><Project Path=\"Lib\\Lib.vbproj\" /></Solution>");
        File.WriteAllText(Path.Combine(dir, "All.sln"),
            "Project(\"{FAE04EC0-301F-11D3-BF4B-00C04F79EFBC}\") = \"App\", \"App\\App.csproj\", \"{1}\"\nEndProject\n");
        try
        {
            string Rel(CodeFile f) => f.RelativePath.Replace('\\', '/');
            Assert.Multiple(() =>
            {
                Assert.That(CodeInput.Discover(dir).Files.Select(Rel), Is.EqualTo(new[] { "App/App.csproj", "App/Program.cs", "Lib/Data.vb", "Lib/Lib.vbproj" }));
                Assert.That(CodeInput.Discover(Path.Combine(dir, "App", "App.csproj")).Files.Select(Rel), Is.EqualTo(new[] { "App.csproj", "Program.cs" }));
                Assert.That(CodeInput.Discover(Path.Combine(dir, "All.slnx")).Files.Select(Rel), Is.EqualTo(new[] { "App/App.csproj", "App/Program.cs", "Lib/Data.vb", "Lib/Lib.vbproj" }));
                Assert.That(CodeInput.Discover(Path.Combine(dir, "All.sln")).Files.Select(Rel), Is.EqualTo(new[] { "App/App.csproj", "App/Program.cs" }));
            });
        }
        finally
        {
            Directory.Delete(dir, recursive: true);
        }
    }

    [Test]
    public async Task CodeVerbMirrorsTheTreeAndKeepsTheEncoding()
    {
        string dir = Path.Combine(TestContext.CurrentContext.WorkDirectory, $"codeverb-{Guid.NewGuid():N}");
        Directory.CreateDirectory(Path.Combine(dir, "in", "Data"));
        byte[] withBom = [0xEF, 0xBB, 0xBF, .. System.Text.Encoding.UTF8.GetBytes("class Repo {}\n")];
        await File.WriteAllBytesAsync(Path.Combine(dir, "in", "Data", "Repo.cs"), withBom);
        var output = new StringWriter();
        int code = await new Sql2PgCli(output, new StringWriter()).InvokeAsync(["code", Path.Combine(dir, "in"), "--out", Path.Combine(dir, "out")]);
        try
        {
            Assert.Multiple(() =>
            {
                Assert.That(code, Is.EqualTo(ExitCodes.Success));
                Assert.That(File.ReadAllBytes(Path.Combine(dir, "out", "Data", "Repo.cs")), Is.EqualTo(withBom));
                Assert.That(output.ToString(), Does.Contain("1 file(s) read"));
            });
        }
        finally
        {
            Directory.Delete(dir, recursive: true);
        }
    }

    /// <summary>
    /// WP A.11: EF functions in one file register PostgresEfFunctions in the DbContext of another
    /// file of the project, and the mssql_compat helpers the code calls go to sql2pg-compat.sql.
    /// </summary>
    [Test]
    public async Task CodeVerbRegistersEfFunctionsAndWritesTheCompatHelpers()
    {
        string dir = Path.Combine(TestContext.CurrentContext.WorkDirectory, $"codeef-{Guid.NewGuid():N}");
        Directory.CreateDirectory(Path.Combine(dir, "in", "App"));
        await File.WriteAllTextAsync(Path.Combine(dir, "in", "App", "App.csproj"), "<Project Sdk=\"Microsoft.NET.Sdk\" />\n");
        await File.WriteAllTextAsync(Path.Combine(dir, "in", "App", "ShopContext.cs"),
            "using Microsoft.EntityFrameworkCore;\npublic sealed class ShopContext : DbContext\n{\n    protected override void OnModelCreating(ModelBuilder modelBuilder)\n    {\n    }\n}\n");
        await File.WriteAllTextAsync(Path.Combine(dir, "in", "App", "Reports.cs"),
            "using System;\nusing System.Linq;\nusing Microsoft.EntityFrameworkCore;\npublic static class Reports\n{\n"
            + "    public static int Late(IQueryable<DateTime> placed) => placed.Count(p => EF.Functions.DateDiffDay(p, DateTime.Now) > 2);\n}\n");
        await File.WriteAllTextAsync(Path.Combine(dir, "in", "App", "Repo.cs"),
            "using Microsoft.Data.SqlClient;\nclass Repo { SqlCommand Find(SqlConnection c) => new SqlCommand(\"SELECT CHARINDEX('a', 'cba', 2)\", c); }\n");
        var output = new StringWriter();
        await new Sql2PgCli(output, new StringWriter()).InvokeAsync(["code", Path.Combine(dir, "in"), "--out", Path.Combine(dir, "out")]);
        try
        {
            string compat = File.ReadAllText(Path.Combine(dir, "out", CodeHelpers.CompatScript));
            Assert.Multiple(() =>
            {
                Assert.That(File.ReadAllText(Path.Combine(dir, "out", "App", "ShopContext.cs")), Does.Contain("PostgresEfFunctions.Register(modelBuilder);"), output.ToString());
                Assert.That(File.ReadAllText(Path.Combine(dir, "out", "App", "Reports.cs")), Does.Contain("PostgresEfFunctions.DateDiff(\"day\", p, DateTime.Now)"));
                Assert.That(File.Exists(Path.Combine(dir, "out", "App", "PostgresEfFunctions.cs")), Is.True);
                Assert.That(compat, Does.Contain("CREATE SCHEMA IF NOT EXISTS mssql_compat;"));
                Assert.That(compat, Does.Contain("FUNCTION mssql_compat.datediff(").And.Contain("FUNCTION mssql_compat.charindex("));
                Assert.That(output.ToString(), Does.Contain("Wrote " + CodeHelpers.CompatScript));
            });
        }
        finally
        {
            Directory.Delete(dir, recursive: true);
        }
    }

    /// <summary>WP A.7: code that uses SqlBulkCopy gets PostgresBulkCopy, once, in its project's folder and language.</summary>
    [Test]
    public async Task CodeVerbAddsTheBulkCopyClassToTheProject()
    {
        string dir = Path.Combine(TestContext.CurrentContext.WorkDirectory, $"codebulk-{Guid.NewGuid():N}");
        Directory.CreateDirectory(Path.Combine(dir, "in", "App", "Data"));
        await File.WriteAllTextAsync(Path.Combine(dir, "in", "App", "App.csproj"), "<Project Sdk=\"Microsoft.NET.Sdk\" />\n");
        const string Loader = "using Microsoft.Data.SqlClient;\nclass Loader { void Load(SqlConnection c) { using var b = new SqlBulkCopy(c); } }\n";
        await File.WriteAllTextAsync(Path.Combine(dir, "in", "App", "Data", "Loader.cs"), Loader);
        await File.WriteAllTextAsync(Path.Combine(dir, "in", "App", "Data", "Loader2.cs"), Loader.Replace("Loader", "Loader2", StringComparison.Ordinal));
        var output = new StringWriter();
        int code = await new Sql2PgCli(output, new StringWriter()).InvokeAsync(["code", Path.Combine(dir, "in"), "--out", Path.Combine(dir, "out")]);
        try
        {
            Assert.Multiple(() =>
            {
                Assert.That(code, Is.EqualTo(ExitCodes.Success), output.ToString());
                Assert.That(File.ReadAllText(Path.Combine(dir, "out", "App", "PostgresBulkCopy.cs")), Is.EqualTo(CodeHelpers.Source(CodeHelpers.BulkCopy, "C#")));
                Assert.That(Directory.GetFiles(Path.Combine(dir, "out"), "PostgresBulkCopy.*", SearchOption.AllDirectories), Has.Length.EqualTo(1));
                Assert.That(File.ReadAllText(Path.Combine(dir, "out", "App", "Data", "Loader.cs")), Does.Contain("new PostgresBulkCopy(c)"));
                Assert.That(output.ToString(), Does.Contain("Added " + Path.Combine("App", "PostgresBulkCopy.cs")));
            });
        }
        finally
        {
            Directory.Delete(dir, recursive: true);
        }
    }

    [Test]
    public void BothLanguagesHaveTheBulkCopyClass() =>
        Assert.Multiple(() =>
        {
            Assert.That(CodeHelpers.Source(CodeHelpers.BulkCopy, "C#"), Does.Contain("public sealed class PostgresBulkCopy"));
            Assert.That(CodeHelpers.Source(CodeHelpers.BulkCopy, "VB"), Does.Contain("Public NotInheritable Class PostgresBulkCopy"));
        });

    /// <summary>WP A.8: the table-valued parameter class, in both languages; a file with two Structured parameters needs it once.</summary>
    [Test]
    public void TableValuedParametersAddTheTableValueClass()
    {
        const string Code = """
            using System.Data;
            using Microsoft.Data.SqlClient;
            class Calls
            {
                void Run(SqlCommand c, DataTable a, DataTable b)
                {
                    c.Parameters.Add("@A", SqlDbType.Structured).Value = a;
                    c.Parameters.Add(new SqlParameter("@B", SqlDbType.Structured) { Value = b });
                }
            }
            """;
        var result = new CodeConverter(new CodeConversionOptions(new ConversionOptions())).ConvertFile("Calls.cs", Code);
        Assert.Multiple(() =>
        {
            Assert.That(result.Helpers, Is.EqualTo(new[] { CodeHelpers.TableValue }));
            Assert.That(CodeHelpers.Source(CodeHelpers.TableValue, "C#"), Does.Contain("public static class PostgresTableValue"));
            Assert.That(CodeHelpers.Source(CodeHelpers.TableValue, "VB"), Does.Contain("Public Module PostgresTableValue"));
        });
    }

    [Test]
    public void DapperTableValuedParametersAddBothClasses()
    {
        const string Code = """
            using System.Data;
            using Dapper;
            class Calls
            {
                void Run(IDbConnection c, DataTable ids) => c.Execute("dbo.P", new { Ids = ids.AsTableValuedParameter("dbo.IdList") }, commandType: CommandType.StoredProcedure);
            }
            """;
        var result = new CodeConverter(new CodeConversionOptions(new ConversionOptions())).ConvertFile("Calls.cs", Code);
        Assert.Multiple(() =>
        {
            Assert.That(result.Helpers, Is.EquivalentTo(new[] { CodeHelpers.TableValue, CodeHelpers.DapperTableValue }));
            Assert.That(result.NewText, Does.Contain("new { Ids = PostgresDapperTableValue.From(ids) }"));
            Assert.That(CodeHelpers.Source(CodeHelpers.DapperTableValue, "C#"), Does.Contain("public static class PostgresDapperTableValue"));
            Assert.That(CodeHelpers.Source(CodeHelpers.DapperTableValue, "VB"), Does.Contain("Public Module PostgresDapperTableValue"));
        });
    }

    [Test]
    public void SqlDataRecordsAddTheDataRecordClassAndDropTheServerImport()
    {
        const string Code = """
            using System.Collections.Generic;
            using System.Data;
            using Microsoft.Data.SqlClient;
            using Microsoft.Data.SqlClient.Server;
            class Rows
            {
                IEnumerable<SqlDataRecord> Records()
                {
                    var record = new SqlDataRecord(new SqlMetaData("Id", SqlDbType.Int));
                    record.SetInt32(0, 1);
                    yield return record;
                }
            }
            """;
        var result = new CodeConverter(new CodeConversionOptions(new ConversionOptions())).ConvertFile("Rows.cs", Code);
        Assert.Multiple(() =>
        {
            Assert.That(result.Helpers, Is.EqualTo(new[] { CodeHelpers.DataRecord }));
            Assert.That(result.NewText, Does.Contain("IEnumerable<PostgresDataRecord>").And.Contain("new PostgresMetaData(\"Id\", NpgsqlDbType.Integer)").And.Not.Contain("SqlClient"));
            Assert.That(CodeHelpers.Source(CodeHelpers.DataRecord, "C#"), Does.Contain("public sealed class PostgresDataRecord").And.Contain("public sealed class PostgresMetaData"));
            Assert.That(CodeHelpers.Source(CodeHelpers.DataRecord, "VB"), Does.Contain("Public NotInheritable Class PostgresDataRecord"));
        });
    }

    [Test]
    public void SqlTypesGettersAddTheSqlTypesClass()
    {
        // A reader from elsewhere (no SqlClient import): the getter still needs the class.
        const string Getter = """
            using System.Data.SqlTypes;
            class Reads
            {
                SqlString Name(dynamic reader) => reader.GetSqlString(0);
            }
            """;
        // SqlTypes alone are .NET's own: nothing to add or report.
        const string TypesOnly = """
            using System.Data.SqlTypes;
            using Microsoft.Data.SqlClient;
            class Values
            {
                SqlInt32 Twice(SqlInt32 x) => x * 2;
            }
            """;
        var converter = new CodeConverter(new CodeConversionOptions(new ConversionOptions()));
        var getter = converter.ConvertFile("Reads.cs", Getter);
        var typesOnly = converter.ConvertFile("Values.cs", TypesOnly);
        Assert.Multiple(() =>
        {
            Assert.That(getter.Helpers, Is.EqualTo(new[] { CodeHelpers.SqlTypes }));
            Assert.That(getter.NewText, Is.EqualTo(Getter));
            Assert.That(typesOnly.Helpers, Is.Empty);
            Assert.That(typesOnly.Diagnostics, Is.Empty);
            Assert.That(CodeHelpers.Source(CodeHelpers.SqlTypes, "C#"), Does.Contain("public static partial class PostgresSqlTypes").And.Not.Contain("Pgvector"));
            Assert.That(CodeHelpers.Source(CodeHelpers.SqlTypes, "VB"), Does.Contain("Partial Public Module PostgresSqlTypes").And.Not.Contain("Pgvector"));
        });
    }

    /// <summary>
    /// WP A.18: vectors (a SqlVector, GetSqlVector, SqlDbType.Vector) add PostgresSqlTypes and its
    /// Pgvector part; json alone adds only PostgresSqlTypes.
    /// </summary>
    [TestCase("SqlVector<float> V(float[] x) => new SqlVector<float>(x);", true)]
    [TestCase("object V(SqlDataReader r) => r.GetSqlVector<float>(0);", true)]
    [TestCase("SqlParameter V() => new SqlParameter(\"@v\", SqlDbType.Vector);", true)]
    [TestCase("SqlJson V(string x) => new SqlJson(x);", false)]
    public void VectorsAddThePgvectorPart(string member, bool vectors)
    {
        string code = "using System.Data;\nusing Microsoft.Data.SqlClient;\nusing Microsoft.Data.SqlTypes;\nclass Vectors\n{\n    " + member + "\n}\n";
        var result = new CodeConverter(new CodeConversionOptions(new ConversionOptions())).ConvertFile("Vectors.cs", code);
        Assert.Multiple(() =>
        {
            Assert.That(result.Helpers, Is.EqualTo(vectors ? new[] { CodeHelpers.SqlTypes, CodeHelpers.SqlVector } : new[] { CodeHelpers.SqlTypes }));
            Assert.That(result.Diagnostics.Where(d => d.Severity == Severity.Error), Is.Empty);
            Assert.That(CodeHelpers.Source(CodeHelpers.SqlVector, "C#"), Does.Contain("[ModuleInitializer]").And.Contain("public static partial class PostgresSqlTypes"));
            Assert.That(CodeHelpers.Source(CodeHelpers.SqlVector, "VB"), Does.Contain("Partial Public Module PostgresSqlTypes").And.Contain("Public Sub UseVector()"));
        });
    }

    /// <summary>WP A.18: without the vector extension the columns are real[], which the plugin does not read: reported.</summary>
    [Test]
    public void VectorsWithoutTheVectorExtensionAreReported()
    {
        const string Code = "using Microsoft.Data.SqlClient;\nclass Reads { object V(SqlDataReader r) => r.GetSqlVector<float>(0); }\n";
        var result = new CodeConverter(new CodeConversionOptions(new ConversionOptions { Extensions = new HashSet<string>() })).ConvertFile("Reads.cs", Code);
        Assert.That(result.Diagnostics.Where(d => d.Severity == Severity.Error).Select(d => d.Code), Is.EqualTo(new[] { DiagnosticCodes.SqlTypes }));
    }

    /// <summary>
    /// WP A.18: a project whose code uses vectors gets the Pgvector package in its project file and
    /// in the Directory.Packages.props above it; another project in the input does not.
    /// </summary>
    [Test]
    public async Task CodeVerbAddsPgvectorToTheProjectsThatUseVectors()
    {
        string dir = Path.Combine(TestContext.CurrentContext.WorkDirectory, $"codevec-{Guid.NewGuid():N}");
        Directory.CreateDirectory(Path.Combine(dir, "in", "App", "Data"));
        Directory.CreateDirectory(Path.Combine(dir, "in", "Other"));
        Directory.CreateDirectory(Path.Combine(dir, "in", "Loose"));
        const string Project = "<Project Sdk=\"Microsoft.NET.Sdk\">\n  <ItemGroup>\n    <PackageReference Include=\"Microsoft.Data.SqlClient\" />\n  </ItemGroup>\n</Project>\n";
        await File.WriteAllTextAsync(Path.Combine(dir, "in", "Directory.Packages.props"),
            "<Project>\n  <ItemGroup>\n    <PackageVersion Include=\"Microsoft.Data.SqlClient\" Version=\"7.1.2\" />\n  </ItemGroup>\n</Project>\n");
        await File.WriteAllTextAsync(Path.Combine(dir, "in", "App", "App.csproj"), Project);
        await File.WriteAllTextAsync(Path.Combine(dir, "in", "Other", "Other.csproj"), Project);
        const string Reads = "using Microsoft.Data.SqlClient;\nclass Reads { object V(SqlDataReader r) => r.GetSqlVector<float>(0); }\n";
        await File.WriteAllTextAsync(Path.Combine(dir, "in", "App", "Data", "Reads.cs"), Reads);
        await File.WriteAllTextAsync(Path.Combine(dir, "in", "Other", "Plain.cs"), "using Microsoft.Data.SqlClient;\nclass Plain { SqlConnection C() => new SqlConnection(); }\n");
        await File.WriteAllTextAsync(Path.Combine(dir, "in", "Loose", "Reads.cs"), Reads);
        var output = new StringWriter();
        int code = await new Sql2PgCli(output, new StringWriter()).InvokeAsync(["code", Path.Combine(dir, "in"), "--out", Path.Combine(dir, "out")]);
        try
        {
            Assert.Multiple(() =>
            {
                Assert.That(code, Is.EqualTo(ExitCodes.Success), output.ToString());
                Assert.That(File.ReadAllText(Path.Combine(dir, "out", "App", "App.csproj")), Does.Contain("<PackageReference Include=\"Pgvector\" />"));
                Assert.That(File.ReadAllText(Path.Combine(dir, "out", "Other", "Other.csproj")), Does.Not.Contain("Pgvector"));
                Assert.That(File.ReadAllText(Path.Combine(dir, "out", "Directory.Packages.props")), Does.Contain("<PackageVersion Include=\"Pgvector\" Version=\"0.3.2\" />"));
                Assert.That(File.Exists(Path.Combine(dir, "out", "App", "PostgresSqlVector.cs")), Is.True);
                Assert.That(File.Exists(Path.Combine(dir, "out", "App", "PostgresSqlTypes.cs")), Is.True);
                Assert.That(File.Exists(Path.Combine(dir, "out", "Other", "PostgresSqlVector.cs")), Is.False);
                Assert.That(output.ToString(), Does.Contain("Added the Pgvector package to " + Path.Combine("App", "App.csproj")));
                Assert.That(output.ToString(), Does.Contain("The code in the input uses vectors: add the Pgvector package"));
            });
        }
        finally
        {
            Directory.Delete(dir, recursive: true);
        }
    }

    /// <summary>
    /// WP A.19: an entity with a vector property in one project makes the contexts and UseNpgsql
    /// calls of the projects that refer to it map vectors, with Pgvector.EntityFrameworkCore; an
    /// unrelated project's context is left alone. A Dapper project with vectors gets the handler,
    /// and every VB file of it that makes a connection registers the plugin.
    /// </summary>
    [Test]
    public async Task CodeVerbMapsVectorsWhereTheModelIsUsed()
    {
        string dir = Path.Combine(TestContext.CurrentContext.WorkDirectory, $"codeefvec-{Guid.NewGuid():N}");
        async Task Write(string path, string text)
        {
            string full = Path.Combine(dir, "in", path);
            Directory.CreateDirectory(Path.GetDirectoryName(full)!);
            await File.WriteAllTextAsync(full, text);
        }
        static string Project(string package, string? reference = null) =>
            "<Project Sdk=\"Microsoft.NET.Sdk\">\n  <ItemGroup>\n    <PackageReference Include=\"" + package + "\" Version=\"10.0.1\" />\n"
            + (reference is null ? "" : $"    <ProjectReference Include=\"..\\{reference}\\{reference}.csproj\" />\n") + "  </ItemGroup>\n</Project>\n";
        static string Context(string name) =>
            "using Microsoft.EntityFrameworkCore;\npublic class " + name + " : DbContext\n{\n    protected override void OnConfiguring(DbContextOptionsBuilder o) => o.UseSqlServer(\"Server=.;Database=Shop;Integrated Security=true\");\n}\n";

        await Write("Domain/Domain.csproj", Project("Microsoft.Data.SqlClient"));
        await Write("Domain/Doc.cs", "using Microsoft.Data.SqlTypes;\npublic class Doc { public SqlVector<float>? Embedding { get; set; } }\n");
        await Write("Data/Data.csproj", Project("Microsoft.EntityFrameworkCore.SqlServer", "Domain"));
        await Write("Data/DocContext.cs", Context("DocContext"));
        await Write("Other/Other.csproj", Project("Microsoft.EntityFrameworkCore.SqlServer"));
        await Write("Other/OtherContext.cs", Context("OtherContext"));
        await Write("Reports/Reports.vbproj", Project("Microsoft.Data.SqlClient"));
        await Write("Reports/Rows.vb", "Imports Microsoft.Data.SqlTypes\nPublic Class Row\n    Public Property Embedding As SqlVector(Of Single)?\nEnd Class\n");
        await Write("Reports/Queries.vb", "Imports Dapper\nImports Microsoft.Data.SqlClient\nModule Queries\n    Function All(cs As String) As Object\n        Using c = New SqlConnection(cs)\n            Return c.Query(Of Row)(\"SELECT Embedding FROM dbo.Doc\")\n        End Using\n    End Function\nEnd Module\n");

        var output = new StringWriter();
        int code = await new Sql2PgCli(output, new StringWriter()).InvokeAsync(["code", Path.Combine(dir, "in"), "--out", Path.Combine(dir, "out")]);
        string Out(string path) => File.ReadAllText(Path.Combine(dir, "out", path));
        bool Exists(string path) => File.Exists(Path.Combine(dir, "out", path));
        try
        {
            Assert.Multiple(() =>
            {
                Assert.That(code, Is.EqualTo(ExitCodes.Success), output.ToString());
                Assert.That(Out("Data/DocContext.cs"), Does.Contain("npgsql => npgsql.UseVector()").And.Contain("HaveConversion<PostgresVectorConverter>()"));
                Assert.That(Out("Data/Data.csproj"), Does.Contain("<PackageReference Include=\"Pgvector.EntityFrameworkCore\" Version=\"0.3.0\" />"));
                Assert.That(Exists("Data/PostgresEfVector.cs"), Is.True);
                // The entity's project has the vector type; the context's refers to it and gets no copy.
                Assert.That(Exists("Domain/PostgresSqlVector.cs"), Is.True);
                Assert.That(Exists("Data/PostgresSqlVector.cs"), Is.False);
                Assert.That(Out("Domain/Domain.csproj"), Does.Contain("Include=\"Pgvector\""));
                Assert.That(Out("Other/OtherContext.cs"), Does.Not.Contain("UseVector").And.Not.Contain("PostgresVectorConverter"));
                Assert.That(Out("Other/Other.csproj"), Does.Not.Contain("Pgvector"));
                Assert.That(Exists("Reports/PostgresDapperVector.vb"), Is.True);
                Assert.That(Exists("Domain/PostgresDapperVector.cs"), Is.False);
                Assert.That(Out("Reports/Queries.vb"), Does.Contain("PostgresSqlTypes.UseVector()"));
            });
        }
        finally
        {
            Directory.Delete(dir, recursive: true);
        }
    }

    /// <summary>WP A.16: the configuration EF.Functions.Contains searches with, from the source's full-text indexes.</summary>
    [TestCase("d.Body", "\"german\"")]
    [TestCase("EF.Property<string>(d, \"Summary\")", "\"english\"")]
    [TestCase("d.Note", null)]       // not an indexed column's name, and the indexes disagree
    [TestCase("d.Title", null)]      // two tables' Title columns disagree
    [TestCase("d.Details", null)]    // xml: the index is over its text
    public void FullTextSearchUsesTheIndexesConfiguration(string column, string? config)
    {
        var database = Majorsilence.Sql2Postgre.SqlServer.SqlServerScriptReader.Read([("schema.sql", """
            CREATE TABLE dbo.Doc (Id int NOT NULL CONSTRAINT PK_Doc PRIMARY KEY, Title nvarchar(100) NULL, Body nvarchar(max) NULL, Summary nvarchar(max) NULL, Details xml NULL);
            CREATE TABLE dbo.Note (Id int NOT NULL CONSTRAINT PK_Note PRIMARY KEY, Title nvarchar(100) NULL);
            GO
            CREATE FULLTEXT INDEX ON dbo.Doc (Title LANGUAGE 1033, Body LANGUAGE 1031, Summary LANGUAGE 1033, Details LANGUAGE 1033) KEY INDEX PK_Doc;
            CREATE FULLTEXT INDEX ON dbo.Note (Title LANGUAGE 1036) KEY INDEX PK_Note;
            """)]).Database;
        var options = new CodeConversionOptions(new ConversionOptions(), Majorsilence.Sql2Postgre.Translation.Semantics.SemanticModel.Build(database));

        var result = new CodeConverter(options).ConvertFile("a.cs",
            $"using System.Linq;\nusing Microsoft.EntityFrameworkCore;\nclass C {{ int F(DbContext db) => db.Set<Doc>().Count(d => EF.Functions.Contains({column}, \"x\")); }}\n");

        if (config is null)
            Assert.That(result.NewText, Does.Contain("EF.Functions.Contains("));
        else
            Assert.That(result.NewText, Does.Contain($"EF.Functions.ToTsVector({config}, {column}).Matches(PostgresEfFunctions.ContainsQuery({config}, \"x\"))"));
        Assert.That(result.Diagnostics.Count(d => d.Code == DiagnosticCodes.EfSqlServerFunction && d.Severity == (config is null ? Severity.Error : Severity.Warning)), Is.EqualTo(1));
        Assert.That(result.CompatFunctions, config is null ? Is.Empty : Is.EqualTo(new[] { "contains_query" }));
    }

    [Test]
    public async Task CodeVerbNeedsOutOrInPlace()
    {
        var error = new StringWriter();
        int code = await new Sql2PgCli(new StringWriter(), error).InvokeAsync(["code", "."]);
        Assert.That(code, Is.EqualTo(ExitCodes.UsageError), error.ToString());
    }
}
