/**
 * This file is part of CamusDB
 *
 * For the full copyright and license information, please view the LICENSE.txt
 * file that was distributed with this source code.
 */

using System.Reflection;
using System.Text.Json;
using CamusDB.Mcp.Client;
using CamusDB.Mcp.Tools;
using ModelContextProtocol.Server;
using Xunit;

namespace CamusDB.Mcp.Tests;

/// <summary>
/// Tests for the source-generated JSON metadata of the tools. The test process has JSON reflection, which
/// would hide a missing type, so these tests use <see cref="ToolJsonContext"/> as the only resolver. No
/// server is needed.
/// </summary>
public sealed class TestToolJsonContext
{
    private static readonly JsonSerializerOptions SourceGeneratedOnly = new(JsonSerializerDefaults.Web)
    {
        TypeInfoResolver = ToolJsonContext.Default,
    };

    [Fact]
    public void EachToolInputAndResult_HasMetadata()
    {
        MethodInfo[] tools = [.. typeof(CamusDbTools)
            .GetMethods(BindingFlags.Public | BindingFlags.Static)
            .Where(m => m.GetCustomAttribute<McpServerToolAttribute>() is not null)];
        Assert.NotEmpty(tools);

        IEnumerable<Type> types = tools.SelectMany(m => m.GetParameters()
            .Select(p => p.ParameterType)
            .Append(m.ReturnType.GetGenericArguments().Single()));

        // The SDK injects these arguments. They never go through JSON.
        Type[] injected = [typeof(CamusClient), typeof(Config.McpConfig), typeof(CancellationToken)];

        Assert.All(types.Except(injected), type =>
            Assert.True(SourceGeneratedOnly.TryGetTypeInfo(type, out _), $"ToolJsonContext has no entry for {type}."));
    }

    public static TheoryData<object?, string> Cells => new()
    {
        { null, "null" },
        { "x", "\"x\"" },
        { true, "true" },
        { 9007199254740993L, "9007199254740993" },
        { 1.5, "1.5" },
        { 2.25f, "2.25" },
        { new DateTime(2026, 1, 2, 3, 4, 5, DateTimeKind.Utc), "\"2026-01-02T03:04:05Z\"" },
        { Guid.Parse("6f9619ff-8b86-d011-b42d-00c04fc964ff"), "\"6f9619ff-8b86-d011-b42d-00c04fc964ff\"" },
        { new byte[] { 1, 2, 3 }, "\"AQID\"" },
        { new object?[] { 1L, null, "a" }, "[1,null,\"a\"]" },
        { new string?[] { "1.5", null }, "[\"1.5\",null]" },
        { DBNull.Value, "{}" },
    };

    [Theory]
    [MemberData(nameof(Cells))]
    public void EachCellType_SerializesInARow(object? value, string expected)
    {
        SelectQueryResult result = new([new() { ["c"] = value }], RowCount: 1, Truncated: false);

        string json = JsonSerializer.Serialize(result, SourceGeneratedOnly);

        Assert.Equal($"{{\"rows\":[{{\"c\":{expected}}}],\"rowCount\":1,\"truncated\":false}}", json);
    }
}
