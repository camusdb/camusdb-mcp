# Error codes

Each CamusDB error has a code, for example `CADB0516`. For the codes below, a retry of the same tool
call gets the same error. The server adds a hint to the error message that tells what to change.

| Code | Cause | What to do |
| --- | --- | --- |
| `CADB0516` | The login failed: the credentials are missing, wrong or expired. | Correct the variables in [Authentication](authentication.md), then restart the MCP client. |
| `CADB0517` | The user has no privilege on a table that the statement uses. | A superuser must give a grant. See [Privileges](authentication.md#privileges). |
| `CADB0518` | Too many logins for this account in one minute. | Wait, then try again. |
| `CADB0519` | Credentials came without TLS, and CamusDB requires TLS. | Use an `https://` endpoint. See [TLS](authentication.md#tls). |
| `CADB0840` | An inline C# function or trigger used too much time or memory. | Give the function fewer or smaller values, or ask an operator to raise the limit. |
| `CADB0845` | The node cannot compile an inline C# function or trigger. | Read the `state` column of `list_functions` for the reason. If the nodes run different versions, upgrade all of them. |
| `CADB0846` | An inline trigger runs SQL as its owner, and the owner does not exist. | A superuser must create the trigger again. Use `list_triggers` to find it. |
| `CADB0847` | The read needs old data that CamusDB already deleted. | Run the read again as a new statement, or read data that is less old. |

Other codes that the tools give:

| Code | Cause |
| --- | --- |
| `CADB0400` | This server refused the input, for example an invalid name or a statement that writes in `select_query`. The message tells the reason. |
| `CADB0841` | Inline C# functions or triggers are off on the CamusDB server. |
