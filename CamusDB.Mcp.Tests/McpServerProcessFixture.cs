/**
 * This file is part of CamusDB
 *
 * For the full copyright and license information, please view the LICENSE.txt
 * file that was distributed with this source code.
 */

using ModelContextProtocol.Client;
using Xunit;

namespace CamusDB.Mcp.Tests;

/// <summary>
/// Starts the built MCP server (<c>CamusDB.Mcp.dll</c>, which the project reference copies next to the
/// tests) as a child process and connects an MCP client to it over stdio, as an MCP client application
/// does. Tests that use it go through the MCP protocol: argument binding, the call-tool filters and the
/// text of the tool result, which the tests that call the static tool methods cannot see.
///
/// Two processes run: one with <c>CAMUS_MCP_DEFAULT_DATABASE</c> set to the test database, and one with
/// no default database. Both read <c>CAMUS_MCP_ENDPOINT</c> as <see cref="CamusServerFixture"/> does. A
/// call that is refused before it reaches CamusDB needs no CamusDB server.
/// </summary>
public sealed class McpServerProcessFixture : IAsyncLifetime
{
    /// <summary>The client of the server process that has a default database.</summary>
    public McpClient WithDefault { get; private set; } = default!;

    /// <summary>The client of the server process that has no default database.</summary>
    public McpClient WithoutDefault { get; private set; } = default!;

    /// <summary>The default database of <see cref="WithDefault"/>.</summary>
    public string Database { get; } = Environment.GetEnvironmentVariable("CAMUS_MCP_DEFAULT_DATABASE") ?? "test";

    /// <summary>
    /// The command that starts the server. By default it is <c>dotnet</c> with the built assembly. When
    /// <c>CAMUS_MCP_TEST_SERVER</c> has the path of a published binary, the tests start that binary, so
    /// the same tests can check the NativeAOT build.
    /// </summary>
    public static (string FileName, string[] Arguments) ServerCommand =>
        Environment.GetEnvironmentVariable("CAMUS_MCP_TEST_SERVER") is { Length: > 0 } binary
            ? (binary, [])
            : ("dotnet", [Path.Combine(AppContext.BaseDirectory, "CamusDB.Mcp.dll")]);

    /// <summary>
    /// The environment of a server process. The process inherits the test environment (so credentials
    /// such as <c>CAMUS_MCP_USER</c> reach it); these entries replace the ones that choose the endpoint
    /// and the default database. An empty value counts as not set.
    /// </summary>
    public static Dictionary<string, string?> ServerEnvironment(string? defaultDatabase) => new()
    {
        ["CAMUS_MCP_ENDPOINT"] = Environment.GetEnvironmentVariable("CAMUS_MCP_ENDPOINT") ?? "http://localhost:5095",
        ["CAMUS_MCP_CONNECTION_STRING"] = "",
        ["CAMUS_MCP_DEFAULT_DATABASE"] = defaultDatabase ?? "",
    };

    public async Task InitializeAsync()
    {
        WithDefault = await StartAsync(Database);
        WithoutDefault = await StartAsync(null);
    }

    private static Task<McpClient> StartAsync(string? defaultDatabase)
    {
        (string fileName, string[] arguments) = ServerCommand;
        StdioClientTransport transport = new(new StdioClientTransportOptions
        {
            Name = "camusdb-mcp",
            Command = fileName,
            Arguments = arguments,
            EnvironmentVariables = ServerEnvironment(defaultDatabase),
        });

        return McpClient.CreateAsync(transport);
    }

    public async Task DisposeAsync()
    {
        if (WithDefault is not null)
            await WithDefault.DisposeAsync();
        if (WithoutDefault is not null)
            await WithoutDefault.DisposeAsync();
    }
}
