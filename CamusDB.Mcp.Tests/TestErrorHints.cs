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
    [InlineData("CADB0840")]
    [InlineData("CADB0845")]
    [InlineData("CADB0846")]
    [InlineData("CADB0847")]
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

    [Fact]
    public void ErrorHint_CompileFailure_PointsToListFunctions()
    {
        Assert.Contains("list_functions", CamusClient.ErrorHint("CADB0845")!);
    }

    private static CamusClient OfflineClient() => new(McpConfig.FromEnvironment(_ => null));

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
    public async Task ShowCreate_UnknownKind_ListsFunctionAndTrigger()
    {
        CamusException ex = await Assert.ThrowsAsync<CamusException>(() =>
            CamusDbTools.ShowCreate(OfflineClient(), "test", "x", "procedure"));
        Assert.Contains("function", ex.Message);
        Assert.Contains("trigger", ex.Message);
    }

    [Fact]
    public async Task ListTriggers_InvalidTable_IsRefused()
    {
        CamusException ex = await Assert.ThrowsAsync<CamusException>(() =>
            CamusDbTools.ListTriggers(OfflineClient(), "test", "t1 OR 1"));
        Assert.Equal("CADB0400", ex.Code);
    }
}
