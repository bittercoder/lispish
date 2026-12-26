# Where the time goes

Stage S1 of the speed work: real programs measured, to decide what S2 and S3 do. `Lispish.Benchmarks/evaluator-baseline.md`
has the older figures for single forms.

## Conditions

- 2026-12-27, commit `956d9915`, Apple M1 Pro (10 cores, 32 GB), macOS 15.7.3, .NET 11.0.1 Arm64, Release.
- **The machine was busy**, with a load average from 4 to 80. The times in the program, startup and web tables were taken
  at 4 to 10. Allocation figures repeat almost to the byte, so trust them over times.
- `loop` and `loop-async` have two speeds from process to process (80 or 102 ms, 155 or 190 ms), whatever the change.
  Alternate the builds at least three times before believing a time.

## Commands

With the .NET 11 SDK first on the path, from the root of the repository:

```bash
dotnet build -c Release benchmarks/Lispish.Benchmarks
B=benchmarks/Lispish.Benchmarks/bin/Release/net11.0/osx-arm64/Lispish.Benchmarks

$B --program fib 4                  # any file in benchmarks/programs: time, allocation, GC
$B --startup                        # the first evaluator of a process
$B --web-startup                    # a web program up to its first answer
$B --web 20000 8 [/summary]         # benchmarks/web-app under ab
$B --filter '*ProgramBenchmarks*' --inProcess

# CPU: what a running process is doing (macOS)
python3 benchmarks/sample.py -- $B --program fib 12
python3 benchmarks/sample.py --warm 6 -- $B --web 400000 8 /summary

# Allocation: by type and method
dotnet-trace collect --profile gc-verbose -o fib.nettrace -- $B --program fib 2
dotnet run -c Release --project benchmarks/Lispish.Profile -- fib.nettrace

# The experiments behind the estimates below. Apply one, build, run, and take it out again.
git apply benchmarks/spikes/cheap-allocations.patch
git apply benchmarks/spikes/no-thread-statics.patch
```

Don't take CPU attribution from `dotnet-trace`. Its sampler stops a thread only where the runtime can suspend it, and it
put 80% of `loop-async` in `DotNet.StaticType`. The system sampler, which `sample.py` reads, gives that method 1%.

## Programs

Medians from one pass. A second pass agreed within 3%. A later session ran `fib` in 14 to 15 ms, so allow 30% between
sessions.

| Program | What it is | Time | CPU | Allocated | GC pause |
|---|---|---:|---:|---:|---:|
| `fib` | 57,000 calls | 18 ms | 18 ms | 17 MB | 2% |
| `fib-await-once` | `fib` called from an async function | 14 ms | 14 ms | 17 MB | 2% |
| `fib-async` | `fib` with every call awaited | 55 ms | 56 ms | 53 MB | 6% |
| `loop` | 100,000 turns of `while`, `let`, `set!` | 81 ms | 81 ms | 93 MB | 1% |
| `loop-async` | the same with an await each turn | 186 ms | 188 ms | 199 MB | 2% |
| `collections` | `map`, `filter`, `reduce`, maps over 1,000 items | 25 ms | 29 ms | 35 MB | 8% |
| `domain` | records, unions and `match`, 10,000 items | 41 ms | 41 ms | 71 MB | 3% |
| `interop` | at least 20,000 .NET calls | 16 ms | 16 ms | 24 MB | 3% |
| `frames` | 20 reports over a 3,000-row frame | 0.9 ms | 1.0 ms | 2 MB | 3% |
| `channels` | 10,000 values through an unbuffered channel | 46 ms | 210 ms | 56 MB | 5% |
| `processes` | 100 processes, 10,000 messages | 77 ms | 290 ms | 141 MB | 31% |
| `yield` | 10,000 awaits that suspend | 104 ms | 225 ms | 76 MB | 30% |

- A call costs about 300 B: a scope, its array of names, its array of values and the argument array.
- Async code takes about 2.3 to 3.9 times the time of the same sync code, and allocates 2.1 to 3.1 times as much.
  Only the code with the awaits pays: `fib-await-once` is no slower than `fib`.
- Where CPU is well above the time, thread pool threads are spinning. With
  `DOTNET_ThreadPool_UnfairSemaphoreSpinLimit=0`, `channels` used 73 ms of CPU in place of 211, and took 58 ms in place
  of 46.
- `DOTNET_GCgen0size=0x4000000` (64 MB) took `processes` from 77 to 55 ms, with GC pauses down from 31% to 6%. It did
  nothing clear for `channels` or `yield`.

## Startup

| | JIT (as shipped) | ReadyToRun |
|---|---:|---:|
| `lispish --version` | 34 ms | 29 ms |
| `lispish hello.lsp` | 170 ms | 96 ms |
| `lispish test`, 1 file | 265 ms | 172 ms |
| `lispish test`, 10 files | 342 ms | 244 ms |
| `lispish-web`, `lispish new web` to its first answer | 1,336 ms | 699 ms |

Medians of 9 to 15 runs of `dotnet publish` output. ReadyToRun was
`dotnet publish -r osx-arm64 --self-contained false -p:PublishReadyToRun=true`.

The first evaluator of a process takes about 130 ms: 37 ms to read and parse `lib/core` (6.5 MB allocated) and 91 ms to
evaluate it, of which 71 ms is the JIT. A later one takes 8 to 14 ms and 2.4 MB, which is what `lispish test` pays for
each test file.

Inside a web process (`--web-startup`, so these add to more than the table): the web evaluator 280 ms, evaluating the
app 80 ms, starting the server 220 ms, **the first request 850 ms, about 80% of it JIT** while Wolverine compiles the
endpoints. The next route takes 25 ms.

## Web requests

`ab -k -c 8`, server figures only. `/none` is a 404, which runs no Lispish.

| Route | Allocated per request | CPU per request | Requests/s |
|---|---:|---:|---:|
| `/none` | 2.4 KB | 107 µs | 61,000 |
| `/hello/{name}` | 18 KB | 160 to 220 µs | 31,000 to 37,000 |
| `/todos/{id}` (filters 100 items) | 73 KB | 220 to 270 µs | 16,000 |
| `/summary` | 207 KB | 290 to 330 µs | 13,000 |

Under load, most CPU samples are in sockets, ASP.NET Core and waiting threads. `Eval` and `TryLookup` together are under
10% of samples by nearest Lispish method. What Lispish adds is mostly allocation, and the largest single part of it was a
string that `.Member` builds from the imports at every use (27 to 31% of the sampled allocation).

## By mechanism, on the sync path

Share of CPU samples of running threads, by nearest Lispish method (`sample.py`).

| Mechanism | `fib` | `loop` | `domain` | `collections` |
|---|---:|---:|---:|---:|
| `Eval` itself: dispatch and what is inlined into it | 56% | 32% | 43% | 27% |
| Variable lookup and assignment (`TryLookup`, `Assign`) | 16% | 38% | 13% | 9% |
| Call and `let` setup (`Bind`, `LetForm`, `EnterCall`) | 12% | 9% | 13% | 8% |
| Checks of the head and parts (`MayBeChain`, `WritesAWord`) | 5% | 1% | 1% | 1% |
| .NET member lookup, overload choice, invocation | 2% | 0% | 9% | 21% |
| GC (by leaf, overlaps) | 4% | 5% | 6% | 12% |
| Thread-static access (by leaf, overlaps the rows above) | 9% | 10% | 10% | 8% |

`interop` spends about half its samples in `DotNet.*`, choosing and invoking members at each call.

Allocation on the same programs: scopes and their arrays are 89% of `fib`, 81% of `loop`, about 60% of `domain` and 37%
of `collections`. Boxed integers are 16% of `loop` and under 2% of the others. `let` makes a scope **for each name**, and
those scopes and their arrays are over half of what `loop` allocates.

On the async path, closures that the C# compiler allocates on entry to `EvalAsync`, for one lambda that expands macros,
were 32% of `loop-async`'s allocation and 38% of `fib-async`'s.

## Recommendation for S2

In order. "Measured" means a prototype was run; "estimated" means worked out from the profile.

1. **Stop allocating where nothing needs it.** Small, local changes, with no new design.
   `spikes/cheap-allocations.patch` does four: the lambda in `EvalAsync`, the one in `let`'s `NameAt`, the imports string
   of `.Member`, and a cache of static field and property reads. Measured:

   | | Allocation | Time |
   |---|---:|---:|
   | `loop-async` | -47% | -17% (in two passes of three) |
   | `fib-async` | -37% | -18% |
   | `channels` | -29% | -11% |
   | web `/todos/50` | -22% | within noise |
   | web `/summary` | -18% | within noise |
   | `loop`, `processes` | -6 to -7% | 0 to -10% |

   The patch is a prototype: it has no tests, its imports cache misses when two scopes both import, and its static read
   cache needs a check against aliases and unloaded types. `UseMember` still allocates an iterator and closures at each
   call (about 18% of `/todos/50` after the patch).
2. **Resolve variables ahead, with a scope as one object of slots.** Estimated. It addresses the two largest sync costs:
   lookup (9 to 38% of CPU) and scopes (37 to 89% of allocation). A scope today is the `Environment` and two arrays;
   one object with its values in fields or one array would take a call from about 300 B to 100 B or less. Expect 40 to
   60% less allocation and 20 to 35% less time in call- and loop-heavy code, and little in web requests. Giving one
   `let` one scope is part of this and can be done first, if closures still see only earlier bindings.
3. **Cache at the call site.** Estimated. The .NET member or overload chosen, and whether a head is a form, a chain or a
   function. It addresses `DotNet.*` (half of `interop`, a fifth of `collections`) and the 5% of checks in `fib`.
   Expect 20 to 40% on interop-heavy code and about 5% elsewhere. A cache must still notice a name being redefined and
   an assembly being loaded.
4. **One node tree for sync and async.** It is what items 2 and 3 would hang on, and it keeps them from being written
   twice. By itself the evidence for a gain is weak: after item 1, async `fib` is still about 3 times sync `fib`, and much of
   that is `ValueTask` state machines, which a tree does not remove. `Awaits` lookups are 2% of `loop-async`. Code that
   runs once pays to build the tree (`evaluator-baseline.md`), and startup runs a lot of code once, so measure
   `--startup` with it.

Not worth doing: moving `_depth` and `_nestedExpansions` off `[ThreadStatic]`. `spikes/no-thread-statics.patch`, which
simply shares them, gave 0 to 3%, although thread-static access shows as 8 to 10% of samples.

Outside S2, and larger than any of it for short-lived programs: **ship ReadyToRun builds** (the table under Startup).
The container images are the easy case. A .NET tool package would need one for each runtime identifier, which was not
tried.

## S3 (emitting IL)

Not justified now.

- A web request spends little of its CPU in the evaluator.
- Startup is mostly JIT compiling, and emitted code adds to that.
- The sync costs found are lookup, scope allocation and repeated member resolution, which a resolved tree can remove.
- `Eval`'s own 27 to 56% is the most that IL could take on compute code beyond that. Measure it again after items 2 and 3.

## Not measured

- Linux, x64, .NET 10, server GC, and a quiet machine.
- Retained heap and working set (`--process-cost` covers suspended processes).
- Awaits of real I/O, more than 8 concurrent requests, and routes with request bodies.
- `require` of many files and packages, `lispish test` of a web project, and the language server or debugger.
- Large frames and DuckDB (`Frames.cs` covers frame expressions).
- Where `Eval`'s self time goes inside the method.
