# Async code, processes and disposal

A program that [embeds Lispish](embedding.md) controls how top-level code awaits, how processes run, and when an
`Evaluator` is finished.

## Code that awaits

`Eval` and `EvalAll` block the calling thread while top-level code [awaits](async.md). If your program has only one
thread, or mustn't block it, use `EvalAsync` (one expression) or `EvalAllAsync` (source text). Both return a
`Task<SExprBase>`.

```csharp
using Lispish;

using var evaluator = new Evaluator();
var result = await evaluator.EvalAllAsync("(await (System.Threading.Tasks.Task:Delay 10)) 42");
Console.WriteLine(result.ToSyntax()); // 42
```

These never block on a task, including in the files that the code loads or requires. One limit: `load` or `require`
called inside a function that isn't async, or passed to a function such as `map`, can't be suspended. Loading a file
that awaits at its top level is then an error. Load or require such files at the top level, or in an async function.

Calling an async function returns a `DotNetObject` that holds a `Task<object>`. Its result is a .NET value.

```csharp
using Lispish;

using var evaluator = new Evaluator();
var call = evaluator.EvalAll("(define-async (answer) 42) (answer)");

var answer = await (Task<object>)((DotNetObject)call).Value;
Console.WriteLine($"{answer} {answer.GetType().Name}"); // 42 Int64
```

.NET can't wait for an async function used as a delegate that returns nothing, such as an event handler. An error in
one goes to `UnhandledAsyncError`, which writes it to standard error unless you set it.

```csharp
using Lispish;

using var evaluator = new Evaluator
{
    UnhandledAsyncError = error => Console.Error.WriteLine($"handler failed: {error.Message}")
};

evaluator.EvalAll("""
    (define handler
      (cast System.Action
        (async-lambda () (throw (new System.InvalidOperationException "no")))))
    (.Invoke handler)
    """);

await Task.Delay(100); // give the handler time to fail before the program ends
```

A [flow](flows-running.md#when-a-node-fails) or a [`go` block](async.md#errors-nothing-looks-at) that fails unseen is
passed to `UnseenFailed` as text, which writes it to standard error unless you set it. Call `ReportUnseenFailures()`
before your program ends, or a failure from the last second is lost.

## Processes and sharing

These properties of the `Evaluator` control [processes](processes.md). Set them before the program runs.

| Property | What it controls |
| --- | --- |
| `ProcessThreads` | how many threads run processes; one per core unless set |
| `ProcessCrashed` | called when a process ends with an error; writes to standard error unless set |
| `SharingCheck` | the [sharing check](process-sharing.md#the-sharing-check): `Off`, `Warn` (the default) or `Strict` |
| `SharingWarning` | called with each warning from `Warn`; writes to standard error unless set |

The sharing check covers `spawn`, `spawn-link` and `spawn-monitor`. Setting `ProcessThreads` after a process has
started throws `InvalidOperationException`.

```csharp
using Lispish;

using var evaluator = new Evaluator
{
    SharingCheck = SharingCheck.Strict,
    SharingWarning = message => Console.Error.WriteLine(message)
};
```

## Disposing of an evaluator

Dispose of an `Evaluator` when you're finished with it. If you don't, it may never be freed, because .NET keeps the
methods of its classes and its event handlers as long as the process runs.

```csharp
using Lispish;

using var evaluator = new Evaluator();
evaluator.EvalAll("(defclass Greeter (static Hello () string \"hello\"))");
```

Disposing it:

- ends its processes, and it runs no more code. `EvalAll`, `Call` and the like throw `ObjectDisposedException`.
  Code that another thread is already running isn't interrupted.
- removes the handlers that `add!` gave to events.
- disconnects its delegates and class methods. Calling one throws `ObjectDisposedException`. One that returns
  nothing does nothing instead, because nothing would catch what a timer or event handler threw.
- unloads the .NET types it made, once your program holds no object of theirs.

The types are loaded in a collectible assembly load context that belongs to the evaluator. Some tools can't use such
types, for example ones that compile code against your types while the program runs. For them, set
`DefaultAssemblyLoadContext = AssemblyLoadContextKind.Default` on the evaluator, or choose it for one class. Its
types then last as long as the process, and can't use types from a collectible context.

```lisp no-run
(defclass Note
  (:assembly-load-context :default)
  (property Text string))
```
