# Evaluator baseline

Figures for the evaluator before its special forms move from a `switch` to a registry, to compare later versions with.
The programs are in `Evaluation.cs`, and `EvaluatorBenchmarks` in `Program.cs`. Each checks what it gives in its setup,
so one that has stopped working shows as `NA` in the table, with the reason in the log.

## What was measured

- Date: 2026-12-25
- Commit: `a45a3cabe4884354609207f9e910aeb1d25091c3`, whose evaluator is that of `7581d47` on main
- Machine: Apple M1 Pro, 10 cores, 32 GB, macOS 15.7.3
- Runtime: .NET 11.0.1 (SDK 11.0.101), Arm64 RyuJIT, BenchmarkDotNet 0.15.8, in process, Release
- Load: the machine was shared with builds, tests and a virtual machine. The one-minute load average was between 2 and 7
  at the start and end of the runs, on 10 cores.

With the .NET 11 SDK first on the path (BenchmarkDotNet 0.15.8 needs `--inProcess` on .NET 11), from the root of the
repository:

```bash
dotnet run -c Release --project benchmarks/Lispish.Benchmarks -- --filter '*Eval*' --join --inProcess \
  --warmupCount 6 --iterationCount 12 --iterationTime 200
```

It takes about six minutes.

## How much difference is real

The suite was run four times. Each time below is the median of the last three, and the spread is the slowest of those
three over the fastest, less one. The median spread was 4% and the largest 14%.

The first run was about 30% slower than the other three in nearly every benchmark, though the load was no higher than in
the second. The cause is not known. So a stored time is not enough to show a slowdown:

1. Build this baseline's commit and the new one in two worktrees, and run them one after the other in the same session,
   with the same command. Run the same filter for both, as benchmarks in one process affect how each other are compiled.
2. Look at `none` in the special forms and `nothing` in the calls. If they have moved and the change should not have
   touched them, the machine has, and the run is to be done again.
3. Take a difference under 10% to be noise (15% for cold macro expansion). For a smaller one that matters, alternate the
   two at least three times and see whether the new one is slower every time.

Allocations do not depend on the machine's speed. They repeated to the byte in most benchmarks, and within 100 B in cold
macro expansion and 2 KB in start-up and the whole programs, so a change beyond that is real.

The awaited tasks are already complete, so nothing here times the thread pool or a suspended function (`Processes.cs`
does that). Start-up is that of a second or later evaluator in a process, after the core library has been parsed.

## Results

### Function calls (`EvalCallBenchmarks`)

Per evaluation of the call, with a tenth of a turn of the loop around it. `nothing` is that loop with a symbol in place of the call.

| Call | Time (ns) | Spread | Allocated (B) |
|---|---:|---:|---:|
| `apply` | 282 | 1% | 503 |
| `builtin-array` | 139 | 7% | 79 |
| `builtin-binary` | 94.2 | 8% | 31 |
| `closure` | 176 | 10% | 335 |
| `core-count` | 10,416 | 10% | 16,648 |
| `core-map` | 10,109 | 6% | 11,416 |
| `core-nth` | 1,331 | 10% | 1,287 |
| `core-reduce` | 8,292 | 8% | 6,216 |
| `core-some` | 5,540 | 7% | 5,663 |
| `function` | 123 | 8% | 335 |
| `lambda-in-place` | 188 | 9% | 687 |
| `nothing` | 37.6 | 3% | 31 |
| `rest-parameter` | 191 | 3% | 487 |

### Loops (`EvalLoopBenchmarks`)

Per turn.

| Loop | Time (ns) | Spread | Allocated (B) |
|---|---:|---:|---:|
| `deep-recursion` | 297 | 2% | 307 |
| `dotimes` | 421 | 4% | 394 |
| `mutual-tail-call` | 220 | 6% | 333 |
| `self-tail-call` | 211 | 8% | 333 |
| `tail-call-through-forms` | 321 | 5% | 637 |
| `while` | 322 | 3% | 245 |

### Special forms (`EvalFormBenchmarks`)

Per evaluation of the form, with a tenth of a turn of the loop around it. `none` is that loop with a symbol in place of the form. `when-macro` is a cached macro call, to set beside `if`.

| Form | Time (ns) | Spread | Allocated (B) |
|---|---:|---:|---:|
| `and` | 58.4 | 4% | 31 |
| `cast` | 97.5 | 2% | 127 |
| `cond` | 57.2 | 2% | 31 |
| `define` | 72.5 | 1% | 31 |
| `do` | 56.6 | 1% | 31 |
| `if` | 63.1 | 5% | 31 |
| `lambda` | 89.5 | 2% | 367 |
| `lazy-seq` | 70.4 | 4% | 279 |
| `let` | 101 | 4% | 335 |
| `none` | 36.7 | 5% | 31 |
| `or` | 52.5 | 6% | 31 |
| `quasiquote` | 137 | 3% | 423 |
| `quote` | 42.2 | 2% | 31 |
| `set!` | 79.0 | 4% | 63 |
| `try` | 126 | 3% | 287 |
| `typeof` | 69.1 | 3% | 95 |
| `when-macro` | 128 | 4% | 31 |

### Awaiting (`EvalAsyncBenchmarks`)

Per evaluation of the form in an async function, with a tenth of a turn of the loop around it. The awaited task is already complete.

| Form | Time (ns) | Spread | Allocated (B) |
|---|---:|---:|---:|
| `and` | 565 | 3% | 447 |
| `async-call` | 703 | 3% | 783 |
| `await` | 398 | 4% | 335 |
| `cond` | 574 | 1% | 447 |
| `do` | 646 | 2% | 479 |
| `if` | 556 | 1% | 447 |
| `let` | 672 | 5% | 783 |
| `no-await` | 221 | 0% | 151 |
| `or` | 537 | 2% | 407 |
| `try` | 783 | 3% | 799 |

### Macro expansion, cold (`EvalMacroBenchmarks.Cold`)

Per call, expanded every time.

| Macro | Time (ns) | Spread | Allocated (B) |
|---|---:|---:|---:|
| `dotimes` | 16,968 | 9% | 14,429 |
| `thread-three-steps` | 15,428 | 8% | 9,538 |
| `user-quasiquote` | 3,795 | 14% | 2,562 |
| `when` | 3,024 | 4% | 2,220 |

### Macro expansion, cached (`EvalMacroBenchmarks.Cached`)

Per call, expanded once beforehand.

| Macro | Time (ns) | Spread | Allocated (B) |
|---|---:|---:|---:|
| `dotimes` | 961 | 4% | 2,080 |
| `thread-three-steps` | 823 | 4% | 648 |
| `user-quasiquote` | 249 | 5% | 160 |
| `when` | 280 | 7% | 224 |

### Start-up (`EvalStartupBenchmarks`)

Making an evaluator and disposing of it, and the same with a small program run.

| Benchmark | Time (µs) | Spread | Allocated (B) |
|---|---:|---:|---:|
| `New` | 2,108 | 6% | 2,399,998 |
| `NewAndRun` | 2,186 | 8% | 2,482,749 |

### Whole programs (`EvaluatorBenchmarks`, in Program.cs)

Per program.

| Program | Time (µs) | Spread | Allocated (B) |
|---|---:|---:|---:|
| `Fib22` | 16,087 | 4% | 17,424,596 |
| `TailLoopIntegers` | 31,475 | 2% | 37,568,992 |
| `TailLoopDoubles` | 35,096 | 3% | 37,568,992 |
| `LazyPipeline` | 1,619 | 3% | 4,194,769 |
| `GenericDispatch` | 20,203 | 1% | 24,765,782 |
| `MacroLoop` | 38,470 | 1% | 34,369,604 |
| `NewMacroCall` | 3.3 | 4% | 2,293 |
| `NewEvaluator` | 2,104 | 1% | 2,400,652 |
