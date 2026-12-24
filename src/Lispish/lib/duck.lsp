; SQL, Parquet and Arrow files through DuckDB: (require lispish.duck :as duck). The program loads DuckDB itself, with
; (package "DuckDB.NET.Data.Full" "2.0.1"), which brings Apache.Arrow with it, so nothing else carries them. The work is in
; .NET, which finds the package's types by name.
(module lispish.duck
  (export sql read-parquet scan-parquet write-parquet read-arrow scan-arrow write-arrow))

(define (sql query & arguments)
  "Runs a SQL query with DuckDB and returns the result as a frame: (duck/sql \"select * from sales where units > $min\" {\"sales\" sales} :params {:min 3}). The map after the query names the tables it can read, each a frame or a lazy plan. :params gives the values of the query's parameters, a map for $names or a vector for ? marks, which DuckDB never reads as SQL. Each call starts with an empty database. Needs (package \"DuckDB.NET.Data.Full\" \"2.0.1\")."
  (%duck-sql query arguments))

(define (read-parquet path)
  "A frame from a Parquet file, or from the files that a pattern such as \"logs/*.parquet\" matches. Needs the DuckDB package."
  (%duck-read-parquet path))

(define (scan-parquet path)
  "A lazy plan that reads a Parquet file when it is collected, only the columns it uses and a batch of rows at a time. Needs the DuckDB package."
  (%duck-scan-parquet path))

(define (write-parquet data path)
  "Writes a frame or a lazy plan to a Parquet file and returns the number of rows. A plan is run twice: once to find each column's type, and once to write. The file is replaced only once every row has been written. Needs the DuckDB package."
  (%duck-write-parquet data path))

(define (read-arrow path)
  "A frame from an Arrow IPC file or stream, such as a Feather file, without compression. Needs the Apache.Arrow package, which DuckDB.NET.Data.Full brings."
  (%duck-read-arrow path))

(define (scan-arrow path)
  "A lazy plan that reads an Arrow IPC file a record batch at a time when it is collected. Needs the Apache.Arrow package."
  (%duck-scan-arrow path))

(define (write-arrow data path)
  "Writes a frame or a lazy plan to an Arrow IPC file, as Feather version 2 is, and returns the number of rows. A plan is run twice: once to find each column's type, and once to write. The file is replaced only once every row has been written."
  (%duck-write-arrow data path))
