using System.Globalization;
using System.Text;
using Majorsilence.Sql2Postgre.Compat;
using Majorsilence.Sql2Postgre.Integration.Tests.Infrastructure;
using Majorsilence.Sql2Postgre.Model;
using Majorsilence.Sql2Postgre.Postgres;
using Majorsilence.Sql2Postgre.Translation.Semantics;

namespace Majorsilence.Sql2Postgre.Integration.Tests.Translation;

/// <summary>
/// WP 4.33: every zone SQL Server lists in sys.time_zone_info is mapped by mssql_compat.time_zone,
/// and gives the same offset from UTC as SQL Server at noon on the 15th of January, April, July and
/// October of 2022 to 2026. The two engines carry their own time zone data; where they differ, the
/// zone and instants are listed here.
/// </summary>
[Category("Containers")]
public class TimeZoneBothEnginesTests
{
    private static readonly string[] Instants =
        (from year in new[] { 2022, 2023, 2024, 2025, 2026 }
         from month in new[] { 1, 4, 7, 10 }
         select $"{year.ToString(CultureInfo.InvariantCulture)}-{month.ToString("00", CultureInfo.InvariantCulture)}-15 12:00:00").ToArray();

    /// <summary>Zones whose offsets the two engines' time zone data give differently, with the instants where they do.</summary>
    private static readonly Dictionary<string, string[]> KnownDifferences = new(StringComparer.Ordinal)
    {
        // SQL Server keeps the old Windows zone's summer time (+13); Asia/Kamchatka, and Russia, have had none since 2011.
        ["Kamchatka Standard Time"] = Instants.Where(i => !i.Contains("-01-", StringComparison.Ordinal)).ToArray(),
        // The same for the retired Mid-Atlantic zone: summer time that no IANA zone has.
        ["Mid-Atlantic Standard Time"] = Instants.Where(i => i.Contains("-04-", StringComparison.Ordinal) || i.Contains("-07-", StringComparison.Ordinal)).ToArray(),
        // The engines' time zone data differ on Morocco from late 2026.
        ["Morocco Standard Time"] = ["2026-01-15 12:00:00", "2026-10-15 12:00:00"],
    };

    /// <summary>
    /// WP 4.34: sys.time_zone_info as translated lists SQL Server's names, with the offset and
    /// summer time each zone has now. Zones the engines' time zone data differ on, in some part of
    /// the year, are compared by name only.
    /// </summary>
    [Test]
    public async Task TimeZoneInfoListsTheSameZones()
    {
        const string query = "SELECT name, current_utc_offset, is_currently_dst FROM sys.time_zone_info";
        var translation = ScriptTranslator.Translate(query, SemanticModel.Build(new SourceDatabase("", "", 160, [], [], [], [], [], [])),
            new ConversionOptions { TargetVersion = Engines.TargetVersion });
        Assert.That(translation.Prelude, Does.Contain("mssql_compat.sys_time_zone_info"));

        var sqlServer = await BothEngines.RunSqlServerAsync(query);
        var postgres = await BothEngines.RunPostgresAsync(translation.Body, translation.Prelude);

        // Alberta, British Columbia and Manitoba are the zones newer SQL Server 2022 images added (permanent
        // summer time, which Windows flags as summer time); the offset agrees, the flag may not.
        string[] differ = [.. KnownDifferences.Keys, "Cuba Standard Time", "Alberta Standard Time", "British Columbia Standard Time", "Manitoba Standard Time"];
        List<string> Rows(QueryResult result) =>
            result.Rows.Select(r => differ.Contains(r[0]) ? r[0] : string.Join(' ', r)).Order(StringComparer.Ordinal).ToList();
        Assert.That(Rows(postgres), Is.EqualTo(Rows(sqlServer)));
    }

    [Test]
    public async Task EveryZoneGivesTheSameOffsets()
    {
        var zones = (await BothEngines.RunSqlServerAsync("SELECT name FROM sys.time_zone_info ORDER BY name")).Rows.Select(r => (string)r[0]!).ToList();
        Assert.That(zones, Has.Count.GreaterThan(130));

        string values = string.Join(", ", zones.Select((z, i) => $"({i.ToString(CultureInfo.InvariantCulture)}, '{z.Replace("'", "''")}')"));
        string instants = string.Join(", ", Instants.Select(i => $"('{i}')"));
        var sqlServer = await BothEngines.RunSqlServerAsync(
            $"SELECT z.i, t.t, DATEPART(tzoffset, CAST(t.t AS datetime2) AT TIME ZONE z.name) FROM (VALUES {values}) AS z(i, name) CROSS JOIN (VALUES {instants}) AS t(t) ORDER BY z.i, t.t");

        var setup = new StringBuilder("CREATE SCHEMA mssql_compat;\n").Append(CompatScripts.Create("time_zone", "mssql_compat"));
        var postgres = await BothEngines.RunPostgresAsync(
            $"SELECT z.i, t.t, CAST(extract(epoch FROM t.t::timestamp - (mssql_compat.at_time_zone(t.t::timestamp, z.name) AT TIME ZONE 'UTC')) / 60 AS integer) FROM (VALUES {values}) AS z(i, name) CROSS JOIN (VALUES {instants}) AS t(t) ORDER BY z.i, t.t",
            setup.ToString());

        Assert.That(postgres.Rows, Has.Count.EqualTo(sqlServer.Rows.Count));
        var differences = sqlServer.Rows.Zip(postgres.Rows)
            .Where(p => Convert.ToInt32(p.First[2], CultureInfo.InvariantCulture) != Convert.ToInt32(p.Second[2], CultureInfo.InvariantCulture))
            .Select(p => (Zone: zones[Convert.ToInt32(p.First[0], CultureInfo.InvariantCulture)], At: (string)p.First[1]!, SqlServer: p.First[2], Postgres: p.Second[2]))
            .Where(d => !(KnownDifferences.TryGetValue(d.Zone, out var at) && at.Contains(d.At)))
            .ToList();
        Assert.That(differences, Is.Empty, string.Join("\n", differences.Select(d => $"{d.Zone} at {d.At}: SQL Server {d.SqlServer}, PostgreSQL {d.Postgres}")));
    }
}
