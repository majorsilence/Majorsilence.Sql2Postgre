using System.Text.RegularExpressions;
using Majorsilence.Sql2Postgre.Model;
using Majorsilence.Sql2Postgre.Shared;
using Majorsilence.Sql2Postgre.Translation.Names;
using Majorsilence.Sql2Postgre.Translation.PgAst;
using Microsoft.SqlServer.TransactSql.ScriptDom;

namespace Majorsilence.Sql2Postgre.Translation.Sql;

/// <summary>
/// SQL Server Audit DDL a routine runs, over the <c>pgaudit</c> extension (WP 4.29). PostgreSQL has
/// no audits, so an audit, a server specification and a database specification are rows of the
/// catalog helper's <c>server_audits</c>, <c>audit_specifications</c> and <c>audit_actions</c>
/// (which <c>sys.server_audits</c> and the two specification views read). A trigger on those
/// tables runs <c>apply_audit()</c>, which sets <c>pgaudit.log</c> (the classes of the enabled
/// action groups) and <c>pgaudit.role</c> (a role granted the privileges of the enabled object
/// actions) for the database. As in SQL Server an audit and its specifications are created
/// disabled and audit nothing until <c>STATE = ON</c>. Every statement is plain SQL, so dynamic
/// SQL can run it too.
/// </summary>
public sealed partial class ProceduralTranslator
{
    private PgName AuditTable(string table, TSqlFragment source, BodyState st)
    {
        if (!_x.Options.AllowsExtension(PermittedExtensions.PgAudit))
            throw ExpressionTranslator.Untranslatable(source, "SQL Server Audit (it needs the pgaudit extension, which is disabled)", DiagnosticCodes.ExtensionDisabled);
        if (!_x.Options.UseCompatSchema)
            throw ExpressionTranslator.Untranslatable(source, "SQL Server Audit (it needs the mssql_compat catalog helper, and the compat schema is disabled)",
                DiagnosticCodes.CompatDisabled);
        st.C.CompatFunctions.Add(CatalogViews.Helper);
        st.C.Extensions.Add(PermittedExtensions.PgAudit);
        return new PgName(_x.Options.CompatSchemaName, table);
    }

    private static string AuditName(Identifier name)
    {
        if (name.Value.StartsWith(MarkerPrefix, StringComparison.Ordinal))
            throw ExpressionTranslator.Untranslatable(name, "SQL Server Audit DDL with a name put in at run time", DiagnosticCodes.DynamicSqlUntranslatable);
        return name.Value;
    }

    private static void ReportAuditDdl(BodyState st) =>
        st.C.Report(DiagnosticCodes.AuditDdl, Severity.Info,
            "SQL Server Audit becomes pgaudit: an audit and its specifications are rows of mssql_compat.server_audits, audit_specifications and audit_actions "
            + "(sys.server_audits and the specification views read them), and from what is enabled mssql_compat.apply_audit() sets pgaudit.log and pgaudit.role "
            + "for the database (ALTER DATABASE … SET, which a new session picks up). The target is the PostgreSQL server log, and pgaudit must be loaded "
            + "(shared_preload_libraries). An audit and its specifications are created disabled, as in SQL Server.");

    private static void Unmapped(BodyState st, string message) => st.C.Report(DiagnosticCodes.AuditActionUnmapped, Severity.Warning, message);

    private static PgExpr On(bool on) => new PgKeyword(on ? "true" : "false");

    private static PgExpr Text(string value) => PgLiteral.String(value);

    /// <summary>A call of a helper that returns the name, or raises the error SQL Server gives when there is none (or when it must be disabled first).</summary>
    private static PgExpr CheckedName(PgName table, string function, params PgExpr[] args) =>
        new PgFunctionCall($"{NameMapper.Quote(table.Schema)}.{function}", args);

    // ---- audits ----

    private List<PgPlStatement> CreateServerAudit(CreateServerAuditStatement create, BodyState st)
    {
        var audits = AuditTable("server_audits", create, st);
        ReportAuditDdl(st);
        string name = AuditName(create.AuditName);
        bool enabled = ReadAuditOptions(create.AuditTarget, create.Options, create.PredicateExpression, name, st) ?? false;
        return [new PgSqlStatement(new PgInsert(audits, ["name", "is_state_enabled"], new PgValues([[Text(name), On(enabled)]])))];
    }

    private List<PgPlStatement> AlterServerAudit(AlterServerAuditStatement alter, BodyState st)
    {
        var audits = AuditTable("server_audits", alter, st);
        ReportAuditDdl(st);
        string name = AuditName(alter.AuditName);
        bool? enabled = ReadAuditOptions(alter.AuditTarget, alter.Options, alter.PredicateExpression, name, st);
        if (alter.RemoveWhere)
            Unmapped(st, $"REMOVE WHERE on audit {name}: pgaudit has no filter on an audit, so there is none to remove.");
        var set = new List<PgAssignment>();
        if (enabled is { } on)
            set.Add(new PgAssignment("is_state_enabled", On(on)));
        if (alter.NewName is { } newName)
            set.Add(new PgAssignment("name", Text(AuditName(newName))));
        // An update of nothing still checks the audit is there.
        if (set.Count == 0)
            set.Add(new PgAssignment("name", new PgColumnRef("name")));
        return [new PgSqlStatement(new PgUpdate(audits, null, set) { Where = new PgBinary("=", new PgColumnRef("name"), CheckedName(audits, "server_audit", Text(name), Text("alter"), On(alter.NewName is not null))) })];
    }

    /// <summary>The audit's STATE (null when the statement does not say), and a warning for each option pgaudit has no counterpart of.</summary>
    private static bool? ReadAuditOptions(AuditTarget? target, IList<AuditOption> options, BooleanExpression? predicate, string name, BodyState st)
    {
        bool? enabled = null;
        if (target is { TargetKind: not AuditTargetKind.ApplicationLog and not AuditTargetKind.SecurityLog } || target is { TargetOptions.Count: > 0 })
            Unmapped(st, $"Audit {name} writes to {target!.TargetKind}{(target.TargetOptions.Count > 0 ? " (its FILEPATH, MAXSIZE and other target options are dropped)" : "")}: "
                         + "pgaudit writes to the PostgreSQL server log, whose destination, location and size log_destination and the logging settings decide.");
        foreach (var option in options)
        {
            switch (option)
            {
                case StateAuditOption state:
                    enabled = state.Value == OptionState.On;
                    break;
                case OnFailureAuditOption { OnFailureAction: not AuditFailureActionType.Continue } failure:
                    Unmapped(st, $"ON_FAILURE = {failure.OnFailureAction} of audit {name} is dropped: pgaudit never stops the server or fails a statement because logging failed.");
                    break;
                case QueueDelayAuditOption or OnFailureAuditOption or AuditGuidAuditOption or OperatorAuditOption:
                    // QUEUE_DELAY, ON_FAILURE = CONTINUE and AUDIT_GUID have no effect on what is logged.
                    break;
            }
        }
        if (predicate is not null)
            Unmapped(st, $"The WHERE predicate of audit {name} is dropped: pgaudit has no filter on an audit, so it logs everything its settings cover.");
        return enabled;
    }

    private List<PgPlStatement> DropServerAudit(DropServerAuditStatement drop, BodyState st)
    {
        var audits = AuditTable("server_audits", drop, st);
        ReportAuditDdl(st);
        string name = AuditName(drop.Name);
        // The function raises when there is no such audit; IF EXISTS leaves that out. The foreign
        // key refuses an audit a specification still names.
        return
        [
            new PgSqlStatement(new PgDelete(audits, null)
            {
                Where = new PgBinary("=", new PgColumnRef("name"), drop.IsIfExists ? Text(name) : CheckedName(audits, "server_audit", Text(name), Text("drop"), On(true))),
            }),
        ];
    }

    // ---- specifications ----

    private List<PgPlStatement> CreateAuditSpecification(AuditSpecificationStatement create, string scope, BodyState st)
    {
        var specifications = AuditTable("audit_specifications", create, st);
        var actions = AuditTable("audit_actions", create, st);
        ReportAuditDdl(st);
        string name = AuditName(create.SpecificationName);
        string audit = AuditName(create.AuditName);
        var result = new List<PgPlStatement>
        {
            new PgSqlStatement(new PgInsert(specifications, ["scope", "name", "audit", "is_state_enabled"],
                new PgValues([[Text(scope), Text(name), Text(audit), On(create.AuditState == OptionState.On)]]))),
        };
        AddParts(create.Parts.Where(p => !p.IsDrop), scope, name, actions, result, st);
        return result;
    }

    private List<PgPlStatement> AlterAuditSpecification(AuditSpecificationStatement alter, string scope, BodyState st)
    {
        var specifications = AuditTable("audit_specifications", alter, st);
        var actions = AuditTable("audit_actions", alter, st);
        ReportAuditDdl(st);
        string name = AuditName(alter.SpecificationName);
        var result = new List<PgPlStatement>();
        var set = new List<PgAssignment>();
        if (alter.AuditState != OptionState.NotSet)
            set.Add(new PgAssignment("is_state_enabled", On(alter.AuditState == OptionState.On)));
        if (alter.AuditName is { } audit)
            set.Add(new PgAssignment("audit", Text(AuditName(audit))));
        var checkedName = CheckedName(specifications, "audit_specification", Text(scope), Text(name));
        // An update of nothing still checks the specification is there.
        if (set.Count == 0)
            set.Add(new PgAssignment("name", new PgColumnRef("name")));
        result.Add(new PgSqlStatement(new PgUpdate(specifications, null, set)
        {
            Where = new PgBinary("AND", new PgBinary("=", new PgColumnRef("scope"), Text(scope)), new PgBinary("=", new PgColumnRef("name"), checkedName)),
        }));
        AddParts(alter.Parts.Where(p => !p.IsDrop), scope, name, actions, result, st);
        foreach (var part in alter.Parts.Where(p => p.IsDrop))
            foreach (var row in Rows(part.Details, st))
            {
                PgExpr where = new PgBinary("AND", new PgBinary("=", new PgColumnRef("scope"), Text(scope)),
                    new PgBinary("AND", new PgBinary("=", new PgColumnRef("specification"), Text(name)), new PgBinary("=", new PgColumnRef("action"), Text(row.Action))));
                // A schema's rows have no object name, a group's no schema either.
                where = new PgBinary("AND", where, row.ObjectSchema is null
                    ? new PgIsNull(new PgColumnRef("object_schema"))
                    : new PgBinary("=", new PgColumnRef("object_schema"), Text(row.ObjectSchema)));
                where = new PgBinary("AND", where, row.ObjectName is null
                    ? new PgIsNull(new PgColumnRef("object_name"))
                    : new PgBinary("=", new PgColumnRef("object_name"), Text(row.ObjectName)));
                result.Add(new PgSqlStatement(new PgDelete(actions, null) { Where = where }));
            }
        return result;
    }

    private List<PgPlStatement> DropAuditSpecification(DropUnownedObjectStatement drop, string scope, BodyState st)
    {
        var specifications = AuditTable("audit_specifications", drop, st);
        ReportAuditDdl(st);
        string name = AuditName(drop.Name);
        return
        [
            new PgSqlStatement(new PgDelete(specifications, null)
            {
                Where = new PgBinary("AND", new PgBinary("=", new PgColumnRef("scope"), Text(scope)),
                    new PgBinary("=", new PgColumnRef("name"), drop.IsIfExists ? Text(name) : CheckedName(specifications, "audit_specification", Text(scope), Text(name), On(true)))),
            }),
        ];
    }

    private void AddParts(IEnumerable<AuditSpecificationPart> parts, string scope, string specification, PgName actions, List<PgPlStatement> result, BodyState st)
    {
        var rows = parts.SelectMany(p => Rows(p.Details, st)).ToList();
        if (rows.Count == 0)
            return;
        PgExpr Nullable(string? value) => value is null ? new PgKeyword("NULL") : Text(value);
        result.Add(new PgSqlStatement(new PgInsert(actions, ["scope", "specification", "action", "classes", "privilege", "object_schema", "object_name"],
            new PgValues(rows.Select(r => (IReadOnlyList<PgExpr>)[Text(scope), Text(specification), Text(r.Action), Text(r.Classes), Nullable(r.Privilege),
                Nullable(r.ObjectSchema), Nullable(r.ObjectName)]).ToList()))));
    }

    /// <summary>One row of audit_actions: what a specification audits, as SQL Server names it and as pgaudit does.</summary>
    private sealed record AuditRow(string Action, string Classes, string? Privilege = null, string? ObjectSchema = null, string? ObjectName = null);

    /// <summary>The rows an action group or action specification becomes; an action pgaudit has no counterpart for stays a row that audits nothing, with a warning.</summary>
    private List<AuditRow> Rows(AuditSpecificationDetail detail, BodyState st)
    {
        switch (detail)
        {
            case AuditActionGroupReference reference:
            {
                string group = GroupName(reference.Group);
                if (GroupClasses.TryGetValue(reference.Group, out string? classes))
                    return [new AuditRow(group, classes)];
                Unmapped(st, $"{group} is not audited: {UnmappedGroupReason(reference.Group)}");
                return [new AuditRow(group, "")];
            }
            case AuditActionSpecification specification:
                return ActionRows(specification, st);
            default:
                throw ExpressionTranslator.Untranslatable(detail, "this audit specification detail", DiagnosticCodes.DdlInRoutine);
        }
    }

    private List<AuditRow> ActionRows(AuditActionSpecification specification, BodyState st)
    {
        var target = specification.TargetObject;
        var rows = new List<AuditRow>();
        if (specification.Principals.Any(p => p.PrincipalType != PrincipalType.Public && !(p.Identifier?.Value.Equals("public", StringComparison.OrdinalIgnoreCase) ?? false)))
            Unmapped(st, "BY a principal other than public is audited for every role: pgaudit does not filter by who runs a statement.");
        if (target.Columns is { Count: > 0 })
            Unmapped(st, "The columns an audit action names are not kept: pgaudit audits the whole table.");
        foreach (var action in specification.Actions)
        {
            string kind = action.ActionKind.ToString().ToUpperInvariant();
            string? privilege = action.ActionKind is DatabaseAuditActionKind.Select or DatabaseAuditActionKind.Insert or DatabaseAuditActionKind.Update or DatabaseAuditActionKind.Delete
                ? kind : null;
            switch (target.ObjectKind)
            {
                case SecurityObjectKind.Object or SecurityObjectKind.Schema when privilege is not null:
                {
                    var parts = target.ObjectName.MultiPartIdentifier.Identifiers.Select(i => i.Value).ToList();
                    if (parts.Any(p => p.StartsWith(MarkerPrefix, StringComparison.Ordinal)))
                        throw ExpressionTranslator.Untranslatable(target, "SQL Server Audit DDL with an object named at run time", DiagnosticCodes.DynamicSqlUntranslatable);
                    if (target.ObjectKind == SecurityObjectKind.Schema)
                    {
                        rows.Add(new AuditRow(kind, "", privilege, _names.Schema(parts[^1]), null));
                        Unmapped(st, $"{kind} ON SCHEMA::{parts[^1]} audits the tables the schema has when the specification is applied; a table created later is not audited.");
                    }
                    else
                    {
                        var name = _model.ResolveRelation(ToSchemaObjectName(parts), st.C.Schema)
                                   ?? new ObjectName(parts.Count > 1 ? parts[^2] : st.C.Schema ?? "dbo", parts[^1]);
                        var pg = _names.Relation(name);
                        rows.Add(new AuditRow(kind, "", privilege, pg.Schema, pg.Name));
                    }
                    break;
                }
                case SecurityObjectKind.Database when action.ActionKind == DatabaseAuditActionKind.Select:
                    rows.Add(new AuditRow(kind, "read"));
                    break;
                case SecurityObjectKind.Database when privilege is not null:
                    rows.Add(new AuditRow(kind, "write"));
                    break;
                case SecurityObjectKind.Database when action.ActionKind == DatabaseAuditActionKind.Execute:
                    rows.Add(new AuditRow(kind, "function"));
                    break;
                default:
                    Unmapped(st, $"{kind} ON {target.ObjectKind.ToString().ToUpperInvariant()} is not audited: pgaudit audits SELECT, INSERT, UPDATE and DELETE of tables (and, for the whole database, function calls).");
                    rows.Add(new AuditRow(kind, ""));
                    break;
            }
        }
        return rows;
    }

    private static SchemaObjectName ToSchemaObjectName(IReadOnlyList<string> parts)
    {
        var name = new SchemaObjectName();
        foreach (string part in parts.Skip(Math.Max(0, parts.Count - 2)))
            name.Identifiers.Add(new Identifier { Value = part });
        return name;
    }

    // ---- action groups ----

    /// <summary>SQL Server's name for an action group: <c>DatabaseRoleMemberChange</c> is DATABASE_ROLE_MEMBER_CHANGE_GROUP.</summary>
    private static string GroupName(AuditActionGroup group)
    {
        string name = Regex.Replace(group.ToString(), "(?<=[a-z])(?=[A-Z])", "_").ToUpperInvariant();
        return name.EndsWith("_GROUP", StringComparison.Ordinal) ? name : name + "_GROUP";
    }

    /// <summary>The pgaudit.log classes an action group is audited as. The classes are wider than the group: DDL is all DDL, not one kind of change.</summary>
    private static readonly Dictionary<AuditActionGroup, string> GroupClasses = new()
    {
        [AuditActionGroup.DatabaseChange] = "ddl",
        [AuditActionGroup.DatabaseObjectChange] = "ddl",
        [AuditActionGroup.SchemaObjectChange] = "ddl",
        [AuditActionGroup.ServerObjectChange] = "ddl",
        [AuditActionGroup.DatabaseOwnershipChange] = "ddl",
        [AuditActionGroup.DatabaseObjectOwnershipChange] = "ddl",
        [AuditActionGroup.SchemaObjectOwnershipChange] = "ddl",
        [AuditActionGroup.ServerObjectOwnershipChange] = "ddl",
        [AuditActionGroup.DatabasePrincipalChange] = "role",
        [AuditActionGroup.ServerPrincipalChange] = "role",
        [AuditActionGroup.DatabaseRoleMemberChange] = "role",
        [AuditActionGroup.ServerRoleMemberChange] = "role",
        [AuditActionGroup.LoginChangePassword] = "role",
        [AuditActionGroup.UserChangePasswordGroup] = "role",
        [AuditActionGroup.ApplicationRoleChangePassword] = "role",
        [AuditActionGroup.DatabasePermissionChange] = "role",
        [AuditActionGroup.SchemaObjectPermissionChange] = "role",
        [AuditActionGroup.DatabaseObjectPermissionChange] = "role",
        [AuditActionGroup.ServerPermissionChange] = "role",
        [AuditActionGroup.ServerObjectPermissionChange] = "role",
        [AuditActionGroup.SchemaObjectAccess] = "read,write",
        [AuditActionGroup.DatabaseObjectAccess] = "read,write",
    };

    private static string UnmappedGroupReason(AuditActionGroup group) => group switch
    {
        AuditActionGroup.SuccessfulLogin or AuditActionGroup.FailedLogin or AuditActionGroup.Logout or AuditActionGroup.SuccessfulDatabaseAuthenticationGroup
            or AuditActionGroup.FailedDatabaseAuthenticationGroup or AuditActionGroup.DatabaseLogoutGroup =>
            "pgaudit does not log connections; PostgreSQL does, with log_connections and log_disconnections, and logs a failed login at every setting",
        AuditActionGroup.AuditChange =>
            "pgaudit does not log changes to its own settings; with the ddl class on, the ALTER DATABASE … SET that mssql_compat.apply_audit() runs is logged",
        AuditActionGroup.TraceChange => "PostgreSQL has no traces",
        _ => "pgaudit has no class for it",
    };
}
