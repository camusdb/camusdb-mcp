# Getting started

## Requirements

- A CamusDB server that the MCP server can reach. A default CamusDB node serves HTTP on port `5095`.
- The [.NET 10 SDK](https://dotnet.microsoft.com/download), to build and run the server.

## Build

```sh
dotnet build camusdb-mcp.sln
```

The build writes the binary to `CamusDB.Mcp/bin/Debug/net10.0/CamusDB.Mcp`.

## Add the server to an MCP client

You do not start the server yourself. The MCP client starts it and talks to it through stdio. You
give the client the command to run and the environment variables to set. The variables are listed
in [Configuration](configuration.md).

In each example below, replace `/path/to` with the folder that holds this repository, and `mydb`
with your database.

### Claude Desktop

Add this to `claude_desktop_config.json`:

```json
{
  "mcpServers": {
    "camusdb": {
      "command": "/path/to/CamusDB.Mcp/bin/Debug/net10.0/CamusDB.Mcp",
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
      "command": "/path/to/CamusDB.Mcp/bin/Debug/net10.0/CamusDB.Mcp",
      "env": {
        "CAMUS_MCP_CONNECTION_STRING": "Endpoint=http://localhost:5095;Database=mydb;Timeout=30"
      }
    }
  }
}
```

### Run without a build

The client can also start the server with `dotnet run`. This builds the server at each start, so
the first tool call is slower:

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
