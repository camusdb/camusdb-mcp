# CamusDB MCP Server

`CamusDB.Mcp` connects AI assistants to a [CamusDB](https://github.com/camusdb/camusdb) database.

It is a [Model Context Protocol](https://modelcontextprotocol.io) (MCP) server. MCP is a standard
that lets an AI application call tools that a separate program supplies. The AI application is the
**MCP client**, for example Claude Desktop, Claude Code or Codex. The client starts this server as a
child process and sends it requests through the process's standard input and output (**stdio**).

The server gives the assistant typed tools to read the schema, run read-only queries, create tables
and insert rows. It uses only one CamusDB package:
[`CamusDB.Client`](https://www.nuget.org/packages/CamusDB.Client).

## Quick start

1. Start a CamusDB server. By default, the MCP server connects to `http://localhost:5095`.
2. Install the [.NET 10 SDK](https://dotnet.microsoft.com/download).
3. Build the server: `dotnet build camusdb-mcp.sln`
4. Add the server to your MCP client. See [Getting started](docs/getting-started.md).

## Documentation

| Document | Contents |
| --- | --- |
| [Getting started](docs/getting-started.md) | Build the server and add it to an MCP client. |
| [Configuration](docs/configuration.md) | The environment variables that the server reads. |
| [Authentication](docs/authentication.md) | Users, privileges and TLS. |
| [Tools](docs/tools.md) | Each tool, its inputs and its results. |
| [Security](docs/security.md) | How the server keeps read tools read-only, and how to limit its access. |
| [Error codes](docs/error-codes.md) | Errors that a retry does not fix, and what to do. |
| [Testing](docs/testing.md) | Run the unit tests and the integration tests. |

## License

MIT. See [LICENSE.txt](LICENSE.txt).
