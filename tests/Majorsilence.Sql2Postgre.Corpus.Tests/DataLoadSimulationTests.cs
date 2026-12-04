using System.Globalization;
using Majorsilence.Sql2Postgre.Integration.Tests.Infrastructure;
using Majorsilence.Sql2Postgre.Model;
using Majorsilence.Sql2Postgre.Postgres;
using Microsoft.Data.SqlClient;
using Npgsql;

namespace Majorsilence.Sql2Postgre.Corpus.Tests;

/// <summary>
/// WideWorldImporters' data-load simulation, run on both engines from the same backup: the
/// original procedures on SQL Server, the converted ones on PostgreSQL, the same three days with
/// the same arguments. The simulation draws customers, items and quantities at random (NEWID,
/// RAND), so the rows differ; what must agree is what the procedures do with them: orders on each
/// day, lines per order, invoices for what was picked, and the business rules the rows obey.
/// </summary>
[Category("Containers")]
[Category("Corpus")]
public class DataLoadSimulationTests
{
    /// <summary>A restore of its own: the run adds rows, which the shared WideWorldImporters must not see.</summary>
    private static readonly CorpusEntry Entry = new("WideWorldImporters_DataLoad", "WideWorldImporters-Full.bak");

    private const string Start = "2016-06-01";
    private const string End = "2016-06-03";
    private const int OrdersPerDay = 60;

    private static readonly string[] Measures =
    [
        // Orders on each of the three days (Wednesday to Friday: no weekend factor).
        "orders",
        "order_days",
        "lines",
        "invoices",
        "invoice_lines",
        "customer_transactions",
        "stock_transactions",
        "purchase_orders",
    ];

    private Dictionary<string, decimal> _sqlServer = null!;
    private Dictionary<string, decimal> _postgres = null!;
    private Dictionary<string, decimal> _sqlServerRules = null!;
    private Dictionary<string, decimal> _postgresRules = null!;
    private PostgresDatabase? _target;

    [OneTimeSetUp]
    public async Task RunBoth()
    {
        _target = await PostgresDatabase.CreateAsync("wwi_dataload");
        var migrated = await CorpusMigration.MigrateAsync(Entry, CorpusMigration.DefaultOptions, _target.ConnectionString);
        Assert.That(migrated.After.Failed + migrated.Before.Failed, Is.Zero, "the migration applies");

        await using (var conn = new SqlConnection(migrated.SourceConnection))
        {
            await conn.OpenAsync();
            // Each row the simulation writes to a memory-optimized table is a commit; forced
            // delayed durability stops each from waiting on the disk (minutes instead of hours on
            // Docker Desktop). It changes when the log reaches the disk, not what is written.
            await Sql(conn, $"ALTER DATABASE [{Entry.Database}] SET DELAYED_DURABILITY = FORCED");
            await Sql(conn, "EXEC DataLoadSimulation.Configuration_ApplyDataLoadSimulationProcedures");
            await Sql(conn, $"""
                EXEC DataLoadSimulation.DailyProcessToCreateHistory @StartDate = '{Start}', @EndDate = '{End}',
                    @AverageNumberOfCustomerOrdersPerDay = {OrdersPerDay}, @SaturdayPercentageOfNormalWorkDay = 50,
                    @SundayPercentageOfNormalWorkDay = 0, @UpdateCustomFields = 0, @IsSilentMode = 1, @AreDatesPrinted = 0
                """);
            _sqlServer = await ReadAsync(conn, MeasureSql(Tsql));
            _sqlServerRules = await ReadAsync(conn, RulesSql(Tsql));
        }

        await using (var conn = new NpgsqlConnection(_target.ConnectionString))
        {
            await conn.OpenAsync();
            await Pg(conn, "CALL dataloadsimulation.configuration_applydataloadsimulationprocedures()");
            await Pg(conn, $"CALL dataloadsimulation.dailyprocesstocreatehistory('{Start}', '{End}', {OrdersPerDay}, 50, 0, false, true, false)");
            _postgres = await ReadAsync(conn, MeasureSql(Postgres));
            _postgresRules = await ReadAsync(conn, RulesSql(Postgres));
        }
        // The counts go to tests/corpus/results/ with the scans', for BACKLOG.md.
        string dir = Path.Combine(CorpusSource.Directory, "results");
        Directory.CreateDirectory(dir);
        File.WriteAllText(Path.Combine(dir, $"WideWorldImporters-dataload-pg{Engines.TargetVersion}.json"),
            System.Text.Json.JsonSerializer.Serialize(new { SqlServer = _sqlServer, PostgreSql = _postgres, SqlServerRules = _sqlServerRules, PostgreSqlRules = _postgresRules },
                new System.Text.Json.JsonSerializerOptions { WriteIndented = true }));
        TestContext.Out.WriteLine($"SQL Server: {Show(_sqlServer)}; {Show(_sqlServerRules)}");
        TestContext.Out.WriteLine($"PostgreSQL: {Show(_postgres)}; {Show(_postgresRules)}");
    }

    [OneTimeTearDown]
    public async Task Drop()
    {
        if (_target is not null)
            await _target.DisposeAsync();
    }

    private static string Show(Dictionary<string, decimal> values) =>
        string.Join(", ", values.Select(kv => $"{kv.Key} {kv.Value.ToString(CultureInfo.InvariantCulture)}"));

    [Test]
    public void BothEnginesAddOrdersOnEachDay()
    {
        Assert.Multiple(() =>
        {
            Assert.That(_sqlServer["order_days"], Is.EqualTo(3m), "SQL Server");
            Assert.That(_postgres["order_days"], Is.EqualTo(3m), "PostgreSQL");
        });
    }

    /// <summary>
    /// Each count from the converted procedures is within half to twice SQL Server's: the
    /// simulation's randomness moves them by a few tens of percent, a translation fault (a branch
    /// never taken, a loop that stops early, a filter that drops rows) by far more.
    /// </summary>
    [TestCaseSource(nameof(Measures))]
    public void TheSameVolume(string measure)
    {
        decimal ss = _sqlServer[measure], pg = _postgres[measure];
        Assert.That(ss, Is.GreaterThan(0m), $"SQL Server adds {measure}");
        Assert.That(pg, Is.InRange(ss / 2, ss * 2), $"{measure}: SQL Server {ss}, PostgreSQL {pg}");
    }

    /// <summary>Rules every row the simulation writes keeps, on both engines: each is 0 when kept.</summary>
    [Test]
    public void TheSameRulesHold()
    {
        Assert.Multiple(() =>
        {
            foreach (var (rule, value) in _sqlServerRules)
            {
                Assert.That(value, Is.Zero, $"SQL Server: {rule}");
                Assert.That(_postgresRules[rule], Is.Zero, $"PostgreSQL: {rule}");
            }
        });
    }

    private sealed record Dialect(Func<string, string> Table, Func<string, string> Column);

    private static readonly Dialect Tsql = new(t => t, c => c);

    private static readonly Dialect Postgres = new(t => t.ToLowerInvariant(), c => c.ToLowerInvariant());

    private static string MeasureSql(Dialect d)
    {
        string T(string t) => d.Table(t);
        string C(string c) => d.Column(c);
        string since = $"'{Start}'";
        return $"""
            SELECT
              (SELECT COUNT(*) FROM {T("Sales.Orders")} WHERE {C("OrderDate")} >= {since}) AS orders,
              (SELECT COUNT(DISTINCT {C("OrderDate")}) FROM {T("Sales.Orders")} WHERE {C("OrderDate")} >= {since}) AS order_days,
              (SELECT COUNT(*) FROM {T("Sales.OrderLines")} AS l JOIN {T("Sales.Orders")} AS o ON o.{C("OrderID")} = l.{C("OrderID")} WHERE o.{C("OrderDate")} >= {since}) AS lines,
              (SELECT COUNT(*) FROM {T("Sales.Invoices")} WHERE {C("InvoiceDate")} >= {since}) AS invoices,
              (SELECT COUNT(*) FROM {T("Sales.InvoiceLines")} AS l JOIN {T("Sales.Invoices")} AS i ON i.{C("InvoiceID")} = l.{C("InvoiceID")} WHERE i.{C("InvoiceDate")} >= {since}) AS invoice_lines,
              (SELECT COUNT(*) FROM {T("Sales.CustomerTransactions")} WHERE {C("TransactionDate")} >= {since}) AS customer_transactions,
              (SELECT COUNT(*) FROM {T("Warehouse.StockItemTransactions")} WHERE {C("TransactionOccurredWhen")} >= {since}) AS stock_transactions,
              (SELECT COUNT(*) FROM {T("Purchasing.PurchaseOrders")} WHERE {C("OrderDate")} >= {since}) AS purchase_orders
            """;
    }

    private static string RulesSql(Dialect d)
    {
        string T(string t) => d.Table(t);
        string C(string c) => d.Column(c);
        string since = $"'{Start}'";
        return $"""
            SELECT
              (SELECT COUNT(*) FROM {T("Sales.Orders")} AS o WHERE o.{C("OrderDate")} >= {since}
                 AND NOT EXISTS (SELECT 1 FROM {T("Sales.OrderLines")} AS l WHERE l.{C("OrderID")} = o.{C("OrderID")})) AS orders_without_lines,
              (SELECT COUNT(*) FROM {T("Sales.Orders")} WHERE {C("OrderDate")} > '{End}') AS orders_after_the_last_day,
              (SELECT COUNT(*) FROM {T("Sales.Invoices")} AS i WHERE i.{C("InvoiceDate")} >= {since}
                 AND NOT EXISTS (SELECT 1 FROM {T("Sales.InvoiceLines")} AS l WHERE l.{C("InvoiceID")} = i.{C("InvoiceID")})) AS invoices_without_lines,
              (SELECT COUNT(*) FROM {T("Sales.Invoices")} AS i WHERE i.{C("InvoiceDate")} >= {since}
                 AND NOT EXISTS (SELECT 1 FROM {T("Sales.CustomerTransactions")} AS t WHERE t.{C("InvoiceID")} = i.{C("InvoiceID")})) AS invoices_without_transactions,
              (SELECT COUNT(*) FROM {T("Sales.OrderLines")} AS l JOIN {T("Sales.Orders")} AS o ON o.{C("OrderID")} = l.{C("OrderID")}
                 WHERE o.{C("OrderDate")} >= {since} AND (l.{C("Quantity")} <= 0 OR l.{C("PickedQuantity")} > l.{C("Quantity")})) AS lines_with_bad_quantities,
              (SELECT COUNT(*) FROM {T("Warehouse.StockItemHoldings")} WHERE {C("QuantityOnHand")} < 0) AS negative_stock
            """;
    }

    private static async Task Sql(SqlConnection conn, string sql)
    {
        await using var cmd = new SqlCommand(sql, conn) { CommandTimeout = 0 };
        await cmd.ExecuteNonQueryAsync();
    }

    private static async Task Pg(NpgsqlConnection conn, string sql)
    {
        await using var cmd = new NpgsqlCommand(sql, conn) { CommandTimeout = 0 };
        await cmd.ExecuteNonQueryAsync();
    }

    private static async Task<Dictionary<string, decimal>> ReadAsync(System.Data.Common.DbConnection conn, string sql)
    {
        await using var cmd = conn.CreateCommand();
        cmd.CommandText = sql;
        cmd.CommandTimeout = 0;
        await using var reader = await cmd.ExecuteReaderAsync();
        Assert.That(await reader.ReadAsync(), Is.True);
        var values = new Dictionary<string, decimal>(StringComparer.Ordinal);
        for (int i = 0; i < reader.FieldCount; i++)
            values[reader.GetName(i)] = Convert.ToDecimal(reader.GetValue(i), CultureInfo.InvariantCulture);
        return values;
    }
}
