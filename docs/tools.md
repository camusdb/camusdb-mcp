# Tools

Each tool call opens a new connection and runs in its own transaction, which commits when the
statement ends (**autocommit**). No tool keeps a transaction open between calls.

Most tools take a `database` input, and it is optional. If a call does not give it, or gives an
empty string, the tool uses `CAMUS_MCP_DEFAULT_DATABASE`. See
[Which database a tool uses](configuration.md#which-database-a-tool-uses).

The `database` input can also select a schema edition. See [Schema editions](#schema-editions).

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
| `list_indexes` | The indexes of a table, with their comments. An index that CamusDB still builds is not listed. |
| `get_table_schema` | The columns of a table or view: name, type, if it accepts `NULL`, if it is in the primary key, and its default value. It does not give comments or other indexes: use `show_create` for the comments of the table and its columns, and `list_indexes` for the indexes and their comments. |
| `list_functions` | The **inline functions** of a database: SQL functions with a C# body (`CREATE FUNCTION … LANGUAGE csharp`). The `state` column tells if the node compiled the function. |
| `list_procedures` | The **stored procedures** of a database: code that `CALL` runs, and that can change data. `form` is `csharp` for a procedure with a C# body in SQL, or `extension`. No tool can call a procedure. |
| `list_triggers` | The triggers of a database, or of one table with the `table` input. A **trigger** is code that runs when a row changes, and it can write to other tables. |
| `show_create` | The statement that creates an object again. Set `kind` to `table` (the default), `view`, `materialized_view`, `sequence`, `function`, `procedure` or `trigger`. A trigger also needs `table`. For a table, `withoutIndexes: true` leaves out the indexes other than the primary key. |
| `get_table_statistics` | The statistics that the query planner uses for a table. Check `last_analyzed` to see how old they are. |

## Diagnostic tools

These tools only read. They show how the server runs.

- Most of them need a superuser or the `MONITOR` privilege when authentication is on. See
  [Privileges](authentication.md#privileges).
- Most of them show only the node that answers, not the whole cluster.
- Each result has at most `CAMUS_MCP_MAX_ROWS` rows. `truncated: true` tells that more rows exist.
- Some tools have an optional `like` input. It keeps only the rows whose statement text, metric name
  or setting name matches a SQL `LIKE` pattern. In a pattern, `%` matches any text.

| Tool | Result |
| --- | --- |
| `get_statement_stats` | For each statement shape: calls, time, rows and errors. It is off until an operator sets `statement_stats_enabled`. |
| `get_slow_queries` | The statements that took longer than a limit, newest first. It is off until an operator sets `slow_query_log_enabled`. |
| `get_index_usage` | For each index of a database, or of one table with the `table` input: how many reads and writes used it. An index that has writes but no reads is a candidate to remove. A unique index is necessary for its constraint, also with no reads. Set `cluster: true` for all nodes, with one row for each index and node. |
| `list_running_queries` | The statements that run now. A user who is not a superuser and has no `MONITOR` privilege sees only their own. Set `cluster: true` for all nodes. |
| `list_transactions` | The open **explicit transactions**: a client started them with `BEGIN` and did not end them. Use it when a write waits and `list_running_queries` does not show the cause. A transaction with `state` = `idle` and `modified_keys` more than 0 holds locks. Set `cluster: true` for all nodes. |
| `list_connections` | The open connections. Set `cluster: true` for all nodes. |
| `get_engine_stats` | Counters and timings of the storage and execution layers. |
| `get_settings` | The settings of the node (`variables`), and the settings changed for the whole cluster (`clusterOverrides`). Only a superuser can read `clusterOverrides`. For a user with `MONITOR`, the result has `clusterOverridesError` in its place. |
| `list_extensions` | The C# extensions (compiled code libraries) that the node loaded. |

To run a `SHOW` statement that has no tool, for example `SHOW GRANTS`, `SHOW PARTITIONS`,
`SHOW EDITIONS` or `SHOW DATABASE ALIASES`, use `select_query`.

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
| Object | `jsonb`, exact |

A JSON array always becomes a SQL array, not a `jsonb` document. To write a document that is an array
to a `jsonb` column, give its JSON text as one string, for example `"[1, {\"a\": 2}]"`.

A `NUMERIC` value in a result is a string, for example `"1.5"`. This keeps all 38 digits. An
`INTERVAL` value in a result is ISO-8601 text, for example `"P1DT2H"` for 1 day and 2 hours. A
`jsonb` value in a result is a string that holds the JSON text.

## Tools that write

| Tool | What it does |
| --- | --- |
| `create_database` | Creates a database. `ifNotExists: true` does nothing if the database exists. |
| `create_table` | Creates a table from a list of columns. |
| `insert_rows` | Inserts rows. Each row is an object of column names and values. |

These tools make the SQL themselves. They accept only names that match `^[a-zA-Z_][a-zA-Z0-9_]*`.
A database name can also have an edition after it, except in `create_database`. The tools send all
values as parameters.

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
| `int64`: 64 bits | `bigint` |
| `int`: 32 bits, from -2147483648 to 2147483647 | `integer` |
| `smallint`: 16 bits, from -32768 to 32767 | |
| `float64` | `float`, `double precision` |
| `float32` | `real` |
| `numeric`: 38 digits, 9 after the decimal point. It takes no size. | `decimal` |
| `string`, `string(N)` | `varchar`, `char`, `text` |
| `bool` | `boolean` |
| `bytes`, `bytes(N)` | `blob` |
| `date`, `datetime` | `timestamp` |
| `uuid` | `guid` |
| `array(T)`, for a type `T` above other than `numeric` | |
| `jsonb`: a JSON document. It cannot have `primary`, `unique` or `index`. | `json` |
| `serial`: an `int64` that gets the next number on each insert | `bigserial` |

Use `int64` for a number that can be larger than 32 bits, for example an ID or a counter. A value
outside the range of `int` or `smallint` fails with `CADB0420`, and the chunk of that row is not stored.

### `insert_rows` options

The tool sends the rows in groups (**chunks**) of 500. Each chunk commits apart from the others, so
a failure in one chunk does not undo the chunks before it.

The first row sets the columns of the insert:

- If a later row has a column that the first row does not have, the tool refuses the call with
  `CADB0400` and stores no row. The message names the row and the column.
- If a later row does not have a column of the first row, the tool writes `NULL` there, not the default
  value of the column. To use the default value, insert that row in a separate call.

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

## Schema editions

A **schema edition** is a named version of the schema of a database. During a migration, two editions
are live at the same time: the previous one and the new one. The old and the new version of an
application can then use the same database, each with its own table and column names.

To select an edition, put its name after the database name: `shop@v2`. Each tool with a `database`
input accepts this form, and `CAMUS_MCP_DEFAULT_DATABASE` accepts it too. `create_database` does not,
because it takes the name of a database.

- To see the editions of a database, run `SHOW EDITIONS` with `select_query`. To see what a live
  migration changes, run `SHOW EDITION 'v2'`.
- With the database name alone, a call during a migration finds the names of the previous edition first,
  and then the names of the new edition. So `list_tables` shows a renamed table two times.
- To write a column that only the new edition has, name the new edition. Without it, the write can fail
  with `CADB0857`.
- A migration can have a deadline. After it, CamusDB refuses the database name alone with `CADB0858`.
  Name the new edition.

No tool starts, completes or rolls back a migration. Schema editions need a CamusDB version later than
0.20.0.
