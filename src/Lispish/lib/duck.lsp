; SQL, Parquet and Arrow files through DuckDB: (require lispish.duck :as duck). The program loads DuckDB itself, with
; (package "DuckDB.NET.Data.Full" "2.0.1"), which brings Apache.Arrow with it, so nothing else carries them. The work is in
; .NET, which finds the package's types by name.
(module lispish.duck
  (export sql read-parquet scan-parquet write-parquet read-arrow scan-arrow write-arrow))

(defn sql
  "Runs a SQL query with DuckDB and returns the result as a frame: (duck/sql \"select * from sales where units > $min\" {\"sales\" sales} :params {:min 3}). The map after the query names the tables it can read, each a frame or a lazy plan. :params gives the values of the query's parameters, a map for $names or a vector for ? marks, which DuckDB never reads as SQL. Each call starts with an empty database. Needs (package \"DuckDB.NET.Data.Full\" \"2.0.1\")."
  [query & arguments] :returns Frame
  (%assume Frame (%duck-sql query arguments)))

(defn read-parquet
  "A frame from a Parquet file, or from the files that a pattern such as \"logs/*.parquet\" matches. Needs the DuckDB package."
  [path] :returns Frame
  (%assume Frame (%duck-read-parquet path)))

(defn scan-parquet
  "A lazy plan that reads a Parquet file when it is collected, only the columns it uses and a batch of rows at a time. Needs the DuckDB package."
  [path] :returns Plan
  (%assume Plan (%duck-scan-parquet path)))

(defn write-parquet
  "Writes a frame or a lazy plan to a Parquet file and returns the number of rows. A plan is run twice: once to find each column's type, and once to write. The file is replaced only once every row has been written. Needs the DuckDB package."
  [data path] :returns Integer
  (%assume Integer (%duck-write-parquet data path)))

(defn read-arrow
  "A frame from an Arrow IPC file or stream, such as a Feather file, without compression. Needs the Apache.Arrow package, which DuckDB.NET.Data.Full brings."
  [path] :returns Frame
  (%assume Frame (%duck-read-arrow path)))

(defn scan-arrow
  "A lazy plan that reads an Arrow IPC file a record batch at a time when it is collected. Needs the Apache.Arrow package."
  [path] :returns Plan
  (%assume Plan (%duck-scan-arrow path)))

(defn write-arrow
  "Writes a frame or a lazy plan to an Arrow IPC file, as Feather version 2 is, and returns the number of rows. A plan is run twice: once to find each column's type, and once to write. The file is replaced only once every row has been written."
  [data path] :returns Integer
  (%assume Integer (%duck-write-arrow data path)))
