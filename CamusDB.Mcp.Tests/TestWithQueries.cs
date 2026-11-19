/**
 * This file is part of CamusDB
 *
 * For the full copyright and license information, please view the LICENSE.txt
 * file that was distributed with this source code.
 */

using System.Text.Json;
using CamusDB.Client;
using CamusDB.Mcp.Client;
using CamusDB.Mcp.Tools;
using Xunit;

namespace CamusDB.Mcp.Tests;

/// <summary>
/// Integration tests for WITH queries (common table expressions) through <c>select_query</c> and
/// <c>explain_query</c>: a WITH in front of a SELECT runs, a WITH in front of a write is refused before
/// it reaches the server, and a recursion over the server's step limit carries the CADB0560 hint.
/// </summary>
[Collection("CamusServer")]
public sealed class TestWithQueries
{
    private readonly CamusServerFixture _fx;

    public TestWithQueries(CamusServerFixture fx) => _fx = fx;

    private CamusClient Camus => _fx.Client;
    private string Db => _fx.Database;

    private static JsonElement Json<T>(T value) => JsonSerializer.SerializeToElement(value);

    private async Task<string> CreateNumbersTableAsync()
    {
        string table = "mcp_cte_" + Guid.NewGuid().ToString("N")[..12];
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

        return table;
    }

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
    public async Task SelectQuery_RunsWithQuery()
    {
        _fx.SkipIfUnavailable();

        string table = await CreateNumbersTableAsync();
        try
        {
            SelectQueryResult result = await CamusDbTools.SelectQuery(
                Camus, _fx.Config, Db,
                $"-- numbers from two up\nWITH big AS (SELECT n FROM {table} WHERE n >= @min) SELECT n FROM big ORDER BY n",
                new Dictionary<string, JsonElement> { ["@min"] = Json(2) },
                null, CancellationToken.None);

            Assert.Equal([2L, 3L], result.Rows.Select(r => Convert.ToInt64(r["n"])));
        }
        finally
        {
            await DropTableAsync(table);
        }
    }

    [SkippableFact]
    public async Task SelectQuery_RunsRecursiveWithQuery()
    {
        _fx.SkipIfUnavailable();

        SelectQueryResult result = await CamusDbTools.SelectQuery(
            Camus, _fx.Config, Db,
            "WITH RECURSIVE r (n) AS (SELECT 1 UNION ALL SELECT n + 1 FROM r WHERE n < 5) SELECT n FROM r ORDER BY n",
            null, null, CancellationToken.None);

        Assert.Equal([1L, 2L, 3L, 4L, 5L], result.Rows.Select(r => Convert.ToInt64(r["n"])));
    }

    [SkippableFact]
    public async Task SelectQuery_RefusesWriteAfterWith_AndLeavesRowsAlone()
    {
        _fx.SkipIfUnavailable();

        string table = await CreateNumbersTableAsync();
        try
        {
            CamusException ex = await Assert.ThrowsAsync<CamusException>(() => CamusDbTools.SelectQuery(
                Camus, _fx.Config, Db,
                $"WITH s AS (SELECT n FROM {table} WHERE n = 1) DELETE FROM {table} WHERE n IN (SELECT n FROM s)",
                null, null, CancellationToken.None));
            Assert.Equal("CADB0400", ex.Code);
            Assert.Contains("only in front of a SELECT", ex.Message);

            SelectQueryResult rows = await CamusDbTools.SelectQuery(
                Camus, _fx.Config, Db, $"SELECT n FROM {table}", null, null, CancellationToken.None);
            Assert.Equal(3, rows.RowCount);
        }
        finally
        {
            await DropTableAsync(table);
        }
    }

    [SkippableFact]
    public async Task SelectQuery_RecursionWithNoEnd_CarriesHint()
    {
        _fx.SkipIfUnavailable();

        // With no condition that ends it, the recursion stops at max_recursive_cte_iterations.
        CamusException ex = await Assert.ThrowsAsync<CamusException>(() => CamusDbTools.SelectQuery(
            Camus, _fx.Config, Db,
            "WITH RECURSIVE r (n) AS (SELECT 1 UNION ALL SELECT n + 1 FROM r) SELECT count(*) AS c FROM r",
            null, null, CancellationToken.None));

        Assert.Equal("CADB0560", ex.Code);
        Assert.Contains("Hint:", ex.Message);
        Assert.Contains("ends the recursion", ex.Message);
    }

    [SkippableFact]
    public async Task ExplainQuery_PrefixesWithQuery()
    {
        _fx.SkipIfUnavailable();

        string table = await CreateNumbersTableAsync();
        try
        {
            string sql = $"WITH big AS (SELECT n FROM {table} WHERE n >= 2) SELECT n FROM big";

            ExplainQueryResult plan = await CamusDbTools.ExplainQuery(Camus, Db, sql, null, CancellationToken.None);
            Assert.NotEmpty(plan.Plan);

            ExplainQueryResult analyzed = await CamusDbTools.ExplainQuery(Camus, Db, sql, "analyze", CancellationToken.None);
            Assert.NotEmpty(analyzed.Plan);
        }
        finally
        {
            await DropTableAsync(table);
        }
    }
}
