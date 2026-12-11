using Majorsilence.Sql2Postgre.Model;
using Majorsilence.Sql2Postgre.Shared;
using Microsoft.SqlServer.TransactSql.ScriptDom;

namespace Majorsilence.Sql2Postgre.Translation.Semantics;

/// <summary>
/// What every name in the database is and what type every expression has, for the translators.
/// Built once from a <see cref="SourceDatabase"/>: tables, views (their columns inferred from
/// their SELECT), table-valued functions (their result columns), scalar function return types,
/// procedure parameters, user types and sequences. Module bodies are parsed with ScriptDom; the
/// parsed trees are kept, so the translators do not parse them again.
/// </summary>
/// <remarks>
/// An unqualified name inside a module is looked up in the module's own schema first and then in
/// <c>dbo</c>, which is how it resolves for the usual case of objects owned by <c>dbo</c> and
/// modules that live beside the objects they use.
/// </remarks>
public sealed partial class SemanticModel
{
    private readonly Dictionary<ObjectName, Table> _tables = new(ObjectNameComparer.Instance);
    private readonly Dictionary<ObjectName, RelationInfo> _relations = new(ObjectNameComparer.Instance);
    private readonly Dictionary<ObjectName, RoutineInfo> _routines = new(ObjectNameComparer.Instance);
    private readonly Dictionary<ObjectName, UserType> _userTypes = new(ObjectNameComparer.Instance);
    private readonly HashSet<ObjectName> _sequences = new(ObjectNameComparer.Instance);
    private readonly Dictionary<ObjectName, TSqlStatement> _moduleTrees = new(ObjectNameComparer.Instance);
    private readonly Dictionary<ObjectName, Module> _modules = new(ObjectNameComparer.Instance);
    private readonly Dictionary<ObjectName, Module> _dynamicModules = new(ObjectNameComparer.Instance);
    private readonly HashSet<ObjectName> _conflictingDynamicModules = new(ObjectNameComparer.Instance);
    private readonly Dictionary<ObjectName, CreateSecurityPolicyStatement> _securityPolicies = new(ObjectNameComparer.Instance);
    private readonly HashSet<ObjectName> _resolvingViews = new(ObjectNameComparer.Instance);
    private readonly List<Diagnostic> _diagnostics = [];
    private readonly List<ObjectDependency> _dependencies = [];
    private string _databaseName = "";

    public const string DefaultSchema = "dbo";

    public IReadOnlyList<Diagnostic> Diagnostics => _diagnostics;

    /// <summary>The catalog's dependencies plus those found by walking every module's parsed body.</summary>
    public IReadOnlyList<ObjectDependency> Dependencies => _dependencies;

    public static SemanticModel Build(SourceDatabase db)
    {
        var model = new SemanticModel();
        model.Load(db);
        return model;
    }

    /// <summary>The database the model was built from.</summary>
    public SourceDatabase Source { get; private set; } = null!;

    private void Load(SourceDatabase db)
    {
        Source = db;
        _databaseName = db.Name;
        foreach (var t in db.Tables)
        {
            _tables[t.Name] = t;
            _relations[t.Name] = new RelationInfo(t.Name, ObjectKind.Table, t.Columns.Select(c => new ColumnInfo(c.Name, ColumnType(c))).ToList());
        }
        foreach (var u in db.UserTypes)
            _userTypes[u.Name] = u;
        foreach (var s in db.Sequences)
            _sequences.Add(s.Name);

        foreach (var m in db.Modules)
        {
            _modules[m.Name] = m;
            if (string.IsNullOrWhiteSpace(m.Definition))
                continue;
            var fragment = new TSql170Parser(initialQuotedIdentifiers: true).Parse(new StringReader(m.Definition), out var errors);
            if (errors.Count > 0 || fragment is not TSqlScript script || script.Batches.SelectMany(b => b.Statements).FirstOrDefault() is not { } statement)
            {
                _diagnostics.Add(new Diagnostic(DiagnosticCodes.ParseError, Severity.Error, m.Name,
                    $"The definition of {m.Name} does not parse: {errors.FirstOrDefault()?.Message}"));
                continue;
            }
            _moduleTrees[m.Name] = statement;
        }

        // Procedures, functions and triggers that procedures create with dynamic SQL of known text:
        // callers of them resolve, and DROP TRIGGER finds their tables. They are not converted on
        // their own (they do not exist until the procedure runs); the dynamic SQL converts them.
        foreach (var statement in _moduleTrees.Values.ToList())
        {
            if (statement is not ProcedureStatementBody { StatementList: { } body })
                continue;
            foreach (var (created, text) in Sql.DynamicSqlText.CreatedModules(body.Statements))
            {
                if (created is CreateSecurityPolicyStatement policy)
                {
                    var policyName = new ObjectName(policy.Name.SchemaIdentifier?.Value ?? DefaultSchema, policy.Name.BaseIdentifier.Value);
                    _securityPolicies.TryAdd(policyName, policy);
                    continue;
                }
                var written = Sql.DynamicSqlText.CreatedName(created)!;
                // Dynamic SQL resolves an unqualified name in the caller's default schema.
                var name = new ObjectName(written.SchemaIdentifier?.Value ?? DefaultSchema, written.BaseIdentifier.Value);
                if (_dynamicModules.TryGetValue(name, out var known))
                {
                    if (!Sql.DynamicSqlText.SameDefinition(known.Definition, text))
                        _conflictingDynamicModules.Add(name);
                    continue;
                }
                if (_modules.ContainsKey(name))
                    continue;
                var kind = created switch
                {
                    ProcedureStatementBody => ObjectKind.Procedure,
                    FunctionStatementBody => ObjectKind.Function,
                    _ => ObjectKind.Trigger,
                };
                var module = new Module(name, kind, text);
                _dynamicModules[name] = module;
                _modules[name] = module;
                _moduleTrees[name] = created;
            }
        }

        // Indexes routines create (in the body or in dynamic SQL of known text): their columns
        // must be indexable. A full-text index on a table that has none is also the table's, so
        // full-text searches of the table translate.
        foreach (var statement in _moduleTrees.Values.ToList())
        {
            if (statement is not ProcedureStatementBody { StatementList: { } body })
                continue;
            var finder = new CreatedIndexFinder();
            statement.Accept(finder);
            foreach (var (e, at) in Sql.DynamicSqlText.DynamicExecutes(body.Statements))
                if (Sql.DynamicSqlText.Constant(e, at) is { } sql
                    && new TSql170Parser(initialQuotedIdentifiers: true).Parse(new StringReader(sql), out var dynamicErrors) is TSqlScript dynamic
                    && dynamicErrors.Count == 0)
                    dynamic.Accept(finder);
            foreach (var index in finder.Indexes)
            {
                var on = new ObjectName(index.OnName.SchemaIdentifier?.Value ?? DefaultSchema, index.OnName.BaseIdentifier.Value);
                foreach (var column in index.Columns.Select(c => c.Column).Concat(index.IncludeColumns))
                    if (column.MultiPartIdentifier?.Identifiers is [.., var last])
                        _routineIndexedColumns.Add($"{on}.{last.Value}");
            }
            foreach (var ft in finder.FullText)
            {
                var tableName = new ObjectName(ft.OnName.SchemaIdentifier?.Value ?? DefaultSchema, ft.OnName.BaseIdentifier.Value);
                foreach (var column in ft.FullTextIndexColumns)
                    _routineIndexedColumns.Add($"{tableName}.{column.Name.Value}");
                if (_tables.TryGetValue(tableName, out var table) && !table.Indexes.Any(i => i.Type == "fulltext"))
                    _tables[tableName] = table with
                    {
                        Indexes = [.. table.Indexes, FullTextIndexReader.Read(ft, table.Name, table.PrimaryKey, table.Uniques, table.Indexes)],
                    };
            }
        }

        // Routine signatures first: a view or function may use a table-valued function.
        foreach (var (name, statement) in _moduleTrees)
            if (statement is FunctionStatementBody or ProcedureStatementBody)
                _routines[name] = Signature(name, statement);

        foreach (var (name, statement) in _moduleTrees)
            if (statement is ViewStatementBody)
                View(name);

        var dependencies = new HashSet<ObjectDependency>(db.Dependencies);
        foreach (var (name, statement) in _moduleTrees)
            foreach (var to in References(name, statement))
                dependencies.Add(new ObjectDependency(name, to));
        _dependencies.AddRange(dependencies.OrderBy(d => d.From.ToString(), StringComparer.OrdinalIgnoreCase)
            .ThenBy(d => d.To.ToString(), StringComparer.OrdinalIgnoreCase));
    }

    // ---- lookup ----

    public Table? Table(ObjectName name) => _tables.GetValueOrDefault(name);

    private readonly HashSet<string> _routineIndexedColumns = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>Whether a procedure creates an index (ordinary or full-text) on the column.</summary>
    public bool IsIndexedByRoutine(ObjectName table, string column) => _routineIndexedColumns.Contains($"{table}.{column}");

    private readonly Dictionary<ObjectName, XmlSchemaTypes?> _xmlSchemaTypes = new(ObjectNameComparer.Instance);

    /// <summary>
    /// The element types of typed xml's schema collection (<c>Person.Survey</c> or <c>DOCUMENT
    /// Person.Survey</c>, a one-part name in <paramref name="defaultSchema"/>); null when the
    /// collection is not known or cannot be read.
    /// </summary>
    public XmlSchemaTypes? XmlSchemaTypesOf(string collection, string defaultSchema)
    {
        string name = collection.StartsWith("DOCUMENT ", StringComparison.Ordinal) ? collection["DOCUMENT ".Length..] : collection;
        int dot = name.LastIndexOf('.');
        var key = dot < 0 ? new ObjectName(defaultSchema, name) : new ObjectName(name[..dot], name[(dot + 1)..]);
        if (!_xmlSchemaTypes.TryGetValue(key, out var types))
        {
            var source = Source.XmlSchemaCollections?.FirstOrDefault(x => ObjectNameComparer.Instance.Equals(x.Name, key));
            types = source is null ? null : XmlSchemaTypes.Read(source.Schemas);
            _xmlSchemaTypes[key] = types;
        }
        return types;
    }

    public RelationInfo? Relation(ObjectName name)
    {
        if (_relations.TryGetValue(name, out var r))
            return r;
        if (_moduleTrees.TryGetValue(name, out var s) && s is ViewStatementBody)
            return View(name);
        return null;
    }

    public RoutineInfo? Routine(ObjectName name) => _routines.GetValueOrDefault(name);

    public Module? Module(ObjectName name) => _modules.GetValueOrDefault(name);

    /// <summary>
    /// A procedure, function or trigger that a procedure of the database creates with dynamic SQL
    /// (null for a module of the database itself, or when two procedures create it differently).
    /// </summary>
    public Module? DynamicModule(ObjectName name) =>
        _conflictingDynamicModules.Contains(name) ? null : _dynamicModules.GetValueOrDefault(name);

    /// <summary>A security policy a procedure creates with dynamic SQL (its CREATE SECURITY POLICY), or null.</summary>
    public CreateSecurityPolicyStatement? SecurityPolicy(ObjectName name) => _securityPolicies.GetValueOrDefault(name);

    /// <summary>The modules procedures create with dynamic SQL, in name order.</summary>
    public IEnumerable<Module> DynamicModules =>
        _dynamicModules.Values.OrderBy(m => m.Name.ToString(), StringComparer.OrdinalIgnoreCase);

    /// <summary>The parsed CREATE statement of a module, or null when it did not parse (or is encrypted).</summary>
    public TSqlStatement? ModuleTree(ObjectName name) => _moduleTrees.GetValueOrDefault(name);

    public bool IsSequence(ObjectName name) => _sequences.Contains(name);

    public UserType? UserType(ObjectName name) => _userTypes.GetValueOrDefault(name);

    /// <summary>
    /// The object a written name refers to: qualified names as written; an unqualified name in the
    /// context schema, then in <c>dbo</c>. Names with a database or server part are external and
    /// return null (see <see cref="IsExternal"/>).
    /// </summary>
    public ObjectName? Resolve(SchemaObjectName written, string? contextSchema, Func<ObjectName, bool> exists)
    {
        if (IsExternal(written, _databaseName))
            return null;
        string name = written.BaseIdentifier.Value;
        if (written.SchemaIdentifier is { } schema)
            return new ObjectName(schema.Value, name);
        foreach (string s in new[] { contextSchema, DefaultSchema }.OfType<string>().Distinct(StringComparer.OrdinalIgnoreCase))
        {
            var candidate = new ObjectName(s, name);
            if (exists(candidate))
                return candidate;
        }
        return new ObjectName(contextSchema ?? DefaultSchema, name);
    }

    public ObjectName? ResolveRelation(SchemaObjectName written, string? contextSchema) =>
        Resolve(written, contextSchema, n => Relation(n) is not null || Routine(n) is { IsTableValued: true });

    public ObjectName? ResolveRoutine(SchemaObjectName written, string? contextSchema) =>
        Resolve(written, contextSchema, n => _routines.ContainsKey(n));

    /// <summary>A four-part name (a linked server), or a three-part name of another database.</summary>
    public static bool IsExternal(SchemaObjectName written, string currentDatabase) =>
        written.ServerIdentifier is not null
        || (written.DatabaseIdentifier is { } db && !string.Equals(db.Value, currentDatabase, StringComparison.OrdinalIgnoreCase));

    public bool IsExternal(SchemaObjectName written) => IsExternal(written, _databaseName);

    // ---- types ----

    /// <summary>A column's type, as read (an alias type is already its base type, with the alias name kept).</summary>
    private static SqlServerType ColumnType(Column c) => c.Type;

    /// <summary>A declared type: built-in as written, or a user alias type resolved to its base type.</summary>
    public SqlServerType TypeOf(DataTypeReference type, string? contextSchema = null)
    {
        var t = ScriptDomTypes.TypeOf(type);
        if (t.Name != "alias" || t.UserTypeName is null)
            return t;
        int dot = t.UserTypeName.IndexOf('.');
        var name = new ObjectName(t.UserTypeName[..dot], t.UserTypeName[(dot + 1)..]);
        if (_userTypes.TryGetValue(name, out var u) && !u.IsTableType)
            return u.BaseType with { UserTypeName = t.UserTypeName };
        if (type is UserDataTypeReference { Name.SchemaIdentifier: null } && contextSchema is not null
            && _userTypes.TryGetValue(new ObjectName(contextSchema, name.Name), out var inContext) && !inContext.IsTableType)
            return inContext.BaseType with { UserTypeName = $"{contextSchema}.{name.Name}" };
        return t;
    }

    /// <summary>
    /// The SQL Server type of an expression, following SQL Server's data type precedence: literals,
    /// columns and variables through the scope, CAST/CONVERT, arithmetic and concatenation, CASE
    /// (highest precedence of its results), built-in functions, scalar UDFs, and scalar subqueries.
    /// Null when it is not evident — never a guess.
    /// </summary>
    public SqlServerType? TypeOf(ScalarExpression e, Scope scope, string? contextSchema = null) => e switch
    {
        ParenthesisExpression p => TypeOf(p.Expression, scope, contextSchema),
        IntegerLiteral i => long.TryParse(i.Value, out long v) && v is >= int.MinValue and <= int.MaxValue
            ? new SqlServerType("int") : new SqlServerType("decimal", Precision: i.Value.Length, Scale: 0),
        NumericLiteral n => NumericLiteralType(n.Value),
        RealLiteral => new SqlServerType("float", Precision: 53),
        MoneyLiteral => new SqlServerType("money"),
        StringLiteral { IsNational: true } s => new SqlServerType("nvarchar", Math.Max(1, s.Value.Length)),
        StringLiteral s => new SqlServerType("varchar", Math.Max(1, s.Value.Length)),
        BinaryLiteral b => new SqlServerType("varbinary", Math.Max(1, (b.Value.Length - 2) / 2)),
        NullLiteral => null,
        VariableReference v => scope.TryVariable(v.Name, out var vt) ? vt : null,
        GlobalVariableExpression g => TypeRules.BuiltinReturnType(g.Name.ToUpperInvariant(), []),
        ColumnReferenceExpression { ColumnType: Microsoft.SqlServer.TransactSql.ScriptDom.ColumnType.Regular, MultiPartIdentifier: { } id } =>
            scope.ResolveColumn(id.Identifiers.Select(x => x.Value).ToList())?.Column.Type
            ?? (SpatialProperty(e, scope, contextSchema) is { } property ? SpatialReturnType(property) : null),
        UserDefinedTypePropertyAccess p => SpatialProperty(p, scope, contextSchema) is { } spatial ? SpatialReturnType(spatial) : null,
        UnaryExpression u => TypeOf(u.Expression, scope, contextSchema),
        BinaryExpression b => Binary(b, scope, contextSchema),
        CastCall c => TypeOf(c.DataType, contextSchema),
        ConvertCall c => TypeOf(c.DataType, contextSchema),
        TryCastCall c => TypeOf(c.DataType, contextSchema),
        TryConvertCall c => TypeOf(c.DataType, contextSchema),
        SearchedCaseExpression c => Results(c.WhenClauses.Select(w => w.ThenExpression).Append(c.ElseExpression), scope, contextSchema),
        SimpleCaseExpression c => Results(c.WhenClauses.Select(w => w.ThenExpression).Append(c.ElseExpression), scope, contextSchema),
        IIfCall i => Results([i.ThenExpression, i.ElseExpression], scope, contextSchema),
        CoalesceExpression c => Results(c.Expressions, scope, contextSchema),
        NullIfExpression n => TypeOf(n.FirstExpression, scope, contextSchema),
        ParameterlessCall p => p.ParameterlessCallType switch
        {
            ParameterlessCallType.CurrentTimestamp => new SqlServerType("datetime"),
            ParameterlessCallType.CurrentDate => new SqlServerType("date"),
            _ => new SqlServerType("nvarchar", 128),
        },
        FunctionCall f => Function(f, scope, contextSchema),
        AtTimeZoneCall => new SqlServerType("datetimeoffset", Scale: 7),
        LeftFunctionCall l => TypeRules.BuiltinReturnType("LEFT", l.Parameters.Select(x => TypeOf(x, scope, contextSchema)).ToList()),
        RightFunctionCall r => TypeRules.BuiltinReturnType("RIGHT", r.Parameters.Select(x => TypeOf(x, scope, contextSchema)).ToList()),
        ScalarSubquery s => OutputColumns(s.QueryExpression, scope, contextSchema).FirstOrDefault()?.Type,
        NextValueForExpression n => ResolveSequenceType(n.SequenceName, contextSchema),
        _ => null,
    };

    private static SqlServerType NumericLiteralType(string text)
    {
        string digits = text.TrimStart('-', '+');
        int point = digits.IndexOf('.');
        int scale = point < 0 ? 0 : digits.Length - point - 1;
        int precision = Math.Max(scale, digits.Replace(".", "").TrimStart('0').Length);
        return new SqlServerType("decimal", Precision: Math.Max(1, precision), Scale: scale);
    }

    private SqlServerType? Binary(BinaryExpression b, Scope scope, string? contextSchema)
    {
        var left = TypeOf(b.FirstExpression, scope, contextSchema);
        var right = TypeOf(b.SecondExpression, scope, contextSchema);
        // SQL Server 2025's ||: bytes for two binary values, else a string.
        if (b.BinaryExpressionType == BinaryExpressionType.Concat)
            return TypeRules.IsBinary(left) && TypeRules.IsBinary(right) ? new SqlServerType("varbinary", -1) : TypeRules.Concatenation(left, right);
        if (b.BinaryExpressionType == BinaryExpressionType.Add && (TypeRules.IsString(left) || TypeRules.IsString(right)))
        {
            // A string plus a number converts the string to the number (precedence); two strings concatenate.
            if (TypeRules.IsNumeric(left) || TypeRules.IsNumeric(right))
                return TypeRules.IsNumeric(left) ? left : right;
            return TypeRules.Concatenation(left, right);
        }
        return TypeRules.Arithmetic(left, right);
    }

    private SqlServerType? Results(IEnumerable<ScalarExpression?> results, Scope scope, string? contextSchema)
    {
        SqlServerType? best = null;
        foreach (var r in results)
        {
            if (r is null or NullLiteral)
                continue;
            var t = TypeOf(r, scope, contextSchema);
            if (t is null)
                return null;
            best = best is null ? t : TypeRules.Combine(best, t);
        }
        return best;
    }

    private SqlServerType? Function(FunctionCall f, Scope scope, string? contextSchema)
    {
        if (XmlMethodTarget(f, scope, contextSchema) is not null)
            return XmlMethodType(f, contextSchema);
        if (SpatialCall(f, scope, contextSchema) is { } spatialCall)
            return SpatialReturnType(spatialCall);
        if (HierarchyIdCall(f, scope, contextSchema) is not null)
            return f.FunctionName.Value.ToLowerInvariant() switch
            {
                "getlevel" => new SqlServerType("smallint"),
                "isdescendantof" => new SqlServerType("bit"),
                "tostring" => new SqlServerType("nvarchar", 4000),
                _ => new SqlServerType("hierarchyid"),
            };
        if (f.CallTarget is MultiPartIdentifierCallTarget { MultiPartIdentifier.Identifiers: { Count: 1 } parts })
        {
            var routine = Routine(new ObjectName(parts[0].Value, f.FunctionName.Value));
            return routine?.ReturnType;
        }
        if (f.CallTarget is not null)
            return null;
        string name = f.FunctionName.Value.ToUpperInvariant();
        var args = f.Parameters.Select(p => TypeOf(p, scope, contextSchema)).ToList();
        return TypeRules.BuiltinReturnType(name, args);
    }

    /// <summary>
    /// The column or expression an xml method (<c>value</c>, <c>query</c>, <c>exist</c>,
    /// <c>modify</c>) is called on, when <paramref name="f"/> is one and its target is typed xml;
    /// otherwise null. A resolved column also says whether it is a <c>nodes()</c> row.
    /// </summary>
    public XmlTarget? XmlMethodTarget(FunctionCall f, Scope scope, string? contextSchema)
    {
        if (f.FunctionName.Value.ToLowerInvariant() is not ("value" or "query" or "exist" or "modify"))
            return null;
        switch (f.CallTarget)
        {
            case MultiPartIdentifierCallTarget mp:
                var parts = mp.MultiPartIdentifier.Identifiers.Select(i => i.Value).ToList();
                return scope.ResolveColumn(parts) is { Column.Type.Name: "xml" } resolved
                    ? new XmlTarget(new ColumnReferenceExpression { MultiPartIdentifier = mp.MultiPartIdentifier }, resolved.Binding.Relation.XmlNodes)
                    : null;
            case ExpressionCallTarget e when TypeOf(e.Expression, scope, contextSchema)?.Name == "xml":
                return new XmlTarget(e.Expression, false);
            default:
                return null;
        }
    }

    /// <summary>
    /// A hierarchyid method (<c>GetLevel</c>, <c>GetAncestor</c>, <c>IsDescendantOf</c>,
    /// <c>GetDescendant</c>, <c>GetReparentedValue</c>, <c>ToString</c>) on a hierarchyid column or
    /// expression, or <c>hierarchyid::GetRoot()</c> / <c>hierarchyid::Parse(…)</c>; null otherwise.
    /// The target is null for the static two.
    /// </summary>
    public HierarchyIdCall? HierarchyIdCall(FunctionCall f, Scope scope, string? contextSchema)
    {
        string method = f.FunctionName.Value.ToLowerInvariant();
        if (f.CallTarget is UserDefinedTypeCallTarget { SchemaObjectName.BaseIdentifier.Value: var type }
            && type.Equals("hierarchyid", StringComparison.OrdinalIgnoreCase) && method is "getroot" or "parse")
            return new HierarchyIdCall(method, null);
        if (method is not ("getlevel" or "getancestor" or "isdescendantof" or "getdescendant" or "getreparentedvalue" or "tostring"))
            return null;
        return f.CallTarget switch
        {
            MultiPartIdentifierCallTarget mp when scope.ResolveColumn(mp.MultiPartIdentifier.Identifiers.Select(i => i.Value).ToList()) is { Column.Type.Name: "hierarchyid" }
                => new HierarchyIdCall(method, new ColumnReferenceExpression { MultiPartIdentifier = mp.MultiPartIdentifier }),
            ExpressionCallTarget e when TypeOf(e.Expression, scope, contextSchema)?.Name == "hierarchyid" => new HierarchyIdCall(method, e.Expression),
            _ => null,
        };
    }

    /// <summary>What an xml method returns: <c>value</c> its second argument's type, <c>exist</c> bit, <c>query</c> xml.</summary>
    private SqlServerType? XmlMethodType(FunctionCall f, string? contextSchema) => f.FunctionName.Value.ToLowerInvariant() switch
    {
        "exist" => new SqlServerType("bit"),
        "query" => new SqlServerType("xml"),
        "value" when f.Parameters is [_, StringLiteral type] && ParseDataType(type.Value) is { } dataType => TypeOf(dataType, contextSchema),
        _ => null,
    };

    /// <summary>A data type written as text (an xml <c>value()</c> method's second argument).</summary>
    public static DataTypeReference? ParseDataType(string text)
    {
        var dataType = new TSql170Parser(initialQuotedIdentifiers: true).ParseScalarDataType(new StringReader(text), out var errors);
        return errors.Count == 0 ? dataType : null;
    }

    private SqlServerType? ResolveSequenceType(SchemaObjectName name, string? contextSchema) =>
        Resolve(name, contextSchema, IsSequence) is { } n && IsSequence(n) ? new SqlServerType("bigint") : null;

    // ---- query scopes and output columns ----

    /// <summary>
    /// The scope of a query specification: its FROM clause's relations (tables, views, TVFs,
    /// derived tables, CTEs, table variables, temp tables, APPLY sides) bound under their aliases.
    /// </summary>
    public Scope QueryScope(QuerySpecification query, Scope outer, string? contextSchema)
    {
        var scope = outer.Child();
        foreach (var reference in query.FromClause?.TableReferences ?? [])
            BindTableReference(reference, scope, contextSchema);
        return scope;
    }

    public void BindTableReference(TableReference reference, Scope scope, string? contextSchema)
    {
        switch (reference)
        {
            case QualifiedJoin j:
                BindTableReference(j.FirstTableReference, scope, contextSchema);
                BindTableReference(j.SecondTableReference, scope, contextSchema);
                break;
            case UnqualifiedJoin j:
                BindTableReference(j.FirstTableReference, scope, contextSchema);
                // The right side of APPLY sees the left side's columns.
                BindTableReference(j.SecondTableReference, scope, contextSchema);
                break;
            case JoinParenthesisTableReference p:
                BindTableReference(p.Join, scope, contextSchema);
                break;
            case NamedTableReference n:
                var relation = NamedRelation(n.SchemaObject, scope, contextSchema);
                scope.Bind(new Binding(n.Alias?.Value ?? n.SchemaObject.BaseIdentifier.Value,
                    relation ?? new RelationInfo(null, ObjectKind.Table, [])));
                break;
            case VariableTableReference v:
                scope.Bind(new Binding(v.Alias?.Value ?? v.Variable.Name, scope.Table(v.Variable.Name) ?? new RelationInfo(null, ObjectKind.Table, [])));
                break;
            case QueryDerivedTable d:
                var columns = OutputColumns(d.QueryExpression, scope.Parent ?? scope, contextSchema);
                if (d.Columns.Count > 0)
                    columns = columns.Select((c, i) => i < d.Columns.Count ? c with { Name = d.Columns[i].Value } : c).ToList();
                scope.Bind(new Binding(d.Alias?.Value ?? "", new RelationInfo(null, ObjectKind.Table, columns)));
                break;
            case InlineDerivedTable v:
                var first = v.RowValues.FirstOrDefault()?.ColumnValues ?? [];
                scope.Bind(new Binding(v.Alias?.Value ?? "", new RelationInfo(null, ObjectKind.Table,
                    v.Columns.Select((c, i) => new ColumnInfo(c.Value, i < first.Count ? TypeOf(first[i], scope, contextSchema) : null)).ToList())));
                break;
            case SchemaObjectFunctionTableReference f when IsXmlNodesCall(f.SchemaObject):
                scope.Bind(new Binding(f.Alias?.Value ?? "nodes",
                    new RelationInfo(null, ObjectKind.Function, f.Columns.Select(col => new ColumnInfo(col.Value, new SqlServerType("xml"))).ToList()) { XmlNodes = true }));
                break;
            case SchemaObjectFunctionTableReference f:
                var routine = ResolveRoutine(f.SchemaObject, contextSchema) is { } rn ? Routine(rn) : null;
                var tvfColumns = routine?.ResultColumns ?? [];
                if (f.Columns.Count > 0)
                    tvfColumns = f.Columns.Select((col, i) => new ColumnInfo(col.Value, i < tvfColumns.Count ? tvfColumns[i].Type : null)).ToList();
                scope.Bind(new Binding(f.Alias?.Value ?? f.SchemaObject.BaseIdentifier.Value,
                    new RelationInfo(routine?.Name, ObjectKind.Function, tvfColumns)));
                break;
            case OpenJsonTableReference o:
                // OPENJSON's WITH columns, or key, value and type.
                scope.Bind(new Binding(o.Alias?.Value ?? "openjson", new RelationInfo(null, ObjectKind.Function,
                    o.SchemaDeclarationItems.Count > 0
                        ? o.SchemaDeclarationItems.Select(i => new ColumnInfo(i.ColumnDefinition.ColumnIdentifier.Value,
                            i.AsJson ? new SqlServerType("nvarchar", -1) : TypeOf(i.ColumnDefinition.DataType, contextSchema))).ToList()
                        : [new ColumnInfo("key", new SqlServerType("nvarchar", 4000)), new ColumnInfo("value", new SqlServerType("nvarchar", -1)), new ColumnInfo("type", new SqlServerType("int"))])));
                break;
            case FullTextTableReference ft:
                // CONTAINSTABLE and FREETEXTTABLE: the full-text key and its rank.
                var keyType = ResolveRelation(ft.TableName, contextSchema) is { } ftName && Table(ftName) is { } ftTable
                    && ftTable.Indexes.FirstOrDefault(i => i.Type == "fulltext")?.FullText?.KeyColumn is { } keyColumn
                        ? ftTable.Columns.FirstOrDefault(col => col.Name.Equals(keyColumn, StringComparison.OrdinalIgnoreCase)) is { } kc ? ColumnType(kc) : null
                        : null;
                scope.Bind(new Binding(ft.Alias?.Value ?? "ft", new RelationInfo(null, ObjectKind.Function,
                    [new ColumnInfo("KEY", keyType), new ColumnInfo("RANK", new SqlServerType("int"))])));
                break;
            case GlobalFunctionTableReference g when g.Name.Value.Equals("REGEXP_SPLIT_TO_TABLE", StringComparison.OrdinalIgnoreCase):
            {
                var text = g.Parameters.Count > 0 ? TypeOf(g.Parameters[0], scope, contextSchema) : null;
                scope.Bind(new Binding(g.Alias?.Value ?? g.Name.Value, new RelationInfo(null, ObjectKind.Function,
                    [new ColumnInfo("value", TypeRules.IsUnicode(text) ? new SqlServerType("nvarchar", -1) : new SqlServerType("varchar", -1)),
                     new ColumnInfo("ordinal", new SqlServerType("bigint"))])));
                break;
            }
            case GlobalFunctionTableReference g when g.Name.Value.Equals("REGEXP_MATCHES", StringComparison.OrdinalIgnoreCase):
            {
                var text = g.Parameters.Count > 0 ? TypeOf(g.Parameters[0], scope, contextSchema) : null;
                scope.Bind(new Binding(g.Alias?.Value ?? g.Name.Value, new RelationInfo(null, ObjectKind.Function,
                    [new ColumnInfo("match_id", new SqlServerType("bigint")), new ColumnInfo("start_position", new SqlServerType("int")),
                     new ColumnInfo("end_position", new SqlServerType("int")),
                     new ColumnInfo("match_value", TypeRules.IsUnicode(text) ? new SqlServerType("nvarchar", -1) : new SqlServerType("varchar", -1)),
                     new ColumnInfo("substring_matches", new SqlServerType("json"))])));
                break;
            }
            case GlobalFunctionTableReference g:
                // STRING_SPLIT and GENERATE_SERIES return one column, value.
                SqlServerType? valueType = g.Name.Value.Equals("STRING_SPLIT", StringComparison.OrdinalIgnoreCase)
                    ? new SqlServerType("nvarchar", -1)
                    : g.Parameters.Count > 0 ? TypeOf(g.Parameters[0], scope, contextSchema) : null;
                scope.Bind(new Binding(g.Alias?.Value ?? g.Name.Value, new RelationInfo(null, ObjectKind.Function, [new ColumnInfo("value", valueType)])));
                break;
            case PivotedTableReference p:
            {
                var inner = scope.Child();
                BindTableReference(p.TableReference, inner, contextSchema);
                var source = inner.Bindings.LastOrDefault()?.Relation.Columns ?? [];
                string pivot = p.PivotColumn.MultiPartIdentifier.Identifiers[^1].Value;
                var values = p.ValueColumns.Select(v => v.MultiPartIdentifier.Identifiers[^1].Value).ToHashSet(StringComparer.OrdinalIgnoreCase);
                var valueColumnType = source.FirstOrDefault(col => values.Contains(col.Name))?.Type;
                bool count = p.AggregateFunctionIdentifier.Identifiers[^1].Value.Equals("COUNT", StringComparison.OrdinalIgnoreCase);
                var pivotColumns = source.Where(col => !string.Equals(col.Name, pivot, StringComparison.OrdinalIgnoreCase) && !values.Contains(col.Name))
                    .Concat(p.InColumns.Select(i => new ColumnInfo(i.Value, count ? new SqlServerType("int") : valueColumnType))).ToList();
                scope.Bind(new Binding(p.Alias?.Value ?? "", new RelationInfo(null, ObjectKind.Table, pivotColumns)));
                break;
            }
            case UnpivotedTableReference u:
            {
                var inner = scope.Child();
                BindTableReference(u.TableReference, inner, contextSchema);
                var source = inner.Bindings.LastOrDefault()?.Relation.Columns ?? [];
                var inNames = u.InColumns.Select(i => i.MultiPartIdentifier.Identifiers[^1].Value).ToHashSet(StringComparer.OrdinalIgnoreCase);
                var unpivotColumns = source.Where(col => !inNames.Contains(col.Name))
                    .Append(new ColumnInfo(u.PivotColumn.Value, new SqlServerType("nvarchar", 128)))
                    .Append(new ColumnInfo(u.ValueColumn.Value, source.FirstOrDefault(col => inNames.Contains(col.Name))?.Type)).ToList();
                scope.Bind(new Binding(u.Alias?.Value ?? "", new RelationInfo(null, ObjectKind.Table, unpivotColumns)));
                break;
            }
        }
    }

    /// <summary>A named relation in FROM: a CTE in scope, a temp table, a table, a view or a TVF.</summary>
    private RelationInfo? NamedRelation(SchemaObjectName written, Scope scope, string? contextSchema)
    {
        if (written.SchemaIdentifier is null && scope.Cte(written.BaseIdentifier.Value) is { } cte)
            return cte;
        if (written.BaseIdentifier.Value.StartsWith('#'))
            return scope.Table(written.BaseIdentifier.Value);
        if (written.DatabaseIdentifier is null && written.SchemaIdentifier is { } catalog && Sql.CatalogViews.IsCatalogSchema(catalog.Value))
            return Sql.CatalogViews.Find(catalog.Value, written.BaseIdentifier.Value) is { } view
                ? new RelationInfo(null, ObjectKind.Function, view.Columns)
                : null;
        if (ResolveRelation(written, contextSchema) is not { } name)
            return null;
        if (Relation(name) is { } relation)
            return relation;
        return Routine(name) is { ResultColumns: { } cols } routine ? new RelationInfo(routine.Name, ObjectKind.Function, cols) : null;
    }

    /// <summary>Registers a WITH clause's CTEs in the scope (a recursive CTE's columns come from its anchor member).</summary>
    public void DefineCtes(WithCtesAndXmlNamespaces? with, Scope scope, string? contextSchema)
    {
        foreach (var cte in with?.CommonTableExpressions ?? [])
        {
            var query = cte.QueryExpression;
            var anchor = query;
            while (anchor is BinaryQueryExpression bin)
                anchor = bin.FirstQueryExpression;
            var columns = OutputColumns(anchor, scope, contextSchema);
            if (cte.Columns.Count > 0)
                columns = cte.Columns.Select((c, i) => new ColumnInfo(c.Value, i < columns.Count ? columns[i].Type : null)).ToList();
            scope.DefineCte(cte.ExpressionName.Value, new RelationInfo(null, ObjectKind.Table, columns));
        }
    }

    /// <summary>The columns a query returns, named as SQL Server names them, with their types where evident.</summary>
    public IReadOnlyList<ColumnInfo> OutputColumns(QueryExpression query, Scope outer, string? contextSchema)
    {
        switch (query)
        {
            case QueryParenthesisExpression p:
                return OutputColumns(p.QueryExpression, outer, contextSchema);
            case BinaryQueryExpression b:
                return OutputColumns(b.FirstQueryExpression, outer, contextSchema);
            case QuerySpecification spec:
                var scope = QueryScope(spec, outer, contextSchema);
                var columns = new List<ColumnInfo>();
                foreach (var element in spec.SelectElements)
                {
                    switch (element)
                    {
                        case SelectScalarExpression s:
                            columns.Add(new ColumnInfo(OutputName(s), TypeOf(s.Expression, scope, contextSchema)));
                            break;
                        case SelectStarExpression star when star.Qualifier is { } q:
                            var parts = q.Identifiers.Select(i => i.Value).ToList();
                            if (scope.ResolveQualifier(parts[^1], parts.Count > 1 ? parts[^2] : null) is { } qualified)
                                columns.AddRange(qualified.Relation.Columns);
                            break;
                        case SelectStarExpression:
                            foreach (var binding in scope.Bindings)
                                columns.AddRange(binding.Relation.Columns);
                            break;
                    }
                }
                return columns;
            default:
                return [];
        }
    }

    /// <summary>A select item's name: its alias, else the column's own name, else empty (SQL Server's "no column name").</summary>
    public static string OutputName(SelectScalarExpression s) =>
        s.ColumnName?.Value
        ?? (s.Expression is ColumnReferenceExpression { MultiPartIdentifier: { } id } ? id.Identifiers[^1].Value : "");

    // ---- views and routines ----

    private RelationInfo? View(ObjectName name)
    {
        if (_relations.TryGetValue(name, out var known))
            return known;
        if (!_moduleTrees.TryGetValue(name, out var s) || s is not ViewStatementBody view || !_resolvingViews.Add(name))
            return null;
        try
        {
            var root = new Scope();
            DefineCtes(view.SelectStatement.WithCtesAndXmlNamespaces, root, name.Schema);
            var columns = OutputColumns(view.SelectStatement.QueryExpression, root, name.Schema).ToList();
            if (view.Columns.Count > 0)
                columns = view.Columns.Select((c, i) => new ColumnInfo(c.Value, i < columns.Count ? columns[i].Type : null)).ToList();
            var relation = new RelationInfo(name, ObjectKind.View, columns);
            _relations[name] = relation;
            return relation;
        }
        finally
        {
            _resolvingViews.Remove(name);
        }
    }

    private RoutineInfo Signature(ObjectName name, TSqlStatement statement)
    {
        IList<ProcedureParameter> parameters = statement switch
        {
            FunctionStatementBody f => f.Parameters,
            ProcedureStatementBody p => p.Parameters,
            _ => [],
        };
        var paramInfos = parameters.Select(p => new ParameterInfo(p.VariableName.Value.TrimStart('@'),
            TypeOf(p.DataType, name.Schema), p.Modifier == ParameterModifier.Output, p.Value is not null)).ToList();

        if (statement is not FunctionStatementBody function)
            return new RoutineInfo(name, ObjectKind.Procedure, paramInfos, null, null);

        var scope = new Scope();
        foreach (var p in paramInfos)
            scope.DefineVariable(p.Name, p.Type);
        return function.ReturnType switch
        {
            ScalarFunctionReturnType scalar => new RoutineInfo(name, ObjectKind.Function, paramInfos, TypeOf(scalar.DataType, name.Schema), null),
            SelectFunctionReturnType inline => new RoutineInfo(name, ObjectKind.Function, paramInfos, null,
                OutputColumns(inline.SelectStatement.QueryExpression, WithCtes(inline.SelectStatement, scope, name.Schema), name.Schema)),
            TableValuedFunctionReturnType table => new RoutineInfo(name, ObjectKind.Function, paramInfos, null,
                table.DeclareTableVariableBody.Definition.ColumnDefinitions
                    .Select(c => new ColumnInfo(c.ColumnIdentifier.Value, c.DataType is null ? null : TypeOf(c.DataType, name.Schema))).ToList()),
            _ => new RoutineInfo(name, ObjectKind.Function, paramInfos, null, null),
        };
    }

    private Scope WithCtes(SelectStatement select, Scope scope, string schema)
    {
        DefineCtes(select.WithCtesAndXmlNamespaces, scope, schema);
        return scope;
    }

    // ---- dependencies ----

    /// <summary>The objects a module's body names (tables, views, functions, procedures, sequences), resolved; external names reported.</summary>
    private IEnumerable<ObjectName> References(ObjectName module, TSqlStatement statement)
    {
        var collector = new ReferenceCollector();
        statement.Accept(collector);
        var found = new HashSet<ObjectName>(ObjectNameComparer.Instance);
        foreach (var written in collector.Names)
        {
            if (IsExternal(written))
            {
                _diagnostics.Add(new Diagnostic(DiagnosticCodes.ExternalReference, Severity.Error, module,
                    $"{module} refers to {string.Join('.', new[] { written.ServerIdentifier, written.DatabaseIdentifier, written.SchemaIdentifier, written.BaseIdentifier }.Where(i => i is not null).Select(i => i!.Value))}, in another database or on a linked server; PostgreSQL cannot reach it from here."));
                continue;
            }
            if (written.BaseIdentifier.Value.StartsWith('#') || written.BaseIdentifier.Value.StartsWith('@'))
                continue;
            var name = Resolve(written, module.Schema, n => _tables.ContainsKey(n) || _moduleTrees.ContainsKey(n) || _sequences.Contains(n) || _modules.ContainsKey(n));
            if (name is not null && !ObjectNameComparer.Instance.Equals(name, module)
                && (_tables.ContainsKey(name) || _modules.ContainsKey(name) || _sequences.Contains(name)))
                found.Add(name);
        }
        return found;
    }

    private sealed class CreatedIndexFinder : TSqlFragmentVisitor
    {
        public List<CreateFullTextIndexStatement> FullText { get; } = [];
        public List<CreateIndexStatement> Indexes { get; } = [];

        public override void Visit(CreateFullTextIndexStatement node) => FullText.Add(node);

        public override void Visit(CreateIndexStatement node) => Indexes.Add(node);
    }

    private sealed class ReferenceCollector : TSqlFragmentVisitor
    {
        public List<SchemaObjectName> Names { get; } = [];

        public override void Visit(NamedTableReference node) => Names.Add(node.SchemaObject);

        public override void Visit(SchemaObjectFunctionTableReference node)
        {
            if (!IsXmlNodesCall(node.SchemaObject))
                Names.Add(node.SchemaObject);
        }

        public override void Visit(FullTextTableReference node) => Names.Add(node.TableName);

        public override void Visit(NextValueForExpression node) => Names.Add(node.SequenceName);

        public override void Visit(ProcedureReference node) => Names.Add(node.Name);

        /// <summary>
        /// <c>schema.function(…)</c> names a user-defined function. A longer call target is a method
        /// on a column or variable (<c>p.Demographics.value(…)</c>, <c>t.geo.STDistance(…)</c>), not an object.
        /// </summary>
        public override void Visit(FunctionCall node)
        {
            if (node.CallTarget is MultiPartIdentifierCallTarget { MultiPartIdentifier.Identifiers: { Count: 1 } parts })
            {
                var name = new SchemaObjectName();
                foreach (var p in parts)
                    name.Identifiers.Add(p);
                name.Identifiers.Add(node.FunctionName);
                Names.Add(name);
            }
        }
    }
}

public sealed partial class SemanticModel
{
    /// <summary>
    /// <c>CROSS APPLY t.doc.nodes('…')</c> or <c>doc.nodes('…')</c>: the xml <c>nodes()</c> method
    /// on a column, which ScriptDom reads as a function name in FROM.
    /// </summary>
    public static bool IsXmlNodesCall(SchemaObjectName name) =>
        string.Equals(name.BaseIdentifier.Value, "nodes", StringComparison.OrdinalIgnoreCase)
        && name.SchemaIdentifier is not null;
}

/// <summary>Compares object names as SQL Server does under its usual collations: case-insensitively.</summary>
public sealed class ObjectNameComparer : IEqualityComparer<ObjectName>
{
    public static readonly ObjectNameComparer Instance = new();

    public bool Equals(ObjectName? x, ObjectName? y) =>
        x is null ? y is null : y is not null
            && string.Equals(x.Schema, y.Schema, StringComparison.OrdinalIgnoreCase)
            && string.Equals(x.Name, y.Name, StringComparison.OrdinalIgnoreCase);

    public int GetHashCode(ObjectName obj) =>
        HashCode.Combine(obj.Schema.ToUpperInvariant(), obj.Name.ToUpperInvariant());
}
