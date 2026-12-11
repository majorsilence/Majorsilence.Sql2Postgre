using System.Text;
using Majorsilence.Sql2Postgre.Model;
using Majorsilence.Sql2Postgre.Translation.PgAst;
using Microsoft.SqlServer.TransactSql.ScriptDom;

namespace Majorsilence.Sql2Postgre.Translation.Sql;

/// <summary>
/// SQL Server 2025's regular expressions (RE2) as PostgreSQL's (ARE, <c>regexp_like</c> and the
/// rest, all in 15). The functions take the same arguments in the same order; what differs is the
/// dialect: RE2's <c>.</c> leaves out a newline unless the <c>s</c> flag is given and its
/// <c>[^a]</c> takes one, where ARE has one switch for both; <c>\b</c> is ARE's <c>\y</c>; and
/// both are case-sensitive whatever the column's collation. A literal pattern is rewritten
/// (<c>.</c> as <c>[^\n]</c>, <c>\b</c> as <c>\y</c>, <c>\z</c> as <c>\Z</c>); another pattern is
/// passed as it is with the nearest flags (S2P3057).
/// </summary>
public sealed partial class ExpressionTranslator
{
    private PgExpr RegexpLike(RegexpLikePredicate p, ExpressionContext c)
    {
        var (pattern, flags) = RegexArguments(p.Pattern, p.Flags, c, p);
        return new PgFunctionCall("regexp_like", [RegexText(p.Text, c), pattern, flags]);
    }

    /// <summary>REGEXP_COUNT, REGEXP_INSTR, REGEXP_SUBSTR or REGEXP_REPLACE; null for another name.</summary>
    private PgExpr? RegexFunction(string name, FunctionCall f, ExpressionContext c)
    {
        var a = f.Parameters;
        PgExpr Arg(int i, string fallback) => a.Count > i ? Scalar(a[i], c) : new PgLiteral(fallback);
        ScalarExpression? At(int i) => a.Count > i ? a[i] : null;
        void Arity(int min, int max)
        {
            if (a.Count < min || a.Count > max)
                throw Untranslatable(f, $"{name} with {a.Count} argument(s)");
        }
        switch (name)
        {
            case "REGEXP_COUNT":
            {
                Arity(2, 4);
                var (pattern, flags) = RegexArguments(a[1], At(3), c, f);
                return new PgFunctionCall("regexp_count", [RegexText(a[0], c), pattern, Arg(2, "1"), flags]);
            }
            case "REGEXP_SUBSTR":
            {
                Arity(2, 6);
                var (pattern, flags) = RegexArguments(a[1], At(4), c, f);
                return new PgFunctionCall("regexp_substr", [RegexText(a[0], c), pattern, Arg(2, "1"), Arg(3, "1"), flags, Arg(5, "0")]);
            }
            case "REGEXP_INSTR":
            {
                Arity(2, 7);
                var (pattern, flags) = RegexArguments(a[1], At(5), c, f);
                return new PgFunctionCall("regexp_instr", [RegexText(a[0], c), pattern, Arg(2, "1"), Arg(3, "1"), Arg(4, "0"), flags, Arg(6, "0")]);
            }
            case "REGEXP_REPLACE":
            {
                Arity(2, 6);
                var (pattern, flags) = RegexArguments(a[1], At(5), c, f);
                // SQL Server replaces every match (occurrence 0) unless told which; regexp_replace the first.
                PgExpr replacement = a.Count > 2 ? new PgCast(Text(a[2], c), "text") : PgLiteral.String("");
                if (options.TargetVersion >= 16)
                    return new PgFunctionCall("regexp_replace", [RegexText(a[0], c), pattern, replacement, Arg(3, "1"), Arg(4, "0"), flags]);
                // PostgreSQL 15 has no start or occurrence: only all ('g') or the first, from the start.
                bool fromStart = At(3) is null or IntegerLiteral { Value: "1" };
                string? all = At(4) switch
                {
                    null or IntegerLiteral { Value: "0" } => "g",
                    IntegerLiteral { Value: "1" } => "",
                    _ => null,
                };
                if (!fromStart || all is null || flags is not PgLiteral { Sql: var quoted })
                    throw new UntranslatableException(DiagnosticCodes.RegexDialect,
                        $"REGEXP_REPLACE with a start or an occurrence needs PostgreSQL 16 (the target is {options.TargetVersion}): {Text(f)}");
                return new PgFunctionCall("regexp_replace", [RegexText(a[0], c), pattern, replacement, PgLiteral.String(quoted[1..^1].Replace("''", "'") + all)]);
            }
            default:
                return null;
        }
    }

    /// <summary>
    /// REGEXP_SPLIT_TO_TABLE (value, ordinal) as regexp_split_to_table WITH ORDINALITY, or
    /// REGEXP_MATCHES as the mssql_compat helper regexp_match_rows; null for another name.
    /// </summary>
    public PgFromItem? RegexTableFunction(GlobalFunctionTableReference g, string alias, ExpressionContext c)
    {
        var a = g.Parameters;
        string name = g.Name.Value.ToUpperInvariant();
        if (name is not ("REGEXP_SPLIT_TO_TABLE" or "REGEXP_MATCHES"))
            return null;
        if (a.Count is < 2 or > 3)
            throw Untranslatable(g, $"{name} with {a.Count} argument(s)");
        var (pattern, flags) = RegexArguments(a[1], a.Count > 2 ? a[2] : null, c, g);
        if (name == "REGEXP_SPLIT_TO_TABLE")
            return new PgFunctionRef("regexp_split_to_table", [RegexText(a[0], c), pattern, flags], alias, ["value", "ordinal"]) { WithOrdinality = true };
        if (a[1] is not StringLiteral { Value: var re })
            throw new UntranslatableException(DiagnosticCodes.RegexDialect, $"REGEXP_MATCHES with a pattern that is not a literal (its capture groups are counted when it is translated): {Text(g)}");
        var call = (PgFunctionCall)Compat("regexp_match_rows", [RegexText(a[0], c), pattern, flags, new PgLiteral(CaptureGroups(re).ToString(System.Globalization.CultureInfo.InvariantCulture))], c, g);
        return new PgFunctionRef(call.Name, call.Arguments, alias, ["match_id", "start_position", "end_position", "match_value", "substring_matches"]);
    }

    /// <summary>The capturing groups of a pattern: each ( not escaped, not in brackets, and not (?…).</summary>
    private static int CaptureGroups(string re)
    {
        int groups = 0;
        bool inClass = false;
        for (int i = 0; i < re.Length; i++)
        {
            char ch = re[i];
            if (ch == '\\')
                i++;
            else if (inClass)
                inClass = ch != ']';
            else if (ch == '[')
            {
                inClass = true;
                if (i + 1 < re.Length && re[i + 1] == '^')
                    i++;
                if (i + 1 < re.Length && re[i + 1] == ']')
                    i++;
            }
            else if (ch == '(' && (i + 1 >= re.Length || re[i + 1] != '?'))
                groups++;
        }
        return groups;
    }

    /// <summary>The searched string as text; a case-insensitive column's nondeterministic collation (which no regular expression may use) set aside.</summary>
    private PgExpr RegexText(ScalarExpression e, ExpressionContext c)
    {
        var text = new PgCast(Text(e, c), "text");
        return MentionsCaseInsensitiveColumn(e, c) ? new PgTemplate("{0} COLLATE \"default\"", [text]) : text;
    }

    /// <summary>The pattern and the flags (always a literal) as PostgreSQL reads them.</summary>
    private (PgExpr Pattern, PgExpr Flags) RegexArguments(ScalarExpression pattern, ScalarExpression? flags, ExpressionContext c, TSqlFragment source)
    {
        string given = flags switch
        {
            null or NullLiteral => "",
            StringLiteral s => s.Value,
            _ => throw new UntranslatableException(DiagnosticCodes.RegexDialect, $"a regular expression whose flags are not a literal: {Text(source)}"),
        };
        string letterCase = "";
        bool multiline = false, dotAll = false;
        foreach (char flag in given)
        {
            switch (flag)
            {
                case 'i' or 'c': letterCase = flag.ToString(); break;
                case 'm': multiline = true; break;
                case 's': dotAll = true; break;
                default:
                    throw new UntranslatableException(DiagnosticCodes.RegexDialect, $"the regular expression flag '{flag}': {Text(source)}");
            }
        }
        if (pattern is StringLiteral { Value: var re })
        {
            if (re.StartsWith("(?i)", StringComparison.Ordinal))
            {
                letterCase = "i";
                re = re[4..];
            }
            // With . rewritten, ARE's default (newlines are ordinary characters) is RE2's; m makes
            // ^ and $ match at newlines too ('w').
            string rewritten = Rewrite(re, rewriteDot: !dotAll, source);
            return (PgLiteral.String(rewritten), PgLiteral.String(letterCase + (multiline ? "w" : "")));
        }
        c.Report(DiagnosticCodes.RegexDialect, Severity.Warning,
            $"The regular expression is not a literal, so it is passed to PostgreSQL as it is, with the nearest flags: "
            + $"there . and [^…] both leave out a newline (RE2's [^…] takes one), and \\b is a backspace, not a word boundary: {Text(source)}");
        string newline = (multiline, dotAll) switch { (false, false) => "p", (true, false) => "n", (true, true) => "w", _ => "" };
        return (new PgCast(Text(pattern, c), "text"), PgLiteral.String(letterCase + newline));
    }

    /// <summary>A literal RE2 pattern in ARE's spelling, or reported when it uses what ARE lacks.</summary>
    private static string Rewrite(string re, bool rewriteDot, TSqlFragment source)
    {
        UntranslatableException Unsupported(string what) =>
            new(DiagnosticCodes.RegexDialect, $"the regular expression uses {what}, which PostgreSQL's do not have: {Text(source)}");
        var sb = new StringBuilder(re.Length + 8);
        bool inClass = false;
        for (int i = 0; i < re.Length; i++)
        {
            char ch = re[i];
            if (ch == '\\' && i + 1 < re.Length)
            {
                char next = re[++i];
                switch (next)
                {
                    case 'b' when !inClass: sb.Append(@"\y"); break;
                    case 'B' when !inClass: sb.Append(@"\Y"); break;
                    case 'z': sb.Append(@"\Z"); break;
                    case 'p' or 'P': throw Unsupported(@"Unicode classes (\p)");
                    case 'Q' or 'E': throw Unsupported(@"\Q…\E quoting");
                    case 'C': throw Unsupported(@"\C");
                    default: sb.Append(ch).Append(next); break;
                }
                continue;
            }
            if (inClass)
            {
                // A POSIX class ([:alpha:]) inside the brackets ends at its own :].
                if (ch == '[' && i + 1 < re.Length && re[i + 1] == ':' && re.IndexOf(":]", i + 2, StringComparison.Ordinal) is int end and >= 0)
                {
                    sb.Append(re, i, end + 2 - i);
                    i = end + 1;
                    continue;
                }
                if (ch == ']')
                    inClass = false;
                sb.Append(ch);
                continue;
            }
            switch (ch)
            {
                case '[':
                    inClass = true;
                    sb.Append(ch);
                    // A ] first (after any ^) is a member, not the end.
                    if (i + 1 < re.Length && re[i + 1] == '^')
                        sb.Append(re[++i]);
                    if (i + 1 < re.Length && re[i + 1] == ']')
                        sb.Append(re[++i]);
                    break;
                case '.' when rewriteDot:
                    sb.Append(@"[^\n]");
                    break;
                case '(' when i + 1 < re.Length && re[i + 1] == '?':
                    if (i + 2 < re.Length && re[i + 2] == ':')
                        sb.Append(ch);
                    else
                        throw Unsupported("a (?…) group other than (?:…) (named groups, or flags past the start)");
                    break;
                default:
                    sb.Append(ch);
                    break;
            }
        }
        return sb.ToString();
    }
}
