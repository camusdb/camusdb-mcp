/**
 * This file is part of CamusDB
 *
 * For the full copyright and license information, please view the LICENSE.txt
 * file that was distributed with this source code.
 */

using System.Text.Json;
using CamusDB.Client;
using ModelContextProtocol;
using ModelContextProtocol.Protocol;
using ModelContextProtocol.Server;

namespace CamusDB.Mcp.Tools;

/// <summary>
/// The call-tool filter that lets the agent see why a tool call failed.
///
/// <para>The MCP SDK turns an exception from a tool into a result with <c>isError: true</c>. For an
/// <see cref="McpException"/>, the text of that result holds the exception message. For any other
/// exception, it holds only "An error occurred invoking '&lt;tool&gt;'.", and the real message goes to
/// the log. Every error of this server is a <see cref="CamusException"/>, so without this filter the agent
/// cannot tell a typo in a table name from a missing grant or a refused statement.</para>
///
/// <para>The filter converts the exceptions whose message is written for the caller into an
/// <see cref="McpException"/> with the same message:</para>
/// <list type="bullet">
/// <item>a <see cref="CamusException"/>, from CamusDB.Client, the statement guard and the input checks.
/// The text starts with the error code, for example <c>CADB0400: select_query only accepts …</c>;</item>
/// <item>an <see cref="ArgumentException"/> or a <see cref="JsonException"/> from the binding of the
/// arguments, for example a missing required argument.</item>
/// </list>
/// <para>Other exceptions keep the generic text, because their message can hold details that are not
/// written for the caller. A cancellation passes through unchanged.</para>
/// </summary>
public static class ToolErrorFilter
{
    /// <summary>Wraps the call-tool handler <paramref name="next"/> with the conversion.</summary>
    public static McpRequestHandler<CallToolRequestParams, CallToolResult> Wrap(
        McpRequestHandler<CallToolRequestParams, CallToolResult> next) =>
        async (context, cancellationToken) =>
        {
            try
            {
                return await next(context, cancellationToken).ConfigureAwait(false);
            }
            catch (Exception ex) when (AgentMessage(ex) is { } message)
            {
                throw new McpException(message, ex);
            }
        };

    /// <summary>
    /// The text the agent gets for <paramref name="exception"/>, or null when the exception keeps the
    /// SDK's generic text.
    /// </summary>
    public static string? AgentMessage(Exception exception) => exception switch
    {
        CamusException camus when string.IsNullOrEmpty(camus.Code) => camus.Message,
        CamusException camus => $"{camus.Code}: {camus.Message}",
        ArgumentException or JsonException => $"Invalid arguments: {exception.Message}",
        _ => null,
    };
}
