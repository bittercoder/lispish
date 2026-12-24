# Data frame benchmarks

These are timings of the [`f/` verbs](data-frames.md), including where they're slow. All were measured on 25 December
2026 on one machine, so compare them with each other rather than with yours.

| | |
|---|---|
| Machine | Apple M1 Pro, 10 cores, 32 GB |
| System | macOS 15.7.3 |
| .NET | 11.0.1, Arm64 |
| Tool | BenchmarkDotNet 0.15.8, `--job short --inProcess` |
| Load average | from about 11 falling to 3, with other programs open |

A short job takes only three measurements, on a machine that was also doing other work. Treat a difference of less than
half as much again as noise.

## Column expressions

Each row is one call on a frame of 1,000,000 rows. *Before* is the build just before column expressions got their
[vector loops](frames-kernels.md#several-values-at-a-time). That change also removed overheads around the loops, so not
all of the difference is SIMD.

| Expression | Before | Now | Now, without SIMD |
|---|--:|--:|--:|
| int `+` int | 1.7 ms | 0.57 ms | 0.82 ms |
| double `*` double | 7.5 ms | 0.60 ms | 0.71 ms |
| int `>` constant | 3.0 ms | 0.27 ms | 0.59 ms |
| `(/ (- x y) (+ y 1.0))` | 24 ms | 1.7 ms | 2.1 ms |
| decimal `*` decimal | 11 ms | 6.0 ms | 6.1 ms |
| `if` between two columns | 128 ms | 5.2 ms | 13 ms |
| `f/where`, 10 columns, half kept | 25 ms | 11 ms | 16 ms |
| sum of ints | 4.2 ms | 0.47 ms | 0.89 ms |
| sum of doubles | 4.3 ms | 1.2 ms | 1.2 ms |
| group by int, 100 groups | 16 ms | 9.0 ms | 9.4 ms |
| group by string, 100 groups | 31 ms | 19 ms | 16 ms |

`f/where` costs far more than the comparison in it, because it copies every column.

### Functions of numbers

Each row is one `f/with` on 1,000,000 rows, with no missing values. *Each row* is the same build with the
[kernel](frames-kernels.md) turned off, which calls the function once for each row. `:i` and `:j` are ints and `:x` is
doubles. The load average was about 7.

| Expression | Each row | Kernel |
|---|--:|--:|
| `(inc :i)` | 334 ms | 0.65 ms |
| `(dec :x)` | 377 ms | 0.38 ms |
| `(abs :i)` | 448 ms | 0.59 ms |
| `(abs :x)` | 659 ms | 0.43 ms |
| `(quot :i :j)` | 1,649 ms | 2.2 ms |
| `(rem :i :j)` | 2,038 ms | 2.5 ms |
| `(mod :i :j)` | 3,582 ms | 7.4 ms |
| `(min :i :j)` | 6,723 ms | 1.1 ms |
| `(max :x 0.0)` | 7,037 ms | 1.0 ms |
| `(min :i :x)`, ints with doubles | 7,079 ms | 25 ms |
| `(zero? :i)` | 180 ms | 0.21 ms |
| `(even? :i)` | 2,258 ms | 0.73 ms |
| `(double :i)` | 180 ms | 1.0 ms |
| `(int :x)` | 53 ms | 1.1 ms |

### Without SIMD

The last column has `DOTNET_EnableHWIntrinsic=0`, which also slows parts of .NET that aren't frame code. Grouping has no
vector loops, so its two columns differ only by noise. At 10,000,000 rows, `if` took 46 ms with SIMD and 131 ms without.

## Calls for each row

An expression [with no kernel](frames-kernels.md#which-expressions-have-a-kernel) calls a function for every row. Here
that's hundreds of times slower or more. The load average fell from 6 to 3 during these.

| `f/with` on 1,000,000 rows | Time | Allocated |
|---|--:|--:|
| `(+ :i 1)`, a kernel | 0.52 ms | 8 MB |
| `(next :i)`, your own function | 293 ms | 332 MB |
| `(.ToUpper :s)`, a .NET member | 850 ms | 1,015 MB |
| `(str :i)`, a function with no kernel | 8,891 ms | 10,411 MB |

## Reading and joining

| On 1,000,000 rows | Time | Allocated |
|---|--:|--:|
| `f/read` of a CSV file, 4 columns | 653 ms | 245 MB |
| `f/join` with a table of 100 keys | 24 ms | 66 MB |

Reading CSV is the slow step in many programs. [Every field becomes a string](frames-storage.md#where-values-are-created)
before it's parsed.

## Against DuckDB

The same work on a frame of four columns, done by `f/` verbs and by [`duck/sql`](frames-duckdb.md). DuckDB ran with its
default settings.

| Call | 100,000 rows | 1,000,000 rows |
|---|--:|--:|
| `duck/sql` with no table | 11 ms | 12 ms |
| `duck/sql`, hand over the table, count it | 30 ms | 152 ms |
| group by, `f/` | 0.88 ms | 8.6 ms |
| group by, SQL | 33 ms | 153 ms |
| filter, `f/` | 0.59 ms | 5.5 ms |
| filter, SQL | 39 ms | 232 ms |
| join, `f/` | 2.7 ms | 25 ms |
| join, SQL | 55 ms | 386 ms |

For data already in a frame, the `f/` verbs were faster every time. [Each `duck/sql` call](frames-duckdb-internals.md)
opens a database and copies the table in, then copies the result out.

The SQL group by takes about as long as the hand-over alone. The filter and join return many rows, and cost more.

These don't measure queries on Parquet files, or queries harder than these.

## Running them

```sh
dotnet run -c Release --project benchmarks/Lispish.Benchmarks -- --filter '*Frame*' --job short --inProcess
```

`--inProcess` is needed on .NET 11. Add `DOTNET_EnableHWIntrinsic=0` in front to run without SIMD.
