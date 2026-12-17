# Testing

```sh
dotnet test camusdb-mcp.sln
```

There are two kinds of tests:

- **Unit tests** check the code of this server only. They always run.
- **Integration tests** call the tools against a real CamusDB server. If no server answers, they
  skip.

The protocol tests (`TestMcpProtocol`) start the built server, `CamusDB.Mcp.dll`, with `dotnet`, and
call the tools through the MCP protocol, as an MCP client does. They check the text of a failed
call, the input schema of the tools, and that stdout carries only MCP messages. The tests of calls
that the server refuses before CamusDB need no CamusDB server.

## Run the integration tests

1. Start a CamusDB server.
2. Create a database named `test`.
3. Run the tests:

   ```sh
   CAMUS_MCP_ENDPOINT=http://localhost:5095 CAMUS_MCP_DEFAULT_DATABASE=test \
   dotnet test camusdb-mcp.sln
   ```

The tests read the same variables as the server (see [Configuration](configuration.md)). To test
against a server with authentication on, also set `CAMUS_MCP_USER` and `CAMUS_MCP_PASSWORD`.

Set `CAMUS_MCP_REQUIRE_SERVER=1` to make the integration tests fail, not skip, when no server
answers. CI sets it.

The test of `get_settings` for a user with the `MONITOR` privilege needs a server with authentication
on, and a `CAMUS_MCP_USER` that is a superuser. Without them, it skips. CI has authentication off, so it
skips there.

## Tests that need a new CamusDB version

The tests of schema editions, `SHOW CLUSTER INDEX USAGE` and the `MONITOR` privilege need a CamusDB
version later than 0.20.0. They skip on an older server.

## Inline function, procedure and trigger tests

Some tests create inline C# functions, procedures and triggers. By default, CamusDB refuses them with
`CADB0841`, and these tests skip. To run them, add these lines to the CamusDB configuration file,
then restart CamusDB:

```yaml
inline_functions_enabled: true
inline_triggers_enabled: true
inline_procedures_enabled: true
```

CamusDB does not start if its configuration file has a key that it does not know. Versions before 0.20.0
do not know `inline_procedures_enabled`.

No environment variable sets these values.

## CI

CI runs the tests against the `camusdb/camusdb:latest` Docker image, with authentication off. It
replaces the configuration file of the image with `.github/camusdb-ci.yml`, which turns on the
inline settings.
