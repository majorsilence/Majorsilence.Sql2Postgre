using Majorsilence.Sql2Postgre.Model;
using Majorsilence.Sql2Postgre.Translation.PgAst;
using Majorsilence.Sql2Postgre.Translation.Semantics;
using Microsoft.SqlServer.TransactSql.ScriptDom;

namespace Majorsilence.Sql2Postgre.Translation.Sql;

/// <summary>
/// Strings and their bytes, and <c>COMPRESS</c>/<c>DECOMPRESS</c>. SQL Server converts between
/// binary and string types byte for byte: <c>nchar</c>/<c>nvarchar</c> are UTF-16LE,
/// <c>char</c>/<c>varchar</c> the collation's code page. PostgreSQL's cast between <c>text</c> and
/// <c>bytea</c> writes the bytes as hex text and reads a string's backslashes as escapes, so the
/// conversions go through the mssql_compat <c>string_bytes</c> helpers.
/// </summary>
public sealed partial class ExpressionTranslator
{
    private const string StringBytes = "string_bytes";
    private const string Gzip = "gzip";

    /// <summary>
    /// The PostgreSQL encoding of a <c>char</c>/<c>varchar</c> value's collation. A script without a
    /// collation is taken to have SQL Server's usual one, of code page 1252.
    /// </summary>
    private string CodePage(SqlServerType type, TSqlFragment source) =>
        KnownCodePage(type.Collation ?? model.Source?.DefaultCollation)
        ?? throw Untranslatable(source, $"the bytes of a char or varchar value under the collation {type.Collation ?? model.Source?.DefaultCollation} (only code page 1252 and UTF-8 collations are known)");

    private static string? KnownCodePage(string? collation)
    {
        if (string.IsNullOrEmpty(collation))
            return "WIN1252";
        if (collation.EndsWith("_UTF8", StringComparison.OrdinalIgnoreCase))
            return "UTF8";
        return collation.StartsWith("Latin1_General", StringComparison.OrdinalIgnoreCase)
            || collation.StartsWith("SQL_Latin1_General_CP1_", StringComparison.OrdinalIgnoreCase)
            ? "WIN1252" : null;
    }

    /// <summary>
    /// WP 4.35: the text an explicit conversion of a Unicode value to <c>char</c>, <c>varchar</c> or
    /// <c>text</c> of code page 1252 writes: a character the code page lacks as its best fit or ?.
    /// </summary>
    private PgExpr BestFit(PgExpr text, ScalarExpression operand, SqlServerType to, ExpressionContext c)
    {
        var from = TypeOf(operand, c);
        if (to.Name is not ("char" or "varchar" or "text") || !TypeRules.IsUnicode(from) || AlwaysFits(operand))
            return text;
        string? collation = (operand as PrimaryExpression)?.Collation?.Value ?? from!.Collation ?? model.Source?.DefaultCollation;
        if (KnownCodePage(collation) != "WIN1252")
            return text;
        if (!options.UseCompatSchema)
        {
            c.Report(DiagnosticCodes.CodePageCharactersKept, Severity.Info,
                "The conversion to varchar keeps characters code page 1252 lacks, where SQL Server writes a best fit or ?: the mssql_compat helper that does the same is disabled.");
            return text;
        }
        return CompatIn(StringBytes, "best_fit_1252", [text], c, operand);
    }

    /// <summary>A value whose characters the code page certainly holds: such a literal, or a month or day name.</summary>
    private static bool AlwaysFits(ScalarExpression e) => Bare(e) switch
    {
        StringLiteral s => s.Value.All(ch => ch < '\u0080' || ch is >= '\u00A0' and <= '\u00FF'),
        FunctionCall { CallTarget: null } f => f.FunctionName.Value.Equals("DATENAME", StringComparison.OrdinalIgnoreCase),
        _ => false,
    };

    /// <summary>The bytes SQL Server stores for a string value of <paramref name="type"/>.</summary>
    private PgExpr Encoded(PgExpr text, SqlServerType type, ExpressionContext c, TSqlFragment source) =>
        TypeRules.IsUnicode(type)
            ? CompatIn(StringBytes, "to_utf16le", [text], c, source)
            : CompatIn(StringBytes, "to_codepage", [text, PgLiteral.String(CodePage(type, source))], c, source);

    /// <summary>The string of <paramref name="type"/> that binary data is.</summary>
    private PgExpr Decoded(PgExpr bytes, SqlServerType type, ExpressionContext c, TSqlFragment source) =>
        TypeRules.IsUnicode(type)
            ? CompatIn(StringBytes, "from_utf16le", [bytes], c, source)
            : CompatIn(StringBytes, "from_codepage", [bytes, PgLiteral.String(CodePage(type, source))], c, source);

    /// <summary>
    /// A string converted to <c>binary(n)</c> or <c>varbinary(n)</c>: its bytes, cut to n, and for
    /// <c>binary</c> filled with zeros up to n.
    /// </summary>
    private PgExpr ToBinary(ScalarExpression operand, SqlServerType from, SqlServerType to, ExpressionContext c)
    {
        var bytes = Encoded(PaddedText(operand, c), from, c, operand);
        if (to.IsMax || to.Length is not int length || length <= 0)
            return bytes;
        if (to.Name == "binary")
            bytes = new PgTemplate($"({{0}} || decode(repeat('00', {length}), 'hex'))", [bytes]);
        return new PgTemplate($"substring({{0}} from 1 for {length})", [bytes]);
    }

    /// <summary>
    /// A value as part of a string of <paramref name="type"/>: binary data converted as SQL Server
    /// converts it implicitly (assigned to a string column, or beside strings in ISNULL, CASE or
    /// CONCAT); anything else as it is.
    /// </summary>
    public PgExpr AsString(ScalarExpression value, PgExpr translated, SqlServerType? type, ExpressionContext c) =>
        TypeRules.IsString(type) && TypeRules.IsBinary(TypeOf(value, c)) ? Decoded(translated, type!, c, value) : translated;

    /// <summary>The bytes <c>COMPRESS</c> takes from its argument.</summary>
    private PgExpr Compressed(FunctionCall f, ExpressionContext c)
    {
        var argument = f.Parameters[0];
        var type = TypeOf(argument, c);
        PgExpr bytes = argument is NullLiteral ? new PgCast(PgLiteral.Null, "bytea")
            : TypeRules.IsBinary(type) ? Scalar(argument, c)
            : TypeRules.IsString(type) ? Encoded(PaddedText(argument, c), type!, c, argument)
            : throw Untranslatable(f, type is null ? "COMPRESS of a value whose type is not known" : $"COMPRESS of {type.Name}");
        c.Report(DiagnosticCodes.CompressStored, Severity.Warning,
            "COMPRESS writes gzip without compressing it (stored blocks): DECOMPRESS reads it, but it is no smaller than the value, "
            + "and its bytes differ from those SQL Server writes for the same value.");
        return CompatIn(Gzip, "compress", [bytes], c, f);
    }

    private PgExpr Decompressed(FunctionCall f, ExpressionContext c) =>
        CompatIn(Gzip, "decompress", [Scalar(f.Parameters[0], c)], c, f);
}
