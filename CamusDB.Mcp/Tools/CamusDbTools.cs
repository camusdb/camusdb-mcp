
/**
 * This file is part of CamusDB
 *
 * For the full copyright and license information, please view the LICENSE.txt
 * file that was distributed with this source code.
 */

using System.ComponentModel;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using CamusDB.Client;
using CamusDB.Mcp.Client;
using CamusDB.Mcp.Config;
using ModelContextProtocol.Server;

namespace CamusDB.Mcp.Tools;

// -------------------------------------------------------------------------
// Result envelopes (one record per tool)
// -------------------------------------------------------------------------

/// <summary>Result of <c>list_databases</c>: the database names in the cluster.</summary>
public sealed record ListDatabasesResult(string[] Databases);

/// <summary>Result of <c>list_tables</c>: the table names in a database.</summary>
public sealed record ListTablesResult(string[] Tables);

/// <summary>Result of <c>list_branches</c>: one row per branch of the queried root database.</summary>
public sealed record ListBranchesResult(Dictionary<string, object?>[] Branches);

/// <summary>Result of <c>list_ancestors</c>: one row per ancestor of the queried branch database.</summary>
public sealed record ListAncestorsResult(Dictionary<string, object?>[] Ancestors);

/// <summary>
/// Result of <c>list_views</c>: the plain view names, and one row per materialized view with its
/// populated flag and last refresh time.
/// </summary>
public sealed record ListViewsResult(string[] Views, Dictionary<string, object?>[] MaterializedViews);

/// <summary>Result of <c>list_sequences</c>: one row per sequence in a database.</summary>
public sealed record ListSequencesResult(Dictionary<string, object?>[] Sequences);

/// <summary>Result of <c>list_functions</c>: one row per inline function in a database.</summary>
public sealed record ListFunctionsResult(Dictionary<string, object?>[] Functions);

/// <summary>
/// Result of <c>list_procedures</c>: one row per procedure that <c>CALL</c> can run in a database, in the
/// inline C# form and in the extension form.
/// </summary>
public sealed record ListProceduresResult(Dictionary<string, object?>[] Procedures);

/// <summary>Result of <c>list_triggers</c>: one row per trigger (inline or extension form) in a database.</summary>
public sealed record ListTriggersResult(Dictionary<string, object?>[] Triggers);

/// <summary>Result of <c>show_create</c>: the object's name and the DDL statement that recreates it.</summary>
public sealed record ShowCreateResult(string Name, string Ddl);

/// <summary>Result of <c>get_table_statistics</c>: one row per statistics target, discriminated by <c>kind</c>.</summary>
public sealed record GetTableStatisticsResult(Dictionary<string, object?>[] Statistics);

/// <summary>Result of <c>list_indexes</c>: one row per readable index on a table.</summary>
public sealed record ListIndexesResult(Dictionary<string, object?>[] Indexes);

/// <summary>Result of <c>get_table_schema</c>: one row per column of a table.</summary>
public sealed record GetTableSchemaResult(Dictionary<string, object?>[] Columns);

/// <summary>Result of <c>select_query</c>: the (possibly capped) rows and whether more existed.</summary>
public sealed record SelectQueryResult(Dictionary<string, object?>[] Rows, int RowCount, bool Truncated);

/// <summary>Result of <c>explain_query</c>: the plan rows.</summary>
public sealed record ExplainQueryResult(Dictionary<string, object?>[] Plan);

/// <summary>Result of <c>create_database</c>.</summary>
public sealed record CreateDatabaseResult(bool Ok);

/// <summary>Result of <c>create_table</c>.</summary>
public sealed record CreateTableResult(bool Ok);

/// <summary>
/// Result of <c>insert_rows</c>: the number of rows written (inserted plus updated, under an upsert)
/// and, when a RETURNING list was requested, the returned rows; null otherwise.
/// </summary>
public sealed record InsertRowsResult(int Inserted, Dictionary<string, object?>[]? Returned = null);

/// <summary>Result of <c>get_statement_stats</c>: one row per statement shape, and whether more existed.</summary>
public sealed record GetStatementStatsResult(Dictionary<string, object?>[] Statements, bool Truncated);

/// <summary>Result of <c>get_slow_queries</c>: the slow query log entries, newest first.</summary>
public sealed record GetSlowQueriesResult(Dictionary<string, object?>[] Queries, bool Truncated);

/// <summary>Result of <c>get_index_usage</c>: one row per index with its read and write counters.</summary>
public sealed record GetIndexUsageResult(Dictionary<string, object?>[] Indexes, bool Truncated);

/// <summary>Result of <c>list_running_queries</c>: one row per statement that runs now.</summary>
public sealed record ListRunningQueriesResult(Dictionary<string, object?>[] Queries, bool Truncated);

/// <summary>Result of <c>list_transactions</c>: one row per open explicit transaction.</summary>
public sealed record ListTransactionsResult(Dictionary<string, object?>[] Transactions, bool Truncated);

/// <summary>Result of <c>list_connections</c>: one row per open client or peer connection.</summary>
public sealed record ListConnectionsResult(Dictionary<string, object?>[] Connections, bool Truncated);

/// <summary>Result of <c>get_engine_stats</c>: one row per engine metric.</summary>
public sealed record GetEngineStatsResult(Dictionary<string, object?>[] Stats, bool Truncated);

/// <summary>
/// Result of <c>get_settings</c>: the effective configuration of the node that answers, and the
/// cluster settings that a <c>SET CLUSTER SETTING</c> changed. <c>ClusterOverrides</c> is null when the
/// user can read the variables but not the overrides, and <c>ClusterOverridesError</c> then says why.
/// </summary>
public sealed record GetSettingsResult(
    Dictionary<string, object?>[] Variables,
    Dictionary<string, object?>[]? ClusterOverrides,
    bool Truncated,
    string? ClusterOverridesError = null);

/// <summary>Result of <c>list_extensions</c>: one row per extension build the node loaded.</summary>
public sealed record ListExtensionsResult(Dictionary<string, object?>[] Extensions, bool Truncated);

// -------------------------------------------------------------------------
// Column definition input model for create_table
// -------------------------------------------------------------------------

/// <summary>Typed column definition supplied to <c>create_table</c>.</summary>
public sealed class ColumnDefinition
{
    [Description("Column name (valid SQL identifier).")]
    public string Name { get; set; } = "";

    [Description(CamusDbTools.AcceptedTypesDescription)]
    public string Type { get; set; } = "";

    [Description("If true, this column is part of the PRIMARY KEY.")]
    public bool Primary { get; set; }

    [Description("If true, adds a NOT NULL constraint.")]
    public bool NotNull { get; set; }

    [Description("If true, creates a secondary index on this column (as a table-level KEY ix_<table>_<column>).")]
    public bool Index { get; set; }

    [Description("If true, the column gets a UNIQUE constraint (a unique secondary index). Index need not also be set.")]
    public bool Unique { get; set; }

    [Description("SQL default value expression (e.g. '0', 'true', \"'hello'\"). Null means no default.")]
    public string? Default { get; set; }
}

// -------------------------------------------------------------------------
// Tool class
// -------------------------------------------------------------------------

/// <summary>
/// MCP tool implementations for CamusDB. All tools are stateless autocommit adapters over the
/// <c>CamusDB.Client</c> provider. Read tools never execute mutating SQL (enforced by
/// <see cref="StatementGuard"/>); mutating tools compose SQL from typed inputs and validate
/// identifiers before interpolation, passing values only through the parameterized channel.
/// </summary>
[McpServerToolType]
public sealed class CamusDbTools
{
    /// <summary>The type list shown to the client in the <c>create_table</c> descriptions and errors.</summary>
    internal const string AcceptedTypesDescription =
        "SQL type: oid, int64, int, smallint, float64, float32, numeric, string, string(N), bool, bytes, " +
        "bytes(N), date, datetime, uuid, jsonb, array(T) for a scalar T other than jsonb and numeric, or serial. int holds " +
        "only 32-bit values and smallint only 16-bit values: use int64 for larger numbers, such as ids and " +
        "counters. Aliases: object_id (oid); bigint (int64); integer (int); float, double precision (float64); real (float32); decimal (numeric); " +
        "varchar, char, text (string, also sized); boolean (bool); blob (bytes, also sized); timestamp " +
        "(datetime); guid (uuid); json (jsonb); bigserial (serial). numeric has a fixed precision of 38 and " +
        "scale of 9 and takes no (p, s) arguments. A jsonb column cannot be a primary key, unique or indexed here.";

    /// <summary>
    /// Added to the description of each <c>database</c> argument. The argument is optional for the
    /// agent (<see cref="DefaultValueAttribute"/> keeps it out of the schema's required list), and a
    /// missing or empty value falls back to CAMUS_MCP_DEFAULT_DATABASE.
    /// </summary>
    private const string DefaultDatabaseNote =
        " Omit it, or pass an empty string, to use the default database of the MCP server " +
        "(CAMUS_MCP_DEFAULT_DATABASE); with no default, the call fails.";

    private const string DatabaseDescription =
        "Database name, or database@edition (such as shop@v2) to use one schema edition." + DefaultDatabaseNote;

    // Mirrors the column types of the CamusDB grammar: field_type, and the types that the grammar reads
    // as plain words (BIGINT, JSONB / JSON, and the SERIAL / BIGSERIAL shorthand). So a type
    // the server would parse is accepted here and anything else is refused before SQL composition.
    // The type text is interpolated into the CREATE TABLE statement, so this match is also what keeps
    // it from carrying anything but a type.
    private const string ScalarTypePattern =
        "oid|object_id|int64|bigint|int|integer|smallint|float64|double\\s+precision|float32|float|real|" +
        "bool|boolean|date|datetime|timestamp|" +
        "uuid|guid|numeric|decimal|(?:string|varchar|char|text|bytes|blob)(?:\\s*\\(\\s*\\d+\\s*\\))?";

    private static readonly Regex ColumnTypeRegex = new(
        $"^(?:(?:{ScalarTypePattern})|array\\s*\\(\\s*(?:{ScalarTypePattern})\\s*\\)|jsonb|json|serial|bigserial)\\z",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);

    // -------------------------------------------------------------------------
    // Read tools
    // -------------------------------------------------------------------------

    /// <summary>Lists all databases in the CamusDB cluster.</summary>
    [McpServerTool]
    [Description("List all databases in the CamusDB cluster.")]
    public static async Task<ListDatabasesResult> ListDatabases(
        CamusClient camus,
        CancellationToken ct)
    {
        QueryResult result = await camus.QueryAsync(null, "SHOW DATABASES", null, 0, ct).ConfigureAwait(false);
        string[] names = result.Rows
            .Select(r => GetStringField(r, "Database"))
            .Where(n => n.Length > 0)
            .ToArray();
        return new ListDatabasesResult(names);
    }

    /// <summary>Lists all tables in the given database.</summary>
    [McpServerTool]
    [Description("List all tables in a database.")]
    public static async Task<ListTablesResult> ListTables(
        CamusClient camus,
        [Description(DatabaseDescription), DefaultValue(null)] string? database,
        CancellationToken ct)
    {
        database = RequiredDatabase(camus, database);
        QueryResult result = await camus.QueryAsync(database, "SHOW TABLES", null, 0, ct).ConfigureAwait(false);
        string[] names = result.Rows
            .Select(r => GetStringField(r, "tables", "Table", "table"))
            .Where(n => n.Length > 0)
            .ToArray();
        return new ListTablesResult(names);
    }

    /// <summary>Lists all branches of a root database.</summary>
    [McpServerTool]
    [Description("List all branches of a root database. Returns an empty list if no branches exist. The database parameter is the root database whose branches to list; an unknown name surfaces a DatabaseDoesntExist error.")]
    public static async Task<ListBranchesResult> ListBranches(
        CamusClient camus,
        [Description("Root database name whose branches to list." + DefaultDatabaseNote), DefaultValue(null)] string? database,
        CancellationToken ct)
    {
        database = RequiredDatabase(camus, database);
        QueryResult result = await camus.QueryAsync(database, $"SHOW BRANCHES FROM {IdentifierValidator.WithoutEdition(database)}", null, 0, ct).ConfigureAwait(false);
        return new ListBranchesResult([.. result.Rows.Select(BranchToRow)]);
    }

    /// <summary>Lists all readable indexes on a table.</summary>
    [McpServerTool]
    [Description("List all readable indexes on a table. Indexes still being backfilled are omitted.")]
    public static async Task<ListIndexesResult> ListIndexes(
        CamusClient camus,
        [Description(DatabaseDescription), DefaultValue(null)] string? database,
        [Description("Table name.")] string table,
        CancellationToken ct)
    {
        database = RequiredDatabase(camus, database);
        IdentifierValidator.Validate(table, "table");
        QueryResult result = await camus.QueryAsync(database, $"SHOW INDEXES FROM {table}", null, 0, ct).ConfigureAwait(false);
        return new ListIndexesResult([.. result.Rows]);
    }

    /// <summary>
    /// Returns the columns of a table or view. SHOW COLUMNS has a fixed row shape with no comment, so the
    /// description sends the agent to <c>show_create</c> and <c>list_indexes</c> for the rest.
    /// </summary>
    [McpServerTool]
    [Description("Get the columns of a table or view: name, type, nullability, primary key, default and identity. It does not return comments or secondary indexes: use show_create for the table and column comments, and list_indexes for the indexes and their comments.")]
    public static async Task<GetTableSchemaResult> GetTableSchema(
        CamusClient camus,
        [Description(DatabaseDescription), DefaultValue(null)] string? database,
        [Description("Table name.")] string table,
        CancellationToken ct)
    {
        database = RequiredDatabase(camus, database);
        IdentifierValidator.Validate(table, "table");
        QueryResult result = await camus.QueryAsync(database, $"SHOW COLUMNS FROM {table}", null, 0, ct).ConfigureAwait(false);
        return new GetTableSchemaResult([.. result.Rows]);
    }

    /// <summary>Lists the ancestors of a branch database.</summary>
    [McpServerTool]
    [Description("List the ancestors of a branch database: its parent, grandparent and so on up to the root (depth 1 = immediate parent). Returns an empty list for a root database.")]
    public static async Task<ListAncestorsResult> ListAncestors(
        CamusClient camus,
        [Description("Branch database name whose ancestors to list." + DefaultDatabaseNote), DefaultValue(null)] string? database,
        CancellationToken ct)
    {
        database = RequiredDatabase(camus, database);
        QueryResult result = await camus.QueryAsync(database, $"SHOW ANCESTORS FROM {IdentifierValidator.WithoutEdition(database)}", null, 0, ct).ConfigureAwait(false);
        return new ListAncestorsResult([.. result.Rows.Select(AncestorToRow)]);
    }

    /// <summary>Lists the views and materialized views in a database.</summary>
    [McpServerTool]
    [Description("List the views and materialized views in a database. Each materialized view reports whether it is populated and when it was last refreshed.")]
    public static async Task<ListViewsResult> ListViews(
        CamusClient camus,
        [Description(DatabaseDescription), DefaultValue(null)] string? database,
        CancellationToken ct)
    {
        database = RequiredDatabase(camus, database);
        QueryResult views = await camus.QueryAsync(database, "SHOW VIEWS", null, 0, ct).ConfigureAwait(false);
        QueryResult materialized = await camus.QueryAsync(database, "SHOW MATERIALIZED VIEWS", null, 0, ct).ConfigureAwait(false);

        string[] names = views.Rows
            .Select(r => GetStringField(r, "views", "view"))
            .Where(n => n.Length > 0)
            .ToArray();
        return new ListViewsResult(names, [.. materialized.Rows]);
    }

    /// <summary>Lists the sequences in a database.</summary>
    [McpServerTool]
    [Description("List the sequences in a database with their options (start_value, increment, min_value, max_value, cache, owned_by, comment). reserved_upto is an upper bound on the values issued so far, not the last value.")]
    public static async Task<ListSequencesResult> ListSequences(
        CamusClient camus,
        [Description(DatabaseDescription), DefaultValue(null)] string? database,
        CancellationToken ct)
    {
        database = RequiredDatabase(camus, database);
        QueryResult result = await camus.QueryAsync(database, "SHOW SEQUENCES", null, 0, ct).ConfigureAwait(false);
        return new ListSequencesResult([.. result.Rows]);
    }

    /// <summary>Lists the inline C# functions of a database.</summary>
    [McpServerTool]
    [Description("List the inline C# functions of a database (SHOW FUNCTIONS, created with CREATE FUNCTION ... LANGUAGE csharp): name, arguments, returns, null_input, language, owner, generation (how many times the function was replaced), source_sha256, rule_revision and state. The state is the view of the node that answers: 'not compiled', 'compiled', or 'failed: <reason>'; read it when a statement fails with CADB0845. A function body reads no table, so a SELECT that calls one stays read-only. Use show_create with kind 'function' for the body. Functions of a loaded C# extension are listed by list_extensions instead. Requires SELECT or CREATE on the database.")]
    public static async Task<ListFunctionsResult> ListFunctions(
        CamusClient camus,
        [Description(DatabaseDescription), DefaultValue(null)] string? database,
        CancellationToken ct)
    {
        database = RequiredDatabase(camus, database);
        QueryResult result = await camus.QueryAsync(database, "SHOW FUNCTIONS", null, 0, ct).ConfigureAwait(false);
        return new ListFunctionsResult([.. result.Rows]);
    }

    /// <summary>Lists the stored procedures of a database.</summary>
    [McpServerTool]
    [Description("List the stored procedures of a database (SHOW PROCEDURES): name, arguments, form ('csharp' for an inline C# body, or 'extension'), extension, owner, generation (how many times the procedure was replaced), source_sha256, rule_revision, created_at and state. The state is the view of the node that answers: 'not compiled', 'compiled', or 'failed: <reason>'. A procedure can change data, and the SQL of an inline procedure runs with the rights of its owner; no tool of this server can CALL one. For a procedure of an extension, only name, form and extension have a value. Use show_create with kind 'procedure' for the body. Requires SELECT or CREATE on the database.")]
    public static async Task<ListProceduresResult> ListProcedures(
        CamusClient camus,
        [Description(DatabaseDescription), DefaultValue(null)] string? database,
        CancellationToken ct)
    {
        database = RequiredDatabase(camus, database);
        QueryResult result = await camus.QueryAsync(database, "SHOW PROCEDURES", null, 0, ct).ConfigureAwait(false);
        return new ListProceduresResult([.. result.Rows]);
    }

    /// <summary>Lists the triggers of a database, or of one table.</summary>
    [McpServerTool]
    [Description("List the row triggers of a database (SHOW TRIGGERS), or of one table (SHOW TRIGGERS ON table): name, table, timing (BEFORE or AFTER), events, form ('csharp' for an inline body, or the extension form with type_name and extension), owner, source_sha256 and created_at. A trigger fires on insert_rows and can write to other tables in the same transaction, so check the triggers of a table before you insert into it. Use show_create with kind 'trigger' and the table for the body. Requires SELECT or ALTER on the database.")]
    public static async Task<ListTriggersResult> ListTriggers(
        CamusClient camus,
        [Description(DatabaseDescription), DefaultValue(null)] string? database,
        [Description("Optional table name. When set, only the triggers of this table are listed.")] string? table = null,
        CancellationToken ct = default)
    {
        database = RequiredDatabase(camus, database);

        string sql = "SHOW TRIGGERS";
        if (!string.IsNullOrWhiteSpace(table))
        {
            IdentifierValidator.Validate(table, "table");
            sql = $"SHOW TRIGGERS ON {table}";
        }

        QueryResult result = await camus.QueryAsync(database, sql, null, 0, ct).ConfigureAwait(false);
        return new ListTriggersResult([.. result.Rows]);
    }

    /// <summary>Returns the DDL statement that recreates a table, view, materialized view, sequence, function, procedure or trigger.</summary>
    [McpServerTool]
    [Description("Get the DDL statement that recreates an object (SHOW CREATE TABLE / VIEW / MATERIALIZED VIEW / SEQUENCE / FUNCTION / PROCEDURE / TRIGGER). Kind is 'table' (default), 'view', 'materialized_view', 'sequence', 'function' or 'procedure' (an inline C# function or procedure, with its body) or 'trigger' (with its body or its EXTERNAL NAME; needs table).")]
    public static async Task<ShowCreateResult> ShowCreate(
        CamusClient camus,
        [Description(DatabaseDescription), DefaultValue(null)] string? database,
        [Description("Object name.")] string name,
        [Description("Object kind: 'table' (default), 'view', 'materialized_view', 'sequence', 'function', 'procedure' or 'trigger'.")] string? kind = null,
        [Description("Tables only: if true, omits the secondary indexes (SHOW CREATE TABLE ... WITHOUT INDEXES). The primary key is always included.")] bool withoutIndexes = false,
        [Description("Triggers only (required for kind 'trigger'): the table the trigger is on (SHOW CREATE TRIGGER name ON table).")] string? table = null,
        CancellationToken ct = default)
    {
        database = RequiredDatabase(camus, database);
        IdentifierValidator.Validate(name, "name");

        string sql = (kind?.Trim().ToLowerInvariant() ?? "table") switch
        {
            "" or "table" => withoutIndexes ? $"SHOW CREATE TABLE {name} WITHOUT INDEXES" : $"SHOW CREATE TABLE {name}",
            "view" => $"SHOW CREATE VIEW {name}",
            "materialized_view" or "materialized view" => $"SHOW CREATE MATERIALIZED VIEW {name}",
            "sequence" => $"SHOW CREATE SEQUENCE {name}",
            "function" => $"SHOW CREATE FUNCTION {name}",
            "procedure" => $"SHOW CREATE PROCEDURE {name}",
            "trigger" => $"SHOW CREATE TRIGGER {name} ON {ValidatedTriggerTable(table)}",
            _ => throw new CamusException("CADB0400",
                $"Unknown object kind '{kind}'. Accepted: table, view, materialized_view, sequence, function, procedure, trigger."),
        };

        QueryResult result = await camus.QueryAsync(database, sql, null, 0, ct).ConfigureAwait(false);
        if (result.Rows.Count == 0)
            throw new CamusException("CADB0400", $"SHOW CREATE returned no row for '{name}'.");

        // The DDL column is named after the statement ("Create Table", "create view", ...), so it is
        // found by its prefix rather than by one fixed name.
        Dictionary<string, object?> row = result.Rows[0];
        string ddl = row
            .Where(kv => kv.Key.StartsWith("create", StringComparison.OrdinalIgnoreCase))
            .Select(kv => kv.Value?.ToString() ?? "")
            .FirstOrDefault() ?? "";
        return new ShowCreateResult(name, ddl);
    }

    /// <summary>
    /// Validates the table of a <c>SHOW CREATE TRIGGER</c>. A trigger name is unique per table only,
    /// so the statement needs the table, and a missing one is refused here with a direct message.
    /// </summary>
    private static string ValidatedTriggerTable(string? table)
    {
        if (string.IsNullOrWhiteSpace(table))
            throw new CamusException("CADB0400",
                "show_create with kind 'trigger' needs table: the table the trigger is on. Call list_triggers to find it.");
        return IdentifierValidator.Validate(table, "table");
    }

    /// <summary>Returns the optimizer statistics for a table.</summary>
    [McpServerTool]
    [Description("Get the optimizer statistics for a table (SHOW STATISTICS FOR TABLE): one row per target, discriminated by 'kind' (table counters, per-column estimates, composite-key estimates, per-index entry counts). Columns that do not apply to a row's kind are null. Check last_analyzed before trusting the values; run ANALYZE out of band to refresh them.")]
    public static async Task<GetTableStatisticsResult> GetTableStatistics(
        CamusClient camus,
        [Description(DatabaseDescription), DefaultValue(null)] string? database,
        [Description("Table name.")] string table,
        CancellationToken ct)
    {
        database = RequiredDatabase(camus, database);
        IdentifierValidator.Validate(table, "table");
        QueryResult result = await camus.QueryAsync(database, $"SHOW STATISTICS FOR TABLE {table}", null, 0, ct).ConfigureAwait(false);
        return new GetTableStatisticsResult([.. result.Rows]);
    }

    // -------------------------------------------------------------------------
    // Query tools
    // -------------------------------------------------------------------------

    /// <summary>Executes a read-only SELECT or SHOW statement.</summary>
    [McpServerTool]
    [Description("Execute a SELECT, SHOW or DESCRIBE statement, including UNION / INTERSECT / EXCEPT [ALL] set operations and WITH [RECURSIVE] queries (common table expressions). Mutating statements (INSERT, UPDATE, DELETE, DROP, CREATE, also after a WITH clause) and row-locking reads (SELECT ... FOR UPDATE) are rejected before execution. Results are capped at max_rows (default 1000). NUMERIC values are returned as their exact decimal text, and INTERVAL values as ISO-8601 text such as 'P1DT2H'. Parameters may be JSON scalars, arrays of scalars (bound as array parameters) or objects (bound as jsonb documents).")]
    public static async Task<SelectQueryResult> SelectQuery(
        CamusClient camus,
        McpConfig config,
        [Description("Database name, or database@edition (such as shop@v2) to use one schema edition. Omit it, or pass an empty string, to use the default database of the MCP server (CAMUS_MCP_DEFAULT_DATABASE). With no default, only statements that need no database run, such as SHOW DATABASES."), DefaultValue(null)] string? database,
        [Description("SQL SELECT (optionally after a WITH clause), SHOW or DESCRIBE statement to execute.")] string sql,
        [Description("Named parameters referenced in the SQL with @name placeholders. Values are JSON scalars, arrays of scalars, or objects (bound as jsonb). A number with more than 15 significant digits binds as an exact NUMERIC.")] Dictionary<string, JsonElement>? parameters = null,
        [Description("Maximum rows to return (default 1000, hard cap).")] int? maxRows = null,
        CancellationToken ct = default)
    {
        // Security: classify and reject mutating statements before any execution.
        StatementGuard.AssertReadOnly(sql);

        int cap = Math.Min(maxRows ?? config.MaxRows, config.MaxRows);
        QueryResult result = await camus.QueryAsync(database, sql, parameters, cap, ct).ConfigureAwait(false);
        return new SelectQueryResult([.. result.Rows], result.Rows.Count, result.Truncated);
    }

    /// <summary>Executes an EXPLAIN statement to get the query plan.</summary>
    [McpServerTool]
    [Description("Execute an EXPLAIN statement. Mode can be 'plan' (default), 'logical', 'physical', or 'analyze'. If the sql argument already starts with EXPLAIN, it is forwarded as-is; otherwise EXPLAIN is prepended to the SELECT, which may start with a WITH clause. Rows come parent first; on current servers each row has a depth (0 for the root, one more for each level down), and a client must read it to rebuild the tree, because a join or a set operation has two children. 'analyze' runs the SELECT and reports measured per-operator statistics (actual_rows, rows_read and actual_time_ms, which includes the time of the node's inputs); it is unsupported on a FROM-less SELECT, and surfaces as a tool error there. A row-locking read (FOR UPDATE) is accepted in the plan modes, which take no lock, and rejected under 'analyze', which takes the locks.")]
    public static async Task<ExplainQueryResult> ExplainQuery(
        CamusClient camus,
        [Description(DatabaseDescription), DefaultValue(null)] string? database,
        [Description("SQL to explain: a SELECT statement (optionally after a WITH clause) or a full EXPLAIN statement.")] string sql,
        [Description("Plan mode: 'plan' (default), 'logical', 'physical', or 'analyze'.")] string? mode = null,
        CancellationToken ct = default)
    {
        database = RequiredDatabase(camus, database);
        string keyword = StatementGuard.AssertExplain(sql, mode);

        string explainSql;
        if (keyword == "EXPLAIN")
        {
            explainSql = sql;
        }
        else
        {
            // CamusDB grammar: EXPLAIN (LOGICAL) / EXPLAIN (PHYSICAL) / EXPLAIN (ANALYZE) / EXPLAIN
            string prefix = mode?.ToLowerInvariant() switch
            {
                "logical" => "EXPLAIN (LOGICAL)",
                "physical" => "EXPLAIN (PHYSICAL)",
                "analyze" => "EXPLAIN (ANALYZE)",
                _ => "EXPLAIN",
            };
            explainSql = $"{prefix} {sql}";
        }

        QueryResult result = await camus.QueryAsync(database, explainSql, null, 0, ct).ConfigureAwait(false);
        return new ExplainQueryResult([.. result.Rows]);
    }

    // -------------------------------------------------------------------------
    // Mutating tools
    // -------------------------------------------------------------------------

    /// <summary>Creates a new database.</summary>
    [McpServerTool]
    [Description("Create a new database. Composes and executes CREATE DATABASE [IF NOT EXISTS] <name>.")]
    public static async Task<CreateDatabaseResult> CreateDatabase(
        CamusClient camus,
        [Description("Database name (valid SQL identifier).")] string name,
        [Description("If true, uses CREATE DATABASE IF NOT EXISTS (no error if the database already exists).")] bool ifNotExists = false,
        CancellationToken ct = default)
    {
        IdentifierValidator.Validate(name, "database name");
        await camus.CreateDatabaseAsync(name, ifNotExists, ct).ConfigureAwait(false);
        return new CreateDatabaseResult(Ok: true);
    }

    /// <summary>Creates a new table from a typed column definition list.</summary>
    [McpServerTool]
    [Description("Create a new table. Columns are specified as a typed list; identifiers and types are validated before SQL composition. Accepted types: oid, int64, int (32-bit range), smallint (16-bit range), float64, float32, numeric, string, string(N), bool, bytes, bytes(N), date, datetime, uuid, jsonb, array(T) for a scalar T other than jsonb and numeric, serial (an int64 identity column), and their SQL aliases.")]
    public static async Task<CreateTableResult> CreateTable(
        CamusClient camus,
        [Description(DatabaseDescription), DefaultValue(null)] string? database,
        [Description("Table name (valid SQL identifier).")] string name,
        [Description("Column definitions.")] IReadOnlyList<ColumnDefinition> columns,
        [Description("If true, uses CREATE TABLE IF NOT EXISTS.")] bool ifNotExists = false,
        CancellationToken ct = default)
    {
        database = RequiredDatabase(camus, database);
        IdentifierValidator.Validate(name, "table name");

        if (columns == null || columns.Count == 0)
            throw new CamusException("CADB0400", "At least one column is required.");

        StringBuilder sb = new();
        sb.Append(ifNotExists ? "CREATE TABLE IF NOT EXISTS " : "CREATE TABLE ");
        sb.Append(name);
        sb.Append(" (");

        // CamusDB has no column-level INDEX constraint: a non-unique secondary index is a table-level
        // KEY <name> (<column>) item, appended after the columns.
        List<string> indexedColumns = [];

        for (int i = 0; i < columns.Count; i++)
        {
            ColumnDefinition col = columns[i];
            IdentifierValidator.Validate(col.Name, "column name");
            ValidateSqlType(col.Type);

            if (i > 0) sb.Append(", ");
            sb.Append(col.Name);
            sb.Append(' ');
            sb.Append(col.Type);

            if (col.Primary) sb.Append(" PRIMARY KEY");
            else
            {
                if (col.NotNull) sb.Append(" NOT NULL");
                if (col.Unique) sb.Append(" UNIQUE");
                else if (col.Index) indexedColumns.Add(col.Name);
            }

            if (col.Default is not null)
            {
                sb.Append(" DEFAULT(");
                sb.Append(col.Default);
                sb.Append(')');
            }
        }

        foreach (string column in indexedColumns)
        {
            string indexName = $"ix_{name}_{column}";
            IdentifierValidator.Validate(indexName, "index name");
            sb.Append(", KEY ");
            sb.Append(indexName);
            sb.Append(" (");
            sb.Append(column);
            sb.Append(')');
        }

        sb.Append(')');

        await camus.ExecuteNonQueryAsync(database, sb.ToString(), null, ct).ConfigureAwait(false);
        return new CreateTableResult(Ok: true);
    }

    /// <summary>Inserts rows into a table using parameterized INSERT statements.</summary>
    [McpServerTool]
    [Description("Insert one or more rows into a table. Rows are a list of column→value objects. Values are passed as SQL parameters (no string interpolation). Large batches are chunked to respect the per-transaction mutation limit; each chunk commits on its own. onConflict sets what happens to a row whose unique key is already taken: 'error' (default) fails the chunk, 'do_nothing' skips the row (INSERT ... ON CONFLICT DO NOTHING), and 'upsert' updates the stored row with the row's values (UPSERT INTO, or ON CONFLICT (conflictColumns) DO UPDATE). With 'upsert', a key must appear only once in a chunk of 500 rows. returning lists columns to read back from each written row, such as generated ids. Returns the number of rows written: inserted plus updated rows; skipped rows are not counted.")]
    public static async Task<InsertRowsResult> InsertRows(
        CamusClient camus,
        [Description(DatabaseDescription), DefaultValue(null)] string? database,
        [Description("Table name.")] string table,
        [Description("Rows to insert. The first row sets the columns of the insert: a later row with another column is refused, and a column that a later row leaves out is written as NULL, not as its default. Each row is an object mapping column names to values (string, number, bool, null, an array of scalars for an array column, or an object for a jsonb column). For a jsonb document that is an array, pass its JSON text as one string.")] IReadOnlyList<Dictionary<string, JsonElement>> rows,
        [Description("What to do with a row whose unique key is already taken: 'error' (default), 'do_nothing' or 'upsert'. 'upsert' needs the UPDATE privilege as well as INSERT.")] string? onConflict = null,
        [Description("The columns of the unique index that decides a conflict (the arbiter), for example ['email']. Omitted: 'do_nothing' uses every unique index and 'upsert' uses the primary key. With 'upsert', every inserted column that is not listed here is updated.")] IReadOnlyList<string>? conflictColumns = null,
        [Description("Columns to return from each written row, or ['*'] for every column. The values are the stored values, so they include defaults such as gen_id(), sequence and serial values. Under 'upsert' an updated row returns its new values. Needs the SELECT privilege.")] IReadOnlyList<string>? returning = null,
        CancellationToken ct = default)
    {
        database = RequiredDatabase(camus, database);
        IdentifierValidator.Validate(table, "table");

        string action = ParseConflictAction(onConflict);
        string[] arbiter = [.. conflictColumns ?? []];
        foreach (string col in arbiter)
            IdentifierValidator.Validate(col, "conflict column");
        if (action == "error" && arbiter.Length > 0)
            throw new CamusException("CADB0400", "conflictColumns needs onConflict 'do_nothing' or 'upsert'.");

        string returningClause = BuildReturningClause(returning);

        if (rows == null || rows.Count == 0)
            return new InsertRowsResult(0, returningClause.Length > 0 ? [] : null);

        // The first row gives the column names; validate all column names, and check every row against
        // them before the first chunk is sent, so a refused call stores nothing.
        string[] columns = [.. rows[0].Keys];
        foreach (string col in columns)
            IdentifierValidator.Validate(col, "column name");
        AssertRowColumns(columns, rows);

        // UPSERT INTO is the server's short form of ON CONFLICT (<primary key>) DO UPDATE, so it is
        // used when no arbiter is named; a named arbiter needs the explicit clause.
        string verb = action == "upsert" && arbiter.Length == 0 ? "UPSERT INTO " : "INSERT INTO ";
        string suffix = BuildConflictClause(action, columns, arbiter) + returningClause;

        int totalInserted = 0;
        List<Dictionary<string, object?>>? returned = returningClause.Length > 0 ? [] : null;

        // Chunk to stay within MaxMutationsPerTransaction. 500 rows per batch is safe for
        // tables with up to 40 secondary indexes (500 * 40 = 20,000 = MaxMutationsPerTransaction).
        const int ChunkSize = 500;
        foreach (IEnumerable<Dictionary<string, JsonElement>> chunk in Chunk(rows, ChunkSize))
        {
            List<Dictionary<string, JsonElement>> rowList = chunk.ToList();
            string sql = BuildInsertSql(verb, table, columns, rowList) + suffix;
            Dictionary<string, JsonElement> parameters = BuildInsertParameters(columns, rowList);

            if (returned is null)
            {
                totalInserted += await camus.ExecuteNonQueryAsync(database, sql, parameters, ct).ConfigureAwait(false);
                continue;
            }

            // The row count of a RETURNING statement always equals the number of returned rows.
            QueryResult result = await camus.ExecuteReturningAsync(database, sql, parameters, ct).ConfigureAwait(false);
            returned.AddRange(result.Rows);
            totalInserted += result.Rows.Count;
        }

        return new InsertRowsResult(totalInserted, returned?.ToArray());
    }

    // -------------------------------------------------------------------------
    // Diagnostic tools
    // -------------------------------------------------------------------------

    /// <summary>Returns the per-shape statement statistics of the node.</summary>
    [McpServerTool]
    [Description("Get the statement statistics of the node that answers (SHOW STATEMENT STATS): one row per statement shape with calls, total_ms, min_ms and mean_ms, rows read and returned, full scans, spills, errors, retries and plan changes. Use it to find the statements that cost the most in total, not only the slow ones. Off by default: an operator turns it on with statement_stats_enabled. Requires a superuser or the MONITOR privilege when authentication is enabled. The totals are in memory and one node's view only.")]
    public static async Task<GetStatementStatsResult> GetStatementStats(
        CamusClient camus,
        McpConfig config,
        [Description("Optional LIKE pattern on the statement text, for example '%FROM orders%'.")] string? like = null,
        CancellationToken ct = default)
    {
        QueryResult result = await QueryDiagnosticAsync(camus, config, null, "SHOW STATEMENT STATS" + LikeClause(like), ct).ConfigureAwait(false);
        return new GetStatementStatsResult([.. result.Rows], result.Truncated);
    }

    /// <summary>Returns the slow query log of the node.</summary>
    [McpServerTool]
    [Description("Get the slow query log of the node that answers (SHOW SLOW QUERIES): statements that ran at or above slow_query_log_threshold_ms, newest first, with their duration, database and text. Off by default: an operator turns it on with slow_query_log_enabled. Requires a superuser or the MONITOR privilege when authentication is enabled. The log is in memory and one node's view only.")]
    public static async Task<GetSlowQueriesResult> GetSlowQueries(
        CamusClient camus,
        McpConfig config,
        [Description("Optional LIKE pattern on the statement text, for example '%FROM orders%'.")] string? like = null,
        CancellationToken ct = default)
    {
        QueryResult result = await QueryDiagnosticAsync(camus, config, null, "SHOW SLOW QUERIES" + LikeClause(like), ct).ConfigureAwait(false);
        return new GetSlowQueriesResult([.. result.Rows], result.Truncated);
    }

    /// <summary>Returns the read and write counters of the indexes in a database.</summary>
    [McpServerTool]
    [Description("Get index usage counters (SHOW INDEX USAGE): for each index, how often statements read it (reads), how often a constraint check read it (constraint_reads), and how often writes maintained it (writes), since tracked_since. An index with reads = 0 and constraint_reads = 0 but writes > 0 over a long window is a candidate to drop; a unique index or primary key enforces a constraint and is not removable for that reason. Requires a superuser or the MONITOR privilege when authentication is enabled. The counters are in memory and one node's view only, so an index is unused only if it is unused on every node: set cluster = true (SHOW CLUSTER INDEX USAGE) for one row per index and node. In that form, do not call an index unused when a row has its error column set or counting = false.")]
    public static async Task<GetIndexUsageResult> GetIndexUsage(
        CamusClient camus,
        McpConfig config,
        [Description(DatabaseDescription), DefaultValue(null)] string? database,
        [Description("Optional table name. Omitted: every index of every table in the database.")] string? table = null,
        [Description("If true, collects the counters from every node of the cluster.")] bool cluster = false,
        CancellationToken ct = default)
    {
        database = RequiredDatabase(camus, database);
        string sql = cluster ? "SHOW CLUSTER INDEX USAGE" : "SHOW INDEX USAGE";
        if (!string.IsNullOrEmpty(table))
        {
            IdentifierValidator.Validate(table, "table");
            sql += $" FROM {table}";
        }

        QueryResult result = await QueryDiagnosticAsync(camus, config, database, sql, ct).ConfigureAwait(false);
        return new GetIndexUsageResult([.. result.Rows], result.Truncated);
    }

    /// <summary>Lists the statements that run now.</summary>
    [McpServerTool]
    [Description("List the statements that run now (SHOW QUERIES, or SHOW CLUSTER QUERIES with cluster = true), with their query_id, user, database, transaction, phase, elapsed_ms and text. A superuser or a user with the MONITOR privilege sees every statement; another user sees only their own. A transaction that waits for its client runs no statement and is not listed here: use list_transactions. In the cluster form, a node that does not answer gives one row with its error column set.")]
    public static async Task<ListRunningQueriesResult> ListRunningQueries(
        CamusClient camus,
        McpConfig config,
        [Description("Optional LIKE pattern on the statement text, for example '%FROM orders%'.")] string? like = null,
        [Description("If true, collects the statements from every node of the cluster.")] bool cluster = false,
        CancellationToken ct = default)
    {
        string sql = (cluster ? "SHOW CLUSTER QUERIES" : "SHOW QUERIES") + LikeClause(like);
        QueryResult result = await QueryDiagnosticAsync(camus, config, null, sql, ct).ConfigureAwait(false);
        return new ListRunningQueriesResult([.. result.Rows], result.Truncated);
    }

    /// <summary>Lists the open explicit transactions.</summary>
    [McpServerTool]
    [Description("List the open explicit transactions (SHOW TRANSACTIONS, or SHOW CLUSTER TRANSACTIONS with cluster = true), oldest first: transaction_id, database, user, client_address, isolation, mode, age_ms, idle_ms, state ('idle', 'running', 'finalizing' or 'killing'), last_sql, modified_keys and holds_ddl_lock. Use it when a write or a schema change waits or fails with a conflict and list_running_queries does not show the cause: an idle transaction with modified_keys > 0 holds row locks, and one with holds_ddl_lock = true stops each schema change of its database. The transaction of an autocommit statement is not listed. This tool only reads; an operator ends a transaction with KILL TRANSACTION '<transaction_id>'. A superuser or a user with the MONITOR privilege sees every transaction; another user sees only their own. In the cluster form, a node that does not answer gives one row with its error column set.")]
    public static async Task<ListTransactionsResult> ListTransactions(
        CamusClient camus,
        McpConfig config,
        [Description("If true, collects the transactions from every node of the cluster.")] bool cluster = false,
        CancellationToken ct = default)
    {
        string sql = cluster ? "SHOW CLUSTER TRANSACTIONS" : "SHOW TRANSACTIONS";
        QueryResult result = await QueryDiagnosticAsync(camus, config, null, sql, ct).ConfigureAwait(false);
        return new ListTransactionsResult([.. result.Rows], result.Truncated);
    }

    /// <summary>Lists the open connections.</summary>
    [McpServerTool]
    [Description("List the open client and peer connections (SHOW CONNECTIONS, or SHOW CLUSTER CONNECTIONS with cluster = true), with protocol, user, age_ms, idle_ms, requests and active_queries. A superuser or a user with the MONITOR privilege sees every connection; another user sees only their own.")]
    public static async Task<ListConnectionsResult> ListConnections(
        CamusClient camus,
        McpConfig config,
        [Description("If true, collects the connections from every node of the cluster.")] bool cluster = false,
        CancellationToken ct = default)
    {
        string sql = cluster ? "SHOW CLUSTER CONNECTIONS" : "SHOW CONNECTIONS";
        QueryResult result = await QueryDiagnosticAsync(camus, config, null, sql, ct).ConfigureAwait(false);
        return new ListConnectionsResult([.. result.Rows], result.Truncated);
    }

    /// <summary>Returns the engine metrics of the node.</summary>
    [McpServerTool]
    [Description("Get the engine metrics of the node that answers (SHOW ENGINE STATS): counters and latency distributions of the storage, Raft and execution layers. Two readings a short time apart show a rate. Requires a superuser or the MONITOR privilege when authentication is enabled.")]
    public static async Task<GetEngineStatsResult> GetEngineStats(
        CamusClient camus,
        McpConfig config,
        [Description("Optional LIKE pattern on the metric name, for example 'raft.executor%'.")] string? like = null,
        CancellationToken ct = default)
    {
        QueryResult result = await QueryDiagnosticAsync(camus, config, null, "SHOW ENGINE STATS" + LikeClause(like), ct).ConfigureAwait(false);
        return new GetEngineStatsResult([.. result.Rows], result.Truncated);
    }

    /// <summary>Returns the effective configuration of the node and the cluster setting overrides.</summary>
    [McpServerTool]
    [Description("Get the server settings. 'variables' (SHOW VARIABLES) is the configuration the node that answers runs: one row per setting with its value, type, default, source (default, config, env, cli or cluster), mutability (runtime or restart) and scope (cluster or node); secrets are masked. 'clusterOverrides' (SHOW CLUSTER SETTINGS) lists only the settings that a SET CLUSTER SETTING changed for the whole cluster, so it is empty until someone changes one. This tool only reads settings. When authentication is enabled, 'variables' requires a superuser or the MONITOR privilege, and 'clusterOverrides' requires a superuser: for another user it is absent, and 'clusterOverridesError' says why.")]
    public static async Task<GetSettingsResult> GetSettings(
        CamusClient camus,
        McpConfig config,
        [Description("Optional LIKE pattern on the setting name, for example 'slow_query%'.")] string? like = null,
        CancellationToken ct = default)
    {
        string likeClause = LikeClause(like);
        QueryResult variables = await QueryDiagnosticAsync(camus, config, null, "SHOW VARIABLES" + likeClause, ct).ConfigureAwait(false);

        QueryResult overrides;
        try
        {
            overrides = await QueryDiagnosticAsync(camus, config, null, "SHOW CLUSTER SETTINGS" + likeClause, ct).ConfigureAwait(false);
        }
        catch (CamusException ex) when (ex.Code == "CADB0517")
        {
            // The MONITOR privilege covers SHOW VARIABLES and not SHOW CLUSTER SETTINGS. The variables are
            // still a useful answer, so a user with MONITOR gets them with the reason for the missing part.
            return new GetSettingsResult([.. variables.Rows], null, variables.Truncated,
                "CADB0517: SHOW CLUSTER SETTINGS requires a superuser. In variables, source = 'cluster' marks " +
                "each setting that was changed for the whole cluster.");
        }

        return new GetSettingsResult([.. variables.Rows], [.. overrides.Rows], variables.Truncated || overrides.Truncated);
    }

    /// <summary>Lists the extension builds the node loaded.</summary>
    [McpServerTool]
    [Description("List the C# extension builds the node loaded (SHOW EXTENSIONS): name, version, trust, sha256 and the functions, triggers, procedures, aggregates and table functions each one registered, with their SQL signatures. With a database, status is 'installed' for the build that database uses, 'available' for the others, and 'missing' for an extension the database installed that this node does not load. Node-local; requires a superuser when authentication is enabled.")]
    public static async Task<ListExtensionsResult> ListExtensions(
        CamusClient camus,
        McpConfig config,
        [Description("Optional database name (or database@edition), to see which extensions that database installed.")] string? database = null,
        CancellationToken ct = default)
    {
        // A null, empty or white-space name counts as no name, as in McpConfig.ResolveDatabase.
        string? name = string.IsNullOrWhiteSpace(database) ? null : IdentifierValidator.ValidateDatabase(database);

        QueryResult result = await QueryDiagnosticAsync(camus, config, name, "SHOW EXTENSIONS", ct).ConfigureAwait(false);
        return new ListExtensionsResult([.. result.Rows], result.Truncated);
    }

    // -------------------------------------------------------------------------
    // Private helpers
    // -------------------------------------------------------------------------

    /// <summary>
    /// The database of a tool that cannot run without one: the <paramref name="database"/> argument, or
    /// the default database when the argument is missing or empty (see
    /// <see cref="McpConfig.RequireDatabase"/>). The name can select a schema edition (<c>shop@v2</c>). It
    /// is validated, because some tools put its database part in the SQL text
    /// (<c>SHOW BRANCHES FROM &lt;database&gt;</c>, see <see cref="IdentifierValidator.WithoutEdition"/>).
    /// </summary>
    private static string RequiredDatabase(CamusClient camus, string? database) =>
        IdentifierValidator.ValidateDatabase(camus.Config.RequireDatabase(database));

    private static Task<QueryResult> QueryDiagnosticAsync(
        CamusClient camus, McpConfig config, string? database, string sql, CancellationToken ct) =>
        camus.QueryAsync(database, sql, null, config.MaxRows, ct);

    private static string LikeClause(string? like) =>
        string.IsNullOrEmpty(like) ? "" : " LIKE " + QuoteLiteral(like, "like pattern");

    /// <summary>
    /// Quotes <paramref name="value"/> as a plain single-quoted SQL string literal, with each quote
    /// doubled. The SHOW ... LIKE grammar takes a literal, not a placeholder, so this is the only way
    /// the value reaches the statement. The CamusDB lexer does not accept a control character in a
    /// plain literal, and a backslash in one is an ordinary character, so a value with a control
    /// character is refused and nothing else can end the literal early.
    /// </summary>
    public static string QuoteLiteral(string value, string what)
    {
        foreach (char c in value)
        {
            if (c is '\a' or '\b' or '\f' or '\n' or '\r' or '\t' or '\v' or '\0')
                throw new CamusException("CADB0400", $"The {what} must not contain control characters.");
        }

        return "'" + value.Replace("'", "''") + "'";
    }

    /// <summary>
    /// Normalizes the <c>onConflict</c> input of <c>insert_rows</c> to <c>error</c>,
    /// <c>do_nothing</c> or <c>upsert</c>. Throws <see cref="CamusException"/> with code
    /// <c>CADB0400</c> for anything else.
    /// </summary>
    public static string ParseConflictAction(string? onConflict) =>
        (onConflict?.Trim().ToLowerInvariant() ?? "") switch
        {
            "" or "error" => "error",
            "do_nothing" or "do nothing" or "nothing" => "do_nothing",
            "upsert" or "update" or "do_update" or "do update" => "upsert",
            _ => throw new CamusException("CADB0400",
                $"Unknown onConflict value '{onConflict}'. Accepted: error, do_nothing, upsert."),
        };

    /// <summary>
    /// Composes the ON CONFLICT clause of <c>insert_rows</c> (with a leading space), or an empty
    /// string when none is needed: for <c>error</c>, and for an <c>upsert</c> with no arbiter, which
    /// is sent as UPSERT INTO. An upsert whose columns are all in the arbiter has nothing to update,
    /// so it leaves a taken key's row as it is, as UPSERT INTO does.
    /// </summary>
    public static string BuildConflictClause(string action, IReadOnlyList<string> columns, IReadOnlyList<string> arbiter)
    {
        if (action == "error" || (action == "upsert" && arbiter.Count == 0))
            return "";

        string target = arbiter.Count > 0 ? $" ({string.Join(", ", arbiter)})" : "";
        string[] updated = action == "upsert"
            ? [.. columns.Where(c => !arbiter.Contains(c, StringComparer.OrdinalIgnoreCase))]
            : [];

        if (updated.Length == 0)
            return $" ON CONFLICT{target} DO NOTHING";

        return $" ON CONFLICT{target} DO UPDATE SET " +
               string.Join(", ", updated.Select(c => $"{c} = excluded.{c}"));
    }

    /// <summary>
    /// Composes the RETURNING clause of <c>insert_rows</c> (with a leading space), or an empty string
    /// when no column is requested. Each item must be <c>*</c> or a valid identifier, so no expression
    /// is ever interpolated.
    /// </summary>
    public static string BuildReturningClause(IReadOnlyList<string>? returning)
    {
        if (returning is null || returning.Count == 0)
            return "";

        foreach (string item in returning)
        {
            if (item != "*")
                IdentifierValidator.Validate(item, "returning column");
        }

        return " RETURNING " + string.Join(", ", returning);
    }

    /// <summary>
    /// Refuses a row that has a column the first row does not have. The INSERT statement names the columns
    /// of the first row only, so such a value would be left out while the tool reports a success. Throws
    /// <see cref="CamusException"/> with code <c>CADB0400</c> that names the row and its extra columns. The
    /// names are compared as written, because the values are read by the same exact name.
    /// </summary>
    private static void AssertRowColumns(string[] columns, IReadOnlyList<Dictionary<string, JsonElement>> rows)
    {
        HashSet<string> known = new(columns, StringComparer.Ordinal);
        for (int r = 1; r < rows.Count; r++)
        {
            string[] extra = [.. rows[r].Keys.Where(k => !known.Contains(k))];
            if (extra.Length == 0)
                continue;

            throw new CamusException("CADB0400",
                $"Row {r + 1} has {(extra.Length == 1 ? "a column" : "columns")} that row 1 does not have: " +
                $"{string.Join(", ", extra.Select(c => $"'{c}'"))}. Row 1 sets the columns of the insert, and the " +
                "names must match exactly, also in letter case. No row was stored. Give the column in row 1 too " +
                "(null for no value), or insert the rows with other columns in a separate call.");
        }
    }

    private static string BuildInsertSql(string verb, string table, string[] columns, List<Dictionary<string, JsonElement>> rows)
    {
        StringBuilder sb = new();
        sb.Append(verb);
        sb.Append(table);
        sb.Append(" (");
        sb.Append(string.Join(", ", columns));
        sb.Append(") VALUES ");

        for (int r = 0; r < rows.Count; r++)
        {
            if (r > 0) sb.Append(", ");
            sb.Append('(');
            for (int c = 0; c < columns.Length; c++)
            {
                if (c > 0) sb.Append(", ");
                sb.Append('@');
                sb.Append(ParamName(r, columns[c]));
            }
            sb.Append(')');
        }

        return sb.ToString();
    }

    private static Dictionary<string, JsonElement> BuildInsertParameters(
        string[] columns, List<Dictionary<string, JsonElement>> rows)
    {
        Dictionary<string, JsonElement> parameters = new();
        for (int r = 0; r < rows.Count; r++)
        {
            foreach (string col in columns)
            {
                JsonElement elem = rows[r].TryGetValue(col, out JsonElement v) ? v : default;
                parameters["@" + ParamName(r, col)] = elem;
            }
        }
        return parameters;
    }

    private static string ParamName(int rowIndex, string column) => $"r{rowIndex}_{column}";

    /// <summary>
    /// Validates a <c>create_table</c> column type against the types the CamusDB grammar accepts.
    /// Throws <see cref="CamusException"/> with code <c>CADB0400</c> for anything else.
    /// </summary>
    public static void ValidateSqlType(string type)
    {
        if (string.IsNullOrWhiteSpace(type))
            throw new CamusException("CADB0400", "Column type must not be empty.");
        if (ColumnTypeRegex.IsMatch(type))
            return;
        throw new CamusException("CADB0400", $"Unknown column type '{type}'. {AcceptedTypesDescription}");
    }

    private static IEnumerable<IEnumerable<T>> Chunk<T>(IReadOnlyList<T> source, int size)
    {
        for (int i = 0; i < source.Count; i += size)
            yield return source.Skip(i).Take(size);
    }

    /// <summary>
    /// Reads a string cell from a materialized row, trying the candidate column names in order and
    /// falling back to a case-insensitive match. Returns an empty string when absent or null.
    /// </summary>
    private static string GetStringField(Dictionary<string, object?> row, params string[] candidates)
    {
        foreach (string candidate in candidates)
        {
            if (row.TryGetValue(candidate, out object? value) && value is not null)
                return value.ToString() ?? "";
        }

        foreach (string candidate in candidates)
        {
            foreach ((string key, object? value) in row)
            {
                if (string.Equals(key, candidate, StringComparison.OrdinalIgnoreCase) && value is not null)
                    return value.ToString() ?? "";
            }
        }

        return "";
    }

    // The branch tools send SHOW BRANCHES / SHOW ANCESTORS as SQL, which is also what the client's
    // ShowBranchesAsync/ShowAncestorsAsync send since 0.16.7 (earlier clients called REST routes the
    // server never had). The rows keep the camelCase forkTimestamp key the tool returned before, so
    // its output is unchanged.
    private static Dictionary<string, object?> BranchToRow(Dictionary<string, object?> row) => new()
    {
        ["database"] = row.GetValueOrDefault("database"),
        ["id"] = row.GetValueOrDefault("id"),
        ["depth"] = row.GetValueOrDefault("depth"),
        ["parent"] = row.GetValueOrDefault("parent"),
        ["forkTimestamp"] = row.GetValueOrDefault("fork_timestamp"),
    };

    // SHOW ANCESTORS has no parent column: each row is itself a step up the parent chain.
    private static Dictionary<string, object?> AncestorToRow(Dictionary<string, object?> row) => new()
    {
        ["database"] = row.GetValueOrDefault("database"),
        ["id"] = row.GetValueOrDefault("id"),
        ["depth"] = row.GetValueOrDefault("depth"),
        ["forkTimestamp"] = row.GetValueOrDefault("fork_timestamp"),
    };
}
