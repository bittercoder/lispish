# Evaluator baseline

For whole programs, startup, web requests and profiles, see [`../README.md`](../README.md).

Figures for the evaluator before its special forms move from a `switch` to a registry, to compare later versions with.
The programs are in `Evaluation.cs`, and `EvaluatorBenchmarks` in `Program.cs`. Each checks what it gives in its setup,
so one that has stopped working shows as `NA` in the table, with the reason in the log.

## What was measured

- Date: 2026-12-25
- Commit: `03ec1b7484866cb6419bc6dc37c211df40b0cbee`, whose evaluator is that of `f0cb60c` on main
- Machine: Apple M1 Pro, 10 cores, 32 GB, macOS 15.7.3
- Runtime: .NET 11.0.1 (SDK 11.0.101), Arm64 RyuJIT, BenchmarkDotNet 0.15.8, in process, Release
- Load: **the machine was not quiet.** Other builds, test suites, benchmarks and a virtual machine were running. The
  one-minute load average, on 10 cores, was sampled every 20 seconds and went from 3 to 17 in the first run, 6 to 26 in
  the second and 3 to 33 in the third. Record these again on an idle machine if the figures themselves matter.

With the .NET 11 SDK first on the path (BenchmarkDotNet 0.15.8 needs `--inProcess` on .NET 11), from the root of the
repository:

```bash
dotnet run -c Release --project benchmarks/Lispish.Benchmarks -- --filter '*Eval*' --join --inProcess \
  --warmupCount 6 --iterationCount 12 --iterationTime 200
```

It takes about six minutes.

## How much difference is real

The suite was run three times. Each time below is the median of the three, and the spread is the slowest over the
fastest, less one. The median spread was 5% and the largest 17% (tail calls, in the loops). Most special forms were
within 2%.

An earlier set of four runs had one that was about 30% slower than the others in nearly every benchmark, though the load
was no higher than in another of them. The cause is not known. So a stored time is not enough to show a slowdown:

1. Build this baseline's commit and the new one in two worktrees, and run them one after the other in the same session,
   with the same command. Run the same filter for both, as benchmarks in one process affect how each other are compiled.
2. Look at `none` in the special forms and `nothing` in the calls. If they have moved and the change should not have
   touched them, the machine has, and the run is to be done again.
3. Take a difference to be real only if it is over 10% (20% for loops and cold macro expansion) and also over the spread
   recorded for its row, which is larger for some, such as `quasiquote`. For a smaller one that matters, alternate the
   two at least three times and see whether the new one is slower every time.

Allocations do not depend on the machine's speed. They repeated to the byte in most benchmarks, and within 100 B in cold
macro expansion and 4 KB in start-up and the whole programs, so a change beyond that is real.

The awaited tasks are already complete, so nothing here times the thread pool or a suspended function (`Processes.cs`
does that). Start-up is that of a second or later evaluator in a process, after the core library has been parsed.

## Results

### Function calls (`EvalCallBenchmarks`)

Per evaluation of the call, with a hundredth of a turn of the loop around it. `nothing` is that loop with a symbol in place of the call.

| Call | Time (ns) | Spread | Allocated (B) |
|---|---:|---:|---:|
| `apply` | 264 | 4% | 475 |
| `builtin-array` | 118 | 4% | 51 |
| `builtin-binary` | 73.4 | 3% | 3 |
| `closure` | 159 | 4% | 307 |
| `core-count` | 10,878 | 7% | 16,620 |
| `core-map` | 10,192 | 4% | 11,387 |
| `core-nth` | 1,334 | 0% | 1,259 |
| `core-reduce` | 8,569 | 1% | 6,188 |
| `core-some` | 5,668 | 0% | 5,635 |
| `function` | 102 | 2% | 307 |
| `lambda-in-place` | 169 | 1% | 659 |
| `nothing` | 14.7 | 3% | 3 |
| `rest-parameter` | 174 | 1% | 459 |

### Loops (`EvalLoopBenchmarks`)

Per turn.

| Loop | Time (ns) | Spread | Allocated (B) |
|---|---:|---:|---:|
| `deep-recursion` | 304 | 1% | 307 |
| `dotimes` | 425 | 8% | 394 |
| `mutual-tail-call` | 240 | 17% | 333 |
| `self-tail-call` | 231 | 17% | 333 |
| `tail-call-through-forms` | 331 | 12% | 637 |
| `while` | 330 | 8% | 245 |

### Special forms (`EvalFormBenchmarks`)

Per evaluation of the form, with a hundredth of a turn of the loop around it. `none` is that loop with a symbol in place of the form. `when-macro` is a cached macro call, to set beside `if`.

| Form | Time (ns) | Spread | Allocated (B) |
|---|---:|---:|---:|
| `and` | 36.0 | 2% | 3 |
| `cast` | 76.3 | 2% | 99 |
| `cond` | 35.1 | 1% | 3 |
| `define` | 49.4 | 0% | 3 |
| `do` | 34.2 | 1% | 3 |
| `if` | 41.3 | 1% | 3 |
| `lambda` | 69.2 | 2% | 339 |
| `lazy-seq` | 49.3 | 6% | 251 |
| `let` | 82.5 | 1% | 307 |
| `none` | 14.8 | 2% | 3 |
| `or` | 30.7 | 2% | 3 |
| `quasiquote` | 120 | 16% | 395 |
| `quote` | 19.6 | 4% | 3 |
| `set!` | 54.7 | 4% | 35 |
| `try` | 106 | 4% | 259 |
| `typeof` | 47.0 | 6% | 67 |
| `when-macro` | 110 | 3% | 3 |

### Awaiting (`EvalAsyncBenchmarks`)

Per evaluation of the form in an async function, with a hundredth of a turn of the loop around it. The awaited task is already complete. `none` is that loop with no form and no await, and is what to subtract.

| Form | Time (ns) | Spread | Allocated (B) |
|---|---:|---:|---:|
| `and` | 522 | 6% | 376 |
| `async-call` | 649 | 7% | 712 |
| `await` | 333 | 7% | 264 |
| `cast` | 643 | 3% | 664 |
| `cond` | 510 | 4% | 376 |
| `do` | 580 | 7% | 408 |
| `if` | 506 | 6% | 376 |
| `let` | 621 | 5% | 712 |
| `new` | 1,143 | 8% | 1,424 |
| `no-await` | 155 | 8% | 80 |
| `none` | 79.3 | 8% | 80 |
| `or` | 479 | 6% | 336 |
| `set!` | 599 | 4% | 600 |
| `try` | 745 | 9% | 728 |

### Macro expansion, cold (`EvalMacroBenchmarks.Cold`)

Per call, expanded every time. The times and allocations are from one later run of the macro benchmarks alone, at
`bae67b7`, where the copy of the call keeps its position, under load too (8 to 15). The spreads are those of the three runs
before it.

| Macro | Time (ns) | Spread | Allocated (B) |
|---|---:|---:|---:|
| `dotimes` | 17,499 | 13% | 14,286 |
| `thread-three-steps` | 14,960 | 12% | 9,270 |
| `user-quasiquote` | 3,644 | 15% | 2,359 |
| `when` | 2,976 | 10% | 2,074 |

### Macro expansion, cached (`EvalMacroBenchmarks.Cached`)

Per call, expanded once beforehand.

| Macro | Time (ns) | Spread | Allocated (B) |
|---|---:|---:|---:|
| `dotimes` | 1,022 | 12% | 2,080 |
| `thread-three-steps` | 858 | 4% | 648 |
| `user-quasiquote` | 254 | 6% | 160 |
| `when` | 297 | 9% | 224 |

### Start-up (`EvalStartupBenchmarks`)

Making an evaluator and disposing of it, and the same with a small program run.

| Benchmark | Time (µs) | Spread | Allocated (B) |
|---|---:|---:|---:|
| `New` | 2,209 | 12% | 2,397,697 |
| `NewAndRun` | 2,325 | 7% | 2,480,370 |

### Whole programs (`EvaluatorBenchmarks`, in Program.cs)

Per program.

| Program | Time (µs) | Spread | Allocated (B) |
|---|---:|---:|---:|
| `Fib22` | 16,875 | 5% | 17,424,400 |
| `TailLoopIntegers` | 33,312 | 5% | 37,569,048 |
| `TailLoopDoubles` | 36,291 | 5% | 37,569,688 |
| `LazyPipeline` | 1,648 | 9% | 4,194,772 |
| `GenericDispatch` | 21,098 | 6% | 24,765,901 |
| `MacroLoop` | 38,027 | 1% | 34,369,688 |

## Running from a tree, left to the speed stage

Recorded on 2026-12-26, against `67974c7e`.

`Eval` and the forms run from lists. Running them, and async code, from a tree that can be executed was put off to the
speed stage (S2), where a gain in speed can pay for what it allocates.

What was measured is the least such a tree could cost: each head symbol held a two-field node for its list, and `Eval`
ran the form through it. The node had no child nodes. It was not committed.

| Allocated | Lists | With the node |
|---|---:|---:|
| A host evaluates `(if true 1 2)`, built anew | 304 B | 336 B |
| Cold expansion of `when` | 2,115 B | 2,211 B |
| Cold expansion of `dotimes` | 15,856 B | 16,710 to 16,892 B |
| Parsing a one-function program | 1,608 B | 1,688 B |
| A new evaluator | about 2,453 KB | about 2,464 KB |
| The same list run again | 256 B | 256 B |
| A loop of 1,000 turns | 304,496 B | 304,496 B |

- Code that runs once, such as a new macro expansion, has to build its node. Code that runs again allocates nothing
  more.
- The load average was 100 to 140, so the times say nothing. Suspended processes were not measured.
- Not tried: a node field on `List`, which would add 8 B to every cons cell, and a weak table, which adds a lookup to
  every evaluation.
- Where a tree might gain: a cached macro call looks up two weak tables (`when-macro` is well over twice the time of
  `if` above). This has not been tried.

A tree that only describes a form's parts, kept for each list, was also tried. No async row ran faster for it, and a
cold expansion of `dotimes`, which asks `awaits?`, allocated about 440 B more. It was dropped for `PartWalk`, which
allocates nothing (see `src/Lispish/Forms/README.md`).
