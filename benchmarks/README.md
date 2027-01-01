# Where the time goes

Stage S1 of the speed work: real programs measured, to decide what S2 and S3 do. Three parts of S2 are done: the
needless allocations are gone and the release workflow builds ReadyToRun, scopes were made smaller, and calling a .NET
member again was made cheaper. `Lispish.Benchmarks/evaluator-baseline.md` has the older
figures for single forms.

The programs have declared their types since 2027-01-01, which are checked as they run. The web app does too. Don't
compare their times with the figures below.

## Conditions

- 2026-12-27, Apple M1 Pro (10 cores, 32 GB), macOS 15.7.3, .NET 11.0.1 Arm64, Release. S1 measured `956d9915`, and the "after" figures are from the first part of S2.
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

# An experiment behind the estimates below. Apply it, build, run, and take it out again.
git apply benchmarks/spikes/no-thread-statics.patch
```

Don't take CPU attribution from `dotnet-trace`. Its sampler stops a thread only where the runtime can suspend it, and it
put 80% of `loop-async` in `DotNet.StaticType`. The system sampler, which `sample.py` reads, gives that method 1%.

## Programs

Times are medians after the first part of S2. Allocation is shown before it (`956d9915`) and after. A later session ran
`fib` in 14 to 18 ms, so allow 30% between sessions.

| Program | What it is | Time | CPU | Allocated before | After | GC pause |
|---|---|---:|---:|---:|---:|---:|
| `fib` | 57,000 calls | 18 ms | 18 ms | 17 MB | 17 MB | 2% |
| `fib-await-once` | `fib` called from an async function | 14 ms | 14 ms | 17 MB | 17 MB | 2% |
| `fib-async` | `fib` with every call awaited | 45 ms | 46 ms | 53 MB | 33 MB | 5% |
| `loop` | 100,000 turns of `while`, `let`, `set!` | 80 ms | 80 ms | 93 MB | 87 MB | 2% |
| `loop-async` | the same with an await each turn | 151 ms | 153 ms | 199 MB | 98 MB | 1% |
| `collections` | `map`, `filter`, `reduce`, maps over 1,000 items | 25 ms | 27 ms | 35 MB | 32 MB | 8% |
| `domain` | records, unions and `match`, 10,000 items | 40 ms | 40 ms | 71 MB | 66 MB | 3% |
| `interop` | at least 20,000 .NET calls | 13 ms | 14 ms | 24 MB | 17 MB | 3% |
| `frames` | 20 reports over a 3,000-row frame | 1.0 ms | 1.0 ms | 2 MB | 2 MB | 4% |
| `channels` | 10,000 values through an unbuffered channel | 43 ms | 200 ms | 56 MB | 39 MB | 4% |
| `processes` | 100 processes, 10,000 messages | 71 ms | 287 ms | 141 MB | 131 MB | 26% |
| `yield` | 10,000 awaits that suspend | 99 ms | 243 ms | 76 MB | 64 MB | 30% |

- A call cost about 300 B: a scope, its array of names, its array of values and the argument array. It now costs a scope
  of about 100 B and the argument array (see Smaller scopes).
- Async code takes about 1.9 to 2.5 times the time of the same sync code, and allocates 1.1 to 1.9 times as much.
  Only the code with the awaits pays: `fib-await-once` is no slower than `fib`.
- Where CPU is well above the time, thread pool threads are spinning. With
  `DOTNET_ThreadPool_UnfairSemaphoreSpinLimit=0`, `channels` used 73 ms of CPU in place of 211, and took 58 ms in place
  of 46.
- `DOTNET_GCgen0size=0x4000000` (64 MB) took `processes` from 77 to 55 ms, with GC pauses down from 31% to 6%. It did
  nothing clear for `channels` or `yield`.

## Smaller scopes

The second part of S2. A scope is one object of about 100 B. A call's scope is given its function's parameter names and
the argument array, so it has no arrays of its own, and a lone binding, such as each one `let` makes, is held in two
fields. Variables are still found by name, walking out through the scopes, so `def` at any depth, macros, the debugger
and threads see what they did before.

Both builds measured in one session, alternating five times, with the load average going from 9 to 5. Times are the
medians of the five.

| Program | Time before | After | Allocated before | After |
|---|---:|---:|---:|---:|
| `fib` | 14.1 ms | 12.9 ms | 17 MB | 7 MB |
| `fib-await-once` | 14.4 ms | 13.1 ms | 17 MB | 7 MB |
| `fib-async` | 47 ms | 45 ms | 33 MB | 24 MB |
| `loop` | 81 ms | 78 ms | 87 MB | 47 MB |
| `loop-async` | 159 ms | 149 ms | 98 MB | 59 MB |
| `domain` | 40 ms | 36 ms | 66 MB | 39 MB |
| `collections` | 25 ms | 24 ms | 32 MB | 24 MB |
| `processes` | 74 ms | 64 ms | 129 MB | 85 MB |
| `channels` | 42 ms | 40 ms | 39 MB | 34 MB |

`interop`, `frames` and `yield` changed by no more than the noise. Allocation fell by about what was estimated, and time
by much less: 4 to 11% on call- and loop-heavy code, where 20 to 35% was estimated. Most of the allocation that went was
cheap to collect.

Not done:

- Finding each variable's place before the code runs. A macro, or a `def` in a branch or a default, can add a name to
  a scope as it runs, so a place found ahead would need a proof or a check at each use.
- Skipping the walk to reach the language's own names. A trial that skipped it without any check took `loop` from 76 to
  69 ms, and did little for `fib` and `domain`. Doing it safely means knowing that no scope anywhere has bound the name.
- One scope for all the names of a `let`. A function made by one value must not see the names after it.

## .NET calls

The third part of S2. The members of a type were already kept, and so was the overload chosen for a group of methods and
the kinds of the arguments. A profile showed that what remained was the work around them, so no cache was added:

- A method that is the only one of its name, such as `.Add` on a list or `BigInteger:Divide`, was never kept, and each
  call built the lists that choosing among several takes. It is now matched by itself.
- Finding a kept choice hashed every overload, 27 of them for `StringBuilder.Append`. Now only the first is hashed.
- Each parameter's type was asked of reflection at each call. It is read once for each method.
- A call through reflection made a closure.

Both builds measured in one session, alternating five times, with the load average going from 11 to 4. Times are the
medians of the five.

| Program | Time before | After | Allocated before | After |
|---|---:|---:|---:|---:|
| `interop` | 13.1 ms | 9.7 ms | 16 MB | 10 MB |
| `collections` | 23.0 ms | 20.4 ms | 24 MB | 21 MB |
| `domain` | 36 ms | 32 ms | 39 MB | 32 MB |

The times of `interop` and `collections` were within 0.8 ms of their medians in every run. Two runs of `domain`, one of
each build, took 10 ms longer than the rest. `fib`, `loop`, `frames`, `channels` and the async ones allocate the same and
changed by no more than the noise, in an earlier session with a load of 9 to 65.

A call to the only method of its name allocates about 600 B, from 1,400 B, and a call chosen among several about 110 B
less (`DotNetCallAllocationTests`).

A cache at the call site would now gain little: finding the kept choice is about 3% of the samples of `interop`. Left in
those programs:

- A call with a list or a function as an argument is chosen afresh each time, with generic type inference. That is
  `System.String:Join` of a sequence in `collections`, and every LINQ method given a lambda.
- The extension methods of a name are gathered from the imported namespaces at each call.

## Startup

The release workflow builds ReadyToRun since the first part of S2 (`-p:LispishReadyToRun=true`). No release has been
published that way yet.

| | JIT | ReadyToRun |
|---|---:|---:|
| `lispish --version` | 31 ms | 30 ms |
| `lispish hello.lsp` | 164 ms | 94 ms |
| `lispish test`, 1 file | 265 ms | 172 ms |
| `lispish test`, 10 files | 342 ms | 244 ms |
| `lispish-web hello.lsp` | 285 ms | 210 ms |
| `lispish-web`, `lispish new web` to its first answer | 1,294 ms | 708 ms |

Medians of 11 to 25 runs of `dotnet publish` output on osx-arm64. The two `lispish test` rows are from S1.

| Size | JIT | ReadyToRun |
|---|---:|---:|
| `lispish` package for one platform | 1.5 MB | 3.5 to 3.7 MB |
| `lispish-web` package for one platform | 18 MB | 43 to 46 MB |
| `lispish`, unpacked | 3.9 MB | 8.1 to 8.9 MB |
| `lispish-web`, unpacked | 49 MB | 106 to 115 MB |

The first evaluator of a process takes about 130 ms: 37 ms to read and parse `lib/core` (6.5 MB allocated) and 91 ms to
evaluate it, of which 71 ms is the JIT. A later one takes 8 to 14 ms and 2.4 MB, which is what `lispish test` pays for
each test file.

Inside a web process (`--web-startup`, so these add to more than the table): the web evaluator 280 ms, evaluating the
app 80 ms, starting the server 220 ms, **the first request 850 ms, about 80% of it JIT** while Wolverine compiles the
endpoints. The next route takes 25 ms.

## Web requests

`ab -k -c 8`, server figures only. `/none` is a 404, which runs no Lispish. CPU and requests per second vary by 30% or
more from run to run here, so compare allocation.

| Route | Allocated before | After | CPU per request | Requests/s |
|---|---:|---:|---:|---:|
| `/none` | 2.4 KB | 2.4 KB | 107 µs | 61,000 |
| `/hello/{name}` | 18 KB | 15 KB | 190 to 230 µs | 30,000 to 36,000 |
| `/todos/50` (filters 100 items) | 74 KB | 45 KB | 260 µs | 16,000 to 17,000 |
| `/summary` | 207 KB | 134 KB | 300 µs | 14,000 to 16,000 |

Under load, most CPU samples are in sockets, ASP.NET Core and waiting threads. In S1, `Eval` and `TryLookup` together
were under 10% of samples by nearest Lispish method. What Lispish adds is mostly allocation.

## By mechanism, on the sync path

This section was measured in S1, before the allocations were removed, so its shares have moved since.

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

In order. "Estimated" means worked out from the profile.

1. **Stop allocating where nothing needs it.** Done. These allocated at every use: the lambda in `EvalAsync`, the one
   in `let`'s `NameAt`, the imports string of `.Member`, closures in `DotChain`, alias expansion, member lookup and
   `UseMember`, and the name and closures of a `Type:Member` read. None of them needed a cache of values: the imports in
   scope are one interned `ImportSet`, and the rest pass their state to the lambda. `DotNetMemberCacheTests` checks
   that naming a member again allocates nothing. `fib-async` allocates 37% less, `loop-async` 51%, `channels` 29%,
   `interop` 29% and web `/todos/50` 40%.
2. **Resolve variables ahead, with a scope as one object of slots.** The scopes are done (see Smaller scopes):
   13 to 57% less allocation in the programs that changed, but only 4 to 11% less time in call- and loop-heavy code. Variables are not resolved ahead,
   so lookup, 9 to 38% of CPU in S1, is much as it was.
3. **Cache at the call site.** The .NET half is done without one (see .NET calls): 26% less time in `interop`, where 20
   to 40% was estimated, and 11% in `collections`. Keeping whether a head is a form, a chain or a function, the 5% of
   checks in `fib`, is not done, and is estimated at about 5%. A cache must still notice a name being redefined.
4. **One node tree for sync and async.** It is what items 2 and 3 would hang on, and it keeps them from being written
   twice. By itself the evidence for a gain is weak: after item 1, async `fib` is still about 2.5 times sync `fib`, and much of
   that is `ValueTask` state machines, which a tree does not remove. `Awaits` lookups are 2% of `loop-async`. Code that
   runs once pays to build the tree (`evaluator-baseline.md`), and startup runs a lot of code once, so measure
   `--startup` with it.

Not worth doing: moving `_depth` and `_nestedExpansions` off `[ThreadStatic]`. `spikes/no-thread-statics.patch`, which
simply shares them, gave 0 to 3%, although thread-static access shows as 8 to 10% of samples.

Done outside this list, and larger than any of it for short-lived programs: the release workflow builds ReadyToRun (the tables under
Startup). The images and the tools use one package for each platform. `lispish.any` and `lispish-web.any` hold IL, for
platforms that have none.

## What types cost

`--types [functions]` times a call of a function with a typed parameter beside the same call without one, then check and
completion in a file of that many typed functions. These are the figures to compare changes to the type code with.

```bash
$B --types                          # 1,000 functions
$B --types 250
```

Measured on `54a61087`, 2027-01-01, Apple M1 Pro, .NET 11.0.1 Arm64, Release, with a load average of about 13. Times are
medians of 15 runs; allocation is for one call, one check or one completion.

| Call of `(f v)` in a loop | Time | Allocated |
|---|---:|---:|
| no type | 388 ns | 312 B |
| `Integer` | 455 ns | 576 B |
| `(or String Integer nil)` | 542 ns | 832 B |
| a record | 438 ns | 504 B |
| a union | 671 ns | 736 B |
| `(Vector Integer)`, the same 1,000 items each time | 491 ns | 600 B |

Since then a definition is looked up by name, a type question reads only the functions it needs, and diagnostics wait
until nothing more has arrived. `--types` now times completion and diagnostics separately, after an edit of a server that
has nothing left to do, for a name and for a key of a record, whose type has to be worked out. Before and after on the
same machine on 2027-01-01, with a load average of 7 to 50, medians of three runs:

| File of typed functions | 100 | 300 | 1,000 |
|---|---:|---:|---:|
| type pass of one check | 10 to 9 ms | 23 to 23 ms | 96 to 44 ms |
| check | 41 to 28 ms | 122 to 75 ms | 331 to 144 ms |
| completion of a name after an edit | 24 to 8 ms | 66 to 16 ms | 344 to 53 ms |
| completion of a key after an edit | 11 to 9 ms | 29 to 25 ms | 113 to 89 ms |

The diagnostics row of `--types` is timed from the edit, so it includes the completion and the 25 ms that the server
waits. The key's edit does not parse, so its diagnostics are the parse error alone.

The figures of `54a61087`:

| File of typed functions | 250 | 1,000 |
|---|---:|---:|
| check | 67 ms, 25 MB | 448 ms, 93 MB |
| completion just after an edit | 58 ms, 33 MB | 387 ms, 131 MB |

## S3 (emitting IL)

Not justified now.

- A web request spends little of its CPU in the evaluator.
- Startup is mostly JIT compiling, and emitted code adds to that.
- The sync costs found are lookup, scope allocation and repeated member resolution, which a resolved tree can remove.
- `Eval`'s own 27 to 56% is the most that IL could take on compute code beyond that. Measure it again after items 2 and 3.

## Not measured

- Times on Linux, x64 and .NET 10, server GC, and a quiet machine.
- Startup of the ReadyToRun builds anywhere but osx-arm64.
- The Windows packages. They build, but none has been run.
- Retained heap and working set (`--process-cost` covers suspended processes).
- Awaits of real I/O, more than 8 concurrent requests, and routes with request bodies.
- `require` of many files and packages, `lispish test` of a web project, and the language server or debugger.
- Large frames and DuckDB (`Frames.cs` covers frame expressions).
- Where `Eval`'s self time goes inside the method.
