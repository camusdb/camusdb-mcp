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
2. Install `camusdb-mcp` as one native binary that does not need .NET, or as a .NET tool. See
   [Install](https://github.com/camusdb/camusdb-mcp/blob/main/docs/install.md).
3. Add the server to your MCP client. See [Getting started](https://github.com/camusdb/camusdb-mcp/blob/main/docs/getting-started.md).

## Documentation

| Document | Contents |
| --- | --- |
| [Install](https://github.com/camusdb/camusdb-mcp/blob/main/docs/install.md) | Native binaries for Linux, macOS and Windows, the .NET tool, and the build from source. |
| [Getting started](https://github.com/camusdb/camusdb-mcp/blob/main/docs/getting-started.md) | Add the server to an MCP client. |
| [Configuration](https://github.com/camusdb/camusdb-mcp/blob/main/docs/configuration.md) | The environment variables that the server reads. |
| [Authentication](https://github.com/camusdb/camusdb-mcp/blob/main/docs/authentication.md) | Users, privileges and TLS. |
| [Tools](https://github.com/camusdb/camusdb-mcp/blob/main/docs/tools.md) | Each tool, its inputs and its results. |
| [Security](https://github.com/camusdb/camusdb-mcp/blob/main/docs/security.md) | How the server keeps read tools read-only, and how to limit its access. |
| [Error codes](https://github.com/camusdb/camusdb-mcp/blob/main/docs/error-codes.md) | Errors that a retry does not fix, and what to do. |
| [Testing](https://github.com/camusdb/camusdb-mcp/blob/main/docs/testing.md) | Run the unit tests, the integration tests and the test of the native binary. |
| [Releasing](https://github.com/camusdb/camusdb-mcp/blob/main/docs/releasing.md) | Publish a version on GitHub and nuget.org. |

## License

MIT. See [LICENSE.txt](https://github.com/camusdb/camusdb-mcp/blob/main/LICENSE.txt).
