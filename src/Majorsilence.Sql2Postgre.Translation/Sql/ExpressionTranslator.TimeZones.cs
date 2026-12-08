using Majorsilence.Sql2Postgre.Model;
using Majorsilence.Sql2Postgre.Translation.PgAst;
using Microsoft.SqlServer.TransactSql.ScriptDom;

namespace Majorsilence.Sql2Postgre.Translation.Sql;

/// <summary>
/// WP 4.33: time zones and offsets. <c>AT TIME ZONE</c>, <c>SWITCHOFFSET</c>,
/// <c>TODATETIMEOFFSET</c> and <c>DATETIMEOFFSETFROMPARTS</c> give a datetimeoffset, which is
/// <c>timestamptz</c> here: the instant, without the offset. Where SQL Server reads such a value's
/// wall-clock time (a CAST to a date or time type, DATEPART, YEAR, …) the local time in its zone or
/// offset is computed instead (<see cref="LocalTime"/>).
/// </summary>
public sealed partial class ExpressionTranslator
{
    private const string TimeZoneHelper = "time_zone";

    private static ScalarExpression Bare(ScalarExpression e) => e is ParenthesisExpression p ? Bare(p.Expression) : e;

    private static string? OffsetFunction(ScalarExpression e) =>
        Bare(e) is FunctionCall { CallTarget: null } f && f.FunctionName.Value.ToUpperInvariant() is var name
        && name is "SWITCHOFFSET" or "TODATETIMEOFFSET" or "DATETIMEOFFSETFROMPARTS"
            ? name : null;

    /// <summary>An expression that gives a datetimeoffset with a zone or offset of its own.</summary>
    private static bool IsOffsetExpression(ScalarExpression e) => Bare(e) is AtTimeZoneCall || OffsetFunction(e) is not null;

    private static bool IsLocalTimeType(string name) => name is "datetime" or "datetime2" or "smalldatetime" or "date" or "time";

    /// <summary>The value where it is not read as a local time: the instant, with the difference reported.</summary>
    private PgExpr OffsetValue(ScalarExpression e, ExpressionContext c)
    {
        var instant = Instant(e, c);
        c.Report(DiagnosticCodes.OffsetKeptAsInstant, Severity.Warning,
            $"{(Bare(e) is AtTimeZoneCall ? "AT TIME ZONE" : OffsetFunction(e))} gives a datetimeoffset; timestamptz keeps the instant, not the offset. "
            + "CAST to a date or time type, DATEPART, DATENAME, YEAR, MONTH and DAY give its local time as SQL Server does; returned or stored as is, it shows in the session's time zone.");
        return instant;
    }

    /// <summary>The instant (timestamptz) an offset expression is.</summary>
    private PgExpr Instant(ScalarExpression e, ExpressionContext c)
    {
        if (Bare(e) is AtTimeZoneCall zoned)
            return CompatIn(TimeZoneHelper, "at_time_zone", [ZoneOperand(zoned.DateValue, c), Scalar(zoned.TimeZone, c)], c, zoned);
        var f = (FunctionCall)Bare(e);
        var a = f.Parameters;
        switch (OffsetFunction(e))
        {
            case "SWITCHOFFSET":
                Expect(f, 2);
                // The same instant with another offset; a value without one is taken as UTC, as SQL Server takes it.
                return IsOffsetExpression(a[0]) ? Instant(a[0], c)
                    : TypeOf(a[0], c)?.Name == "datetimeoffset" ? Scalar(a[0], c)
                    : new PgAtTimeZone(AsTimestamp(a[0], c), PgLiteral.String("UTC"));
            case "TODATETIMEOFFSET":
                Expect(f, 2);
                return new PgAtTimeZone(new PgBinary("-", AsTimestamp(a[0], c), Offset(a[1], c, f)), PgLiteral.String("UTC"));
            default:
                Expect(f, 10);
                return Compat("datetimeoffsetfromparts", a.Select(p => Scalar(p, c)).ToList(), c, f);
        }
    }

    /// <summary>The wall-clock time SQL Server reads from an offset expression, or null for any other expression.</summary>
    private PgExpr? LocalTime(ScalarExpression e, ExpressionContext c)
    {
        if (Bare(e) is AtTimeZoneCall zoned)
            return new PgAtTimeZone(Instant(e, c), CompatIn(TimeZoneHelper, "time_zone", [Scalar(zoned.TimeZone, c)], c, zoned));
        if (OffsetFunction(e) is not { } name)
            return null;
        var f = (FunctionCall)Bare(e);
        var a = f.Parameters;
        switch (name)
        {
            case "SWITCHOFFSET":
                var instant = Instant(e, c);
                return new PgBinary("+", new PgAtTimeZone(instant, PgLiteral.String("UTC")), Offset(a[1], c, f));
            case "TODATETIMEOFFSET":
                Expect(f, 2);
                return AsTimestamp(a[0], c);
            default:
                Expect(f, 10);
                return Compat("datetime2fromparts", [.. a.Take(7).Select(p => Scalar(p, c)), Scalar(a[9], c)], c, f);
        }
    }

    /// <summary>SYSDATETIMEOFFSET(): the server's time, whose local time and offset are the session TimeZone's.</summary>
    private static bool IsServerTime(ScalarExpression e) =>
        Bare(e) is FunctionCall { CallTarget: null, Parameters.Count: 0 } f && f.FunctionName.Value.Equals("SYSDATETIMEOFFSET", StringComparison.OrdinalIgnoreCase);

    /// <summary>The value DATEPART and DATENAME read their part from.</summary>
    private PgExpr WallClock(ScalarExpression e, ExpressionContext c) =>
        IsServerTime(e) ? new PgKeyword("localtimestamp") : LocalTime(e, c) ?? AsTimestamp(e, c);

    /// <summary>WP 4.34: DATEPART(tzoffset, x), the offset in minutes, or DATENAME's, written +05:30.</summary>
    private PgExpr TzOffset(ScalarExpression e, bool asText, TSqlFragment source, ExpressionContext c)
    {
        if (IsServerTime(e) || IsOffsetExpression(e))
        {
            var instant = IsServerTime(e) ? new PgFunctionCall("now", []) : Instant(e, c);
            var offset = new PgBinary("-", WallClock(e, c), new PgAtTimeZone(instant, PgLiteral.String("UTC")));
            return asText ? CompatIn(TimeZoneHelper, "offset_text", [offset], c, source)
                : new PgCast(new PgBinary("/", new PgTemplate("extract(epoch FROM {0})", [offset]), new PgLiteral("60")), "integer");
        }
        string? type = TypeOf(e, c)?.Name;
        // A datetime2 has no offset: SQL Server gives 0.
        if (type == "datetime2")
            return new PgCase(null, [new PgWhen(new PgIsNull(Scalar(e, c), Negated: true), asText ? PgLiteral.String("+00:00") : new PgLiteral("0"))], null);
        throw Untranslatable(source, type switch
        {
            "datetime" or "smalldatetime" or "date" or "time" => $"the tzoffset of a {type}, which fails in SQL Server too (error 9810)",
            "datetimeoffset" => "the tzoffset of a stored or computed datetimeoffset: timestamptz keeps the instant, not the offset",
            _ => "the tzoffset of this value (translated for AT TIME ZONE, the offset functions, SYSDATETIMEOFFSET and datetime2)",
        });
    }

    /// <summary>AT TIME ZONE's value: a datetimeoffset stays an instant; anything else is a local time in the zone.</summary>
    private PgExpr ZoneOperand(ScalarExpression e, ExpressionContext c) =>
        IsOffsetExpression(e) ? Instant(e, c)
        : TypeOf(e, c)?.Name == "datetimeoffset" ? Scalar(e, c)
        : AsTimestamp(e, c);

    /// <summary>An offset ('+05:30' or minutes) as an interval.</summary>
    private PgExpr Offset(ScalarExpression offset, ExpressionContext c, TSqlFragment source) =>
        CompatIn(TimeZoneHelper, "offset_interval", [Scalar(offset, c)], c, source);

    private static void Expect(FunctionCall f, int count)
    {
        if (f.Parameters.Count != count)
            throw Untranslatable(f, $"{f.FunctionName.Value} with {f.Parameters.Count} arguments");
    }
}
