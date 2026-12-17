/**
 * This file is part of CamusDB
 *
 * For the full copyright and license information, please view the LICENSE.txt
 * file that was distributed with this source code.
 */

using CamusDB.Mcp.Client;
using CamusDB.Mcp.Config;
using CamusDB.Mcp.Tools;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

McpConfig config = McpConfig.FromEnvironment();

HostApplicationBuilder builder = Host.CreateApplicationBuilder(args);

// stdout is the MCP JSON-RPC channel: the stdio transport must not write anything else there. The
// console logger writes to stdout by default, so every level goes to stderr instead. The minimum level
// keeps the host's startup messages out of the log.
builder.Logging.AddConsole(options => options.LogToStandardErrorThreshold = LogLevel.Trace);
builder.Logging.SetMinimumLevel(LogLevel.Warning);

// Register config and the CamusDB.Client-backed adapter so tools can inject them.
builder.Services.AddSingleton(config);
builder.Services.AddSingleton<CamusClient>();

// MCP server over stdio. The filter gives the agent the code and the message of a failed call. The JSON
// options hold the source-generated metadata of the tool types, which a NativeAOT build needs.
builder.Services
    .AddMcpServer()
    .WithStdioServerTransport()
    .WithTools<CamusDbTools>(ToolJsonContext.CreateOptions())
    .WithRequestFilters(filters => filters.AddCallToolFilter(ToolErrorFilter.Wrap));

await builder.Build().RunAsync();
