/**
 * This file is part of CamusDB
 *
 * For the full copyright and license information, please view the LICENSE.txt
 * file that was distributed with this source code.
 */

using CamusDB.Client;
using CamusDB.Mcp.Client;
using CamusDB.Mcp.Config;
using CamusDB.Mcp.Tools;
using Xunit;

namespace CamusDB.Mcp.Tests;

/// <summary>
/// Unit tests for the remediation hints of <see cref="CamusClient.ErrorHint"/>, and for the
/// arguments that <c>show_create</c> refuses before it sends any statement. No server is needed.
/// </summary>
public sealed class TestErrorHints
{
    [Theory]
    [InlineData("CADB0516")]
    [InlineData("CADB0517")]
    [InlineData("CADB0518")]
    [InlineData("CADB0519")]
    [InlineData("CADB0560")]
    [InlineData("CADB0561")]
    [InlineData("CADB0562")]
    [InlineData("CADB0564")]
    [InlineData("CADB0840")]
    [InlineData("CADB0845")]
    [InlineData("CADB0846")]
    [InlineData("CADB0847")]
    [InlineData("CADB0850")]
    [InlineData("CADB0853")]
    [InlineData("CADB0857")]
    [InlineData("CADB0858")]
    public void ErrorHint_KnownCode_GivesHint(string code)
    {
        string? hint = CamusClient.ErrorHint(code);
        Assert.False(string.IsNullOrWhiteSpace(hint));
    }

    [Theory]
    [InlineData("CADB0400")]
    [InlineData("CADB0504")]
    [InlineData("CADB0841")]
    [InlineData("")]
    public void ErrorHint_OtherCode_GivesNull(string code) => Assert.Null(CamusClient.ErrorHint(code));

    [Fact]
    public void ErrorHint_SnapshotTooOld_SaysNotToRetryAtSameTimestamp()
    {
        string hint = CamusClient.ErrorHint("CADB0847")!;
        Assert.Contains("same timestamp", hint);
        Assert.Contains("newer time", hint);
    }

    [Theory]
    [InlineData("CADB0560", "max_recursive_cte_iterations")]
    [InlineData("CADB0561", "max_table_function_rows")]
    [InlineData("CADB0562", "statement_timeout_ms")]
    [InlineData("CADB0564", "max_tables_per_statement")]
    public void ErrorHint_StatementLimit_NamesSettingAndSaysNotToRetry(string code, string setting)
    {
        string hint = CamusClient.ErrorHint(code)!;
        Assert.Contains(setting, hint);
        Assert.Contains("retrying will not help", hint);
    }

    [Fact]
    public void ErrorHint_CompileFailure_PointsToListFunctions()
    {
        Assert.Contains("list_functions", CamusClient.ErrorHint("CADB0845")!);
    }

    [Theory]
    [InlineData("CADB0853")]
    [InlineData("CADB0857")]
    [InlineData("CADB0858")]
    public void ErrorHint_Edition_PointsToShowEditions(string code) =>
        Assert.Contains("SHOW EDITIONS", CamusClient.ErrorHint(code)!);

    [Theory]
    [InlineData("GRANT MONITOR ON *.*")]
    [InlineData("GRANT EXECUTE ON FUNCTION")]
    [InlineData("ON <database>.*")]
    public void ErrorHint_MissingPrivilege_NamesEachKindOfGrant(string grant) =>
        Assert.Contains(grant, CamusClient.ErrorHint("CADB0517")!);

    [Fact]
    public void WithHint_RateLimitedLogin_SaysHowLongToWait()
    {
        CamusException refused = new("CADB0518", "Too many login attempts") { RetryAfter = TimeSpan.FromSeconds(41.2) };

        CamusException hinted = CamusClient.WithHint(refused);

        Assert.Equal("CADB0518", hinted.Code);
        Assert.StartsWith("Too many login attempts Hint: ", hinted.Message);
        Assert.Contains("in 42 seconds", hinted.Message);
        Assert.Equal(refused.RetryAfter, hinted.RetryAfter);
        Assert.Same(refused, hinted.InnerException);
    }

    [Fact]
    public void WithHint_NoWaitTimeOrNoHint_AddsNone()
    {
        Assert.DoesNotContain("seconds", CamusClient.WithHint(new CamusException("CADB0518", "Busy")).Message);

        CamusException other = new("CADB0400", "Bad input");
        Assert.Same(other, CamusClient.WithHint(other));
    }

    private static CamusClient OfflineClient() => new(McpConfig.FromEnvironment(_ => null));

    // -------------------------------------------------------------------------
    // ToolErrorFilter: the text the agent reads for a failed call
    // -------------------------------------------------------------------------

    [Fact]
    public void AgentMessage_CamusException_StartsWithCode()
    {
        Assert.Equal(
            "CADB0400: select_query only accepts SELECT",
            ToolErrorFilter.AgentMessage(new CamusException("CADB0400", "select_query only accepts SELECT")));
    }

    [Fact]
    public void AgentMessage_ArgumentBindingError_NamesTheArgument()
    {
        string? message = ToolErrorFilter.AgentMessage(new ArgumentException(
            "The arguments dictionary is missing a value for the required parameter 'sql'.", "arguments"));
        Assert.NotNull(message);
        Assert.StartsWith("Invalid arguments: ", message);
        Assert.Contains("'sql'", message);

        Assert.StartsWith("Invalid arguments: ", ToolErrorFilter.AgentMessage(new System.Text.Json.JsonException("bad value")));
    }

    [Fact]
    public void AgentMessage_OtherException_KeepsGenericText()
    {
        Assert.Null(ToolErrorFilter.AgentMessage(new InvalidOperationException("internal detail")));
        Assert.Null(ToolErrorFilter.AgentMessage(new OperationCanceledException()));
    }

    [Fact]
    public async Task Tool_WithoutDatabaseOrDefault_IsRefusedBeforeAnyStatement()
    {
        CamusException ex = await Assert.ThrowsAsync<CamusException>(() =>
            CamusDbTools.ListTables(OfflineClient(), null, CancellationToken.None));
        Assert.Equal("CADB0400", ex.Code);
        Assert.Contains("CAMUS_MCP_DEFAULT_DATABASE", ex.Message);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("  ")]
    public async Task ShowCreate_TriggerWithoutTable_IsRefused(string? table)
    {
        CamusException ex = await Assert.ThrowsAsync<CamusException>(() =>
            CamusDbTools.ShowCreate(OfflineClient(), "test", "audit", "trigger", table: table));
        Assert.Equal("CADB0400", ex.Code);
        Assert.Contains("list_triggers", ex.Message);
    }

    [Fact]
    public async Task ShowCreate_TriggerWithInvalidTable_IsRefused()
    {
        CamusException ex = await Assert.ThrowsAsync<CamusException>(() =>
            CamusDbTools.ShowCreate(OfflineClient(), "test", "audit", "trigger", table: "t; DROP TABLE x"));
        Assert.Equal("CADB0400", ex.Code);
    }

    [Fact]
    public async Task ShowCreate_UnknownKind_ListsFunctionProcedureAndTrigger()
    {
        CamusException ex = await Assert.ThrowsAsync<CamusException>(() =>
            CamusDbTools.ShowCreate(OfflineClient(), "test", "x", "index"));
        Assert.Contains("function", ex.Message);
        Assert.Contains("procedure", ex.Message);
        Assert.Contains("trigger", ex.Message);
    }

    private static Dictionary<string, System.Text.Json.JsonElement> Row(params string[] columns) =>
        columns.ToDictionary(c => c, _ => System.Text.Json.JsonSerializer.SerializeToElement(1));

    /// <summary>
    /// The insert names the columns of the first row only. A value of another column in a later row used to
    /// be left out while the tool reported a success.
    /// </summary>
    [Fact]
    public async Task InsertRows_LaterRowWithOtherColumn_IsRefusedWithItsName()
    {
        CamusException one = await Assert.ThrowsAsync<CamusException>(() => CamusDbTools.InsertRows(
            OfflineClient(), "test", "t", [Row("id", "f"), Row("id", "f"), Row("id", "b", "f")]));
        Assert.Equal("CADB0400", one.Code);
        Assert.Contains("Row 3 has a column that row 1 does not have: 'b'.", one.Message);

        CamusException more = await Assert.ThrowsAsync<CamusException>(() => CamusDbTools.InsertRows(
            OfflineClient(), "test", "t", [Row("id"), Row("ID", "b")]));
        Assert.Contains("Row 2 has columns that row 1 does not have: 'ID', 'b'.", more.Message);
    }

    [Fact]
    public async Task ListTriggers_InvalidTable_IsRefused()
    {
        CamusException ex = await Assert.ThrowsAsync<CamusException>(() =>
            CamusDbTools.ListTriggers(OfflineClient(), "test", "t1 OR 1"));
        Assert.Equal("CADB0400", ex.Code);
    }
}
