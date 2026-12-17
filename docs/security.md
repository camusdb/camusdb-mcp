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
4. `CAMUS_MCP_DEFAULT_DATABASE` does not limit the assistant. It only sets the database for a call
   that names none. A call can name any database that the CamusDB user can reach. To limit the
   databases, give the user grants on those databases only.

## How the read tools stay read-only

`select_query` and `explain_query` accept SQL text from the assistant. Before they send it to
CamusDB, a check in this server (`StatementGuard`) refuses each statement that can change data. The
error code is `CADB0400`. This check is always on.

The check does these steps:

1. It skips white space, SQL comments (`-- …` and `/* … */`) and opening parentheses. So a comment
   cannot hide the first word, and `(SELECT …) UNION SELECT …` counts as a `SELECT`.
2. If the first word is `WITH`, it skips the `WITH` clause and reads the word after the clause:
   - The clause is a list of named queries in parentheses (**common table expressions**). CamusDB
     accepts only a query there, so these parts cannot write.
   - The statement after the clause can write, for example `WITH s AS (…) DELETE …`.
   - To find the end of each parenthesis, the check reads string literals, quoted names,
     dollar-quoted text and comments as the CamusDB lexer reads them.
   - If the check cannot read the clause, it refuses the statement.
3. It reads the full word and compares it to an allowed list, without regard to case:

   | Tool | Allowed words |
   | --- | --- |
   | `select_query` | `SELECT`, `SHOW`, `DESCRIBE`, `DESC`, or `WITH` and then `SELECT` |
   | `explain_query` | `EXPLAIN`, `SELECT`, or `WITH` and then `SELECT` |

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
`/* SELECT */ INSERT …` and `WITH s AS (SELECT ')') UPDATE …`.

### Inline functions and procedures

A `SELECT` can call an inline C# function. This does not break the check, because the body of a
function cannot read a table or run SQL. A trigger or a procedure can run SQL, but a `SELECT` does
not start a trigger, and `CALL` is not an allowed first word.

## How the tools that write stay safe

`create_database`, `create_table` and `insert_rows` do not accept SQL text. They make the SQL from
typed inputs:

- They accept only names that match `^[a-zA-Z_][a-zA-Z0-9_]*`. A database name can have a
  [schema edition](tools.md#schema-editions) after it (`shop@v2`). The edition goes to CamusDB with the
  request, never in the SQL text.
- `create_table` accepts only the types in [the type list](tools.md#create_table-columns).
- They send all values as parameters, never in the SQL text.
