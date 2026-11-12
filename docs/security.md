# Security

## What the assistant can do

The assistant can do all that the MCP server can do. The server can do all that its CamusDB user can
do.

1. If CamusDB authentication is off (the default), each person who can start the binary and reach
   CamusDB has full access.
2. If authentication is on, give the server its own user with the fewest grants that the assistant
   needs. See [Privileges](authentication.md#privileges). A CamusDB grant is the only limit that
   stays in effect if this server has a bug.
3. The password or token is in the MCP client's configuration file, for example
   `claude_desktop_config.json` or `.mcp.json`. Keep that file secret. Or use a short-lived
   `CAMUS_MCP_ACCESS_TOKEN` in place of a password.
4. Set `CAMUS_MCP_DEFAULT_DATABASE` to a database that the assistant is permitted to change.

## How the read tools stay read-only

`select_query` and `explain_query` accept SQL text from the assistant. Before they send it to
CamusDB, a check in this server (`StatementGuard`) refuses each statement that can change data. The
error code is `CADB0400`. This check is always on.

The check does these steps:

1. It removes the SQL comments (`-- …` and `/* … */`), so a comment cannot hide the first word.
2. It removes the opening parentheses, so `(SELECT …) UNION SELECT …` counts as a `SELECT`.
3. It reads the full first word and compares it to an allowed list, without regard to case:

   | Tool | Allowed first words |
   | --- | --- |
   | `select_query` | `SELECT`, `SHOW`, `DESCRIBE`, `DESC` |
   | `explain_query` | `EXPLAIN`, `SELECT` |

   A longer word, for example `SELECTED`, does not match.
4. It refuses a call to `nextval()` or `setval()`. These functions change a sequence, so they write.
   `currval()` and `lastval()` only read, so they are allowed.
5. It refuses a **row-locking read**: `FOR UPDATE`, `FOR NO KEY UPDATE`, `FOR SHARE` or
   `FOR KEY SHARE`. Such a read stops other users from changing the rows. Because each tool call
   ends its transaction at once, the lock protects nothing and only blocks other writers.
   `explain_query` accepts the read in each mode except `analyze`, because only `analyze` runs it.

Steps 4 and 5 search the text with and without comments. A string that contains these words also
causes a refusal. This is the safe direction.

`CamusDB.Mcp.Tests/TestStatementGuard.cs` tests the check, with cases such as
`/* SELECT */ INSERT …`.

### Inline functions

A `SELECT` can call an inline C# function. This does not break the check, because the body of a
function cannot read a table or run SQL. A trigger or a procedure can run SQL, but a `SELECT` does
not start a trigger, and `CALL` is not an allowed first word.

## How the tools that write stay safe

`create_database`, `create_table` and `insert_rows` do not accept SQL text. They make the SQL from
typed inputs:

- They accept only names that match `^[a-zA-Z_][a-zA-Z0-9_]*`.
- `create_table` accepts only the types in [the type list](tools.md#create_table-columns).
- They send all values as parameters, never in the SQL text.
