# Error codes

Each CamusDB error has a code, for example `CADB0516`. When a tool call fails, the result has
`isError: true`, and its text has this form:

```text
An error occurred invoking '<tool>': <code>: <message>
```

For example:

```text
An error occurred invoking 'select_query': CADB0400: select_query only accepts SELECT, SHOW and DESCRIBE statements; got 'DELETE'. Use the appropriate mutating tool instead.
```

If the tool call has a missing or wrong argument, the text has `Invalid arguments:` in place of a
code, and it names the argument.

For the codes below, a retry of the same tool call gets the same error. The server adds
`Hint: <what to change>` to the end of the message.

| Code | Cause | What to do |
| --- | --- | --- |
| `CADB0516` | The login failed: the credentials are missing, wrong or expired. | Correct the variables in [Authentication](authentication.md), then restart the MCP client. |
| `CADB0517` | The user does not have a privilege that the statement needs: on a table, on an inline function, or for a diagnostic tool. | A superuser must give a grant. See [Privileges](authentication.md#privileges). |
| `CADB0518` | Too many logins for this account in one minute. | Wait, then try again. If CamusDB gives the time to wait, the hint tells it. |
| `CADB0519` | Credentials came without TLS, and CamusDB requires TLS. | Use an `https://` endpoint. See [TLS](authentication.md#tls). |
| `CADB0560` | A `WITH RECURSIVE` query made more steps or rows than CamusDB permits. | Add a condition that stops the recursion, or use `UNION` in place of `UNION ALL`. An operator can raise `max_recursive_cte_iterations` or `max_recursive_cte_rows`. |
| `CADB0561` | A function in `FROM`, for example `generate_series`, made too many rows in one read. | Give it smaller arguments, or add a `LIMIT`. An operator can raise `max_table_function_rows`. |
| `CADB0562` | The statement ran longer than the statement timeout. CamusDB stopped it and kept none of its changes. | Make the statement cheaper, or split it. Use `explain_query` to see the plan. An operator can raise `statement_timeout_ms`. |
| `CADB0564` | The statement reads too many tables. Each join, subquery, common table expression and view counts. | Split the statement. An operator can raise `max_tables_per_statement`. |
| `CADB0840` | An inline C# function or trigger used too much time or memory. | Give the function fewer or smaller values, or ask an operator to raise the limit. |
| `CADB0845` | The node cannot compile an inline C# function or trigger. | Read the `state` column of `list_functions` for the reason. If the nodes run different versions, upgrade all of them. |
| `CADB0846` | An inline trigger runs SQL as its owner, and the owner does not exist. | A superuser must create the trigger again. Use `list_triggers` to find it. |
| `CADB0847` | The read needs old data that CamusDB already deleted. | Run the read again as a new statement, or read data that is less old. |
| `CADB0850` | The read in a branch names a time before the branch was made. | Read at a newer time, or read in the source database. `list_ancestors` shows the source and the time. |
| `CADB0853` | The [schema edition](tools.md#schema-editions) in the database name does not exist, or it takes no requests. | Run `SHOW EDITIONS` with `select_query`, then name an edition that is `Active` or `Current`. |
| `CADB0857` | During a schema edition migration, CamusDB could not compute a column that another edition has. | If the message tells you to name the edition, use `database@edition`. If not, correct the value in the row. |
| `CADB0858` | The deadline of a schema edition migration passed, and the call used the previous edition or no edition. | Name the new edition, for example `shop@v2`. |

Other codes that the tools give:

| Code | Cause |
| --- | --- |
| `CADB0400` | This server refused the input, for example an invalid name or a statement that writes in `select_query`. The message tells the reason. |
| `CADB0420` | A value is outside the range of an `int` or `smallint` column. Use `int64` for larger numbers. |
| `CADB0841` | Inline C# functions, procedures or triggers are off on the CamusDB server. |
