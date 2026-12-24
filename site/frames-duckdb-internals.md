# How lispish.duck works

[`lispish.duck`](frames-duckdb.md) runs DuckDB inside your program's process. Frames go in as Apache Arrow record
batches, and results come back through .NET's `System.Data` interfaces.

```lisp no-run
(package "DuckDB.NET.Data.Full" "2.0.1")
(require lispish.frames :as f)
(require lispish.duck :as duck)
(define sales (f/columns :region #("north" "south") :units #(3 5)))

(duck/sql "select sum(units) as units from sales" {"sales" sales})
```

Lispish doesn't reference the DuckDB or Arrow packages. It finds their types by name after your `(package ...)` line
loads them. A program that doesn't use SQL carries neither, and DuckDB's native library is large.

## What one call does

1. Opens a new database in memory.
2. Reads every table once to choose a SQL type for each column.
3. Creates each table, and appends the rows to it as Arrow record batches of up to 100,000 rows.
4. Runs the query.
5. Reads the result row by row into typed columns.
6. Closes the database.

Every call copies the whole of each table into DuckDB, even if the query reads one column of one row. Nothing is kept
for the next call. If you have several questions about the same data, ask them in one query.

A [lazy plan](frames-lazy.md) given as a table runs twice: once for the types, and once for the rows. It isn't held as a
frame in between.

## Types on the way

| Frame column | In DuckDB |
|---|---|
| `:int` | `BIGINT` |
| `:double` | `DOUBLE` |
| `:decimal` | `DECIMAL(38, s)`, where `s` is the most decimal places in the column |
| `:string` | `VARCHAR` |
| `:bool` | `BOOLEAN` |
| `:date` | `DATE` for days, otherwise `TIMESTAMP` |
| `:any` of large integers | `HUGEINT` |
| only `nil` | `VARCHAR` |

An `:any` column of anything else has no SQL type, so it's an error. A number of more than 38 digits is an error too.

Coming back, the types aren't always the ones you sent. A `HUGEINT`, such as the sum of a `BIGINT` column, is an `:int`
column if every value fits 64 bits. A time of day comes back as an `:any` column.

## What runs where

`duck/sql` runs the whole query in DuckDB, which can use several cores. The `f/` verbs run in Lispish on one thread, on
the arrays the frame already has.

`duck/scan-parquet` is different. DuckDB reads the file, but only the columns the plan asks for. The plan's filters and
summaries run in Lispish, so every row of those columns is read into frames first. To filter inside DuckDB, write the
`where` in a `duck/sql` query on the file.

`duck/write-parquet` copies the data into a DuckDB table and writes the file from there. `duck/write-arrow` and
`duck/read-arrow` use only the Arrow package.

## When to use it

Use the `f/` verbs for filtering, adding columns and grouping frames you already have. There's no copy to pay for.

Use `duck/sql` when you want SQL, such as window functions. A query on a Parquet file also filters inside DuckDB, so
only its result becomes a frame. [Benchmarks](frames-benchmarks.md#against-duckdb) has
timings for both.
