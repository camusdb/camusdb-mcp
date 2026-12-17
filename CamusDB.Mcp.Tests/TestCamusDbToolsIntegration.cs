
/**
 * This file is part of CamusDB
 *
 * For the full copyright and license information, please view the LICENSE.txt
 * file that was distributed with this source code.
 */

using System.Text.Json;
using CamusDB.Client;
using CamusDB.Mcp.Client;
using CamusDB.Mcp.Config;
using CamusDB.Mcp.Tools;
using Xunit;

namespace CamusDB.Mcp.Tests;

/// <summary>
/// End-to-end tests that drive the real MCP tool methods against a live CamusDB instance.
///
/// These exercise the full round-trip through <c>CamusDB.Client</c> and the CamusDB server —
/// the layer the pure-logic unit tests (see <see cref="TestStatementGuard"/>) cannot reach. In
/// particular, <see cref="ListTables_ReturnsCreatedTable"/> is a regression guard for the
/// column-name mismatch bug where <c>SHOW TABLES</c> returns its result under the <c>tables</c>
/// column but the tool only looked for <c>Table</c>/<c>table</c>, silently yielding an empty list.
///
/// Each test that mutates schema uses a unique table name so the suite is safe to re-run against a
/// persistent database, and drops the table on the way out.
/// </summary>
[Collection("CamusServer")]
public sealed class TestCamusDbToolsIntegration
{
    private readonly CamusServerFixture _fx;

    public TestCamusDbToolsIntegration(CamusServerFixture fx) => _fx = fx;

    private CamusClient Camus => _fx.Client;
    private string Db => _fx.Database;

    private static string UniqueTableName() => "mcp_it_" + Guid.NewGuid().ToString("N")[..12];

    private static JsonElement Json<T>(T value) => JsonSerializer.SerializeToElement(value);

    private async Task DropTableAsync(string table)
    {
        try
        {
            await Camus.ExecuteNonQueryAsync(Db, $"DROP TABLE {table}", null, CancellationToken.None);
        }
        catch
        {
            // Best-effort cleanup; a failed drop must not mask the test's own assertion outcome.
        }
    }

    [SkippableFact]
    public async Task ListDatabases_IncludesTestDatabase()
    {
        _fx.SkipIfUnavailable();

        ListDatabasesResult result = await CamusDbTools.ListDatabases(Camus, CancellationToken.None);

        Assert.Contains(Db, result.Databases);
    }

    [SkippableFact]
    public async Task ListTables_ReturnsCreatedTable()
    {
        _fx.SkipIfUnavailable();

        string table = UniqueTableName();
        try
        {
            await CamusDbTools.CreateTable(
                Camus, Db, table,
                [
                    new ColumnDefinition { Name = "id", Type = "oid", Primary = true, Default = "gen_id()" },
                    new ColumnDefinition { Name = "name", Type = "string(100)" },
                ],
                ifNotExists: false,
                CancellationToken.None);

            ListTablesResult result = await CamusDbTools.ListTables(Camus, Db, CancellationToken.None);

            // Regression: before the fix this array was always empty because of the SHOW TABLES
            // column-name mismatch, regardless of how many tables the database actually had.
            Assert.Contains(table, result.Tables);
        }
        finally
        {
            await DropTableAsync(table);
        }
    }

    [SkippableFact]
    public async Task GetTableSchema_ReturnsDeclaredColumns()
    {
        _fx.SkipIfUnavailable();

        string table = UniqueTableName();
        try
        {
            await CamusDbTools.CreateTable(
                Camus, Db, table,
                [
                    new ColumnDefinition { Name = "id", Type = "oid", Primary = true, Default = "gen_id()" },
                    new ColumnDefinition { Name = "name", Type = "string(100)" },
                    new ColumnDefinition { Name = "age", Type = "int64" },
                ],
                ifNotExists: false,
                CancellationToken.None);

            GetTableSchemaResult schema = await CamusDbTools.GetTableSchema(Camus, Db, table, CancellationToken.None);

            // Every declared column should surface in the schema output (column-name key varies by
            // server version, so match against any string cell in each row).
            IEnumerable<string> cells = schema.Columns
                .SelectMany(row => row.Values)
                .Select(v => v?.ToString() ?? "");

            HashSet<string> present = new(cells, StringComparer.OrdinalIgnoreCase);
            Assert.Contains("id", present);
            Assert.Contains("name", present);
            Assert.Contains("age", present);
        }
        finally
        {
            await DropTableAsync(table);
        }
    }

    [SkippableFact]
    public async Task InsertRows_ThenSelect_RoundTripsData()
    {
        _fx.SkipIfUnavailable();

        string table = UniqueTableName();
        try
        {
            await CamusDbTools.CreateTable(
                Camus, Db, table,
                [
                    new ColumnDefinition { Name = "id", Type = "oid", Primary = true, Default = "gen_id()" },
                    new ColumnDefinition { Name = "name", Type = "string(100)" },
                    new ColumnDefinition { Name = "age", Type = "int64" },
                ],
                ifNotExists: false,
                CancellationToken.None);

            List<Dictionary<string, JsonElement>> rows =
            [
                new() { ["name"] = Json("Alice"), ["age"] = Json(30) },
                new() { ["name"] = Json("Bob"), ["age"] = Json(41) },
            ];

            InsertRowsResult inserted = await CamusDbTools.InsertRows(Camus, Db, table, rows, ct: CancellationToken.None);
            Assert.Equal(2, inserted.Inserted);

            SelectQueryResult selected = await CamusDbTools.SelectQuery(
                Camus, _fx.Config, Db, $"SELECT name, age FROM {table}", null, null, CancellationToken.None);

            Assert.Equal(2, selected.RowCount);
            List<string> names = selected.Rows
                .Select(r => r.TryGetValue("name", out object? v) ? v?.ToString() ?? "" : "")
                .ToList();
            Assert.Contains("Alice", names);
            Assert.Contains("Bob", names);
        }
        finally
        {
            await DropTableAsync(table);
        }
    }

    [SkippableFact]
    public async Task ListIndexes_ReturnsPrimaryKeyIndex()
    {
        _fx.SkipIfUnavailable();

        string table = UniqueTableName();
        try
        {
            await CamusDbTools.CreateTable(
                Camus, Db, table,
                [
                    new ColumnDefinition { Name = "id", Type = "oid", Primary = true, Default = "gen_id()" },
                    new ColumnDefinition { Name = "email", Type = "string(200)", Index = true, Unique = true },
                ],
                ifNotExists: false,
                CancellationToken.None);

            ListIndexesResult result = await CamusDbTools.ListIndexes(Camus, Db, table, CancellationToken.None);

            // A table with a primary key and a unique secondary index has at least one readable index.
            Assert.NotEmpty(result.Indexes);
        }
        finally
        {
            await DropTableAsync(table);
        }
    }

    [SkippableFact]
    public async Task ExplainQuery_ReturnsPlan()
    {
        _fx.SkipIfUnavailable();

        string table = UniqueTableName();
        try
        {
            await CamusDbTools.CreateTable(
                Camus, Db, table,
                [new ColumnDefinition { Name = "id", Type = "oid", Primary = true, Default = "gen_id()" }],
                ifNotExists: false,
                CancellationToken.None);

            ExplainQueryResult plan = await CamusDbTools.ExplainQuery(
                Camus, Db, $"EXPLAIN SELECT * FROM {table}", null, CancellationToken.None);

            // The plan rows carry a column schema (stage/node/detail/estimated_rows/estimated_cost);
            // a physical scan of the table surfaces at least one node.
            Assert.NotEmpty(plan.Plan);

            IEnumerable<string> nodes = plan.Plan
                .SelectMany(row => row.Values)
                .Select(v => v?.ToString() ?? "");
            Assert.Contains(nodes, n => n.Contains("scan", StringComparison.OrdinalIgnoreCase));
        }
        finally
        {
            await DropTableAsync(table);
        }
    }

    [SkippableFact]
    public async Task SelectQuery_RunsParenthesizedSetOperation()
    {
        _fx.SkipIfUnavailable();

        string table = UniqueTableName();
        try
        {
            await CamusDbTools.CreateTable(
                Camus, Db, table,
                [
                    new ColumnDefinition { Name = "id", Type = "oid", Primary = true, Default = "gen_id()" },
                    new ColumnDefinition { Name = "n", Type = "int64" },
                ],
                ifNotExists: false,
                CancellationToken.None);

            await CamusDbTools.InsertRows(
                Camus, Db, table,
                [
                    new() { ["n"] = Json(1) },
                    new() { ["n"] = Json(2) },
                    new() { ["n"] = Json(3) },
                ],
                ct: CancellationToken.None);

            SelectQueryResult result = await CamusDbTools.SelectQuery(
                Camus, _fx.Config, Db,
                $"(SELECT n FROM {table} WHERE n <= 2) UNION ALL SELECT n FROM {table} WHERE n >= 2 ORDER BY 1",
                null, null, CancellationToken.None);

            Assert.Equal([1L, 2L, 2L, 3L], result.Rows.Select(r => Convert.ToInt64(r["n"])));
        }
        finally
        {
            await DropTableAsync(table);
        }
    }

    private async Task<string> CreateKeyValueTableAsync()
    {
        string table = UniqueTableName();
        await CamusDbTools.CreateTable(
            Camus, Db, table,
            [
                new ColumnDefinition { Name = "k", Type = "string(20)", Primary = true },
                new ColumnDefinition { Name = "n", Type = "int64" },
            ],
            ifNotExists: false,
            CancellationToken.None);

        await CamusDbTools.InsertRows(
            Camus, Db, table,
            [
                new() { ["k"] = Json("a"), ["n"] = Json(1) },
                new() { ["k"] = Json("b"), ["n"] = Json(2) },
            ],
            ct: CancellationToken.None);

        return table;
    }

    private async Task<Dictionary<string, long>> ReadKeyValuesAsync(string table)
    {
        SelectQueryResult result = await CamusDbTools.SelectQuery(
            Camus, _fx.Config, Db, $"SELECT k, n FROM {table} ORDER BY k", null, null, CancellationToken.None);
        return result.Rows.ToDictionary(r => (string)r["k"]!, r => Convert.ToInt64(r["n"]));
    }

    [SkippableFact]
    public async Task InsertRows_DoNothing_SkipsTakenKeys()
    {
        _fx.SkipIfUnavailable();

        string table = await CreateKeyValueTableAsync();
        try
        {
            InsertRowsResult inserted = await CamusDbTools.InsertRows(
                Camus, Db, table,
                [
                    new() { ["k"] = Json("a"), ["n"] = Json(10) },
                    new() { ["k"] = Json("c"), ["n"] = Json(3) },
                ],
                onConflict: "do_nothing",
                ct: CancellationToken.None);

            Assert.Equal(1, inserted.Inserted);
            Assert.Null(inserted.Returned);
            Assert.Equal(new Dictionary<string, long> { ["a"] = 1, ["b"] = 2, ["c"] = 3 }, await ReadKeyValuesAsync(table));
        }
        finally
        {
            await DropTableAsync(table);
        }
    }

    [SkippableFact]
    public async Task InsertRows_Upsert_UpdatesStoredRowsOnPrimaryKey()
    {
        _fx.SkipIfUnavailable();

        string table = await CreateKeyValueTableAsync();
        try
        {
            InsertRowsResult inserted = await CamusDbTools.InsertRows(
                Camus, Db, table,
                [
                    new() { ["k"] = Json("a"), ["n"] = Json(10) },
                    new() { ["k"] = Json("d"), ["n"] = Json(4) },
                ],
                onConflict: "upsert",
                ct: CancellationToken.None);

            Assert.Equal(2, inserted.Inserted);
            Assert.Equal(new Dictionary<string, long> { ["a"] = 10, ["b"] = 2, ["d"] = 4 }, await ReadKeyValuesAsync(table));
        }
        finally
        {
            await DropTableAsync(table);
        }
    }

    [SkippableFact]
    public async Task InsertRows_UpsertOnUniqueColumn_ReturnsUpdatedRow()
    {
        _fx.SkipIfUnavailable();

        string table = UniqueTableName();
        try
        {
            await CamusDbTools.CreateTable(
                Camus, Db, table,
                [
                    new ColumnDefinition { Name = "id", Type = "oid", Primary = true, Default = "gen_id()" },
                    new ColumnDefinition { Name = "email", Type = "string(100)", NotNull = true, Unique = true },
                    new ColumnDefinition { Name = "name", Type = "string(100)" },
                ],
                ifNotExists: false,
                CancellationToken.None);

            InsertRowsResult first = await CamusDbTools.InsertRows(
                Camus, Db, table,
                [new() { ["email"] = Json("x@example.com"), ["name"] = Json("A") }],
                returning: ["id"],
                ct: CancellationToken.None);

            InsertRowsResult second = await CamusDbTools.InsertRows(
                Camus, Db, table,
                [new() { ["email"] = Json("x@example.com"), ["name"] = Json("B") }],
                onConflict: "upsert",
                conflictColumns: ["email"],
                returning: ["id", "name"],
                ct: CancellationToken.None);

            Assert.Equal(1, second.Inserted);
            Dictionary<string, object?> row = Assert.Single(second.Returned!);
            Assert.Equal("B", row["name"]);
            Assert.Equal(Assert.Single(first.Returned!)["id"]?.ToString(), row["id"]?.ToString());
        }
        finally
        {
            await DropTableAsync(table);
        }
    }

    [SkippableFact]
    public async Task InsertRows_Returning_ReturnsGeneratedIds()
    {
        _fx.SkipIfUnavailable();

        string table = UniqueTableName();
        try
        {
            await CamusDbTools.CreateTable(
                Camus, Db, table,
                [
                    new ColumnDefinition { Name = "id", Type = "oid", Primary = true, Default = "gen_id()" },
                    new ColumnDefinition { Name = "name", Type = "string(100)" },
                ],
                ifNotExists: false,
                CancellationToken.None);

            InsertRowsResult inserted = await CamusDbTools.InsertRows(
                Camus, Db, table,
                [
                    new() { ["name"] = Json("Alice") },
                    new() { ["name"] = Json("Bob") },
                ],
                returning: ["*"],
                ct: CancellationToken.None);

            Assert.Equal(2, inserted.Inserted);
            Assert.NotNull(inserted.Returned);
            Assert.Equal(["Alice", "Bob"], inserted.Returned.Select(r => (string)r["name"]!));
            Assert.All(inserted.Returned, r => Assert.False(string.IsNullOrEmpty(r["id"]?.ToString())));
        }
        finally
        {
            await DropTableAsync(table);
        }
    }

    [SkippableFact]
    public async Task DiagnosticTools_RunAgainstServer()
    {
        _fx.SkipIfUnavailable();

        string table = await CreateKeyValueTableAsync();
        try
        {
            McpConfig config = _fx.Config;
            CancellationToken ct = CancellationToken.None;

            await CamusDbTools.GetStatementStats(Camus, config, "%FROM%", ct);
            await CamusDbTools.GetSlowQueries(Camus, config, "it's %", ct);
            await CamusDbTools.ListRunningQueries(Camus, config, null, cluster: false, ct);
            await CamusDbTools.ListRunningQueries(Camus, config, "%x%", cluster: true, ct);
            await CamusDbTools.ListConnections(Camus, config, cluster: false, ct);
            await CamusDbTools.ListConnections(Camus, config, cluster: true, ct);
            await CamusDbTools.ListExtensions(Camus, config, null, ct);
            await CamusDbTools.ListExtensions(Camus, config, Db, ct);

            GetEngineStatsResult engine = await CamusDbTools.GetEngineStats(Camus, config, null, ct);
            Assert.NotEmpty(engine.Stats);

            GetSettingsResult settings = await CamusDbTools.GetSettings(Camus, config, null, ct);
            Assert.NotEmpty(settings.Variables);
            GetSettingsResult filtered = await CamusDbTools.GetSettings(Camus, config, "slow_query%", ct);
            Assert.All(filtered.Variables, r => Assert.StartsWith("slow_query", r["variable"]?.ToString()));

            GetIndexUsageResult usage = await CamusDbTools.GetIndexUsage(Camus, config, Db, table, ct: ct);
            Assert.NotEmpty(usage.Indexes);
            await CamusDbTools.GetIndexUsage(Camus, config, Db, null, ct: ct);
        }
        finally
        {
            await DropTableAsync(table);
        }
    }

    /// <summary>
    /// SHOW CLUSTER INDEX USAGE is newer than the plain form (CamusDB 0.20.1), so an older server refuses it
    /// and the test skips.
    /// </summary>
    [SkippableFact]
    public async Task GetIndexUsage_Cluster_ReturnsRowsWithNode()
    {
        _fx.SkipIfUnavailable();

        string table = await CreateKeyValueTableAsync();
        try
        {
            GetIndexUsageResult usage;
            try
            {
                usage = await CamusDbTools.GetIndexUsage(Camus, _fx.Config, Db, table, cluster: true, CancellationToken.None);
            }
            catch (CamusException ex) when (ex.Message.Contains("Expected: SHOW", StringComparison.Ordinal) || ex.Message.Contains("syntax", StringComparison.OrdinalIgnoreCase))
            {
                Skip.If(true, $"The server has no SHOW CLUSTER INDEX USAGE: {ex.Message}");
                return;
            }

            Assert.NotEmpty(usage.Indexes);
            Assert.All(usage.Indexes, r => Assert.True(r.ContainsKey("node") && r.ContainsKey("counting") && r.ContainsKey("error")));
        }
        finally
        {
            await DropTableAsync(table);
        }
    }

    /// <summary>
    /// An idle transaction that wrote a row holds its lock and runs no statement, so only
    /// list_transactions shows it.
    /// </summary>
    [SkippableFact]
    public async Task ListTransactions_ReturnsIdleTransactionThatHoldsRows()
    {
        _fx.SkipIfUnavailable();

        string table = await CreateKeyValueTableAsync();
        try
        {
            await using CamusConnection connection = new(_fx.Config.BuildConnectionString(Db));
            await connection.OpenAsync();
            CamusTransaction transaction = await connection.BeginTransactionAsync();
            try
            {
                using CamusCommand insert = connection.CreateCamusCommand($"INSERT INTO {table} (k, n) VALUES ('c', 3)");
                insert.Transaction = transaction;
                await insert.ExecuteNonQueryAsync();

                foreach (bool cluster in new[] { false, true })
                {
                    ListTransactionsResult open = await CamusDbTools.ListTransactions(Camus, _fx.Config, cluster, CancellationToken.None);
                    Dictionary<string, object?> row = Assert.Single(
                        open.Transactions, r => (r["last_sql"] as string)?.Contains(table, StringComparison.Ordinal) == true);
                    Assert.Equal("idle", row["state"]);
                    Assert.True(Convert.ToInt64(row["modified_keys"]) > 0);
                }
            }
            finally
            {
                await transaction.RollbackAsync();
            }

            ListTransactionsResult after = await CamusDbTools.ListTransactions(Camus, _fx.Config, ct: CancellationToken.None);
            Assert.DoesNotContain(after.Transactions, r => (r["last_sql"] as string)?.Contains(table, StringComparison.Ordinal) == true);
        }
        finally
        {
            await DropTableAsync(table);
        }
    }

    /// <summary>
    /// A user with only the MONITOR privilege can read SHOW VARIABLES and not SHOW CLUSTER SETTINGS.
    /// get_settings must return the variables, and say why the overrides are missing. The test needs a
    /// server with authentication on, and a configured user that is a superuser.
    /// </summary>
    [SkippableFact]
    public async Task GetSettings_MonitorUser_ReturnsVariablesWithoutOverrides()
    {
        _fx.SkipIfUnavailable();
        Skip.If(_fx.Config.User is null, "The test needs a server with authentication on (CAMUS_MCP_USER).");

        string user = "mcp_mon_" + Guid.NewGuid().ToString("N")[..12];
        string password = "Mcp-" + Guid.NewGuid().ToString("N");
        CancellationToken ct = CancellationToken.None;
        try
        {
            await Camus.ExecuteNonQueryAsync(Db, $"CREATE USER {user} IDENTIFIED BY '{password}'", null, ct);
            await Camus.ExecuteNonQueryAsync(Db, $"GRANT MONITOR ON *.* TO {user}", null, ct);

            CamusClient monitor = new(new McpConfig
            {
                BaseConnectionString = _fx.Config.BaseConnectionString,
                DefaultDatabase = Db,
                User = user,
                Password = password,
            });

            GetSettingsResult settings;
            try
            {
                settings = await CamusDbTools.GetSettings(monitor, _fx.Config, "slow_query%", ct);
            }
            catch (CamusException ex) when (ex.Code == "CADB0517")
            {
                Skip.If(true, "The server is older than 0.20.1, where MONITOR does not cover SHOW VARIABLES.");
                return;
            }

            Assert.NotEmpty(settings.Variables);
            Assert.Null(settings.ClusterOverrides);
            Assert.Contains("CADB0517", settings.ClusterOverridesError);

            GetSettingsResult asSuperuser = await CamusDbTools.GetSettings(Camus, _fx.Config, "slow_query%", ct);
            Assert.NotNull(asSuperuser.ClusterOverrides);
            Assert.Null(asSuperuser.ClusterOverridesError);
        }
        finally
        {
            try { await Camus.ExecuteNonQueryAsync(Db, $"DROP USER {user}", null, ct); } catch { }
        }
    }

    /// <summary>
    /// list_extensions treats an empty or white-space database as missing, like the other tools. It
    /// used to reject a white-space name with CADB0400 "Empty database is not allowed.".
    /// </summary>
    [SkippableFact]
    public async Task ListExtensions_EmptyOrWhiteSpaceDatabase_IsTreatedAsMissing()
    {
        _fx.SkipIfUnavailable();

        McpConfig config = _fx.Config;
        CancellationToken ct = CancellationToken.None;

        string missing = JsonSerializer.Serialize(await CamusDbTools.ListExtensions(Camus, config, null, ct));

        foreach (string database in new[] { "", " ", "\t" })
        {
            ListExtensionsResult result = await CamusDbTools.ListExtensions(Camus, config, database, ct);
            Assert.Equal(missing, JsonSerializer.Serialize(result));
        }
    }

    [SkippableFact]
    public async Task ExplainQuery_PlansLockingReadWithoutLocking()
    {
        _fx.SkipIfUnavailable();

        string table = UniqueTableName();
        try
        {
            await CamusDbTools.CreateTable(
                Camus, Db, table,
                [new ColumnDefinition { Name = "id", Type = "oid", Primary = true, Default = "gen_id()" }],
                ifNotExists: false,
                CancellationToken.None);

            ExplainQueryResult plan = await CamusDbTools.ExplainQuery(
                Camus, Db, $"SELECT id FROM {table} FOR UPDATE SKIP LOCKED", null, CancellationToken.None);

            IEnumerable<string> cells = plan.Plan
                .SelectMany(row => row.Values)
                .Select(v => v?.ToString() ?? "");
            Assert.Contains(cells, c => c.Contains("lock_rows", StringComparison.OrdinalIgnoreCase));

            await Assert.ThrowsAsync<CamusDB.Client.CamusException>(() => CamusDbTools.ExplainQuery(
                Camus, Db, $"SELECT id FROM {table} FOR UPDATE", "analyze", CancellationToken.None));
        }
        finally
        {
            await DropTableAsync(table);
        }
    }

    [SkippableFact]
    public async Task CreateTable_NonUniqueIndex_CreatesSecondaryIndex()
    {
        _fx.SkipIfUnavailable();

        string table = UniqueTableName();
        try
        {
            await CamusDbTools.CreateTable(
                Camus, Db, table,
                [
                    new ColumnDefinition { Name = "id", Type = "oid", Primary = true, Default = "gen_id()" },
                    new ColumnDefinition { Name = "city", Type = "string(50)", Index = true },
                ],
                ifNotExists: false,
                CancellationToken.None);

            ListIndexesResult result = await CamusDbTools.ListIndexes(Camus, Db, table, CancellationToken.None);

            IEnumerable<string> cells = result.Indexes.SelectMany(r => r.Values).Select(v => v?.ToString() ?? "");
            Assert.Contains($"ix_{table}_city", cells);
        }
        finally
        {
            await DropTableAsync(table);
        }
    }

    [SkippableFact]
    public async Task Numeric_RoundTripsExactly_IncludingValuesWiderThanDecimal()
    {
        _fx.SkipIfUnavailable();

        string table = UniqueTableName();
        try
        {
            await CamusDbTools.CreateTable(
                Camus, Db, table,
                [
                    new ColumnDefinition { Name = "id", Type = "int64", Primary = true },
                    new ColumnDefinition { Name = "amount", Type = "numeric" },
                ],
                ifNotExists: false,
                CancellationToken.None);

            // 38 significant digits: a System.Decimal cannot hold this value.
            const string wide = "12345678901234567890123456789.123456789";

            List<Dictionary<string, JsonElement>> rows =
            [
                new() { ["id"] = Json(1), ["amount"] = JsonDocument.Parse(wide).RootElement.Clone() },
                new() { ["id"] = Json(2), ["amount"] = Json("1.5") },
                new() { ["id"] = Json(3), ["amount"] = Json(42) },
            ];

            InsertRowsResult inserted = await CamusDbTools.InsertRows(Camus, Db, table, rows, ct: CancellationToken.None);
            Assert.Equal(3, inserted.Inserted);

            SelectQueryResult selected = await CamusDbTools.SelectQuery(
                Camus, _fx.Config, Db, $"SELECT id, amount FROM {table} ORDER BY id", null, null, CancellationToken.None);

            Assert.Equal([wide, "1.5", "42"], selected.Rows.Select(r => r["amount"]).ToArray());
        }
        finally
        {
            await DropTableAsync(table);
        }
    }

    /// <summary>
    /// A JSON object used to be stored as NULL while insert_rows reported a success. It must be stored as
    /// a document, and a column that cannot hold a document must give an error and no row.
    /// </summary>
    [SkippableFact]
    public async Task Jsonb_ObjectRoundTrips_AndIsNeverStoredAsNull()
    {
        _fx.SkipIfUnavailable();

        string table = UniqueTableName();
        CancellationToken ct = CancellationToken.None;
        try
        {
            await CamusDbTools.CreateTable(
                Camus, Db, table,
                [
                    new ColumnDefinition { Name = "id", Type = "bigint", Primary = true },
                    new ColumnDefinition { Name = "doc", Type = "jsonb" },
                    new ColumnDefinition { Name = "note", Type = "text" },
                ],
                ct: ct);

            JsonElement document = JsonDocument.Parse("{\"kind\": \"login\", \"n\": 12345678901234567890.5}").RootElement.Clone();
            InsertRowsResult inserted = await CamusDbTools.InsertRows(
                Camus, Db, table,
                [
                    new() { ["id"] = Json(1), ["doc"] = document },
                    new() { ["id"] = Json(2), ["doc"] = Json("[1, {\"a\": 2}]") },
                ],
                ct: ct);
            Assert.Equal(2, inserted.Inserted);

            SelectQueryResult found = await CamusDbTools.SelectQuery(
                Camus, _fx.Config, Db, $"SELECT id, doc FROM {table} WHERE doc @> @part",
                new() { ["@part"] = JsonDocument.Parse("{\"kind\": \"login\"}").RootElement.Clone() }, ct: ct);
            Dictionary<string, object?> row = Assert.Single(found.Rows);
            Assert.Contains("12345678901234567890.5", row["doc"] as string);

            await Assert.ThrowsAsync<CamusException>(() => CamusDbTools.InsertRows(
                Camus, Db, table, [new() { ["id"] = Json(3), ["note"] = document }], ct: ct));

            SelectQueryResult all = await CamusDbTools.SelectQuery(Camus, _fx.Config, Db, $"SELECT id FROM {table}", ct: ct);
            Assert.Equal(2, all.RowCount);
        }
        finally
        {
            await DropTableAsync(table);
        }
    }

    /// <summary>
    /// A row with a column that the first row does not have is refused before the first chunk of 500 rows,
    /// so the call stores nothing. A row that leaves out a column of the first row stores NULL there.
    /// </summary>
    [SkippableFact]
    public async Task InsertRows_ChecksTheColumnsOfEveryRowBeforeTheFirstChunk()
    {
        _fx.SkipIfUnavailable();

        string table = UniqueTableName();
        CancellationToken ct = CancellationToken.None;
        try
        {
            await CamusDbTools.CreateTable(
                Camus, Db, table,
                [
                    new ColumnDefinition { Name = "id", Type = "int64", Primary = true },
                    new ColumnDefinition { Name = "n", Type = "int64", Default = "7" },
                ],
                ct: ct);

            List<Dictionary<string, JsonElement>> rows = [.. Enumerable.Range(1, 600)
                .Select(i => new Dictionary<string, JsonElement> { ["id"] = Json(i) })];
            rows[^1]["n"] = Json(1);

            CamusException ex = await Assert.ThrowsAsync<CamusException>(() =>
                CamusDbTools.InsertRows(Camus, Db, table, rows, ct: ct));
            Assert.Contains("Row 600", ex.Message);
            Assert.Contains("'n'", ex.Message);

            SelectQueryResult none = await CamusDbTools.SelectQuery(Camus, _fx.Config, Db, $"SELECT id FROM {table}", ct: ct);
            Assert.Equal(0, none.RowCount);

            await CamusDbTools.InsertRows(
                Camus, Db, table,
                [new() { ["id"] = Json(1), ["n"] = Json(5) }, new() { ["id"] = Json(2) }], ct: ct);
            SelectQueryResult stored = await CamusDbTools.SelectQuery(
                Camus, _fx.Config, Db, $"SELECT n FROM {table} ORDER BY id", ct: ct);
            Assert.Equal([5L, null], stored.Rows.Select(r => r["n"]));
        }
        finally
        {
            await DropTableAsync(table);
        }
    }

    /// <summary>The names int64 and bigint hold 64-bit values, and int, integer and smallint do not.</summary>
    [SkippableTheory]
    [InlineData("int64", true)]
    [InlineData("bigint", true)]
    [InlineData("int", false)]
    [InlineData("integer", false)]
    [InlineData("smallint", false)]
    public async Task CreateTable_IntegerTypes_HaveTheDocumentedRange(string type, bool holds64Bits)
    {
        _fx.SkipIfUnavailable();

        string table = UniqueTableName();
        CancellationToken ct = CancellationToken.None;
        try
        {
            await CamusDbTools.CreateTable(
                Camus, Db, table,
                [
                    new ColumnDefinition { Name = "id", Type = "int64", Primary = true },
                    new ColumnDefinition { Name = "v", Type = type },
                ],
                ct: ct);

            Task<InsertRowsResult> Insert() => CamusDbTools.InsertRows(
                Camus, Db, table, [new() { ["id"] = Json(1), ["v"] = Json(3_000_000_000L) }], ct: ct);

            if (holds64Bits)
                Assert.Equal(1, (await Insert()).Inserted);
            else
                Assert.Equal("CADB0420", (await Assert.ThrowsAsync<CamusException>(Insert)).Code);
        }
        finally
        {
            await DropTableAsync(table);
        }
    }

    [SkippableFact]
    public async Task SelectQuery_BindsArrayParameter()
    {
        _fx.SkipIfUnavailable();

        string table = UniqueTableName();
        try
        {
            await CamusDbTools.CreateTable(
                Camus, Db, table,
                [
                    new ColumnDefinition { Name = "id", Type = "int64", Primary = true },
                    new ColumnDefinition { Name = "tags", Type = "array(string)" },
                ],
                ifNotExists: false,
                CancellationToken.None);

            List<Dictionary<string, JsonElement>> rows =
            [
                new() { ["id"] = Json(1), ["tags"] = Json(new[] { "a", "b" }) },
                new() { ["id"] = Json(2), ["tags"] = Json(Array.Empty<string>()) },
                new() { ["id"] = Json(3), ["tags"] = Json(new[] { "c" }) },
            ];
            await CamusDbTools.InsertRows(Camus, Db, table, rows, ct: CancellationToken.None);

            SelectQueryResult selected = await CamusDbTools.SelectQuery(
                Camus, _fx.Config, Db, $"SELECT id, tags FROM {table} WHERE id = ANY(@ids) ORDER BY id",
                new Dictionary<string, JsonElement> { ["@ids"] = Json(new[] { 1, 3 }) }, null, CancellationToken.None);

            Assert.Equal([1L, 3L], selected.Rows.Select(r => r["id"]).ToArray());
            Assert.Equal(new object?[] { "a", "b" }, (object?[])selected.Rows[0]["tags"]!);
        }
        finally
        {
            await DropTableAsync(table);
        }
    }

    [SkippableFact]
    public async Task ShowCreate_ReturnsTableDdl()
    {
        _fx.SkipIfUnavailable();

        string table = UniqueTableName();
        try
        {
            await CamusDbTools.CreateTable(
                Camus, Db, table,
                [
                    new ColumnDefinition { Name = "id", Type = "oid", Primary = true, Default = "gen_id()" },
                    new ColumnDefinition { Name = "email", Type = "string(200)", Index = true },
                ],
                ifNotExists: false,
                CancellationToken.None);

            ShowCreateResult full = await CamusDbTools.ShowCreate(Camus, Db, table, null, false, ct: CancellationToken.None);
            Assert.Equal(table, full.Name);
            Assert.Contains("CREATE TABLE", full.Ddl, StringComparison.OrdinalIgnoreCase);
            Assert.Contains($"ix_{table}_email", full.Ddl);

            ShowCreateResult bare = await CamusDbTools.ShowCreate(Camus, Db, table, "table", true, ct: CancellationToken.None);
            Assert.DoesNotContain($"ix_{table}_email", bare.Ddl);
        }
        finally
        {
            await DropTableAsync(table);
        }
    }

    [SkippableFact]
    public async Task ListViews_AndListSequences_ReturnCreatedObjects()
    {
        _fx.SkipIfUnavailable();

        string table = UniqueTableName();
        string view = table + "_v";
        string sequence = table + "_seq";
        try
        {
            await CamusDbTools.CreateTable(
                Camus, Db, table,
                [new ColumnDefinition { Name = "id", Type = "int64", Primary = true }],
                ifNotExists: false,
                CancellationToken.None);
            await Camus.ExecuteNonQueryAsync(Db, $"CREATE VIEW {view} AS SELECT id FROM {table}", null, CancellationToken.None);
            await Camus.ExecuteNonQueryAsync(Db, $"CREATE SEQUENCE {sequence}", null, CancellationToken.None);

            ListViewsResult views = await CamusDbTools.ListViews(Camus, Db, CancellationToken.None);
            Assert.Contains(view, views.Views);

            ListSequencesResult sequences = await CamusDbTools.ListSequences(Camus, Db, CancellationToken.None);
            Assert.Contains(sequences.Sequences, r => r.TryGetValue("sequence", out object? v) && (v as string) == sequence);

            ShowCreateResult viewDdl = await CamusDbTools.ShowCreate(Camus, Db, view, "view", false, ct: CancellationToken.None);
            Assert.Contains("CREATE VIEW", viewDdl.Ddl, StringComparison.OrdinalIgnoreCase);

            ShowCreateResult sequenceDdl = await CamusDbTools.ShowCreate(Camus, Db, sequence, "sequence", false, ct: CancellationToken.None);
            Assert.Contains("CREATE SEQUENCE", sequenceDdl.Ddl, StringComparison.OrdinalIgnoreCase);
        }
        finally
        {
            try { await Camus.ExecuteNonQueryAsync(Db, $"DROP VIEW {view}", null, CancellationToken.None); } catch { }
            try { await Camus.ExecuteNonQueryAsync(Db, $"DROP SEQUENCE {sequence}", null, CancellationToken.None); } catch { }
            await DropTableAsync(table);
        }
    }

    [SkippableFact]
    public async Task GetTableStatistics_AndDescribe_Succeed()
    {
        _fx.SkipIfUnavailable();

        string table = UniqueTableName();
        try
        {
            await CamusDbTools.CreateTable(
                Camus, Db, table,
                [new ColumnDefinition { Name = "id", Type = "int64", Primary = true }],
                ifNotExists: false,
                CancellationToken.None);

            GetTableStatisticsResult stats = await CamusDbTools.GetTableStatistics(Camus, Db, table, CancellationToken.None);
            Assert.NotNull(stats.Statistics);

            SelectQueryResult described = await CamusDbTools.SelectQuery(
                Camus, _fx.Config, Db, $"DESCRIBE {table}", null, null, CancellationToken.None);
            Assert.Contains(described.Rows, r => r.Values.Any(v => (v as string) == "id"));
        }
        finally
        {
            await DropTableAsync(table);
        }
    }

    [SkippableFact]
    public async Task ListBranches_AndListAncestors_SeeBranchDatabase()
    {
        _fx.SkipIfUnavailable();

        string branch = "mcp_br_" + Guid.NewGuid().ToString("N")[..12];
        try
        {
            await Camus.ExecuteNonQueryAsync(Db, $"CREATE DATABASE {branch} BRANCH FROM {Db}", null, CancellationToken.None);

            ListBranchesResult branches = await CamusDbTools.ListBranches(Camus, Db, CancellationToken.None);
            Dictionary<string, object?> row = Assert.Single(branches.Branches, r => (r["database"] as string) == branch);
            Assert.Equal(Db, row["parent"]);
            Assert.Equal(1L, row["depth"]);
            Assert.False(string.IsNullOrEmpty(row["forkTimestamp"] as string));

            ListAncestorsResult ancestors = await CamusDbTools.ListAncestors(Camus, branch, CancellationToken.None);
            Assert.Contains(ancestors.Ancestors, r => (r["database"] as string) == Db);
        }
        finally
        {
            try { await Camus.ExecuteNonQueryAsync(Db, $"DROP DATABASE {branch}", null, CancellationToken.None); } catch { }
        }
    }

    [SkippableFact]
    public async Task ListAncestors_OfRootDatabase_IsEmpty()
    {
        _fx.SkipIfUnavailable();

        ListAncestorsResult result = await CamusDbTools.ListAncestors(Camus, Db, CancellationToken.None);

        Assert.Empty(result.Ancestors);
    }
}
