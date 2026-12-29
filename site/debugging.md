# Debugging

`lispish dap` starts the Lispish debugger. With it you set breakpoints, step through a program and look at what its
functions hold. It speaks the [Debug Adapter Protocol](https://microsoft.github.io/debug-adapter-protocol/), so VS Code
and other editors that can start a debug adapter can use it.

There's more on [processes and async code](debugging-processes.md), [the standard library](debugging-library.md),
[flows](debugging-flows.md) and [requests for tools](tool-protocol.md).

## Installing the adapter

The adapter is part of the `lispish` tool, so [installing the tool](installing.md#installing-the-tools) installs it.
Releases up to 0.5.2 don't have `lispish dap`.

To run it from a [source checkout](getting-started.md#installing), use
`dotnet run --project src/Lispish --no-launch-profile -- dap`. It then waits for an editor to talk to it.

The program you debug can't read from the keyboard: its standard input is empty. What it writes to `Console` is shown in
the debug console. The programs it starts have an empty input too. What they print goes to the adapter's standard
error, not to the debug console.

## VS Code

The [extension](editor-setup.md#vs-code) starts the adapter for you. Open a `.lsp` file, click in the margin to set a
breakpoint and press F5. Without a `launch.json`, the open file runs. To choose what runs, add a configuration:

```json
{
  "version": "0.2.0",
  "configurations": [
    {
      "type": "lispish",
      "request": "launch",
      "name": "Run main",
      "program": "${workspaceFolder}/main.lsp",
      "args": ["--verbose"],
      "stopOnEntry": false
    }
  ]
}
```

| Setting | What it does |
| --- | --- |
| `program` | The file to run, or a [project](projects.md): its folder or its `project.lsp`. Required. |
| `args` | The program's arguments, which it reads as `*args*` |
| `cwd` | The folder to run in |
| `stopOnEntry` | Stops at the first line |
| `stepIntoCore` | Lets stepping go into the [standard library](debugging-library.md). Off by default. |
| `breakOnFlowError` | Stops when a node of a [flow](debugging-flows.md#breakpoints-in-flows) fails on an item |
| `flowStateIntervalMs` | How often a [running flow](tool-protocol.md#the-flow-state-event) is sampled. 250 by default. |
| `lispishSourceRoot` | A checkout's `src/Lispish` folder, to [show the library from](debugging-library.md) |

The extension finds `lispish` as it does for the [language server](editor-setup.md#vs-code). Its setting here is
`lispish.debug.command`. To run the adapter from the checkout, set that to `dotnet` and `lispish.debug.args` to
`["run", "--project", "/path/to/lispish/src/Lispish", "--no-launch-profile", "--", "dap"]`.

## Stopping and stepping

A program stops at a breakpoint, when you pause it, or at its first line with `stopOnEntry`. You can then:

- **Step over** to the next line of this function, without stopping in what it calls.
- **Step in** to a function that is called.
- **Step out** to the function that called this one.
- **Look at the call stack.** Each frame is a waiting function and the place it has reached.
- **Look at Locals:** the function's parameters and `let` bindings. Lists, vectors, maps and sets open into their items,
  and records into their fields. So do .NET's own collections.
  Other .NET objects open into their public fields and properties.
  A lazy sequence opens into what the program has read of it. Looking at it doesn't read more.
  A lazy sequence or a .NET collection lists up to 10,000 items.
- **Evaluate** an expression in the debug console or by hovering. It runs in the selected frame's scope, can call your
  functions and never stops at a breakpoint.
  Type an expression such as `(take 10 xs)` to read a lazy sequence. A name on its own only shows it.

A line stops once, however many forms are on it, so `(print (add 1 2))` is one step. A tail call replaces its caller,
so a loop written with recursion is one frame. A property that throws is shown as the exception's name.

An error that ends the program is printed to the debug console, and the session ends.

The adapter has no logpoints, no attaching to a running program and no way to change a variable. It only stops on an
exception in a [flow node](debugging-flows.md#breakpoints-in-flows). Conditions and hit counts work only on flow node
breakpoints.

## Debugging from C#

A program that [hosts the evaluator](embedding.md) can attach a debugger of its own. `Debugger` stops the program on
the thread that is running it, and does what your handler returns.

```csharp
using var evaluator = new Evaluator { ProcessThreads = 1 };
var debugger = new Debugger(evaluator) { StepIntoLibrary = false };
debugger.SetBreakpoints("/path/to/main.lsp", [12, 30]);

debugger.Stopped += stop =>
{
    foreach (var frame in stop.Frames)
        Console.WriteLine($"{frame.Name} at {frame.Source}:{frame.Line}");
    foreach (var (name, value) in stop.Frames[0].Locals())
        Console.WriteLine($"  {name} = {value}");
    return Resume.StepOver; // or Continue, StepIn, StepOut
};

Script.Run("/path/to/main.lsp", [], Console.Error, evaluator);
```

The handler runs on the program's thread, which waits until it returns. To let a person choose what happens next, wait
inside it. `ProcessThreads = 1` makes a stop in a [process](debugging-processes.md) pause the other processes.
[Dispose of the evaluator](embedding-lifetime.md#disposing-of-an-evaluator) when you're done.

A `Stop` has `Frames`, innermost first, each with the `Locals()` of its scope. Its `ThreadId` is 1 for the program and
the pid plus 1 for a process, where `Stop.Process` holds the details and mailbox. `debugger.Threads()` lists every
live thread with its waiting calls. `EmbeddedSources.All()` lists the library's files and `EmbeddedSources.Read(id)`
returns one.
