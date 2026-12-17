/**
 * This file is part of CamusDB
 *
 * For the full copyright and license information, please view the LICENSE.txt
 * file that was distributed with this source code.
 */

using System.Diagnostics;
using System.Text.Json;
using ModelContextProtocol.Client;
using ModelContextProtocol.Protocol;
using Xunit;

namespace CamusDB.Mcp.Tests;

/// <summary>
/// End-to-end tests through the MCP protocol, against the server process that an MCP client starts.
/// They check what the agent reads: the text of a failed tool result, the input schema of the tools,
/// and the stdout channel, which must carry only JSON-RPC messages.
///
/// The tests of refused calls need no CamusDB server. The tests that run a statement skip when no
/// CamusDB server answers, as the other integration tests do.
/// </summary>
[Collection("CamusServer")]
public sealed class TestMcpProtocol : IClassFixture<McpServerProcessFixture>
{
    private readonly CamusServerFixture _camus;
    private readonly McpServerProcessFixture _mcp;

    public TestMcpProtocol(CamusServerFixture camus, McpServerProcessFixture mcp)
    {
        _camus = camus;
        _mcp = mcp;
    }

    private static async Task<(bool IsError, string Text)> CallAsync(
        McpClient client, string tool, Dictionary<string, object?> arguments)
    {
        CallToolResult result = await client.CallToolAsync(tool, arguments);
        string text = string.Concat(result.Content.OfType<TextContentBlock>().Select(c => c.Text));
        return (result.IsError == true, text);
    }

    private static async Task<string> FailedCallAsync(McpClient client, string tool, Dictionary<string, object?> arguments)
    {
        (bool isError, string text) = await CallAsync(client, tool, arguments);
        Assert.True(isError, $"{tool} did not fail: {text}");
        Assert.StartsWith($"An error occurred invoking '{tool}': ", text);
        return text;
    }

    // -------------------------------------------------------------------------
    // Refused before CamusDB: no server needed
    // -------------------------------------------------------------------------

    [Fact]
    public async Task GuardRefusal_ReachesAgentWithCode()
    {
        string text = await FailedCallAsync(_mcp.WithDefault, "select_query", new() { ["sql"] = "DELETE FROM orders" });

        Assert.Contains("CADB0400: select_query only accepts SELECT, SHOW and DESCRIBE statements; got 'DELETE'", text);
    }

    [Fact]
    public async Task MissingRequiredArgument_ReachesAgentWithItsName()
    {
        string text = await FailedCallAsync(_mcp.WithDefault, "select_query", []);

        Assert.Contains("Invalid arguments:", text);
        Assert.Contains("'sql'", text);
    }

    [Fact]
    public async Task NoDatabaseAndNoDefault_ReachesAgentWithBothFixes()
    {
        string text = await FailedCallAsync(_mcp.WithoutDefault, "list_tables", []);

        Assert.Contains("CADB0400: No database", text);
        Assert.Contains("CAMUS_MCP_DEFAULT_DATABASE", text);
    }

    [Fact]
    public async Task ListTools_NoToolRequiresDatabase()
    {
        IList<McpClientTool> tools = await _mcp.WithDefault.ListToolsAsync();

        int withDatabase = 0;
        foreach (McpClientTool tool in tools)
        {
            JsonElement schema = tool.ProtocolTool.InputSchema;
            if (!schema.TryGetProperty("properties", out JsonElement properties) || !properties.TryGetProperty("database", out _))
                continue;

            withDatabase++;
            if (schema.TryGetProperty("required", out JsonElement required))
                Assert.DoesNotContain("database", required.EnumerateArray().Select(e => e.GetString()));
        }

        Assert.True(withDatabase >= 17, $"Only {withDatabase} tools take a database.");
    }

    // -------------------------------------------------------------------------
    // Errors from CamusDB: a server is needed
    // -------------------------------------------------------------------------

    [SkippableFact]
    public async Task MissingTable_ReachesAgentWithCodeAndName()
    {
        _camus.SkipIfUnavailable();

        string table = "mcp_missing_" + Guid.NewGuid().ToString("N")[..12];
        string text = await FailedCallAsync(_mcp.WithDefault, "select_query", new() { ["sql"] = $"SELECT * FROM {table}" });

        Assert.Matches($"invoking 'select_query': CADB[0-9]{{4}}: .*{table}", text);
    }

    // The servers of CI run without authentication, so CADB0517 cannot occur there. CADB0560 is an error
    // with a hint that every server gives, and it takes the same path.
    [SkippableFact]
    public async Task HintedError_ReachesAgentWithCodeAndHint()
    {
        _camus.SkipIfUnavailable();

        string text = await FailedCallAsync(_mcp.WithDefault, "select_query", new()
        {
            ["sql"] = "WITH RECURSIVE r (n) AS (SELECT 1 UNION ALL SELECT n + 1 FROM r) SELECT count(*) AS c FROM r",
        });

        Assert.Contains("CADB0560: ", text);
        Assert.Contains("Hint: ", text);
        Assert.Contains("ends the recursion", text);
    }

    [SkippableFact]
    public async Task DefaultDatabase_IsUsedWhenDatabaseIsMissingOrEmpty()
    {
        _camus.SkipIfUnavailable();

        (bool missingIsError, string missing) = await CallAsync(_mcp.WithDefault, "list_tables", []);
        Assert.False(missingIsError, missing);

        (bool emptyIsError, string empty) = await CallAsync(_mcp.WithDefault, "list_tables", new() { ["database"] = "" });
        Assert.False(emptyIsError, empty);

        (bool namedIsError, string named) = await CallAsync(_mcp.WithDefault, "list_tables", new() { ["database"] = _mcp.Database });
        Assert.False(namedIsError, named);
        Assert.Equal(named, missing);

        (bool selectIsError, string select) = await CallAsync(_mcp.WithDefault, "select_query", new() { ["sql"] = "SELECT 1 AS one" });
        Assert.False(selectIsError, select);
    }

    // The cells of a row are declared as object, so a cell type with no entry in ToolJsonContext fails only
    // here, in the server process, where the JSON reflection is off.
    [SkippableFact]
    public async Task EachColumnType_ReachesAgentAsJson()
    {
        _camus.SkipIfUnavailable();

        string table = "mcp_types_" + Guid.NewGuid().ToString("N")[..12];
        (string Name, string Type, object? Value)[] columns =
        [
            ("id", "int64", 1),
            ("c_string", "string", "x"),
            ("c_float64", "float64", 1.5),
            ("c_float32", "float32", 2.25),
            ("c_bool", "bool", true),
            ("c_numeric", "numeric", 12.5),
            ("c_date", "date", "2026-01-02"),
            ("c_datetime", "datetime", "2026-01-02T03:04:05Z"),
            ("c_uuid", "uuid", "6f9619ff-8b86-d011-b42d-00c04fc964ff"),
            ("c_jsonb", "jsonb", new { a = 1 }),
            ("c_ints", "array(int64)", new long?[] { 1, null }),
            ("c_strings", "array(string)", new[] { "a", "b" }),
            ("c_null", "string", null),
        ];

        try
        {
            (bool createIsError, string create) = await CallAsync(_mcp.WithDefault, "create_table", new()
            {
                ["name"] = table,
                ["columns"] = columns.Select(c => new { name = c.Name, type = c.Type, primary = c.Name == "id" }).ToArray(),
            });
            Assert.False(createIsError, create);

            (bool insertIsError, string insert) = await CallAsync(_mcp.WithDefault, "insert_rows", new()
            {
                ["table"] = table,
                ["rows"] = new[] { columns.ToDictionary(c => c.Name, c => c.Value) },
            });
            Assert.False(insertIsError, insert);

            (bool selectIsError, string select) = await CallAsync(
                _mcp.WithDefault, "select_query", new() { ["sql"] = $"SELECT * FROM {table}" });
            Assert.False(selectIsError, select);

            using JsonDocument document = JsonDocument.Parse(select);
            JsonElement row = document.RootElement.GetProperty("rows")[0];
            Assert.Equal(1, row.GetProperty("id").GetInt64());
            Assert.Equal("x", row.GetProperty("c_string").GetString());
            Assert.Equal(1.5, row.GetProperty("c_float64").GetDouble());
            Assert.Equal(2.25, row.GetProperty("c_float32").GetDouble());
            Assert.True(row.GetProperty("c_bool").GetBoolean());
            Assert.Equal("12.5", row.GetProperty("c_numeric").GetString());
            Assert.Equal("2026-01-02T00:00:00Z", row.GetProperty("c_date").GetString());
            Assert.Equal("2026-01-02T03:04:05Z", row.GetProperty("c_datetime").GetString());
            Assert.Equal("6f9619ff-8b86-d011-b42d-00c04fc964ff", row.GetProperty("c_uuid").GetString());
            Assert.Equal(JsonValueKind.String, row.GetProperty("c_jsonb").ValueKind);
            Assert.Equal("[1,null]", row.GetProperty("c_ints").GetRawText());
            Assert.Equal("[\"a\",\"b\"]", row.GetProperty("c_strings").GetRawText());
            Assert.Equal(JsonValueKind.Null, row.GetProperty("c_null").ValueKind);
        }
        finally
        {
            await _camus.Client.ExecuteNonQueryAsync(_mcp.Database, $"DROP TABLE IF EXISTS {table}", null, CancellationToken.None);
        }
    }

    // -------------------------------------------------------------------------
    // stdout is the JSON-RPC channel
    // -------------------------------------------------------------------------

    [Fact]
    public async Task FailedCalls_WriteOnlyJsonRpcToStdout_AndTheLogToStderr()
    {
        (string fileName, string[] arguments) = McpServerProcessFixture.ServerCommand;
        ProcessStartInfo start = new(fileName, arguments)
        {
            RedirectStandardInput = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            UseShellExecute = false,
        };
        foreach ((string key, string? value) in McpServerProcessFixture.ServerEnvironment(null))
            start.Environment[key] = value;

        using Process process = Process.Start(start)!;
        Task<string> stderr = process.StandardError.ReadToEndAsync();
        using CancellationTokenSource timeout = new(TimeSpan.FromSeconds(60));

        List<string> stdout = [];
        try
        {
            await SendAsync(process, new
            {
                jsonrpc = "2.0", id = 1, method = "initialize",
                @params = new { protocolVersion = "2025-06-18", capabilities = new { }, clientInfo = new { name = "test", version = "1" } },
            });
            await ReadResponsesAsync(process, stdout, [1], timeout.Token);

            await SendAsync(process, new { jsonrpc = "2.0", method = "notifications/initialized" });
            await SendAsync(process, CallTool(2, "select_query", new { sql = "DELETE FROM orders" }));
            await SendAsync(process, CallTool(3, "list_tables", new { }));
            await SendAsync(process, CallTool(4, "select_query", new { }));
            await ReadResponsesAsync(process, stdout, [2, 3, 4], timeout.Token);

            // End of input ends the session, and the host stops and flushes its log.
            process.StandardInput.Close();
            string rest = await process.StandardOutput.ReadToEndAsync(timeout.Token);
            stdout.AddRange(rest.Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries));
            await process.WaitForExitAsync(timeout.Token);
        }
        finally
        {
            if (!process.HasExited)
                process.Kill(entireProcessTree: true);
        }

        Assert.DoesNotContain(stdout, line => !IsJsonRpc(line));

        string log = await stderr;
        Assert.Contains("\"select_query\" threw an unhandled exception.", log);
        Assert.Contains("\"list_tables\" threw an unhandled exception.", log);
    }

    private static object CallTool(int id, string name, object arguments) =>
        new { jsonrpc = "2.0", id, method = "tools/call", @params = new { name, arguments } };

    private static async Task SendAsync(Process process, object message)
    {
        await process.StandardInput.WriteLineAsync(JsonSerializer.Serialize(message));
        await process.StandardInput.FlushAsync();
    }

    /// <summary>Reads stdout lines into <paramref name="lines"/> until a response for each id came.</summary>
    private static async Task ReadResponsesAsync(Process process, List<string> lines, int[] ids, CancellationToken ct)
    {
        HashSet<int> pending = [.. ids];
        while (pending.Count > 0)
        {
            string? line = await process.StandardOutput.ReadLineAsync(ct);
            Assert.True(line is not null, $"stdout ended before the responses to {string.Join(", ", pending)}.");
            lines.Add(line);

            if (!IsJsonRpc(line))
                continue;

            using JsonDocument document = JsonDocument.Parse(line);
            if (document.RootElement.TryGetProperty("id", out JsonElement id) && id.ValueKind == JsonValueKind.Number)
                pending.Remove(id.GetInt32());
        }
    }

    private static bool IsJsonRpc(string line)
    {
        try
        {
            using JsonDocument document = JsonDocument.Parse(line);
            return document.RootElement.ValueKind == JsonValueKind.Object &&
                   document.RootElement.TryGetProperty("jsonrpc", out JsonElement version) &&
                   version.GetString() == "2.0";
        }
        catch (JsonException)
        {
            return false;
        }
    }
}
