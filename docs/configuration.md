# Configuration

The server reads its configuration from environment variables only. The MCP client sets them, in
the `env` object of its configuration (see [Getting started](getting-started.md)).

The server connects to CamusDB with a **connection string**: a list of `Key=value` settings,
separated by `;`. For example: `Endpoint=http://localhost:5095;Database=mydb;Timeout=30`. Give a
full connection string in `CAMUS_MCP_CONNECTION_STRING`, or give only `CAMUS_MCP_ENDPOINT` and the
server makes the connection string.

| Variable | Default | Meaning |
| --- | --- | --- |
| `CAMUS_MCP_CONNECTION_STRING` | none | The full connection string. When set, the server ignores `CAMUS_MCP_ENDPOINT`. |
| `CAMUS_MCP_ENDPOINT` | `http://localhost:5095` | The CamusDB address. To spread calls over more than one node, separate the addresses with commas. |
| `CAMUS_MCP_DEFAULT_DATABASE` | none | The database for a tool call that does not name one, or that names an empty string. The `Database` key of the connection string also sets it. It can name a [schema edition](tools.md#schema-editions), for example `shop@v2`. |
| `CAMUS_MCP_TIMEOUT_SECONDS` | `10` | The time limit of one statement. It applies only with `CAMUS_MCP_ENDPOINT`. |
| `CAMUS_MCP_MAX_ROWS` | `1000` | The largest number of rows that `select_query` returns. |
| `CAMUS_MCP_USER` | none | The user to log in as. See [Authentication](authentication.md). |
| `CAMUS_MCP_PASSWORD` | none | The password of that user. |
| `CAMUS_MCP_ACCESS_TOKEN` | none | A login token that you got from another source. The server uses it in place of a user and password. |
| `CAMUS_MCP_TOKEN_LIFETIME_SECONDS` | `600` | How long a login token stays valid. It applies only when the CamusDB server does not give the time. |

## Which database a tool uses

1. A `database` input in the tool call.
2. If the call has none, or gives an empty string: `CAMUS_MCP_DEFAULT_DATABASE`.

The `database` input is optional on each tool. If a tool needs a database and the call gives none,
and no default is set, the call fails with `CADB0400`. The message tells you to give `database` or to
set `CAMUS_MCP_DEFAULT_DATABASE`.

`select_query` runs also with no database. Then only statements that need no database work, for
example `SHOW DATABASES`.

The default database does not limit access. A call can name any database that the CamusDB user can
reach. See [Security](security.md).

## Log

The server writes its log to stderr, at the `Warning` level and higher. stdout carries only the MCP
messages, as the MCP stdio transport requires. Most MCP clients keep the stderr of a server in their
own log. A failed tool call adds an entry with the full error.
