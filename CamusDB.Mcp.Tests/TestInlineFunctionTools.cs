/**
 * This file is part of CamusDB
 *
 * For the full copyright and license information, please view the LICENSE.txt
 * file that was distributed with this source code.
 */

using CamusDB.Client;
using CamusDB.Mcp.Client;
using CamusDB.Mcp.Tools;
using Xunit;

namespace CamusDB.Mcp.Tests;

/// <summary>
/// End-to-end tests for the tools that read inline C# functions, procedures and triggers:
/// <c>list_functions</c>, <c>list_procedures</c>, <c>list_triggers</c>, <c>show_create</c> with kind
/// <c>function</c>, <c>procedure</c> or <c>trigger</c>, and the error hint of a function that goes over
/// its budget.
///
/// The server refuses <c>CREATE FUNCTION</c>, <c>CREATE PROCEDURE</c> and <c>CREATE TRIGGER</c> with
/// <c>LANGUAGE csharp</c> and <c>CADB0841</c> unless <c>inline_functions_enabled</c>,
/// <c>inline_procedures_enabled</c> and <c>inline_triggers_enabled</c> are on. The settings are off by
/// default and come only from the configuration file, so these tests skip on <c>CADB0841</c> (CI mounts a
/// configuration that turns them on).
/// </summary>
[Collection("CamusServer")]
public sealed class TestInlineFunctionTools
{
    private readonly CamusServerFixture _fx;

    public TestInlineFunctionTools(CamusServerFixture fx) => _fx = fx;

    private CamusClient Camus => _fx.Client;
    private string Db => _fx.Database;

    private static string UniqueName(string prefix) => prefix + Guid.NewGuid().ToString("N")[..12];

    private Task ExecuteAsync(string sql) => Camus.ExecuteNonQueryAsync(Db, sql, null, CancellationToken.None);

    /// <summary>Runs a CREATE statement with a C# body, and skips the test when the server has the inline form off.</summary>
    private async Task CreateInlineAsync(string sql)
    {
        try
        {
            await ExecuteAsync(sql);
        }
        catch (CamusException ex) when (ex.Code == "CADB0841")
        {
            Skip.If(true, $"The server has this inline C# form off: {ex.Message}");
        }
    }

    private async Task BestEffortAsync(string sql)
    {
        try
        {
            await ExecuteAsync(sql);
        }
        catch
        {
            // Best-effort cleanup; a failed drop must not mask the test's own assertion outcome.
        }
    }

    private static bool HasValue(Dictionary<string, object?> row, string column, string expected) =>
        row.TryGetValue(column, out object? value) && string.Equals(value as string, expected, StringComparison.Ordinal);

    [SkippableFact]
    public async Task ListFunctions_AndShowCreateFunction_ReturnInlineFunction()
    {
        _fx.SkipIfUnavailable();

        string function = UniqueName("mcp_fn_");
        try
        {
            await CreateInlineAsync($"CREATE FUNCTION {function}(x INT64) RETURNS INT64 LANGUAGE csharp AS $$ return x + 1; $$");

            // The read-only guard passes a SELECT that calls an inline function: its body reads no table.
            SelectQueryResult called = await CamusDbTools.SelectQuery(
                Camus, _fx.Config, Db, $"SELECT {function}(41) AS r", ct: CancellationToken.None);
            Assert.Equal(42L, Convert.ToInt64(called.Rows[0]["r"]));

            ListFunctionsResult functions = await CamusDbTools.ListFunctions(Camus, Db, CancellationToken.None);
            Dictionary<string, object?> row = Assert.Single(functions.Functions, r => HasValue(r, "name", function));
            Assert.True(HasValue(row, "language", "csharp"));
            Assert.True(row.ContainsKey("state"));

            ShowCreateResult ddl = await CamusDbTools.ShowCreate(Camus, Db, function, "function", ct: CancellationToken.None);
            Assert.Equal(function, ddl.Name);
            Assert.Contains($"CREATE FUNCTION {function}", ddl.Ddl, StringComparison.OrdinalIgnoreCase);
            Assert.Contains("LANGUAGE csharp", ddl.Ddl, StringComparison.OrdinalIgnoreCase);
            Assert.Contains("return x + 1;", ddl.Ddl);
        }
        finally
        {
            await BestEffortAsync($"DROP FUNCTION IF EXISTS {function}");
        }
    }

    [SkippableFact]
    public async Task ListProcedures_AndShowCreateProcedure_ReturnInlineProcedure()
    {
        _fx.SkipIfUnavailable();

        string table = UniqueName("mcp_it_");
        string procedure = UniqueName("mcp_pr_");
        try
        {
            await ExecuteAsync($"CREATE TABLE {table} (id INT64 PRIMARY KEY)");
            await CreateInlineAsync(
                $"CREATE PROCEDURE {procedure}(k INT64) LANGUAGE csharp AS " +
                $"$$ await Sql.Set(\"k\", k).ExecuteAsync(\"INSERT INTO {table} (id) VALUES (@k)\"); $$");

            ListProceduresResult procedures = await CamusDbTools.ListProcedures(Camus, Db, CancellationToken.None);
            Dictionary<string, object?> row = Assert.Single(procedures.Procedures, r => HasValue(r, "name", procedure));
            Assert.True(HasValue(row, "form", "csharp"));
            Assert.True(row.ContainsKey("state"));

            ShowCreateResult ddl = await CamusDbTools.ShowCreate(Camus, Db, procedure, "procedure", ct: CancellationToken.None);
            Assert.Equal(procedure, ddl.Name);
            Assert.Contains($"CREATE PROCEDURE {procedure}", ddl.Ddl, StringComparison.OrdinalIgnoreCase);
            Assert.Contains("ExecuteAsync", ddl.Ddl);

            // A procedure writes, so the read-only guard must refuse its call.
            CamusException refused = await Assert.ThrowsAsync<CamusException>(() => CamusDbTools.SelectQuery(
                Camus, _fx.Config, Db, $"CALL {procedure}(1)", ct: CancellationToken.None));
            Assert.Equal("CADB0400", refused.Code);
        }
        finally
        {
            await BestEffortAsync($"DROP PROCEDURE IF EXISTS {procedure}");
            await BestEffortAsync($"DROP TABLE {table}");
        }
    }

    [SkippableFact]
    public async Task ListTriggers_AndShowCreateTrigger_ReturnInlineTrigger()
    {
        _fx.SkipIfUnavailable();

        string table = UniqueName("mcp_it_");
        string log = table + "_log";
        string trigger = table + "_audit";
        try
        {
            await ExecuteAsync($"CREATE TABLE {table} (id INT64 PRIMARY KEY)");
            await ExecuteAsync($"CREATE TABLE {log} (id INT64 PRIMARY KEY)");
            await CreateInlineAsync(
                $"CREATE TRIGGER {trigger} ON {table} AFTER INSERT LANGUAGE csharp AS " +
                $"$$ await Sql.Set(\"id\", NEW!.id).ExecuteAsync(\"INSERT INTO {log} (id) VALUES (@id)\"); $$");

            ListTriggersResult all = await CamusDbTools.ListTriggers(Camus, Db, ct: CancellationToken.None);
            Assert.Contains(all.Triggers, r => HasValue(r, "name", trigger) && HasValue(r, "table", table));

            ListTriggersResult onTable = await CamusDbTools.ListTriggers(Camus, Db, table, CancellationToken.None);
            Dictionary<string, object?> row = Assert.Single(onTable.Triggers);
            Assert.True(HasValue(row, "name", trigger));
            Assert.True(HasValue(row, "timing", "AFTER"));
            Assert.True(HasValue(row, "form", "csharp"));

            ListTriggersResult onLog = await CamusDbTools.ListTriggers(Camus, Db, log, CancellationToken.None);
            Assert.Empty(onLog.Triggers);

            ShowCreateResult ddl = await CamusDbTools.ShowCreate(Camus, Db, trigger, "trigger", table: table, ct: CancellationToken.None);
            Assert.Contains($"CREATE TRIGGER {trigger} ON {table}", ddl.Ddl, StringComparison.OrdinalIgnoreCase);
            Assert.Contains("LANGUAGE csharp", ddl.Ddl, StringComparison.OrdinalIgnoreCase);
        }
        finally
        {
            // DROP TABLE retires the trigger with the table.
            await BestEffortAsync($"DROP TABLE {table}");
            await BestEffortAsync($"DROP TABLE {log}");
        }
    }

    [SkippableFact]
    public async Task SelectQuery_FunctionOverBudget_CarriesHint()
    {
        _fx.SkipIfUnavailable();

        string function = UniqueName("mcp_fn_");
        try
        {
            await CreateInlineAsync(
                $"CREATE FUNCTION {function}(x INT64) RETURNS INT64 LANGUAGE csharp AS $$ long n = x; while (true) {{ n++; }} $$");

            CamusException ex = await Assert.ThrowsAsync<CamusException>(() => CamusDbTools.SelectQuery(
                Camus, _fx.Config, Db, $"SELECT {function}(1) AS r", ct: CancellationToken.None));
            Assert.Equal("CADB0840", ex.Code);
            Assert.Contains("Hint:", ex.Message);
            Assert.Contains("retrying will not help", ex.Message);
        }
        finally
        {
            await BestEffortAsync($"DROP FUNCTION IF EXISTS {function}");
        }
    }
}
