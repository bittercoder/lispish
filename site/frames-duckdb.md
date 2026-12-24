# SQL, Parquet and Arrow

`lispish.duck` queries [frames](data-frames.md) with SQL, and reads and writes Parquet and Arrow files. It uses
[DuckDB](https://duckdb.org/), which you load as a package.

```lisp no-run
(package "DuckDB.NET.Data.Full" "2.0.1")
(require lispish.frames :as f)
(require lispish.duck :as duck)

(define sales (f/columns :region #("north" "south" "north") :units #(3 5 7)))
(duck/sql "select region, sum(units) as units from sales group by region order by region"
          {"sales" sales})
(f/to-csv (duck/sql "select count(*) as n from sales" {"sales" sales}))
;=> "n\n3\n"
```

The first run downloads the package, which has DuckDB for Windows, macOS and Linux, on x64 and arm64. There's no build
for Alpine Linux. The package brings Apache Arrow with it. `lispish.duck` doesn't work [in the browser](browser.md).

## Queries

The map after the query names the tables that the query can read. Each is a frame or a [lazy plan](frames-lazy.md).
The result is a frame.

Pass values with `:params`, as a map for `$names` or a vector for `?` marks. DuckDB never reads a parameter as SQL, so
don't build a query by joining strings.

```lisp no-run
(package "DuckDB.NET.Data.Full" "2.0.1")
(require lispish.frames :as f)
(require lispish.duck :as duck)
(define people (f/columns :name #("ann" "bob") :age #(41 17)))

(define (older-than age)
  (duck/sql "select name from people where age > $age" {"people" people} :params {:age age}))

(f/column (older-than 18) :name)
;=> #("ann")
(f/column (duck/sql "select ? as name" :params #("x'; drop table people; --")) :name)
;=> #("x'; drop table people; --")
```

Each call starts with an empty database in memory, so a table that one query creates is gone for the next. A query can
also read and write files itself, as `select * from 'sales.csv'` does. Don't run SQL that someone else gave you.

A result can hold numbers, strings, bools, dates and times. A UUID is returned as a string. For a list, a struct or a
blob, use `CAST(x AS VARCHAR)` in the query.

A time of day with no date can't be written to Parquet or Arrow, so cast that too before you write it. DuckDB ignores
the case of names, so it can't take a frame that has both `:total` and `:Total`.

## Parquet and Arrow files

`duck/read-parquet` and `duck/read-arrow` return a frame. `duck/write-parquet` and `duck/write-arrow` write a frame or
a plan, and return the number of rows.

```lisp no-run
(package "DuckDB.NET.Data.Full" "2.0.1")
(require lispish.frames :as f)
(require lispish.duck :as duck)
(define sales (f/columns :product #("apple" "pear" "fig") :units #(3 0 5)))

(duck/write-parquet sales "sales.parquet")
;=> 3
(= (duck/read-parquet "sales.parquet") sales)
;=> true
(duck/write-arrow sales "sales.arrow")
;=> 3
```

`duck/read-parquet` also takes a pattern, such as `"logs/*.parquet"`. The files need columns of the same types. A file with exactly the name you give, such as `data[1].parquet`,
is read as that one file.

Arrow files are the IPC file or stream format, which includes Feather version 2. Compressed files can't be read. pandas
and pyarrow compress Feather files unless you pass `compression="uncompressed"`.

A date with a time is written to the microsecond, so .NET's last digit is lost.

## Large files

`duck/scan-parquet` and `duck/scan-arrow` return a lazy plan. It reads only the columns that the plan uses, and
[`f/sink`](frames-streaming.md) reads it a batch at a time.

```lisp no-run
(package "DuckDB.NET.Data.Full" "2.0.1")
(require lispish.frames :as f)
(require lispish.duck :as duck)
(duck/write-parquet (f/columns :product #("apple" "pear" "fig") :units #(3 0 5) :price #(2 3 4))
                    "sales.parquet")

(-> (duck/scan-parquet "sales.parquet")
    (f/where (> :units 0))
    (f/select :product)
    (f/explain)
    (f/sink "sold.csv"))
;out> scan parquet "sales.parquet", reading 2 of 3 columns: :product :units
;out> where (> :units 0)
;out> select :product
;=> 2
```

`duck/write-parquet` and `duck/write-arrow` run a plan twice: once to find each column's type, and once to write. Keep
side effects such as printing out of its expressions. `duck/write-arrow` then holds one batch at a time.
`duck/write-parquet` and `duck/sql` copy all of a plan's rows into DuckDB first.

A file is replaced only after every row is written, so a plan can write over the file it reads.
