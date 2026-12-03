using Majorsilence.Sql2Postgre.Integration.Tests.Infrastructure;
using Majorsilence.Sql2Postgre.Model;
using Majorsilence.Sql2Postgre.Postgres;
using Majorsilence.Sql2Postgre.SqlServer;
using Npgsql;
using Testcontainers.PostgreSql;

namespace Majorsilence.Sql2Postgre.Integration.Tests.Translation;

/// <summary>
/// WP 4.29: SQL Server Audit over pgaudit. The converted procedures create an audit and its
/// specifications (disabled, as in SQL Server), switch them on, and pgaudit then logs what they
/// name; changing and dropping them undoes it. Runs on a PostgreSQL with pgaudit loaded.
/// </summary>
[Category("Containers")]
public class AuditPgAuditTests
{
    private const string Script = """
        CREATE SCHEMA Sales;
        GO
        CREATE TABLE Sales.Ledger (Id int NOT NULL CONSTRAINT PK_Ledger PRIMARY KEY, Amount money NOT NULL);
        GO
        CREATE TABLE Sales.Notes (Id int NOT NULL CONSTRAINT PK_Notes PRIMARY KEY, Note nvarchar(100) NULL);
        GO
        CREATE PROCEDURE dbo.ApplyAuditing AS
        BEGIN
            IF NOT EXISTS (SELECT 1 FROM sys.server_audits WHERE name = N'Shop_Audit')
            BEGIN
                DECLARE @SQL nvarchar(max) = N'
        USE master;
        CREATE SERVER AUDIT [Shop_Audit] TO APPLICATION_LOG WITH (QUEUE_DELAY = 1000, ON_FAILURE = CONTINUE);';
                EXECUTE (@SQL);
            END;
            IF NOT EXISTS (SELECT 1 FROM sys.server_audit_specifications WHERE name = N'Shop_Server')
            BEGIN
                SET @SQL = N'
        USE master;
        CREATE SERVER AUDIT SPECIFICATION [Shop_Server] FOR SERVER AUDIT [Shop_Audit]
        ADD (AUDIT_CHANGE_GROUP),
        ADD (DATABASE_CHANGE_GROUP),
        ADD (DATABASE_ROLE_MEMBER_CHANGE_GROUP),
        ADD (FAILED_LOGIN_GROUP);';
                EXECUTE (@SQL);
            END;
            IF NOT EXISTS (SELECT 1 FROM sys.database_audit_specifications WHERE name = N'Shop_Database')
            BEGIN
                SET @SQL = N'
        CREATE DATABASE AUDIT SPECIFICATION [Shop_Database] FOR SERVER AUDIT [Shop_Audit]
        ADD (SCHEMA_OBJECT_CHANGE_GROUP),
        ADD (SELECT ON OBJECT::[Sales].[Ledger] BY [public]),
        ADD (INSERT, UPDATE, DELETE ON OBJECT::Sales.Ledger BY [dbo]),
        ADD (SELECT ON SCHEMA::Sales BY [public]),
        ADD (EXECUTE ON DATABASE::Shop BY [public]),
        ADD (REFERENCES ON OBJECT::Sales.Ledger BY [public]);';
                EXECUTE (@SQL);
            END;
        END;
        GO
        CREATE PROCEDURE dbo.RemoveAuditing AS
        BEGIN
            IF EXISTS (SELECT 1 FROM sys.database_audit_specifications WHERE name = N'Shop_Database')
                EXECUTE (N'DROP DATABASE AUDIT SPECIFICATION Shop_Database;');
            IF EXISTS (SELECT 1 FROM sys.server_audit_specifications WHERE name = N'Shop_Server')
                EXECUTE (N'USE master; DROP SERVER AUDIT SPECIFICATION Shop_Server;');
            IF EXISTS (SELECT 1 FROM sys.server_audits WHERE name = N'Shop_Audit')
                EXECUTE (N'USE master; DROP SERVER AUDIT [Shop_Audit];');
        END;
        GO
        CREATE PROCEDURE dbo.SwitchAuditing @On bit AS
        BEGIN
            IF @On = 1
            BEGIN
                ALTER SERVER AUDIT [Shop_Audit] WITH (STATE = ON);
                ALTER SERVER AUDIT SPECIFICATION [Shop_Server] WITH (STATE = ON);
                ALTER DATABASE AUDIT SPECIFICATION [Shop_Database] WITH (STATE = ON);
            END
            ELSE
            BEGIN
                ALTER DATABASE AUDIT SPECIFICATION [Shop_Database] WITH (STATE = OFF);
                ALTER SERVER AUDIT SPECIFICATION [Shop_Server] WITH (STATE = OFF);
                ALTER SERVER AUDIT [Shop_Audit] WITH (STATE = OFF);
            END;
            ALTER DATABASE AUDIT SPECIFICATION [Shop_Database] ADD (DELETE ON OBJECT::Sales.Notes BY [public]), DROP (SELECT ON SCHEMA::Sales BY [public]), DROP (DATABASE_CHANGE_GROUP);
        END;
        """;

    private static readonly ConversionOptions Options = new()
        { TargetVersion = Engines.TargetVersion, Extensions = new HashSet<string> { PermittedExtensions.PgAudit } };

    private PostgreSqlContainer _server = null!;
    private PostgresDatabase _target = null!;
    private string _connection = null!;
    private SqlServerDatabase _source = null!;

    [OneTimeSetUp]
    public async Task Migrate()
    {
        _server = await Engines.PgAuditAsync();
        _source = await SqlServerDatabase.CreateAsync(Script, "audit");
        var db = (await SqlServerCatalogReader.ReadAsync(_source.ConnectionString)).Database;
        var schema = SchemaConverter.Convert(db, Options);
        Assert.That(schema.Objects.Where(o => o.Status == ObjectStatus.Manual).Select(o => $"{o.Source}: {string.Join("; ", o.Diagnostics.Select(d => d.Message))}"), Is.Empty);
        Assert.That(schema.Objects.Any(o => o.Kind == ObjectKind.Extension && o.TargetName == "pgaudit"), Is.True);
        _target = await PostgresDatabase.CreateAsync("audit", _server.GetConnectionString());
        // Each statement on a connection of its own, so a setting ALTER DATABASE … SET made applies to it.
        _connection = new NpgsqlConnectionStringBuilder(_target.ConnectionString) { Pooling = false }.ConnectionString;
        var applied = await PgApplier.ApplyAsync(schema.Objects, _target.ConnectionString);
        Assert.That(applied.Failed, Is.Zero, string.Join("\n", applied.Outcomes.Where(o => o.Status == ApplyStatus.Failed).Select(o => $"{o.TargetName}: {o.Message}")));
    }

    [OneTimeTearDown]
    public async Task Drop()
    {
        if (_target is not null)
            await _target.DisposeAsync();
        if (_source is not null)
            await _source.DisposeAsync();
    }

    private async Task<string?> Text(string sql)
    {
        await using var conn = new NpgsqlConnection(_connection);
        await conn.OpenAsync();
        return (await new NpgsqlCommand(sql, conn).ExecuteScalarAsync()) is string s ? s : null;
    }

    private async Task Run(string sql)
    {
        await using var conn = new NpgsqlConnection(_connection);
        await conn.OpenAsync();
        await new NpgsqlCommand(sql, conn).ExecuteNonQueryAsync();
    }

    private Task<string?> Setting(string name) => Text($"SELECT mssql_compat.database_setting('{name}')");

    private async Task<string> LogSince(DateTime since)
    {
        var (_, stderr) = await _server.GetLogsAsync(since);
        return stderr;
    }

    [Test]
    public async Task TheAuditLifecycle()
    {
        // Created disabled, as in SQL Server: pgaudit has nothing to do yet.
        await Run("CALL public.applyauditing()");
        Assert.That(await Text("SELECT string_agg(name || ':' || is_state_enabled, ',' ORDER BY name) FROM mssql_compat.sys_server_audits"), Is.EqualTo("Shop_Audit:false"));
        Assert.That(await Text("SELECT string_agg(name || ':' || is_state_enabled, ',') FROM mssql_compat.sys_server_audit_specifications"), Is.EqualTo("Shop_Server:false"));
        Assert.That(await Text("SELECT string_agg(name || ':' || is_state_enabled, ',') FROM mssql_compat.sys_database_audit_specifications"), Is.EqualTo("Shop_Database:false"));
        Assert.That(await Setting("pgaudit.log"), Is.Null);
        Assert.That(await Setting("pgaudit.role"), Is.Null);
        // Running it again changes nothing: the existence checks see them.
        await Run("CALL public.applyauditing()");
        Assert.That(await Text("SELECT count(*)::text FROM mssql_compat.audit_actions"), Is.EqualTo("12"));
        DateTime before = DateTime.UtcNow.AddSeconds(-1);
        await Run("SELECT count(*) FROM sales.ledger");
        Assert.That(await LogSince(before), Does.Not.Contain("AUDIT:"));

        // Switched on: the classes of the action groups (audit change and failed login have none)
        // and a role granted what the object actions name.
        await Run("CALL public.switchauditing(true)");
        Assert.That(await Text("SELECT string_agg(name || ':' || is_state_enabled, ',') FROM mssql_compat.sys_server_audits"), Is.EqualTo("Shop_Audit:true"));
        Assert.That(await Setting("pgaudit.log"), Is.EqualTo("ddl,function,role"));
        Assert.That(await Setting("pgaudit.role"), Is.EqualTo("mssql_compat_audit"));
        // SwitchAuditing added DELETE ON sales.notes and dropped SELECT ON SCHEMA::Sales and DATABASE_CHANGE_GROUP.
        Assert.That(await Text("SELECT string_agg(action || ':' || COALESCE(object_name, '-'), ',' ORDER BY action, object_name) FROM mssql_compat.audit_actions WHERE scope = 'DATABASE'"),
            Does.Contain("DELETE:notes").And.Not.Contain("DATABASE_CHANGE_GROUP"));
        Assert.That(await Text("SELECT has_table_privilege('mssql_compat_audit', 'sales.notes', 'DELETE')::text"), Is.EqualTo("true"));
        Assert.That(await Text("SELECT has_table_privilege('mssql_compat_audit', 'sales.notes', 'SELECT')::text"), Is.EqualTo("false"));
        Assert.That(await Text("SELECT has_table_privilege('mssql_compat_audit', 'sales.ledger', 'SELECT')::text"), Is.EqualTo("true"));

        // pgaudit logs what they name, from a new session.
        before = DateTime.UtcNow.AddSeconds(-1);
        await Run("SELECT count(*) FROM sales.ledger");
        await Run("INSERT INTO sales.ledger (id, amount) VALUES (1, 10)");
        await Run("CREATE TABLE public.audited_ddl (x int)");
        await Run("CREATE ROLE audited_role");
        await Task.Delay(500);
        string log = await LogSince(before);
        Assert.That(log, Does.Contain("AUDIT: OBJECT").And.Contain("sales.ledger"), log);
        Assert.That(log, Does.Contain("AUDIT: SESSION").And.Contain("DDL,CREATE TABLE").And.Contain("audited_ddl"), log);
        Assert.That(log, Does.Contain("ROLE,CREATE ROLE"), log);

        // Switched off and removed: nothing is left set, granted or listed.
        await Run("CALL public.switchauditing(false)");
        Assert.That(await Setting("pgaudit.log"), Is.Null);
        Assert.That(await Setting("pgaudit.role"), Is.Null);
        await Run("CALL public.removeauditing()");
        Assert.That(await Text("SELECT count(*)::text FROM mssql_compat.audit_actions"), Is.EqualTo("0"));
        Assert.That(await Text("SELECT count(*)::text FROM mssql_compat.sys_server_audits"), Is.EqualTo("0"));
        Assert.That(await Text("SELECT has_table_privilege('mssql_compat_audit', 'sales.ledger', 'SELECT')::text"), Is.EqualTo("false"));
        // Running it again drops nothing and does not fail: the existence checks see none.
        await Run("CALL public.removeauditing()");
    }

    [Test]
    public async Task WhatIsEnabledMustBeDisabledBeforeItIsDropped()
    {
        await Run("CALL public.applyauditing()");
        await Run("CALL public.switchauditing(true)");
        // As in SQL Server (33071): an enabled specification, or audit, cannot be dropped.
        await Assert.ThatAsync(() => Run("CALL public.removeauditing()"),
            Throws.TypeOf<PostgresException>().With.Property("MessageText").Contains("requires audit specification to be disabled"));
        await Assert.ThatAsync(() => Run("DELETE FROM mssql_compat.server_audits WHERE name = mssql_compat.server_audit('Shop_Audit', 'drop', true)"),
            Throws.TypeOf<PostgresException>().With.Property("MessageText").Contains("requires audit to be disabled"));
        await Run("CALL public.switchauditing(false)");
        // Dropping an audit drops its specifications and what they audit.
        await Run("DELETE FROM mssql_compat.server_audits WHERE name = mssql_compat.server_audit('Shop_Audit', 'drop', true)");
        Assert.That(await Text("SELECT (SELECT count(*) FROM mssql_compat.audit_specifications) + (SELECT count(*) FROM mssql_compat.audit_actions) || ''"), Is.EqualTo("0"));
    }

    [Test]
    public async Task WhatIsNotThereFailsAsInSqlServer()
    {
        await Assert.ThatAsync(() => Run("DELETE FROM mssql_compat.server_audits WHERE name = mssql_compat.server_audit('Nope')"),
            Throws.TypeOf<PostgresException>().With.Property("MessageText").Contains("because it does not exist"));
        await Assert.ThatAsync(() => Run("INSERT INTO mssql_compat.audit_specifications (scope, name, audit) VALUES ('SERVER', 'Orphan', 'Nope')"),
            Throws.TypeOf<PostgresException>().With.Property("SqlState").EqualTo(PostgresErrorCodes.ForeignKeyViolation));
    }
}
