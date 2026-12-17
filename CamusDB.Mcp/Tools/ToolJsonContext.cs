/**
 * This file is part of CamusDB
 *
 * For the full copyright and license information, please view the LICENSE.txt
 * file that was distributed with this source code.
 */

using System.Text.Json;
using System.Text.Json.Serialization;
using ModelContextProtocol;

namespace CamusDB.Mcp.Tools;

/// <summary>
/// The source-generated JSON metadata of the tools. The reflection of <see cref="JsonSerializer"/> is off
/// in each build of the project, not only in the native one. So each type that a tool takes, returns or
/// puts in a cell must have an entry here.
///
/// <list type="bullet">
/// <item>A missing input or result type stops the server at startup, when the SDK makes the schema of
/// the tool.</item>
/// <item>A missing cell type fails only when a row has such a value, because the cells of a row are
/// declared as <see cref="object"/>. The list of cell types must hold each CLR type that
/// <c>CamusClient.ReadCell</c> can return.</item>
/// </list>
/// </summary>
// Results: one entry per tool.
[JsonSerializable(typeof(ListDatabasesResult))]
[JsonSerializable(typeof(ListTablesResult))]
[JsonSerializable(typeof(ListBranchesResult))]
[JsonSerializable(typeof(ListAncestorsResult))]
[JsonSerializable(typeof(ListViewsResult))]
[JsonSerializable(typeof(ListSequencesResult))]
[JsonSerializable(typeof(ListFunctionsResult))]
[JsonSerializable(typeof(ListProceduresResult))]
[JsonSerializable(typeof(ListTriggersResult))]
[JsonSerializable(typeof(ShowCreateResult))]
[JsonSerializable(typeof(GetTableStatisticsResult))]
[JsonSerializable(typeof(ListIndexesResult))]
[JsonSerializable(typeof(GetTableSchemaResult))]
[JsonSerializable(typeof(SelectQueryResult))]
[JsonSerializable(typeof(ExplainQueryResult))]
[JsonSerializable(typeof(CreateDatabaseResult))]
[JsonSerializable(typeof(CreateTableResult))]
[JsonSerializable(typeof(InsertRowsResult))]
[JsonSerializable(typeof(GetStatementStatsResult))]
[JsonSerializable(typeof(GetSlowQueriesResult))]
[JsonSerializable(typeof(GetIndexUsageResult))]
[JsonSerializable(typeof(ListRunningQueriesResult))]
[JsonSerializable(typeof(ListTransactionsResult))]
[JsonSerializable(typeof(ListConnectionsResult))]
[JsonSerializable(typeof(GetEngineStatsResult))]
[JsonSerializable(typeof(GetSettingsResult))]
[JsonSerializable(typeof(ListExtensionsResult))]
// Inputs.
[JsonSerializable(typeof(string))]
[JsonSerializable(typeof(bool))]
[JsonSerializable(typeof(int?))]
[JsonSerializable(typeof(IReadOnlyList<string>))]
[JsonSerializable(typeof(IReadOnlyList<ColumnDefinition>))]
[JsonSerializable(typeof(Dictionary<string, JsonElement>))]
[JsonSerializable(typeof(IReadOnlyList<Dictionary<string, JsonElement>>))]
// Cells, in addition to string and bool. An array(T) cell is an object[], and an array of NUMERIC is a
// string[]. The client gives DBNull for a column type that it does not know.
[JsonSerializable(typeof(long))]
[JsonSerializable(typeof(double))]
[JsonSerializable(typeof(float))]
[JsonSerializable(typeof(DateTime))]
[JsonSerializable(typeof(Guid))]
[JsonSerializable(typeof(byte[]))]
[JsonSerializable(typeof(object[]))]
[JsonSerializable(typeof(string[]))]
[JsonSerializable(typeof(DBNull))]
public sealed partial class ToolJsonContext : JsonSerializerContext
{
    /// <summary>
    /// The serializer options for the tools: the options of the MCP SDK (camelCase names, and the metadata
    /// of the protocol types) with this context in front.
    /// </summary>
    public static JsonSerializerOptions CreateOptions()
    {
        JsonSerializerOptions options = new(McpJsonUtilities.DefaultOptions);
        options.TypeInfoResolverChain.Insert(0, Default);
        options.MakeReadOnly();
        return options;
    }
}
