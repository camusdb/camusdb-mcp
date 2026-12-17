# Getting started

## Requirements

- A CamusDB server that the MCP server can reach. A default CamusDB node serves HTTP on port `5095`.
- The command `camusdb-mcp`. See [Install](install.md).

## Add the server to an MCP client

You do not start the server yourself. The MCP client starts it and talks to it through stdio. You
give the client the command to run and the environment variables to set. The variables are listed
in [Configuration](configuration.md).

In each example below, replace `mydb` with your database. If the client does not find `camusdb-mcp`, use
the full path of the command. An application that you start from the desktop, such as Claude Desktop,
often does not get the `PATH` of your terminal.

### Claude Desktop

Add this to `claude_desktop_config.json`:

```json
{
  "mcpServers": {
    "camusdb": {
      "command": "camusdb-mcp",
      "env": {
        "CAMUS_MCP_ENDPOINT": "http://localhost:5095",
        "CAMUS_MCP_DEFAULT_DATABASE": "mydb"
      }
    }
  }
}
```

### Claude Code

Add this to `.mcp.json` in your project folder:

```json
{
  "mcpServers": {
    "camusdb": {
      "command": "camusdb-mcp",
      "env": {
        "CAMUS_MCP_CONNECTION_STRING": "Endpoint=http://localhost:5095;Database=mydb;Timeout=30"
      }
    }
  }
}
```

### Run from source

The client can also start the server from this repository with `dotnet run`. Replace `/path/to` with the
folder that holds the repository. This builds the server at each start, so the first tool call is slower:

```json
{
  "mcpServers": {
    "camusdb": {
      "command": "dotnet",
      "args": ["run", "--project", "/path/to/camusdb-mcp/CamusDB.Mcp"],
      "env": {
        "CAMUS_MCP_ENDPOINT": "http://localhost:5095",
        "CAMUS_MCP_DEFAULT_DATABASE": "mydb"
      }
    }
  }
}
```

## Next steps

- If the CamusDB server requires a login, read [Authentication](authentication.md).
- For the list of tools, read [Tools](tools.md).
