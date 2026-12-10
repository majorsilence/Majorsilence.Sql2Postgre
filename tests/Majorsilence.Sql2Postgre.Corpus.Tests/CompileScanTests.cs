using System.Text.Json;
using Majorsilence.Sql2Postgre.Data;
using Majorsilence.Sql2Postgre.Integration.Tests.Infrastructure;
using Majorsilence.Sql2Postgre.Model;
using Majorsilence.Sql2Postgre.Postgres;
using Majorsilence.Sql2Postgre.SqlServer;

namespace Majorsilence.Sql2Postgre.Corpus.Tests;

/// <summary>What one migration of a corpus database did, in counts only.</summary>
public sealed record ScanResult(string Database, int PostgresVersion,
    IReadOnlyDictionary<string, int> ObjectsByStatus, IReadOnlyDictionary<string, int> DiagnosticsByCode,
    IReadOnlyList<string> ApplyFailures, IReadOnlyList<string> CopyFailures, IReadOnlyList<string> VerifyFailures,
    long RowsCopied)
{
    /// <summary>What is left untranslated in code (S2P0206, S2P5060 and S2P5070), by the start of each message.</summary>
    public IReadOnlyDictionary<string, int> Untranslated { get; init; } = new Dictionary<string, int>();

    public bool Clean => ApplyFailures.Count == 0 && CopyFailures.Count == 0 && VerifyFailures.Count == 0;
}

/// <summary>
/// The Stage 1 measure: each public sample database is migrated into a fresh PostgreSQL database
/// (schema up to the tables, data, the rest of the schema, checksum verification). Every object
/// that is not Manual must apply, every table must copy and verify. The counts go to
/// <c>tests/corpus/results/</c> for BACKLOG.md. A positive control proves the scan can fail.
/// </summary>
[Category("Containers")]
[Category("Corpus")]
public class CompileScanTests
{
    public static IEnumerable<TestCaseData> Databases() =>
        CorpusEntry.All.Select(e => new TestCaseData(e).SetName($"CompileScan({e.Database})"));

    [TestCaseSource(nameof(Databases))]
    public async Task MigratesWithoutFailures(CorpusEntry entry)
    {
        var result = await ScanAsync(entry);
        Record(result);
        Assert.Multiple(() =>
        {
            Assert.That(result.ApplyFailures, Is.Empty, "objects that are not Manual must apply");
            Assert.That(result.CopyFailures, Is.Empty, "every table must copy");
            Assert.That(result.VerifyFailures, Is.Empty, "every table must verify");
            Assert.That(result.DiagnosticsByCode.Keys, Has.None.StartsWith(DiagnosticCodes.InternalError), "no internal errors (S2P9001)");
        });
    }

    public static IEnumerable<TestCaseData> SpatialDatabases() =>
        CorpusEntry.All.Where(e => e.Database is "AdventureWorks2022" or "WideWorldImporters" or "WideWorldImportersDW")
            .Select(e => new TestCaseData(e).SetName($"CompileScanPostGis({e.Database})"));

    /// <summary>
    /// The databases with geography columns, migrated with <c>postgis</c> into PostGIS: the columns
    /// are PostGIS types, copied as EWKB and verified as EWKB, and spatial indexes are GiST.
    /// </summary>
    [TestCaseSource(nameof(SpatialDatabases))]
    public async Task MigratesWithPostGis(CorpusEntry entry)
    {
        var options = CorpusMigration.DefaultOptions with { Extensions = new HashSet<string> { PermittedExtensions.PostGis } };
        var result = await ScanAsync(entry, options, await Engines.PostGisAsync());
        Record(result, "-postgis");
        Assert.Multiple(() =>
        {
            Assert.That(result.ApplyFailures, Is.Empty, "objects that are not Manual must apply");
            Assert.That(result.CopyFailures, Is.Empty, "every table must copy");
            Assert.That(result.VerifyFailures, Is.Empty, "every table must verify");
            Assert.That(result.DiagnosticsByCode.Keys, Has.None.StartsWith(DiagnosticCodes.InternalError), "no internal errors (S2P9001)");
        });
    }

    /// <summary>
    /// WideWorldImporters migrated with <c>pgaudit</c> into a PostgreSQL that has it loaded: its two
    /// auditing procedures convert (they are Manual without it), and nothing else is.
    /// </summary>
    [Test]
    public async Task MigratesWithPgAudit()
    {
        var entry = CorpusEntry.All.Single(e => e.Database == "WideWorldImporters");
        var options = CorpusMigration.DefaultOptions with { Extensions = new HashSet<string> { PermittedExtensions.PgAudit } };
        await using var target = await PostgresDatabase.CreateAsync("wwi_audit", (await Engines.PgAuditAsync()).GetConnectionString());
        var migrated = await CorpusMigration.MigrateAsync(entry, options, target.ConnectionString);
        var result = Summarize(migrated);
        Record(result, "-pgaudit");
        Assert.Multiple(() =>
        {
            Assert.That(result.ApplyFailures, Is.Empty, "objects that are not Manual must apply");
            Assert.That(result.CopyFailures, Is.Empty, "every table must copy");
            Assert.That(result.VerifyFailures, Is.Empty, "every table must verify");
            Assert.That(result.DiagnosticsByCode.Keys, Has.None.StartsWith(DiagnosticCodes.InternalError), "no internal errors (S2P9001)");
            Assert.That(migrated.Conversion.Objects.Where(o => o.Status == ObjectStatus.Manual).Select(o => o.TargetName), Is.Empty);
        });
    }

    /// <summary>
    /// A deliberately wrong mapping (an identity column typed as date) must be reported. If this
    /// passes silently the scan cannot see failures and its zeros mean nothing.
    /// </summary>
    [Test]
    public async Task PositiveControlIsCaught()
    {
        var entry = CorpusEntry.All.Single(e => e.Database == "Northwind");
        var broken = CorpusMigration.DefaultOptions with { TypeOverrides = new Dictionary<string, string> { ["dbo.Orders.OrderID"] = "date" } };
        var result = await ScanAsync(entry, broken);
        Assert.That(result.Clean, Is.False);
        Assert.That(result.ApplyFailures.Concat(result.CopyFailures), Has.Some.Contains("orders"));
    }

    /// <summary>Scans the shared default-options migration.</summary>
    public static async Task<ScanResult> ScanAsync(CorpusEntry entry) => Summarize(await CorpusMigration.DefaultAsync(entry));

    /// <summary>Scans a migration of its own with these options, on the shared PostgreSQL or the given server.</summary>
    public static async Task<ScanResult> ScanAsync(CorpusEntry entry, ConversionOptions options, string? maintenance = null)
    {
        await using var target = await PostgresDatabase.CreateAsync(entry.Database.ToLowerInvariant(), maintenance ?? await Engines.PostgresAsync());
        return Summarize(await CorpusMigration.MigrateAsync(entry, options, target.ConnectionString));
    }

    private static ScanResult Summarize(MigratedDatabase m)
    {
        var (entry, read, conversion, before, after, copy, verify) = (m.Entry, m.Read, m.Conversion, m.Before, m.After, m.Copy, m.Verify);
        var manual = conversion.Objects.Where(o => o.Status == ObjectStatus.Manual).Select(o => o.TargetName).ToHashSet();
        var applyFailures = before.Outcomes.Concat(after.Outcomes)
            .Where(o => o.Status == ApplyStatus.Failed && !manual.Contains(o.TargetName))
            .Select(o => $"{o.Kind} {o.TargetName}: {o.SqlState} {o.Message}").ToList();

        var diagnostics = read.Diagnostics.Concat(conversion.Diagnostics).Concat(conversion.Objects.SelectMany(o => o.Diagnostics))
            .Concat(copy.Diagnostics)
            .GroupBy(d => $"{d.Code} {d.Severity}").OrderBy(g => g.Key, StringComparer.Ordinal).ToDictionary(g => g.Key, g => g.Count());
        var statuses = conversion.Objects.GroupBy(o => $"{o.Kind} {o.Status}").OrderBy(g => g.Key, StringComparer.Ordinal)
            .ToDictionary(g => g.Key, g => g.Count());

        int.TryParse(Engines.PostgresVersion, out int pg);
        var untranslated = conversion.Objects.SelectMany(o => o.Diagnostics)
            .Where(d => d.Code is DiagnosticCodes.ProceduralStatement or DiagnosticCodes.DynamicSqlUntranslatable or DiagnosticCodes.DdlInRoutine)
            .GroupBy(d => $"{d.Code} {Kind(d.Message)}").OrderByDescending(g => g.Count()).ToDictionary(g => g.Key, g => g.Count());
        return new ScanResult(entry.Database, pg, statuses, diagnostics, applyFailures,
            copy.Tables.Where(t => t.Error is not null).Select(t => $"{t.Target}: {t.Error}").ToList(),
            verify.Tables.Where(t => !t.Passed).Select(t => $"{t.Target}: {t.SourceRows} vs {t.TargetRows} rows, checksum {(t.ChecksumMatches == true ? "ok" : "differs")}").ToList(),
            copy.Tables.Sum(t => t.Rows))
        { Untranslated = untranslated };
    }

    /// <summary>A message without the statement it quotes: the part before the first ':' (or its first 80 characters).</summary>
    private static string Kind(string message)
    {
        int colon = message.IndexOf(':');
        string head = colon > 0 ? message[..colon] : message;
        return head.Length > 80 ? head[..80] : head;
    }

    private static void Record(ScanResult result, string suffix = "")
    {
        string dir = Path.Combine(CorpusSource.Directory, "results");
        System.IO.Directory.CreateDirectory(dir);
        File.WriteAllText(Path.Combine(dir, $"{result.Database}-pg{result.PostgresVersion}{suffix}.json"),
            JsonSerializer.Serialize(result, new JsonSerializerOptions { WriteIndented = true }));
        TestContext.Out.WriteLine($"{result.Database} on PostgreSQL {result.PostgresVersion}: {result.RowsCopied} rows, "
                                  + $"{result.ApplyFailures.Count} apply / {result.CopyFailures.Count} copy / {result.VerifyFailures.Count} verify failures");
        foreach (var f in result.ApplyFailures.Concat(result.CopyFailures).Concat(result.VerifyFailures))
            TestContext.Out.WriteLine("  " + f);
    }
}
