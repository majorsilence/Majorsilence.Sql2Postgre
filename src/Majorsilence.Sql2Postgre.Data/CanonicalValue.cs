using System.Globalization;
using System.Numerics;

namespace Majorsilence.Sql2Postgre.Data;

/// <summary>
/// Writes a value read from SQL Server or PostgreSQL as one canonical string, so the two engines'
/// values can be compared: by the both-engines tests, and by data verification. The two drivers
/// hand back different CLR types for the same SQL value (a SQL Server <c>date</c> arrives as a
/// <see cref="DateTime"/>, a PostgreSQL <c>timestamptz</c> as a UTC <see cref="DateTime"/>), so
/// formatting is by value and, where the CLR type alone is ambiguous, by the column's type name.
/// </summary>
public static class CanonicalValue
{
    /// <summary>The canonical form of SQL <c>NULL</c>.</summary>
    public const string Null = "\\N";

    /// <param name="value">The value as the driver returned it (<see cref="DBNull"/> is NULL).</param>
    /// <param name="typeName">The column's type name as the driver reports it (<c>GetDataTypeName</c>), when known.</param>
    public static string Format(object? value, string? typeName = null) => value switch
    {
        null or DBNull => Null,
        bool b => b ? "1" : "0",
        string s => s,
        char c => c.ToString(),
        sbyte or byte or short or ushort or int or uint or long or ulong or BigInteger =>
            Convert.ToString(value, CultureInfo.InvariantCulture)!,
        decimal d => FormatDecimal(d),
        double d => d.ToString("R", CultureInfo.InvariantCulture),
        float f => f.ToString("R", CultureInfo.InvariantCulture),
        DateOnly d => d.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture),
        DateTime dt when IsDateOnlyType(typeName) => dt.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture),
        DateTime dt => FormatTimestamp(dt, dt.Kind == DateTimeKind.Utc),
        DateTimeOffset dto => FormatTimestamp(dto.UtcDateTime, utc: true),
        TimeOnly t => FormatTime(t.ToTimeSpan()),
        TimeSpan ts => FormatTime(ts),
        Guid g => g.ToString("D"),
        byte[] bytes when typeName?.StartsWith("vector", StringComparison.Ordinal) == true => FormatFloats(PgvectorFloats(bytes)),
        byte[] bytes => Convert.ToHexStringLower(bytes),
        float[] floats => FormatFloats(floats),
        _ => Convert.ToString(value, CultureInfo.InvariantCulture) ?? Null,
    };

    /// <summary>
    /// A JSON document with no whitespace and each object's keys in ordinal order; numbers and
    /// strings as written. SQL Server's json and PostgreSQL's jsonb write the same document with
    /// different key order and spacing.
    /// </summary>
    public static string CanonicalJson(string json)
    {
        using var doc = System.Text.Json.JsonDocument.Parse(json);
        var buffer = new System.IO.MemoryStream();
        using (var writer = new System.Text.Json.Utf8JsonWriter(buffer, new System.Text.Json.JsonWriterOptions
               { Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping }))
            Write(doc.RootElement, writer);
        return System.Text.Encoding.UTF8.GetString(buffer.ToArray());

        static void Write(System.Text.Json.JsonElement e, System.Text.Json.Utf8JsonWriter w)
        {
            switch (e.ValueKind)
            {
                case System.Text.Json.JsonValueKind.Object:
                    w.WriteStartObject();
                    foreach (var p in e.EnumerateObject().OrderBy(p => p.Name, StringComparer.Ordinal))
                    {
                        w.WritePropertyName(p.Name);
                        Write(p.Value, w);
                    }
                    w.WriteEndObject();
                    break;
                case System.Text.Json.JsonValueKind.Array:
                    w.WriteStartArray();
                    foreach (var item in e.EnumerateArray())
                        Write(item, w);
                    w.WriteEndArray();
                    break;
                default:
                    e.WriteTo(w);
                    break;
            }
        }
    }

    /// <summary>pgvector's binary form (int16 dimensions, int16 unused, big-endian float4 elements) as its elements.</summary>
    private static float[] PgvectorFloats(byte[] bytes)
    {
        int n = System.Buffers.Binary.BinaryPrimitives.ReadInt16BigEndian(bytes);
        var floats = new float[n];
        for (int i = 0; i < n; i++)
            floats[i] = System.Buffers.Binary.BinaryPrimitives.ReadSingleBigEndian(bytes.AsSpan(4 + 4 * i));
        return floats;
    }

    private static string FormatFloats(float[] floats) =>
        "[" + string.Join(",", floats.Select(f => f.ToString("R", CultureInfo.InvariantCulture))) + "]";

    /// <summary>Invariant, no trailing zeros after the point, and negative zero as <c>0</c>.</summary>
    private static string FormatDecimal(decimal d)
    {
        string s = d.ToString(CultureInfo.InvariantCulture);
        if (s.Contains('.'))
            s = s.TrimEnd('0').TrimEnd('.');
        return s == "-0" ? "0" : s;
    }

    /// <summary>Microsecond precision (PostgreSQL's), truncated; <c>Z</c> marks a UTC instant.</summary>
    private static string FormatTimestamp(DateTime dt, bool utc)
    {
        long micro = dt.Ticks % TimeSpan.TicksPerSecond / 10;
        string text = string.Create(CultureInfo.InvariantCulture,
            $"{dt:yyyy-MM-dd}T{dt:HH:mm:ss}.{micro:000000}");
        return utc ? text + "Z" : text;
    }

    private static string FormatTime(TimeSpan ts)
    {
        long micro = ts.Ticks % TimeSpan.TicksPerSecond / 10;
        return string.Create(CultureInfo.InvariantCulture,
            $"{(int)ts.TotalHours:00}:{ts.Minutes:00}:{ts.Seconds:00}.{micro:000000}");
    }

    private static bool IsDateOnlyType(string? typeName) =>
        string.Equals(typeName, "date", StringComparison.OrdinalIgnoreCase);
}
