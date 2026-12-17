
/**
 * This file is part of CamusDB
 *
 * For the full copyright and license information, please view the LICENSE.txt
 * file that was distributed with this source code.
 */

using System.Text.Json;
using CamusDB.Client;
using CamusDB.Mcp.Config;

namespace CamusDB.Mcp.Client;

/// <summary>
/// Result of a read query: the materialized rows plus whether more rows existed beyond the
/// requested cap. Each row is a column-name → CLR-value map read out of the
/// <see cref="CamusDataReader"/> column by column.
/// </summary>
public sealed record QueryResult(IReadOnlyList<Dictionary<string, object?>> Rows, bool Truncated);

/// <summary>
/// Thin adapter over <c>CamusDB.Client</c>. Each call opens a short-lived
/// <see cref="CamusConnection"/> scoped to the requested database (autocommit — no transaction
/// handle is carried between calls) and issues the statement through the real client API:
/// reader queries for reads, non-query execution for DML/DDL, and the dedicated client entry
/// point for CREATE DATABASE.
///
/// This replaces the previous hand-rolled REST client; it never issues raw HTTP itself.
///
/// Against a server with authentication enabled the credentials travel in the connection string
/// (see <see cref="McpConfig"/>) and the client handles the login/token exchange itself: one login
/// per credential set, cached process-wide, so the short-lived connections opened here do not each
/// pay for a password verification. Errors that a retry does not fix (authentication, inline C#
/// budgets and compiles, SnapshotTooOld, and the statement limits: recursion, table function rows and
/// the statement timeout) are re-thrown with an actionable hint, since a bare "authentication failed"
/// invites a pointless retry.
/// </summary>
public sealed class CamusClient
{
    private readonly McpConfig _config;

    public CamusClient(McpConfig config) => _config = config;

    /// <summary>The configuration this client connects with, for the default database of a tool call.</summary>
    public McpConfig Config => _config;

    private async Task<CamusConnection> OpenAsync(string? database, CancellationToken ct)
    {
        CamusConnection connection = new(_config.BuildConnectionString(database));
        await connection.OpenAsync(ct).ConfigureAwait(false);
        return connection;
    }

    /// <summary>
    /// Runs <paramref name="action"/>, re-throwing a <see cref="CamusException"/> that has a known
    /// remediation (see <see cref="ErrorHint"/>) with the hint added to the message. The code is
    /// preserved so callers can still branch on it, and <see cref="Tools.ToolErrorFilter"/> puts it in
    /// front of the message that the agent reads. Every other exception passes through untouched.
    /// </summary>
    private static async Task<T> WithErrorDiagnostics<T>(Func<Task<T>> action)
    {
        try
        {
            return await action().ConfigureAwait(false);
        }
        catch (CamusException ex) when (ErrorHint(ex.Code) is not null)
        {
            throw WithHint(ex);
        }
    }

    /// <summary>
    /// Returns <paramref name="ex"/> with its <see cref="ErrorHint"/> added to the message, or the same
    /// exception when its code has no hint. When the server gave a time to wait
    /// (<see cref="CamusException.RetryAfter"/>, on a login that the rate limit refused), the hint says it.
    /// </summary>
    public static CamusException WithHint(CamusException ex)
    {
        if (ErrorHint(ex.Code) is not { } hint)
            return ex;

        string wait = ex.RetryAfter is { } retryAfter
            ? $" The server accepts the next login in {Math.Ceiling(retryAfter.TotalSeconds):0} seconds."
            : "";
        return new CamusException(ex.Code, $"{ex.Message} Hint: {hint}{wait}", ex) { RetryAfter = ex.RetryAfter };
    }

    /// <summary>
    /// Remediation hint for an error code that a retry of the same tool call does not fix, or null
    /// for any other code (which is left alone). The codes are the authentication errors, the
    /// statement limits a read can meet (CADB0560-CADB0562 and CADB0564), the inline C# function and
    /// trigger errors a read or an insert can meet, the snapshots that cannot be read (CADB0847 and
    /// CADB0850), and the schema edition errors of a request (CADB0853, CADB0857 and CADB0858). Each hint
    /// says what has to change instead of a retry.
    /// </summary>
    public static string? ErrorHint(string code) => code switch
    {
        "CADB0516" =>
            "The server requires authentication and the credentials were missing, wrong, or expired. " +
            "Configure CAMUS_MCP_USER and CAMUS_MCP_PASSWORD (or CAMUS_MCP_ACCESS_TOKEN) on the MCP " +
            "server process and restart it; a token passed via CAMUS_MCP_ACCESS_TOKEN is never renewed " +
            "and may simply have expired. Retrying this call will not help.",
        "CADB0517" =>
            "Authenticated, but the user lacks a privilege that the statement needs. A superuser must give it: " +
            "GRANT <privilege> ON <database>.* TO <user> for tables, GRANT EXECUTE ON FUNCTION <name> TO <user> " +
            "for an inline C# function, or GRANT MONITOR ON *.* TO <user> for the diagnostic tools. Some " +
            "statements, such as SHOW EXTENSIONS, accept only a superuser. Retrying will not help.",
        "CADB0518" =>
            "Too many login attempts for this account (the server rate-limits logins per account per " +
            "minute). Wait before retrying.",
        "CADB0519" =>
            "Credentials were sent over a plaintext connection where the server requires TLS. Use an " +
            "https:// endpoint, or run the server with --require-tls-when-auth-enabled false when the " +
            "plaintext hop stays inside the trust boundary.",
        "CADB0560" =>
            "A WITH RECURSIVE query went over max_recursive_cte_iterations (steps) or max_recursive_cte_rows " +
            "(rows); the message names the setting. The same query fails again, so retrying will not help: add " +
            "a condition that ends the recursion, use UNION in place of UNION ALL so a walk over a cycle ends, or " +
            "put a LIMIT on a query that reads the CTE one time. An operator can raise the setting.",
        "CADB0561" =>
            "One read of a function in FROM (such as generate_series or jsonb_each) made more rows than " +
            "max_table_function_rows allows. The count includes rows that a filter then drops. The same read " +
            "fails again, so retrying will not help: narrow the arguments, or add a LIMIT that stops the read " +
            "before the limit. An operator can raise the setting.",
        "CADB0562" =>
            "The statement ran longer than statement_timeout_ms, and the server stopped it. A write was rolled " +
            "back. The same statement times out again, so retrying will not help: make it cheaper (a narrower " +
            "WHERE, an indexed predicate, fewer rows; explain_query shows the plan) or split it. An operator " +
            "can raise statement_timeout_ms, which is one value for the whole cluster.",
        "CADB0564" =>
            "The statement reads more tables than max_tables_per_statement allows. The count includes each " +
            "join, subquery, common table expression and view body. The same statement fails again, so retrying " +
            "will not help: split it into smaller statements. An operator can raise the setting.",
        "CADB0840" =>
            "A call of an inline C# function (or one fire of an inline trigger) went over its time, memory, " +
            "array or stack budget. The same arguments go over it again, so retrying will not help: call the " +
            "function on fewer or smaller values, or ask an operator to raise inline_function_call_timeout_ms " +
            "or inline_function_allocation_limit_bytes.",
        "CADB0845" =>
            "The node that answered could not compile an inline C# function or trigger that the statement " +
            "needs. Other nodes are not affected. Call list_functions (or list_triggers) and read the state " +
            "column of that node for the compiler's reason. A rolling upgrade can cause it: the function " +
            "works again when every node runs the same build.",
        "CADB0846" =>
            "An inline C# trigger on the table runs its SQL as its owner, and the owner no longer exists " +
            "or was never set (the trigger was created while authentication was off). Retrying will not " +
            "help: a superuser must recreate the trigger. Call list_triggers to find it.",
        "CADB0847" =>
            "SnapshotTooOld: the read needs revision history that the server already pruned, for example a " +
            "read older than the retention age. A retry at the same timestamp gets the same answer. Run " +
            "the read again as a new statement, or read as of a newer time.",
        "CADB0850" =>
            "The read names a time before the fork of this branch database, and a branch has no data from " +
            "before its fork. Retrying will not help: read as of a newer time, or run the read in the source " +
            "database. list_ancestors gives the source database and the fork time.",
        "CADB0853" =>
            "The schema edition after '@' in the database name does not exist, or it takes no requests now. " +
            "Retrying will not help: run SHOW EDITIONS through select_query with the database name alone, then " +
            "name an edition whose state is Active or Current, or name no edition.",
        "CADB0857" =>
            "A schema edition migration is live, and the server could not compute a column that another edition " +
            "has. If the message says to name the edition, pass <database>@<edition> as the database (SHOW " +
            "EDITIONS lists the editions). Otherwise, a value of the row breaks the expression or a rule of the " +
            "column in the message: change that value. Retrying with the same values will not help.",
        "CADB0858" =>
            "The deadline of the schema edition migration passed, so the server refuses the previous edition and " +
            "each request that names no edition. Retrying will not help: pass <database>@<edition> with the new " +
            "edition as the database. SHOW EDITIONS through select_query still runs with the database name " +
            "alone, and its Active row is the new edition.",
        _ => null,
    };

    /// <summary>
    /// Executes a read statement (SELECT / SHOW / EXPLAIN family) and materializes up to
    /// <paramref name="cap"/> rows. When <paramref name="cap"/> is non-positive every row is read.
    /// Truncation is detected by attempting to read one row past the cap.
    /// </summary>
    public Task<QueryResult> QueryAsync(
        string? database,
        string sql,
        IReadOnlyDictionary<string, JsonElement>? parameters,
        int cap,
        CancellationToken ct) => WithErrorDiagnostics(async () =>
    {
        await using CamusConnection connection = await OpenAsync(database, ct).ConfigureAwait(false);
        using CamusCommand command = connection.CreateSelectCommand(sql);
        AddParameters(command, parameters);

        await using CamusDataReader reader = await command.ExecuteReaderAsync(ct).ConfigureAwait(false);

        List<Dictionary<string, object?>> rows = [];
        bool truncated = false;

        while (await reader.ReadAsync(ct).ConfigureAwait(false))
        {
            if (cap > 0 && rows.Count >= cap)
            {
                // One extra readable row beyond the cap means the result was truncated.
                truncated = true;
                break;
            }

            rows.Add(ReadRow(reader));
        }

        return new QueryResult(rows, truncated);
    });

    /// <summary>
    /// Executes a mutating statement (DML or DDL) and returns the affected row count. The client
    /// routes CREATE/DROP/ALTER TABLE and index DDL to the DDL endpoint automatically; INSERT/
    /// UPDATE/DELETE go to the non-query endpoint. Values are passed through the parameterized
    /// placeholder channel — never string-interpolated.
    /// </summary>
    public Task<int> ExecuteNonQueryAsync(
        string? database,
        string sql,
        IReadOnlyDictionary<string, JsonElement>? parameters,
        CancellationToken ct) => WithErrorDiagnostics(async () =>
    {
        await using CamusConnection connection = await OpenAsync(database, ct).ConfigureAwait(false);
        using CamusCommand command = connection.CreateCamusCommand(sql);
        AddParameters(command, parameters);

        return await command.ExecuteNonQueryAsync(ct).ConfigureAwait(false);
    });

    /// <summary>
    /// Executes a mutating statement that ends in a <c>RETURNING</c> list and materializes every row
    /// it returns. The command is a write command (not a select command), so the client sends it with
    /// the connection's autocommit write options; the server sends no row before the commit.
    /// </summary>
    public Task<QueryResult> ExecuteReturningAsync(
        string? database,
        string sql,
        IReadOnlyDictionary<string, JsonElement>? parameters,
        CancellationToken ct) => WithErrorDiagnostics(async () =>
    {
        await using CamusConnection connection = await OpenAsync(database, ct).ConfigureAwait(false);
        using CamusCommand command = connection.CreateCamusCommand(sql);
        AddParameters(command, parameters);

        await using CamusDataReader reader = await command.ExecuteReaderAsync(ct).ConfigureAwait(false);

        List<Dictionary<string, object?>> rows = [];
        while (await reader.ReadAsync(ct).ConfigureAwait(false))
            rows.Add(ReadRow(reader));

        return new QueryResult(rows, Truncated: false);
    });

    /// <summary>Creates a database via the client's dedicated CREATE DATABASE entry point.</summary>
    public Task CreateDatabaseAsync(string name, bool ifNotExists, CancellationToken ct) =>
        WithErrorDiagnostics<object?>(async () =>
        {
            await using CamusConnection connection = await OpenAsync(name, ct).ConfigureAwait(false);
            await connection.CreateDatabaseAsync(name, ifNotExists, ct).ConfigureAwait(false);
            return null;
        });

    // -------------------------------------------------------------------------
    // Row / parameter marshalling
    // -------------------------------------------------------------------------

    private static Dictionary<string, object?> ReadRow(CamusDataReader reader)
    {
        Dictionary<string, object?> row = new(reader.FieldCount);
        for (int i = 0; i < reader.FieldCount; i++)
            row[reader.GetName(i)] = ReadCell(reader, i);
        return row;
    }

    /// <summary>
    /// Reads one cell as a JSON-friendly CLR value. Every type takes the client's own conversion
    /// except NUMERIC: the client reads it as a <see cref="decimal"/>, which holds 28-29 significant
    /// digits against NUMERIC's 38 and throws on a wider value. A NUMERIC is returned as its exact
    /// canonical text instead (<c>"1.5"</c>, <c>"1200"</c>), alone or as an array element, so a
    /// select never fails on a wide value and no digit goes through a double on the way to JSON.
    /// </summary>
    private static object? ReadCell(CamusDataReader reader, int ordinal)
    {
        ColumnValue cell = reader.GetColumnValue(ordinal);
        return cell.Type switch
        {
            ColumnType.Null => null,
            ColumnType.Numeric => cell.StrValue,
            ColumnType.Array when cell.ArrayElementType == ColumnType.Numeric =>
                cell.ArrayValues?.Select(e => e.Type == ColumnType.Null ? null : e.StrValue).ToArray() ?? [],
            _ => reader.GetValue(ordinal),
        };
    }

    private static void AddParameters(CamusCommand command, IReadOnlyDictionary<string, JsonElement>? parameters)
    {
        if (parameters is null)
            return;

        foreach ((string key, JsonElement element) in parameters)
        {
            if (element.ValueKind == JsonValueKind.Array)
            {
                (ColumnType elementType, object?[] values) = JsonArrayToColumn(key, element);
                command.Parameters.Add(key, elementType, values, isArray: true);
                continue;
            }

            (ColumnType type, object? value) = JsonElementToColumn(element);
            command.Parameters.Add(key, type, value);
        }
    }

    /// <summary>
    /// Maps a JSON value that is not an array to a CamusDB (<see cref="ColumnType"/>, value) pair. Strings
    /// map to <see cref="ColumnType.String"/> and booleans to <see cref="ColumnType.Bool"/>. A JSON null, and
    /// a value that the caller left out, map to <see cref="ColumnType.Null"/>.
    ///
    /// <para>A JSON object maps to <see cref="ColumnType.Jsonb"/> with its JSON text, so a number in it keeps
    /// each digit. It must never map to NULL: the server would store the NULL and report a success, and the
    /// document would be lost.</para>
    ///
    /// <para>An integer that fits a long maps to <see cref="ColumnType.Integer64"/>. Any other number
    /// maps to <see cref="ColumnType.Float64"/> when a double keeps every digit of its JSON text, and
    /// otherwise to <see cref="ColumnType.Numeric"/> with that exact text — so a 30-digit integer or
    /// a NUMERIC value such as <c>12345678901234567890.123456789</c> binds without rounding. The
    /// server coerces NUMERIC to a float column, and Integer64/Float64 to a NUMERIC column, on
    /// write.</para>
    /// </summary>
    public static (ColumnType Type, object? Value) JsonElementToColumn(JsonElement element) => element.ValueKind switch
    {
        JsonValueKind.String => (ColumnType.String, element.GetString()),
        JsonValueKind.True => (ColumnType.Bool, (object?)true),
        JsonValueKind.False => (ColumnType.Bool, (object?)false),
        JsonValueKind.Number => NumberToColumn(element),
        JsonValueKind.Object => (ColumnType.Jsonb, element.GetRawText()),
        JsonValueKind.Null or JsonValueKind.Undefined => (ColumnType.Null, null),
        _ => throw new CamusException("CADB0400", $"A JSON {element.ValueKind} value cannot be a scalar parameter."),
    };

    /// <summary>
    /// Maps a JSON array to an array parameter: the element type and the element values. Every
    /// non-null element must be a scalar of one JSON kind (all strings, all booleans or all numbers).
    /// Numbers take <see cref="ColumnType.Integer64"/> when each one is an integer, else
    /// <see cref="ColumnType.Float64"/>. An empty array is sent with no element type, and the server
    /// adopts the target column's element type. An all-null array is sent as a string array, because
    /// the client cannot bind non-empty elements without a type; a null element stays null in any
    /// target column.
    /// </summary>
    public static (ColumnType ElementType, object?[] Values) JsonArrayToColumn(string name, JsonElement array)
    {
        List<JsonElement> elements = [.. array.EnumerateArray()];
        object?[] values = new object?[elements.Count];

        JsonValueKind kind = JsonValueKind.Undefined;
        foreach (JsonElement element in elements)
        {
            if (element.ValueKind == JsonValueKind.Null)
                continue;

            JsonValueKind elementKind = element.ValueKind == JsonValueKind.False ? JsonValueKind.True : element.ValueKind;
            if (elementKind is not (JsonValueKind.String or JsonValueKind.True or JsonValueKind.Number))
                throw new CamusException("CADB0400", $"Array parameter '{name}' may only hold strings, numbers, booleans or nulls. {DocumentArrayNote}");
            if (kind != JsonValueKind.Undefined && kind != elementKind)
                throw new CamusException("CADB0400", $"Array parameter '{name}' mixes element kinds; every element must have the same type. {DocumentArrayNote}");
            kind = elementKind;
        }

        bool allIntegers = elements.All(e => e.ValueKind != JsonValueKind.Number || e.TryGetInt64(out _));
        ColumnType elementType = kind switch
        {
            JsonValueKind.String => ColumnType.String,
            JsonValueKind.True => ColumnType.Bool,
            JsonValueKind.Number => allIntegers ? ColumnType.Integer64 : ColumnType.Float64,
            _ => elements.Count == 0 ? ColumnType.Null : ColumnType.String,
        };

        for (int i = 0; i < elements.Count; i++)
        {
            JsonElement element = elements[i];
            values[i] = element.ValueKind switch
            {
                JsonValueKind.String => element.GetString(),
                JsonValueKind.True => true,
                JsonValueKind.False => false,
                JsonValueKind.Number when elementType == ColumnType.Integer64 => element.GetInt64(),
                JsonValueKind.Number => element.GetDouble(),
                _ => null,
            };
        }

        return (elementType, values);
    }

    /// <summary>
    /// The way to write a JSON document whose top level is an array. A JSON array always binds as a typed
    /// SQL array, so the caller must send such a document as text, which the server parses for a jsonb column.
    /// </summary>
    private const string DocumentArrayNote =
        "For a jsonb column, pass a document that is an array as one string with its JSON text.";

    private static (ColumnType Type, object? Value) NumberToColumn(JsonElement element)
    {
        if (element.TryGetInt64(out long l))
            return (ColumnType.Integer64, l);

        string text = element.GetRawText();
        if (element.TryGetDouble(out double d) && double.IsFinite(d) && SignificantDigits(text) <= 15)
            return (ColumnType.Float64, d);

        return (ColumnType.Numeric, text);
    }

    /// <summary>
    /// Counts the significant digits of a JSON number's mantissa: leading zeros and the exponent are
    /// not counted. A double keeps any decimal number of up to 15 significant digits exactly.
    /// </summary>
    private static int SignificantDigits(string text)
    {
        int exponent = text.IndexOfAny(['e', 'E']);
        ReadOnlySpan<char> mantissa = exponent < 0 ? text : text.AsSpan(0, exponent);

        int count = 0;
        bool leading = true;
        int trailingZeros = 0;
        foreach (char c in mantissa)
        {
            if (c is < '0' or > '9')
                continue;
            if (leading && c == '0')
                continue;
            leading = false;
            count++;
            trailingZeros = c == '0' ? trailingZeros + 1 : 0;
        }

        return count - trailingZeros;
    }
}
