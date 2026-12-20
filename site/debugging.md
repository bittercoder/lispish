# Debugging

`lispish-dap` is a debugger for Lispish. It speaks the
[Debug Adapter Protocol](https://microsoft.github.io/debug-adapter-protocol/), so VS Code and any other editor that
can start a debug adapter can use it. With it you can set breakpoints, stop a program, step through it, and look at
what its functions hold.

## Installing the adapter

Like the [language server](editor-setup.md), it is built from a [source checkout](getting-started.md). Publish it to a
folder, and put that folder on your `PATH`:

```sh
dotnet publish src/Lispish.DebugAdapter -c Release -o ~/.local/bin/lispish-dap-dist
export PATH="$HOME/.local/bin/lispish-dap-dist:$PATH"
```

To run it without publishing, use `dotnet run --project src/Lispish.DebugAdapter --no-launch-profile`. It then waits
for an editor to speak to it.

## VS Code

The extension in `editors/vscode` (see [editor setup](editor-setup.md)) starts the adapter for you. Open a `.lsp`
file, click in the margin to set a breakpoint, and press F5. With no `launch.json`, the file that is open is run. To
choose what is run, add a configuration:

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

An editor that was not started from a shell may not have your `PATH`, so you can give the adapter's path in the
`lispish.debug.command` setting. To run it from the checkout, set `lispish.debug.command` to `dotnet` and
`lispish.debug.args` to `["run", "--project", "/path/to/lispish/src/Lispish.DebugAdapter", "--no-launch-profile"]`.

| Setting | What it does |
| --- | --- |
| `program` | The file to run. Required. |
| `args` | The program's arguments, which it reads as `*args*`. |
| `cwd` | The folder to run in. |
| `stopOnEntry` | Stop at the first line of the program. |
| `stepIntoCore` | Let stepping go into the language's own library. Off by default. |
| `lispishSourceRoot` | The `src/Lispish` folder of a checkout, to show the language's own library from. |

## What it can do

A program stops at a breakpoint, or at the first line when it is paused or run with `stopOnEntry`. Then you can:

- **Step.** *Step over* goes to the next line of this function, without stopping in what it calls. *Step in* stops in
  a function that is called. *Step out* stops in the function that called this one. A line stops once, however many
  forms are on it, so `(print (add 1 2))` is one step, not three. A tail call replaces the function that made it, as it
  does when the program runs, so a function that loops by calling itself is one frame.
- **Look at the call stack.** Each frame is a function that is waiting, with the place it is at.
- **Look at locals.** Under *Locals* are the parameters of the function and what it has bound with `let`. A list,
  vector, map or set opens into its items, and a .NET object into its public fields and properties. A property that
  throws is shown as the name of the exception, and does not stop the debugger.
- **Evaluate.** In the debug console, or by hovering, an expression is evaluated in the scope of the frame that is
  selected. It can call the program's functions, and it is never stopped at a breakpoint itself.

What is not yet supported: conditional breakpoints and logpoints, stopping on an exception, attaching to a program that
is already running, and changing a variable.

## Stopping in the language's own library

Much of the language is written in Lispish. The files of `lib/core` are built into the assembly, and so are the
libraries that `require` can load from `lib`. The debugger can stop in them, and you can see their code as you would
your own.

- A breakpoint in one of these files **always stops**, whether stepping goes into them or not.
- **Stepping goes round them** unless `stepIntoCore` is set. So *step in* on a call of `map` goes to the next line of
  your own code, or into your function that `map` calls, and does not wander through the library. Set `stepIntoCore`
  when you want to see how the library does something. Its frames are shown dimmed.

### Where the code is shown from

There are two ways, and both can be used together.

1. **A read-only document.** With nothing set up, the editor opens the embedded text as a document of its own, named
   like `lispish-embedded:/core/lists.lsp`. It is always the text that is running, and cannot be edited. To set a
   breakpoint in one, open it from a stack frame, or add it to the list of breakpoints with that name.
2. **The file in a checkout.** Set `lispishSourceRoot` to the `src/Lispish` folder of a Lispish checkout, and the
   adapter shows `src/Lispish/lib/core/lists.lsp` in place of the embedded copy. You can then open it in the editor at
   any time and set breakpoints in it, and they are kept. It is used **only if its text is the same** as what is
   embedded. If you have edited it, the lines would not be those of the code that runs, so the embedded copy is shown
   and a message says so. Rebuild to run your changes.

```json
{
  "type": "lispish",
  "request": "launch",
  "name": "Run, showing the library from the checkout",
  "program": "${file}",
  "lispishSourceRoot": "/path/to/lispish/src/Lispish",
  "stepIntoCore": true
}
```

The library is loaded before the debugger starts, so a breakpoint cannot stop it while the library itself loads. It
stops when its functions are called by your program.

## Errors

An error that ends the program is printed to the debug console, in the form `lispish` prints it, and the session ends.
Code in the library that fails is still reported at the place in your program that called it, as it is elsewhere. Its
own lines are for the debugger.

## Debugging from C#

A program that hosts the evaluator can attach a debugger of its own, to build a tool other than a Debug Adapter
Protocol server. `Debugger` stops the program on the thread that is running it, and does what the handler returns.

```csharp
var evaluator = new Evaluator();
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

The handler runs on the thread of the program, which waits until it returns. To let a person choose, wait in it. A
debugger that is attached costs a check at each call. Without one there is none to speak of.

`EmbeddedSources.Read("lispish-embedded:/core/lists.lsp")` gives the text of one of the library's files, and
`EmbeddedSources.All()` lists them.
