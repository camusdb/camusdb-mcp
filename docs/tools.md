# Tools

Each tool call opens a new connection and runs in its own transaction, which commits when the
statement ends (**autocommit**). No tool keeps a transaction open between calls.

Most tools take a `database` input, and it is optional. If a call does not give it, or gives an
empty string, the tool uses `CAMUS_MCP_DEFAULT_DATABASE`. See
[Which database a tool uses](configuration.md#which-database-a-tool-uses).

When a call fails, the result has `isError: true`, and its text tells the error code and the reason.
See [Error codes](error-codes.md).

## Schema tools

These tools only read.

| Tool | Result |
| --- | --- |
| `list_databases` | The databases. |
| `list_tables` | The tables of a database. |
| `list_views` | The views and the materialized views of a database. A **materialized view** stores its result; `populated` and `refreshed_at` tell if and when it was filled. |
| `list_sequences` | The sequences of a database. A **sequence** is a counter that gives numbers, for example for IDs. |
| `list_branches` | The branches of a database. A **branch** is a copy of a database that you can change apart from the original. |
| `list_ancestors` | The databases that a branch was copied from. The list is empty for a database that is not a branch. |
| `list_indexes` | The indexes of a table. An index that CamusDB still builds is not listed. |
| `get_table_schema` | The columns of a table: name, type, if it accepts `NULL`, and its default value. |
| `list_functions` | The **inline functions** of a database: SQL functions with a C# body (`CREATE FUNCTION … LANGUAGE csharp`). The `state` column tells if the node compiled the function. |
| `list_triggers` | The triggers of a database, or of one table with the `table` input. A **trigger** is code that runs when a row changes, and it can write to other tables. |
| `show_create` | The statement that creates an object again. Set `kind` to `table` (the default), `view`, `materialized_view`, `sequence`, `function` or `trigger`. A trigger also needs `table`. For a table, `withoutIndexes: true` leaves out the indexes other than the primary key. |
| `get_table_statistics` | The statistics that the query planner uses for a table. Check `last_analyzed` to see how old they are. |

## Diagnostic tools

These tools only read. They show how the server runs.

- Most of them need a superuser when authentication is on.
- Most of them show only the node that answers, not the whole cluster.
- Each result has at most `CAMUS_MCP_MAX_ROWS` rows. `truncated: true` tells that more rows exist.
- Some tools have an optional `like` input. It keeps only the rows whose statement text, metric name
  or setting name matches a SQL `LIKE` pattern. In a pattern, `%` matches any text.

| Tool | Result |
| --- | --- |
| `get_statement_stats` | For each statement shape: calls, time, rows and errors. It is off until an operator sets `statement_stats_enabled`. |
| `get_slow_queries` | The statements that took longer than a limit, newest first. It is off until an operator sets `slow_query_log_enabled`. |
| `get_index_usage` | For each index of a database, or of one table with the `table` input: how many reads and writes used it. An index that has writes but no reads is a candidate to remove. A unique index is necessary for its constraint, also with no reads. |
| `list_running_queries` | The statements that run now. A user who is not a superuser sees only their own. Set `cluster: true` for all nodes. |
| `list_connections` | The open connections. Set `cluster: true` for all nodes. |
| `get_engine_stats` | Counters and timings of the storage and execution layers. |
| `get_settings` | The settings of the node, and the settings changed for the whole cluster. |
| `list_extensions` | The C# extensions (compiled code libraries) that the node loaded. |

To run a `SHOW` statement that has no tool, for example `SHOW GRANTS`, use `select_query`.

The tools return the rows of CamusDB without change. A column that a new CamusDB version adds is
in the result without a change to this server.

## Query tools

| Tool | What it does |
| --- | --- |
| `select_query` | Runs a `SELECT`, `SHOW` or `DESCRIBE` statement. A `SELECT` can start with a `WITH` or `WITH RECURSIVE` clause. It returns at most `maxRows` rows. `maxRows` cannot be more than `CAMUS_MCP_MAX_ROWS`. `truncated: true` tells that more rows exist. |
| `explain_query` | Shows how CamusDB will run a query (its **plan**). Set `mode` to `plan`, `logical`, `physical` or `analyze`. `analyze` runs the query and shows the real rows and times of each step. A statement without `EXPLAIN` gets it added. |

In the result of `explain_query`, a parent step comes before its child steps. On current CamusDB
versions, each row also has a `depth`: `0` for the root, and one more for each level down. A join
can have two child steps, so use `depth` to draw the plan as a tree.

The server refuses each statement that can change data before the statement goes to CamusDB. See
[Security](security.md).

### Parameters

Put a value in a statement as `@name`, and give the value in `parameters`. CamusDB receives the
value apart from the SQL text, so a value cannot change the statement. The JSON type sets the SQL
type:

| JSON value | SQL type |
| --- | --- |
| String, boolean, `null` | String, boolean, `NULL` |
| Integer that fits in 64 bits | `int64` |
| Other number, with 15 significant digits or fewer | `float64` |
| Other number, with more than 15 significant digits | `NUMERIC`, exact |
| Array of values of one JSON type | Array, for example for `WHERE id = ANY(@ids)` |

A `NUMERIC` value in a result is a string, for example `"1.5"`. This keeps all 38 digits. An
`INTERVAL` value in a result is ISO-8601 text, for example `"P1DT2H"` for 1 day and 2 hours.

## Tools that write

| Tool | What it does |
| --- | --- |
| `create_database` | Creates a database. `ifNotExists: true` does nothing if the database exists. |
| `create_table` | Creates a table from a list of columns. |
| `insert_rows` | Inserts rows. Each row is an object of column names and values. |

These tools make the SQL themselves. They accept only names that match `^[a-zA-Z_][a-zA-Z0-9_]*`.
They send all values as parameters.

### `create_table` columns

Each column has `name` and `type`, and these optional flags:

- `primary`: the column is part of the primary key.
- `notNull`: the column does not accept `NULL`.
- `index`: the tool creates an index on the column, named `ix_<table>_<column>`.
- `unique`: two rows cannot have the same value in the column.
- `default`: a SQL expression for the value when an insert gives none, for example `0` or `'hello'`.

Accepted types:

| Type | Other names |
| --- | --- |
| `oid` (a CamusDB object ID) | `object_id` |
| `int64` | `int`, `smallint` |
| `float64`, `float32` | `float`, `real` |
| `numeric`: 38 digits, 9 after the decimal point. It takes no size. | `decimal` |
| `string`, `string(N)` | `varchar`, `char`, `text` |
| `bool` | `boolean` |
| `bytes`, `bytes(N)` | `blob` |
| `date`, `datetime` | `timestamp` |
| `uuid` | `guid` |
| `array(T)`, for a type `T` above | |
| `serial`: an `int64` that gets the next number on each insert | `bigserial` |

### `insert_rows` options

The tool sends the rows in groups (**chunks**) of 500. Each chunk commits apart from the others, so
a failure in one chunk does not undo the chunks before it.

`onConflict` sets what happens when a row has a key that a stored row already has:

| Value | Result |
| --- | --- |
| `error` (default) | The chunk fails. |
| `do_nothing` | The tool skips the row. |
| `upsert` | The tool updates the stored row with the new values. This needs the `UPDATE` privilege. A key can occur only one time in a chunk. |

Other options:

- `conflictColumns`: the columns of the unique key that `upsert` compares. Without it, `upsert` uses
  the primary key.
- `returning`: the columns to read back from each written row, or `["*"]` for all. Use it to get
  values that CamusDB made, for example IDs. This needs the `SELECT` privilege.

The result `inserted` counts the inserted and updated rows. It does not count skipped rows.
