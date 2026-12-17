# Authentication

By default, a CamusDB server does not require a login. Against such a server, do not set the user,
password or token variables.

A CamusDB server that starts with `CAMUSDB_AUTH_ENABLED=true` requires a login. Give the MCP server
a user and a password:

```json
{
  "mcpServers": {
    "camusdb": {
      "command": "/path/to/CamusDB.Mcp/bin/Debug/net10.0/CamusDB.Mcp",
      "env": {
        "CAMUS_MCP_ENDPOINT": "https://camus.internal:7141",
        "CAMUS_MCP_DEFAULT_DATABASE": "mydb",
        "CAMUS_MCP_USER": "mcp",
        "CAMUS_MCP_PASSWORD": "…"
      }
    }
  }
}
```

## How the login works

1. The server sends the user and password to CamusDB one time.
2. CamusDB returns a **token**: a short-lived key that proves the login.
3. Each statement carries the token, not the password.
4. The client library gets a new token before the old one expires.
5. If CamusDB refuses a login because of too many logins, the client library does not send that login
   again before the time that CamusDB gives. Until then, a call that needs a login fails at once with
   `CADB0518`.

The server keeps one token for each user and password, for the life of the process. This is
important, because CamusDB checks a password slowly on purpose, and it limits the number of logins
for each account.

## Other ways to give credentials

- **In the connection string:** `…;User=mcp;Password=…`. If you also set `CAMUS_MCP_USER` or
  `CAMUS_MCP_PASSWORD`, those variables win. They also replace the other names of the same keys
  (`Uid`, `UserId`, `Username`, `Pwd`).
- **A token from another source:** `CAMUS_MCP_ACCESS_TOKEN`. The server cannot renew this token,
  because it has no password. When the token expires, each call fails with `CADB0516`. For a server
  that runs for a long time, use a user and a password.

## Privileges

A **privilege** is a permission to do one action, for example to read a table. A **grant** gives a
privilege to a user. A statement fails with `CADB0517` if the user does not have a privilege that it
needs, for example on one of its tables.

Give the MCP user only the privileges that the assistant needs. For example, this user can read
every table of `analytics` and cannot change data:

```sql
CREATE USER mcp IDENTIFIED BY '…';
GRANT SELECT ON analytics.* TO mcp;
```

With this grant, the tools that write (`create_database`, `create_table`, `insert_rows`) stay
visible to the assistant, but CamusDB refuses them.

### Diagnostic tools

The grant above does not cover most of the [diagnostic tools](tools.md#diagnostic-tools). To let the
assistant use them without a superuser, give the `MONITOR` privilege:

```sql
GRANT MONITOR ON *.* TO mcp;
```

- `MONITOR` gives no access to the rows of a table.
- It shows the names of all databases and tables, and the statements of all users. CamusDB replaces
  each value in the SQL text of another user with `?`.
- `list_extensions`, and the `clusterOverrides` part of `get_settings`, need a superuser.
- CamusDB 0.20.0 and older versions need a superuser for most of the diagnostic tools, also when the
  user has `MONITOR`.

### Inline functions

By default, each user can call an inline C# function. If an administrator removed that right, the user
needs `GRANT EXECUTE ON FUNCTION <name> TO mcp`.

### Changes to users and grants

No tool creates users or changes grants. Only a **superuser** (a user with all privileges) can do
that. Do it from your own connection.

## TLS

TLS encrypts the connection between the MCP server and CamusDB. Use an `https://` endpoint for TLS.

A CamusDB server with authentication on refuses a password or token that comes without TLS. The
error is `CADB0519`. There is one exception: a connection from the same machine
(`http://localhost`) does not need TLS.

A default CamusDB node uses two ports:

| Port | Protocol | Example endpoint |
| --- | --- | --- |
| `5095` | HTTP, no TLS | `http://host:5095` |
| `7141` | HTTPS, with TLS. It is open only when the node has a certificate. | `https://host:7141` |

If a proxy in front of CamusDB removes the TLS, start CamusDB with
`--require-tls-when-auth-enabled false`. Do this only when the connection from the proxy to CamusDB
stays inside a network that you trust.
