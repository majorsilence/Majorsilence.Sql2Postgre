using Majorsilence.Sql2Postgre.Model;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.Text;
using CS = Microsoft.CodeAnalysis.CSharp;
using CSS = Microsoft.CodeAnalysis.CSharp.Syntax;
using VB = Microsoft.CodeAnalysis.VisualBasic;
using VBS = Microsoft.CodeAnalysis.VisualBasic.Syntax;

namespace Majorsilence.Sql2Postgre.CodeConversion.Rules;

/// <summary>
/// ADO.NET on SqlClient to Npgsql, in files that import <c>Microsoft.Data.SqlClient</c> or
/// <c>System.Data.SqlClient</c> (or name them in full):
/// <list type="bullet">
/// <item>namespaces and types;</item>
/// <item><c>SqlDbType.X</c> → <c>NpgsqlDbType.Y</c>;</item>
/// <item>error numbers compared on a caught SqlException → SQLSTATEs;</item>
/// <item>connection string literals;</item>
/// <item>reports for what has no Npgsql counterpart.</item>
/// </list>
/// </summary>
public sealed class AdoNetRule : ICodeRule
{
    public void Apply(CodeContext context)
    {
        ConnectionStringLiterals(context);
        switch (context.Root)
        {
            case CSS.CompilationUnitSyntax cs:
                new CSharp(context).Run(cs);
                break;
            case VBS.CompilationUnitSyntax vb:
                new VisualBasic(context).Run(vb);
                break;
        }
    }

    /// <summary>Any string literal that is a SQL Server connection string (a server key and a database or credential key).</summary>
    private static void ConnectionStringLiterals(CodeContext context)
    {
        foreach (var node in context.Root.DescendantNodes())
        {
            if (context.Language.StringValue(node) is not { } value || !ConnectionStrings.Looks(value))
                continue;
            var notes = new List<ConnectionStringNote>();
            if (ConnectionStrings.Convert(value, notes) is not { } converted)
                continue;
            context.Edit(node, context.Language.StringLiteral(converted, node), "connection string");
            foreach (var n in notes)
                context.Report(n.Code, n.Severity, node, n.Message);
        }
    }

    private static string NewLine(CodeContext c) => c.Text.ToString().Contains("\r\n", StringComparison.Ordinal) ? "\r\n" : "\n";

    /// <summary>The state the two language walkers share: which tokens are already rewritten, and what to report once.</summary>
    private abstract class Walker(CodeContext context)
    {
        protected CodeContext C { get; } = context;
        protected readonly List<TextSpan> Consumed = [];
        protected bool Imported { get; } = context.Imports.Any(i => AdoNetMap.IsSqlClient(i) || AdoNetMap.IsServer(i));
        protected bool UsesDbType;
        private bool _exceptionReported;

        protected bool IsConsumed(TextSpan span) => Consumed.Any(c => c.Contains(span));

        protected void Consume(SyntaxNode node, string replacement, string reason)
        {
            C.Edit(node, replacement, reason);
            Consumed.Add(node.Span);
        }

        /// <summary>Removes a statement or directive with its line, unless a comment goes with it.</summary>
        protected void RemoveLine(SyntaxNode node, string reason)
        {
            bool plain = node.GetLeadingTrivia().All(t => t.RawKind == 0 || string.IsNullOrWhiteSpace(t.ToString()));
            C.Edit(plain ? node.FullSpan : node.Span, "", reason);
            Consumed.Add(node.Span);
        }

        protected void ReportException(SyntaxNodeOrToken at)
        {
            if (_exceptionReported)
                return;
            _exceptionReported = true;
            C.Report(DiagnosticCodes.SqlExceptionToNpgsql, Severity.Warning, at,
                "SqlException becomes NpgsqlException: errors are identified by SqlState (a SQLSTATE such as 23505), not Number, and PostgreSQL's messages differ.");
        }

        /// <summary>A type name used in code: renamed, or reported when it has no counterpart.</summary>
        protected void TypeName(SyntaxToken identifier)
        {
            string name = identifier.ValueText;
            if (AdoNetMap.Types.TryGetValue(name, out var npgsql))
            {
                C.Edit(identifier, npgsql, $"{name} → {npgsql}");
                if (name == "SqlException")
                    ReportException(identifier);
            }
            else if (name == "SqlDbType")
            {
                C.Edit(identifier, "NpgsqlDbType", "SqlDbType → NpgsqlDbType");
                UsesDbType = true;
            }
            else if (AdoNetMap.BulkCopyTypes.TryGetValue(name, out var bulk))
            {
                C.Edit(identifier, bulk, $"{name} → {bulk}");
                if (C.Helpers.Add(CodeHelpers.BulkCopy))
                    C.Report(DiagnosticCodes.SqlBulkCopy, Severity.Warning, identifier,
                        $"SqlBulkCopy becomes PostgresBulkCopy, a class the converter adds to the project ({CodeHelpers.FileName(CodeHelpers.BulkCopy, C.Language.Name)}) "
                        + "with the same members over Npgsql's binary COPY. Unlike SqlBulkCopy, COPY checks constraints and fires triggers whatever the options say, "
                        + "and writes NULL as NULL where SqlBulkCopy without KeepNulls writes the column's default.");
            }
            else if (AdoNetMap.SqlTypesTypes.TryGetValue(name, out var sqlType))
            {
                C.Edit(identifier, sqlType, $"{name} → {sqlType}");
                SqlTypesRenamed = true;
                if (!_sqlTypesTypesReported)
                {
                    _sqlTypesTypesReported = true;
                    C.Helpers.Add(CodeHelpers.SqlTypes);
                    C.Report(DiagnosticCodes.SqlTypes, Severity.Warning, identifier,
                        $"SqlJson and SqlVector become PostgresSqlJson and PostgresSqlVector, classes the converter adds to the project ({CodeHelpers.FileName(CodeHelpers.SqlTypes, C.Language.Name)}, "
                        + $"and {CodeHelpers.FileName(CodeHelpers.SqlVector, C.Language.Name)} for vectors) with the same members. A json column is jsonb, whose text has its own spacing and key order.");
                }
                if (name == "SqlVector")
                    Vectors(identifier);
            }
            else if (AdoNetMap.RecordTypes.TryGetValue(name, out var record))
            {
                C.Edit(identifier, record, $"{name} → {record}");
                if (C.Helpers.Add(CodeHelpers.DataRecord))
                    C.Report(DiagnosticCodes.TableValuedParameter, Severity.Warning, identifier,
                        $"SqlDataRecord and SqlMetaData become PostgresDataRecord and PostgresMetaData, classes the converter adds to the project ({CodeHelpers.FileName(CodeHelpers.DataRecord, C.Language.Name)}) "
                        + "with the same constructors and Set… methods; the rows of the table-valued parameter go to the routine as text (PostgresTableValue.From). "
                        + "An empty sequence is an empty table, where SqlClient refuses it; values are not checked against their column's type; "
                        + "SqlMetaData's other members (InferFromValue, Adjust, collation options) do not exist.");
            }
            else if (AdoNetMap.Unsupported.TryGetValue(name, out var why))
                C.Report(why.Code, Severity.Error, identifier, why.Why);
        }

        /// <summary>A member name (<c>x.Name</c>): SqlDbType and SqlValue properties, members with no counterpart.</summary>
        /// <param name="assigned">The member is set (<c>x.Name = …</c>, or in an initializer).</param>
        protected void MemberName(SyntaxToken identifier, bool assigned)
        {
            string name = identifier.ValueText;
            if (name.Equals("SqlDbType", C.Language.Name == "VB" ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal) && assigned && IsVectorDbType(AssignedValue(identifier)))
                C.Edit(identifier, "DbType", "SqlParameter.SqlDbType = SqlDbType.Vector → NpgsqlParameter.DbType = DbType.Object");
            else if (name == "SqlDbType")
            {
                C.Edit(identifier, "NpgsqlDbType", "SqlParameter.SqlDbType → NpgsqlParameter.NpgsqlDbType");
                UsesDbType = true;
            }
            else if (name.Equals("SqlValue", C.Language.Name == "VB" ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal))
            {
                if (assigned)
                {
                    C.Edit(identifier, "Value", "SqlParameter.SqlValue → NpgsqlParameter.Value");
                    SqlValueSet = true;
                }
                else if (SqlValueRead(identifier) is { } read)
                {
                    // parameter.SqlValue → PostgresSqlTypes.SqlValue(parameter)
                    C.Helpers.Add(CodeHelpers.SqlTypes);
                    C.Edit(new TextSpan(read.Receiver.SpanStart, 0), CodeHelpers.SqlTypes + ".SqlValue(", "SqlParameter.SqlValue read as a SqlTypes value");
                    C.Edit(TextSpan.FromBounds(read.OperatorStart, identifier.Span.End), ")", "SqlParameter.SqlValue read as a SqlTypes value");
                    Consumed.Add(TextSpan.FromBounds(read.OperatorStart, identifier.Span.End));
                    C.Report(DiagnosticCodes.SqlTypes, Severity.Warning, identifier,
                        $"Reading SqlParameter.SqlValue becomes PostgresSqlTypes.SqlValue(parameter), from a class the converter adds to the project ({CodeHelpers.FileName(CodeHelpers.SqlTypes, C.Language.Name)}): "
                        + "the SqlTypes value for the parameter's value (int → SqlInt32, DateTime → SqlDateTime where it fits; a NULL from the parameter's DbType). "
                        + "A converted money is a SqlDecimal, not a SqlMoney, and a tinyint a SqlInt16.");
                }
                else
                    C.Report(DiagnosticCodes.SqlTypes, Severity.Error, identifier,
                        "SqlParameter.SqlValue has no Npgsql counterpart: read Value (a plain .NET value, or DBNull.Value) and make the SqlTypes value from it.");
            }
            else if (AdoNetMap.UnsupportedMembers.TryGetValue(name, out var why))
                C.Report(DiagnosticCodes.SqlClientOnly, Severity.Error, identifier, why);
        }

        /// <summary>The receiver and the dot of <c>receiver.SqlValue</c>, or null for any other shape (<c>receiver?.SqlValue</c>, a With block's <c>.SqlValue</c>).</summary>
        private static (SyntaxNode Receiver, int OperatorStart)? SqlValueRead(SyntaxToken identifier) => identifier.Parent?.Parent switch
        {
            CSS.MemberAccessExpressionSyntax m when m.Name.Identifier == identifier => (m.Expression, m.OperatorToken.SpanStart),
            VBS.MemberAccessExpressionSyntax { Expression: { } receiver } m when m.Name.Identifier == identifier => (receiver, m.OperatorToken.SpanStart),
            _ => null,
        };

        protected bool SqlValueSet;
        protected bool SqlTypesRenamed;
        private bool _sqlTypesTypesReported;
        private bool _gettersReported;
        private bool _valuesReported;

        /// <summary>The file uses System.Data.SqlTypes: imports or names it, calls a GetSql… getter, or sets SqlValue.</summary>
        protected bool UsesSqlTypes => _gettersReported || SqlValueSet || SqlTypesRenamed
                                        || C.Imports.Contains("System.Data.SqlTypes") || C.Imports.Contains("Microsoft.Data.SqlTypes")
                                        || C.Text.ToString().Contains("SqlTypes.", StringComparison.OrdinalIgnoreCase);

        /// <summary>
        /// SqlDataReader's <c>GetSql…</c> getters (WP A.9): the call stays as it is, and the
        /// PostgresSqlTypes class the converter adds gives any data reader the same getters as
        /// extension methods. A getter of a newer SqlClient type (GetSqlJson, …) stays reported.
        /// False when the member is not a getter.
        /// </summary>
        protected bool SqlTypesGetter(SyntaxToken identifier)
        {
            string name = identifier.ValueText;
            var comparison = C.Language.Name == "VB" ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal;
            if (!name.StartsWith("GetSql", comparison) || name.Length <= 6)
                return false;
            if (AdoNetMap.SqlTypesGetters.FirstOrDefault(g => g.Equals(name, comparison)) is { } getter)
            {
                C.Helpers.Add(CodeHelpers.SqlTypes);
                if (!_gettersReported)
                {
                    _gettersReported = true;
                    C.Report(DiagnosticCodes.SqlTypes, Severity.Warning, identifier,
                        $"{getter} is SqlDataReader's: PostgresSqlTypes, a class the converter adds to the project ({CodeHelpers.FileName(CodeHelpers.SqlTypes, C.Language.Name)}), "
                        + "gives any data reader the same GetSql… methods, so the calls stay as they are. A SqlString has the default culture and compare options, not the column's collation; "
                        + "a SqlDecimal the value's precision and scale, not the column's; GetSqlValue picks the type from the PostgreSQL column "
                        + "(a converted tinyint gives SqlInt16, a converted money SqlDecimal).");
                }
                return true;
            }
            if (name.Equals("GetSqlVector", comparison))
            {
                Vectors(identifier);
                return true;
            }
            if (!Imported || !char.IsUpper(name[6]))
                return false;
            C.Report(DiagnosticCodes.SqlTypes, Severity.Error, identifier,
                $"{name} returns a SqlClient value type Npgsql has no counterpart for: use the plain getter ({name.Replace("GetSql", "Get")}) and IsDBNull.");
            return true;
        }

        /// <summary>
        /// Parameter values in a file that uses SqlTypes, wrapped in <c>PostgresSqlTypes.Value(…)</c>
        /// (Npgsql writes no SqlTypes value). A value already wrapped as a table-valued parameter's
        /// rows, or inside rewritten code, is left alone.
        /// </summary>
        protected void SqlTypesParameterValues(IEnumerable<SyntaxNode> values)
        {
            if (!Imported || !UsesSqlTypes)
                return;
            foreach (var value in values)
            {
                if (IsConsumed(value.Span) || !_wrapped.Add(value.SpanStart))
                    continue;
                C.Helpers.Add(CodeHelpers.SqlTypes);
                C.Edit(new TextSpan(value.SpanStart, 0), CodeHelpers.SqlTypes + ".Value(", "a SqlTypes parameter value as the plain value SqlClient sends");
                C.Edit(new TextSpan(value.Span.End, 0), ")", "a SqlTypes parameter value as the plain value SqlClient sends");
                if (_valuesReported)
                    continue;
                _valuesReported = true;
                C.Report(DiagnosticCodes.SqlTypes, Severity.Info, value,
                    $"Npgsql writes no System.Data.SqlTypes value, so the parameter values in this file go through PostgresSqlTypes.Value(…) ({CodeHelpers.FileName(CodeHelpers.SqlTypes, C.Language.Name)}): "
                    + "a SqlTypes value becomes the plain value SqlClient sends (its Null DBNull.Value); other values pass unchanged.");
            }
        }

        /// <summary><c>SqlDbType.X</c>: the whole member access becomes <c>NpgsqlDbType.Y</c>.</summary>
        protected void DbTypeMember(SyntaxNode access, string member)
        {
            if (member == "Vector")
            {
                VectorDbType(access);
                return;
            }
            UsesDbType = true;
            if (AdoNetMap.DbTypes.TryGetValue(member, out var npgsql) && npgsql is not null)
                Consume(access, $"NpgsqlDbType.{npgsql}", $"SqlDbType.{member} → NpgsqlDbType.{npgsql}");
            else if (member == "Structured")
                Structured(access, StructuredSite(access));
            else
            {
                C.Report(DiagnosticCodes.SqlClientOnly, Severity.Error, access, $"SqlDbType.{member} has no NpgsqlDbType counterpart.");
                Consumed.Add(access.Span);
            }
        }

        /// <summary>
        /// <c>SqlDbType.Vector</c> (WP A.18): <c>DbType.Object</c>, so Npgsql takes the type from the
        /// value, pgvector's Vector (no NpgsqlDbType writes one). NpgsqlParameterCollection.Add takes
        /// no DbType, so <c>Parameters.Add(name, SqlDbType.Vector)</c> adds a new NpgsqlParameter; a
        /// <c>SqlDbType</c> property set to it becomes <c>DbType</c> (<see cref="MemberName"/>).
        /// </summary>
        private void VectorDbType(SyntaxNode access)
        {
            Vectors(access);
            Consume(access, (C.Imports.Contains("System.Data") ? "" : "System.Data.") + "DbType.Object", "SqlDbType.Vector → DbType.Object (the type from the value, pgvector's Vector)");
            if (ParametersAdd(access) is not var (first, last))
                return;
            C.Edit(new TextSpan(first.SpanStart, 0), (C.Language.Name == "VB" ? "New" : "new") + " NpgsqlParameter(", "Parameters.Add(name, SqlDbType.Vector) → Parameters.Add(new NpgsqlParameter(name, DbType.Object))");
            C.Edit(new TextSpan(last.Span.End, 0), ")", "Parameters.Add(name, SqlDbType.Vector) → Parameters.Add(new NpgsqlParameter(name, DbType.Object))");
        }

        /// <summary>The first and last arguments of <c>x.Add(name, SqlDbType.Vector, …)</c> when the type is an argument after the first, else null.</summary>
        private static (SyntaxNode First, SyntaxNode Last)? ParametersAdd(SyntaxNode access) => access.Parent switch
        {
            CSS.ArgumentSyntax { Parent: CSS.ArgumentListSyntax { Parent: CSS.InvocationExpressionSyntax { Expression: CSS.MemberAccessExpressionSyntax { Name.Identifier.ValueText: "Add" } } } list } argument
                when list.Arguments.IndexOf(argument) > 0 => (list.Arguments[0], list.Arguments[^1]),
            VBS.SimpleArgumentSyntax { Parent: VBS.ArgumentListSyntax { Parent: VBS.InvocationExpressionSyntax { Expression: VBS.MemberAccessExpressionSyntax { Name.Identifier.ValueText: var name } } } list } argument
                when name.Equals("Add", StringComparison.OrdinalIgnoreCase) && list.Arguments.IndexOf(argument) > 0 => (list.Arguments[0], list.Arguments[^1]),
            _ => null,
        };

        /// <summary><c>SqlDbType.Vector</c> or <c>SqlDbTypeExtensions.Vector</c>, perhaps with its namespace.</summary>
        protected bool IsVectorDbType(SyntaxNode? value) =>
            value is not null && System.Text.RegularExpressions.Regex.IsMatch(value.ToString().Trim(), @"^(?:(?:Microsoft|System)\.Data\.)?SqlDbType(?:Extensions)?\.Vector$",
                C.Language.Name == "VB" ? System.Text.RegularExpressions.RegexOptions.IgnoreCase : System.Text.RegularExpressions.RegexOptions.None);

        /// <summary>The value a member is set to (<c>x.Name = value</c>, or in an initializer), or null.</summary>
        private static SyntaxNode? AssignedValue(SyntaxToken identifier) => identifier.Parent switch
        {
            CSS.IdentifierNameSyntax { Parent: CSS.AssignmentExpressionSyntax a } id when a.Left == id => a.Right,
            CSS.IdentifierNameSyntax { Parent: CSS.MemberAccessExpressionSyntax { Parent: CSS.AssignmentExpressionSyntax a } m } when a.Left == m => a.Right,
            VBS.IdentifierNameSyntax { Parent: VBS.NamedFieldInitializerSyntax f } => f.Expression,
            VBS.IdentifierNameSyntax { Parent: VBS.MemberAccessExpressionSyntax { Parent: VBS.AssignmentStatementSyntax a } m } when a.Left == m => a.Right,
            _ => null,
        };

        private bool _vectorsReported;

        /// <summary>The file uses SqlClient's vectors (WP A.18).</summary>
        protected bool UsesVectors => C.Helpers.Contains(CodeHelpers.SqlVector);

        /// <summary>
        /// Vectors (SqlVector, GetSqlVector, SqlDbType.Vector), WP A.18: Npgsql reads and writes
        /// pgvector's vector only through the Pgvector package's plugin, so the file gets
        /// PostgresSqlTypes' part that uses it (<see cref="CodeHelpers.SqlVector"/>), and
        /// <c>sql2pg code</c> adds the package to the project file.
        /// </summary>
        protected void Vectors(SyntaxNodeOrToken at)
        {
            C.Helpers.Add(CodeHelpers.SqlTypes);
            C.Helpers.Add(CodeHelpers.SqlVector);
            if (_vectorsReported)
                return;
            _vectorsReported = true;
            if (!C.Options.Schema.AllowsExtension(PermittedExtensions.Vector))
            {
                C.Report(DiagnosticCodes.SqlTypes, Severity.Error, at,
                    "The database is converted without the vector (pgvector) extension, so its vector columns are real[], which pgvector's Npgsql plugin does not read or write: "
                    + "read them with GetFieldValue<float[]> and send a float[] (NpgsqlDbType.Array | NpgsqlDbType.Real), or convert the database with the vector extension.");
                return;
            }
            string registration = C.Language.Name == "VB"
                ? "PostgresSqlTypes.UseVector() registers the plugin, and must run before the first connection to the database is made (Npgsql binds a connection to its connection string's data source when it is made, and one made earlier never reads vectors). "
                  + "Visual Basic has no module initializers, so the converter calls it before each statement in this file that makes a connection: if one is made elsewhere first, call it once at startup (Sub Main)."
                : "A module initializer in it registers the plugin when the assembly loads, before the first connection is made (Npgsql binds a connection to its connection string's data source when it is made, and one made earlier never reads vectors).";
            C.Report(DiagnosticCodes.SqlTypes, Severity.Warning, at,
                $"Vectors are read and written through pgvector's Npgsql plugin: the {ProjectFiles.Pgvector} package, which sql2pg code adds to the project file (add it by hand where it does not convert one), "
                + $"and the part of PostgresSqlTypes that uses it, which the converter adds to the project ({CodeHelpers.FileName(CodeHelpers.SqlVector, C.Language.Name)}). {registration} "
                + "GetSqlVector and GetSqlValue give a PostgresSqlVector, but a NULL vector has Length 0 (PostgreSQL does not send the column's dimension); GetValue gives pgvector's Vector, not a SqlVector<float>. "
                + "SqlDbType.Vector becomes DbType.Object, so Npgsql takes the type from the value.");
        }

        /// <summary>A file that uses vectors and Dapper gets the type handler for them (WP A.19); the other files of its project are covered by it.</summary>
        protected void DapperVectors()
        {
            if (UsesVectors && C.Imports.Contains("Dapper"))
                C.Helpers.Add(CodeHelpers.DapperVector);
        }

        /// <summary>
        /// <c>reader.GetFieldValue&lt;SqlVector&lt;float&gt;&gt;(i)</c> → <c>reader.GetSqlVector&lt;float&gt;(i)</c>,
        /// <c>GetFieldValue&lt;SqlJson&gt;(i)</c> → <c>GetSqlJson(i)</c> (WP A.19): Npgsql knows
        /// neither class. <c>GetFieldValueAsync</c> is reported. Other calls are left alone.
        /// </summary>
        /// <param name="name">The generic method's name token.</param>
        /// <param name="argument">Its one type argument.</param>
        /// <param name="end">The end of the type argument list.</param>
        protected void FieldValue(SyntaxToken name, SyntaxNode argument, int end)
        {
            var comparison = C.Language.Name == "VB" ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal;
            bool async = name.ValueText.Equals("GetFieldValueAsync", comparison);
            if (!async && !name.ValueText.Equals("GetFieldValue", comparison))
                return;
            string type = argument.ToString();
            int at = type.LastIndexOf("SqlTypes.", comparison);
            if (at >= 0)
                type = type[(at + "SqlTypes.".Length)..];
            bool json = type.Equals("SqlJson", comparison);
            if (!json && !type.StartsWith("SqlVector", comparison))
                return;
            string getter = json ? "GetSqlJson" : "GetSqlVector";
            if (async)
            {
                C.Report(DiagnosticCodes.SqlTypes, Severity.Error, name,
                    $"{name.ValueText}<{type}> has no counterpart: call {getter}(i) after ReadAsync (the row is already buffered).");
                return;
            }
            string typeArguments = "";
            if (json)
            {
                C.Helpers.Add(CodeHelpers.SqlTypes);
                C.Report(DiagnosticCodes.SqlTypes, Severity.Warning, name,
                    $"GetFieldValue<SqlJson> becomes GetSqlJson, which PostgresSqlTypes ({CodeHelpers.FileName(CodeHelpers.SqlTypes, C.Language.Name)}) gives any data reader. A json column is jsonb, whose text has its own spacing and key order.");
            }
            else
            {
                int open = type.IndexOf(C.Language.Name == "VB" ? '(' : '<');
                if (open < 0)
                    return;
                typeArguments = type[open..];
                Vectors(name);
            }
            C.Edit(TextSpan.FromBounds(name.SpanStart, end), getter + typeArguments, $"GetFieldValue → {getter}");
            Consumed.Add(TextSpan.FromBounds(name.SpanStart, end));
        }

        /// <summary>
        /// Dapper's table-valued parameters (WP A.10, A.14, <see cref="DapperTableValues"/>):
        /// <c>rows.AsTableValuedParameter(…)</c> and a DataTable passed as a value become
        /// <c>PostgresDapperTableValue.From(rows)</c>, a parameter that adds itself as an
        /// NpgsqlParameter of <c>NpgsqlDbType.Unknown</c> holding the rows as text.
        /// </summary>
        protected void DapperTableValuedParameters(IEnumerable<DapperTableValues.Site> sites)
        {
            string files = $"{CodeHelpers.FileName(CodeHelpers.DapperTableValue, C.Language.Name)} and {CodeHelpers.FileName(CodeHelpers.TableValue, C.Language.Name)}";
            foreach (var site in sites)
            {
                if (site.Kind == DapperTableValues.Kind.Refused)
                {
                    C.Report(DiagnosticCodes.TableValuedParameter, Severity.Error, site.At, "Dapper table-valued parameter: " + site.Why);
                    continue;
                }
                var rows = site.Rows!;
                if (IsConsumed(rows.Span) || !_wrapped.Add(rows.SpanStart))
                    continue;
                C.Helpers.Add(CodeHelpers.TableValue);
                C.Helpers.Add(CodeHelpers.DapperTableValue);
                if (site.Head.Length > 0)
                {
                    // SqlMapper.AsTableValuedParameter(rows, …): the call's head becomes the new call.
                    C.Edit(site.Head, CodeHelpers.DapperTableValue + ".From(", "SqlMapper.AsTableValuedParameter → PostgresDapperTableValue.From");
                    Consumed.Add(site.Head);
                }
                else
                    C.Edit(new TextSpan(rows.SpanStart, 0), CodeHelpers.DapperTableValue + ".From(", "Dapper table-valued parameter rows as text of no type");
                if (site.Kind == DapperTableValues.Kind.Call)
                {
                    C.Edit(site.Tail, ")", "AsTableValuedParameter → PostgresDapperTableValue.From");
                    Consumed.Add(site.Tail);
                }
                else
                    C.Edit(new TextSpan(rows.Span.End, 0), ")", "Dapper table-valued parameter rows as text of no type");
                string what = site.Kind == DapperTableValues.Kind.Call
                    ? "Dapper's AsTableValuedParameter becomes PostgresDapperTableValue.From(…)"
                    : "A DataTable Dapper sends as a table-valued parameter is passed as PostgresDapperTableValue.From(…)";
                C.Report(DiagnosticCodes.TableValuedParameter, Severity.Warning, site.At,
                    $"{what}, from classes the converter adds to the project ({files}): a parameter that adds itself as an NpgsqlParameter of NpgsqlDbType.Unknown, "
                    + "with the rows as text, which PostgreSQL reads as the converted routine's array of the table type's composite type. Columns go by position, as SqlClient sends them; "
                    + "the table type's defaults, identity and keys are not applied, and the type name is not needed.");
            }
        }

        /// <summary>Where a Structured parameter's value and TypeName are set (<see cref="TableValuedParameters"/>).</summary>
        protected abstract TableValuedParameters.Site StructuredSite(SyntaxNode access);

        private readonly HashSet<int> _wrapped = [];
        private readonly HashSet<TextSpan> _removed = [];

        /// <summary>
        /// A table-valued parameter (WP A.8): <c>NpgsqlDbType.Unknown</c>, so Npgsql sends the value
        /// as text of no type and the server reads it as the routine's composite array; the value
        /// wrapped in <c>PostgresTableValue.From(…)</c>; <c>TypeName</c> removed.
        /// </summary>
        private void Structured(SyntaxNode access, TableValuedParameters.Site site)
        {
            Consume(access, "NpgsqlDbType.Unknown", "SqlDbType.Structured → NpgsqlDbType.Unknown (a table-valued parameter, sent as text)");
            C.Helpers.Add(CodeHelpers.TableValue);
            foreach (var value in site.Values)
            {
                if (!_wrapped.Add(value.SpanStart))
                    continue;
                C.Edit(new TextSpan(value.SpanStart, 0), CodeHelpers.TableValue + ".From(", "table-valued parameter rows as the text of a composite array");
                C.Edit(new TextSpan(value.Span.End, 0), ")", "table-valued parameter rows as the text of a composite array");
            }
            foreach (var (span, name) in site.TypeNames)
                if (_removed.Add(span))
                {
                    C.Edit(span, "", $"TypeName {name} removed");
                    Consumed.Add(span);
                }
            string file = CodeHelpers.FileName(CodeHelpers.TableValue, C.Language.Name);
            string typeName = site.TypeNames.Count == 0 ? ""
                : $" TypeName ({string.Join(", ", site.TypeNames.Select(t => t.Name).Distinct())}) is removed: NpgsqlParameter has none, and the routine's parameter gives the type.";
            if (site.Values.Count > 0)
                C.Report(DiagnosticCodes.TableValuedParameter, Severity.Warning, access,
                    $"SqlDbType.Structured (a table-valued parameter) becomes NpgsqlDbType.Unknown, and its value PostgresTableValue.From(…), a class the converter adds to the project ({file}): "
                    + "the rows go as text, which PostgreSQL reads as the converted routine's array of the table type's composite type. Columns go by position, as SqlClient sends them; "
                    + "the table type's defaults, identity and keys are not applied." + typeName);
            else
                C.Report(DiagnosticCodes.TableValuedParameter, Severity.Error, access,
                    $"SqlDbType.Structured (a table-valued parameter) becomes NpgsqlDbType.Unknown, but the converter cannot see where the parameter's value is set: "
                    + $"pass the rows (a DataTable, a data reader or IDataRecords) as PostgresTableValue.From(rows), from the class the converter adds to the project ({file})." + typeName);
        }

        /// <summary>The SQLSTATE test for <c>ex.Number == n</c> (or <c>!=</c>), or null for a number with no PostgreSQL counterpart.</summary>
        protected static string? StateTest(string variable, int number, bool equals, string eq, string ne, string or, string and)
        {
            if (!AdoNetMap.ErrorNumbers.TryGetValue(number, out var states))
                return null;
            var tests = states.Select(s => $"{variable}.SqlState {(equals ? eq : ne)} \"{s}\"").ToList();
            return tests.Count == 1 ? tests[0] : "(" + string.Join(equals ? $" {or} " : $" {and} ", tests) + ")";
        }

        protected void ExceptionMember(SyntaxNode at, string member)
        {
            if (AdoNetMap.ExceptionMembers.TryGetValue(member, out var why))
                C.Report(DiagnosticCodes.SqlExceptionMember, Severity.Error, at, why + ".");
        }

        protected void NpgsqlTypesImport(SyntaxNode? afterDirective, string directive, bool alreadyImported)
        {
            if (!UsesDbType || alreadyImported || afterDirective is null)
                return;
            C.Edit(new TextSpan(afterDirective.Span.End, 0), NewLine(C) + directive, "import NpgsqlTypes for NpgsqlDbType");
        }
    }

    private sealed class CSharp(CodeContext context) : Walker(context)
    {
        protected override TableValuedParameters.Site StructuredSite(SyntaxNode access) =>
            TableValuedParameters.CSharp((CSS.MemberAccessExpressionSyntax)access, C.Text);

        public void Run(CSS.CompilationUnitSyntax root)
        {
            CSS.UsingDirectiveSyntax? npgsqlUsing = null;
            bool hasNpgsql = C.Imports.Contains("Npgsql");
            foreach (var u in root.DescendantNodes().OfType<CSS.UsingDirectiveSyntax>())
            {
                if (u.Alias is null && u.StaticKeyword.IsKind(CS.SyntaxKind.None) && AdoNetMap.IsServer(u.Name?.ToString()))
                {
                    // SqlDataRecord's and SqlJson's namespaces: the converter's classes are in the project's global namespace.
                    RemoveLine(u, $"{u.Name} import removed");
                    continue;
                }
                if (Imported && u.Alias is null && u.StaticKeyword.IsKind(CS.SyntaxKind.None) && u.Name?.ToString() == AdoNetMap.DataNamespace)
                {
                    RemoveLine(u, "Microsoft.Data import (SqlDbTypeExtensions) removed");
                    continue;
                }
                if (u.Alias is not null || !u.StaticKeyword.IsKind(CS.SyntaxKind.None) || !AdoNetMap.IsSqlClient(u.Name?.ToString()))
                    continue;
                if (npgsqlUsing is null && !hasNpgsql)
                {
                    Consume(u.Name!, "Npgsql", "SqlClient namespace → Npgsql");
                    npgsqlUsing = u;
                }
                else
                    Consume(u, "", "duplicate import of Npgsql removed");
            }

            // Fully qualified names: Microsoft.Data.SqlClient.SqlConnection → Npgsql.NpgsqlConnection.
            foreach (var node in root.DescendantNodes().Where(n => n is CSS.QualifiedNameSyntax or CSS.MemberAccessExpressionSyntax))
            {
                if (IsConsumed(node.Span) || node.Parent is CSS.UsingDirectiveSyntax)
                    continue;
                string text = node.ToString();
                foreach (string ns in AdoNetMap.SqlClientNamespaces)
                {
                    if (!text.StartsWith(ns + ".", StringComparison.Ordinal))
                        continue;
                    string rest = text[(ns.Length + 1)..];
                    string type = rest.Split('.')[0];
                    if (AdoNetMap.Types.TryGetValue(type, out var npgsql) && !rest[type.Length..].Contains('.'))
                    {
                        Consume(node, "Npgsql." + npgsql + rest[type.Length..], $"{ns}.{type} → Npgsql.{npgsql}");
                        if (type == "SqlException")
                            ReportException(node);
                    }
                }
            }

            var exceptionVariables = ExceptionVariables(root);
            foreach (var binary in root.DescendantNodes().OfType<CSS.BinaryExpressionSyntax>())
            {
                if (!binary.IsKind(CS.SyntaxKind.EqualsExpression) && !binary.IsKind(CS.SyntaxKind.NotEqualsExpression))
                    continue;
                var (access, literal) = (binary.Left, binary.Right) switch
                {
                    (CSS.MemberAccessExpressionSyntax m, CSS.LiteralExpressionSyntax l) => (m, l),
                    (CSS.LiteralExpressionSyntax l, CSS.MemberAccessExpressionSyntax m) => (m, l),
                    _ => (null, null),
                };
                if (access is { Name.Identifier.ValueText: "Number", Expression: CSS.IdentifierNameSyntax variable }
                    && exceptionVariables.Contains(variable.Identifier.ValueText)
                    && literal!.Token.Value is int number)
                {
                    if (StateTest(variable.Identifier.ValueText, number, binary.IsKind(CS.SyntaxKind.EqualsExpression), "==", "!=", "||", "&&") is { } test)
                        Consume(binary, binary.Parent is CSS.IfStatementSyntax or CSS.ParenthesizedExpressionSyntax or CSS.WhenClauseSyntax && test.StartsWith('(')
                            ? test[1..^1] : test, $"SQL Server error {number} → SQLSTATE");
                    else
                    {
                        C.Report(DiagnosticCodes.SqlExceptionMember, Severity.Error, binary,
                            $"SQL Server error {number} has no PostgreSQL SQLSTATE this converter knows: find the SQLSTATE of the same error (PostgreSQL manual, appendix A) and test SqlState.");
                        Consumed.Add(binary.Span);
                    }
                }
            }

            // GetFieldValue<SqlVector<float>> and <SqlJson> first: their type arguments are not renamed on their own.
            foreach (var g in root.DescendantNodes().OfType<CSS.GenericNameSyntax>())
                if (Imported && g.TypeArgumentList.Arguments is [var single] && !IsConsumed(g.Span))
                    FieldValue(g.Identifier, single, g.Span.End);

            foreach (var id in root.DescendantNodes().OfType<CSS.IdentifierNameSyntax>())
            {
                if (IsConsumed(id.Span) || id.Ancestors().Any(a => a is CSS.UsingDirectiveSyntax))
                    continue;
                bool member = id.Parent is CSS.MemberAccessExpressionSyntax ma && ma.Name == id
                              || id.Parent is CSS.MemberBindingExpressionSyntax
                              || id.Parent is CSS.QualifiedNameSyntax q && q.Right == id;
                bool initializerTarget = id.Parent is CSS.AssignmentExpressionSyntax a && a.Left == id && a.Parent is CSS.InitializerExpressionSyntax;
                // System.Data.SqlDbType.X and Microsoft.Data.SqlDbTypeExtensions.X: the whole name.
                if (Imported && id.Identifier.ValueText is "SqlDbType" or "SqlDbTypeExtensions"
                    && id.Parent is CSS.MemberAccessExpressionSyntax { Expression: var ns } qualified && qualified.Name == id && ns.ToString() is "System.Data" or "Microsoft.Data"
                    && qualified.Parent is CSS.MemberAccessExpressionSyntax full && full.Expression == qualified)
                {
                    DbTypeMember(full, full.Name.Identifier.ValueText);
                    continue;
                }
                if (member && id.Parent is CSS.MemberAccessExpressionSyntax { Expression: CSS.IdentifierNameSyntax receiver }
                    && exceptionVariables.Contains(receiver.Identifier.ValueText))
                {
                    ExceptionMember(id.Parent, id.Identifier.ValueText);
                    continue;
                }
                if (member && id.Identifier.ValueText == "AsTableValuedParameter" && C.Imports.Contains("Dapper"))
                    continue;
                if (member && (Imported || C.Imports.Contains("System.Data.SqlTypes")) && SqlTypesGetter(id.Identifier))
                    continue;
                if (!Imported)
                    continue;
                if (member || initializerTarget)
                    MemberName(id.Identifier, initializerTarget
                        || id.Parent is CSS.MemberAccessExpressionSyntax { Parent: CSS.AssignmentExpressionSyntax set } target && set.Left == target);
                else if (id.Identifier.ValueText is "SqlDbType" or "SqlDbTypeExtensions" && id.Parent is CSS.MemberAccessExpressionSyntax dbType && dbType.Expression == id)
                    DbTypeMember(dbType, dbType.Name.Identifier.ValueText);
                else
                    TypeName(id.Identifier);
            }
            // Generic names: GetSqlVector<float>(i) and SqlVector<float>.
            foreach (var g in root.DescendantNodes().OfType<CSS.GenericNameSyntax>())
            {
                if (IsConsumed(g.Span) || g.Ancestors().Any(a => a is CSS.UsingDirectiveSyntax))
                    continue;
                bool member = g.Parent is CSS.MemberAccessExpressionSyntax ma && ma.Name == g || g.Parent is CSS.MemberBindingExpressionSyntax;
                if (member && (Imported || C.Imports.Contains("System.Data.SqlTypes")) && SqlTypesGetter(g.Identifier))
                    continue;
                if (Imported && !member && !(g.Parent is CSS.QualifiedNameSyntax q && q.Right == g))
                    TypeName(g.Identifier);
            }
            if (C.Imports.Contains("Dapper"))
                DapperTableValuedParameters(DapperTableValues.CSharp(root));
            SqlTypesParameterValues(SqlTypesValues.CSharp(root));
            DapperVectors();
            NpgsqlTypesImport(npgsqlUsing, "using NpgsqlTypes;", C.Imports.Contains("NpgsqlTypes"));
        }

        /// <summary>Names of variables holding a SqlException: catch declarations, parameters, locals and <c>is SqlException e</c> patterns.</summary>
        private static HashSet<string> ExceptionVariables(SyntaxNode root)
        {
            var names = new HashSet<string>(StringComparer.Ordinal);
            foreach (var p in root.DescendantNodes().OfType<CSS.ParameterSyntax>())
                if (p.Type is { } type && IsSqlException(type))
                    names.Add(p.Identifier.ValueText);
            foreach (var d in root.DescendantNodes().OfType<CSS.VariableDeclarationSyntax>())
                if (IsSqlException(d.Type))
                    foreach (var v in d.Variables)
                        names.Add(v.Identifier.ValueText);
            foreach (var c in root.DescendantNodes().OfType<CSS.CatchDeclarationSyntax>())
                if (IsSqlException(c.Type) && !c.Identifier.IsKind(CS.SyntaxKind.None))
                    names.Add(c.Identifier.ValueText);
            foreach (var p in root.DescendantNodes().OfType<CSS.DeclarationPatternSyntax>())
                if (IsSqlException(p.Type) && p.Designation is CSS.SingleVariableDesignationSyntax v)
                    names.Add(v.Identifier.ValueText);
            return names;
        }

        private static bool IsSqlException(CSS.TypeSyntax type) =>
            type.ToString() is "SqlException" or "Microsoft.Data.SqlClient.SqlException" or "System.Data.SqlClient.SqlException";
    }

    private sealed class VisualBasic(CodeContext context) : Walker(context)
    {
        protected override TableValuedParameters.Site StructuredSite(SyntaxNode access) =>
            TableValuedParameters.VisualBasic((VBS.MemberAccessExpressionSyntax)access, C.Text);

        public void Run(VBS.CompilationUnitSyntax root)
        {
            VBS.ImportsStatementSyntax? npgsqlImport = null;
            bool hasNpgsql = C.Imports.Contains("Npgsql");
            foreach (var statement in root.Imports)
            {
                foreach (var clause in statement.ImportsClauses.OfType<VBS.SimpleImportsClauseSyntax>())
                {
                    if (clause.Alias is null && AdoNetMap.IsServer(clause.Name.ToString()) && statement.ImportsClauses.Count == 1)
                    {
                        RemoveLine(statement, $"{clause.Name} import removed");
                        continue;
                    }
                    if (Imported && clause.Alias is null && clause.Name.ToString().Equals(AdoNetMap.DataNamespace, StringComparison.OrdinalIgnoreCase)
                        && statement.ImportsClauses.Count == 1)
                    {
                        RemoveLine(statement, "Microsoft.Data import (SqlDbTypeExtensions) removed");
                        continue;
                    }
                    if (clause.Alias is not null || !AdoNetMap.IsSqlClient(clause.Name.ToString()))
                        continue;
                    if (npgsqlImport is null && !hasNpgsql)
                    {
                        Consume(clause.Name, "Npgsql", "SqlClient namespace → Npgsql");
                        npgsqlImport = statement;
                    }
                    else if (statement.ImportsClauses.Count == 1)
                        Consume(statement, "", "duplicate import of Npgsql removed");
                }
            }

            foreach (var node in root.DescendantNodes().Where(n => n is VBS.QualifiedNameSyntax or VBS.MemberAccessExpressionSyntax))
            {
                if (IsConsumed(node.Span) || node.Ancestors().Any(a => a is VBS.ImportsStatementSyntax))
                    continue;
                string text = node.ToString();
                foreach (string ns in AdoNetMap.SqlClientNamespaces)
                {
                    if (!text.StartsWith(ns + ".", StringComparison.OrdinalIgnoreCase))
                        continue;
                    string rest = text[(ns.Length + 1)..];
                    string type = rest.Split('.')[0];
                    if (AdoNetMap.Types.TryGetValue(type, out var npgsql) && !rest[type.Length..].Contains('.'))
                    {
                        Consume(node, "Npgsql." + npgsql + rest[type.Length..], $"{ns}.{type} → Npgsql.{npgsql}");
                        if (type == "SqlException")
                            ReportException(node);
                    }
                }
            }

            var exceptionVariables = ExceptionVariables(root);
            foreach (var binary in root.DescendantNodes().OfType<VBS.BinaryExpressionSyntax>())
            {
                bool equals = binary.IsKind(VB.SyntaxKind.EqualsExpression);
                if (!equals && !binary.IsKind(VB.SyntaxKind.NotEqualsExpression))
                    continue;
                var (access, literal) = (binary.Left, binary.Right) switch
                {
                    (VBS.MemberAccessExpressionSyntax m, VBS.LiteralExpressionSyntax l) => (m, l),
                    (VBS.LiteralExpressionSyntax l, VBS.MemberAccessExpressionSyntax m) => (m, l),
                    _ => (null, null),
                };
                if (access is { Name.Identifier.ValueText: var member, Expression: VBS.IdentifierNameSyntax variable }
                    && member.Equals("Number", StringComparison.OrdinalIgnoreCase)
                    && exceptionVariables.Contains(variable.Identifier.ValueText)
                    && literal!.Token.Value is int number)
                {
                    if (StateTest(variable.Identifier.ValueText, number, equals, "=", "<>", "OrElse", "AndAlso") is { } test)
                        Consume(binary, test, $"SQL Server error {number} → SQLSTATE");
                    else
                    {
                        C.Report(DiagnosticCodes.SqlExceptionMember, Severity.Error, binary,
                            $"SQL Server error {number} has no PostgreSQL SQLSTATE this converter knows: find the SQLSTATE of the same error (PostgreSQL manual, appendix A) and test SqlState.");
                        Consumed.Add(binary.Span);
                    }
                }
            }

            // GetFieldValue<SqlVector<float>> and <SqlJson> first: their type arguments are not renamed on their own.
            foreach (var g in root.DescendantNodes().OfType<VBS.GenericNameSyntax>())
                if (Imported && g.TypeArgumentList.Arguments is [var single] && !IsConsumed(g.Span))
                    FieldValue(g.Identifier, single, g.Span.End);

            foreach (var id in root.DescendantNodes().OfType<VBS.IdentifierNameSyntax>())
            {
                if (IsConsumed(id.Span) || id.Ancestors().Any(a => a is VBS.ImportsStatementSyntax))
                    continue;
                bool member = id.Parent is VBS.MemberAccessExpressionSyntax ma && ma.Name == id
                              || id.Parent is VBS.QualifiedNameSyntax q && q.Right == id;
                bool initializerTarget = id.Parent is VBS.NamedFieldInitializerSyntax f && f.Name == id;
                // System.Data.SqlDbType.X and Microsoft.Data.SqlDbTypeExtensions.X: the whole name.
                if (Imported && (id.Identifier.ValueText.Equals("SqlDbType", StringComparison.OrdinalIgnoreCase) || id.Identifier.ValueText.Equals("SqlDbTypeExtensions", StringComparison.OrdinalIgnoreCase))
                    && id.Parent is VBS.MemberAccessExpressionSyntax { Expression: { } ns } qualified && qualified.Name == id
                    && (ns.ToString().Equals("System.Data", StringComparison.OrdinalIgnoreCase) || ns.ToString().Equals("Microsoft.Data", StringComparison.OrdinalIgnoreCase))
                    && qualified.Parent is VBS.MemberAccessExpressionSyntax full && full.Expression == qualified)
                {
                    DbTypeMember(full, Pascal(full.Name.Identifier.ValueText));
                    continue;
                }
                if (member && id.Parent is VBS.MemberAccessExpressionSyntax { Expression: VBS.IdentifierNameSyntax receiver }
                    && exceptionVariables.Contains(receiver.Identifier.ValueText))
                {
                    ExceptionMember(id.Parent, Pascal(id.Identifier.ValueText));
                    continue;
                }
                if (member && id.Identifier.ValueText.Equals("AsTableValuedParameter", StringComparison.OrdinalIgnoreCase) && C.Imports.Contains("Dapper"))
                    continue;
                if (member && (Imported || C.Imports.Contains("System.Data.SqlTypes")) && SqlTypesGetter(id.Identifier))
                    continue;
                if (!Imported)
                    continue;
                if (member || initializerTarget)
                    MemberName(id.Identifier, initializerTarget
                        || id.Parent is VBS.MemberAccessExpressionSyntax { Parent: VBS.AssignmentStatementSyntax set } target && set.Left == target);
                else if ((id.Identifier.ValueText.Equals("SqlDbType", StringComparison.OrdinalIgnoreCase)
                          || id.Identifier.ValueText.Equals("SqlDbTypeExtensions", StringComparison.OrdinalIgnoreCase))
                         && id.Parent is VBS.MemberAccessExpressionSyntax dbType && dbType.Expression == id)
                    DbTypeMember(dbType, Pascal(dbType.Name.Identifier.ValueText));
                else
                    TypeName(id.Identifier);
            }
            // Generic names: GetSqlVector(Of Single)(i) and SqlVector(Of Single).
            foreach (var g in root.DescendantNodes().OfType<VBS.GenericNameSyntax>())
            {
                if (IsConsumed(g.Span) || g.Ancestors().Any(a => a is VBS.ImportsStatementSyntax))
                    continue;
                bool member = g.Parent is VBS.MemberAccessExpressionSyntax ma && ma.Name == g;
                if (member && (Imported || C.Imports.Contains("System.Data.SqlTypes")) && SqlTypesGetter(g.Identifier))
                    continue;
                if (Imported && !member && !(g.Parent is VBS.QualifiedNameSyntax q && q.Right == g))
                    TypeName(g.Identifier);
            }
            if (C.Imports.Contains("Dapper"))
                DapperTableValuedParameters(DapperTableValues.VisualBasic(root));
            SqlTypesParameterValues(SqlTypesValues.VisualBasic(root));
            DapperVectors();
            NpgsqlTypesImport(npgsqlImport, "Imports NpgsqlTypes", C.Imports.Contains("NpgsqlTypes"));
            if (UsesVectors || C.Options.UsesVectors)
                UseVectorBeforeConnections(root);
        }

        /// <summary>
        /// WP A.18: VB has no module initializers, so a file that uses vectors registers pgvector's
        /// plugin before each statement that makes a connection (<c>New SqlConnection(…)</c>).
        /// Npgsql binds a connection to its connection string's data source when it gets the string,
        /// with the type mappings registered by then.
        /// </summary>
        private void UseVectorBeforeConnections(VBS.CompilationUnitSyntax root)
        {
            var done = new HashSet<int>();
            foreach (var creation in root.DescendantNodes().OfType<VBS.ObjectCreationExpressionSyntax>())
            {
                string type = creation.Type.ToString();
                type = type[(type.LastIndexOf('.') + 1)..];
                if (!type.Equals("SqlConnection", StringComparison.OrdinalIgnoreCase) && !type.Equals("NpgsqlConnection", StringComparison.OrdinalIgnoreCase))
                    continue;
                var statement = creation.FirstAncestorOrSelf<VBS.StatementSyntax>();
                if (statement is not (VBS.LocalDeclarationStatementSyntax or VBS.UsingStatementSyntax or VBS.AssignmentStatementSyntax or VBS.ExpressionStatementSyntax
                        or VBS.CallStatementSyntax or VBS.ReturnStatementSyntax)
                    || IsConsumed(statement.Span) || !done.Add(statement.SpanStart))
                    continue;
                var line = C.Text.Lines.GetLineFromPosition(statement.SpanStart);
                string indent = C.Text.ToString(TextSpan.FromBounds(line.Start, statement.SpanStart));
                string call = CodeHelpers.SqlTypes + ".UseVector()";
                C.Edit(new TextSpan(statement.SpanStart, 0), indent.Trim().Length == 0 ? call + NewLine(C) + indent : call + " : ",
                    "register pgvector's Npgsql plugin before the connection is made");
            }
        }

        /// <summary>VB names are case-insensitive: the member as the map spells it.</summary>
        private static string Pascal(string name) =>
            AdoNetMap.DbTypes.Keys.Concat(AdoNetMap.ExceptionMembers.Keys).FirstOrDefault(k => k.Equals(name, StringComparison.OrdinalIgnoreCase)) ?? name;

        private static HashSet<string> ExceptionVariables(SyntaxNode root)
        {
            var names = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (var c in root.DescendantNodes().OfType<VBS.CatchStatementSyntax>())
                if (c.IdentifierName is { } name && IsSqlException(c.AsClause?.Type))
                    names.Add(name.Identifier.ValueText);
            foreach (var p in root.DescendantNodes().OfType<VBS.ParameterSyntax>())
                if (IsSqlException(p.AsClause?.Type))
                    names.Add(p.Identifier.Identifier.ValueText);
            foreach (var d in root.DescendantNodes().OfType<VBS.VariableDeclaratorSyntax>())
                if (d.AsClause is VBS.SimpleAsClauseSyntax a && IsSqlException(a.Type))
                    foreach (var n in d.Names)
                        names.Add(n.Identifier.ValueText);
            return names;
        }

        private static bool IsSqlException(VBS.TypeSyntax? type) =>
            type?.ToString() is { } t && (t.Equals("SqlException", StringComparison.OrdinalIgnoreCase)
                                          || t.Equals("Microsoft.Data.SqlClient.SqlException", StringComparison.OrdinalIgnoreCase)
                                          || t.Equals("System.Data.SqlClient.SqlException", StringComparison.OrdinalIgnoreCase));
    }
}
