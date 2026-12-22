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
| `flowStateIntervalMs` | The least time between samples of a running flow, 250 by default. See [debugging flows](#debugging-flows). |
| `breakOnFlowError` | Stop whenever a node of a flow fails on an item, as `flow:*/*!error` does. See [breakpoints in flows](#breakpoints-in-flows). |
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

Not supported: logpoints, stopping on an exception anywhere but in a node of a [flow](#breakpoints-in-flows), attaching
to a program that is already running, and changing a variable. A condition or a hit count works on the breakpoints of a
flow's nodes, and not on other lines.

## Async functions and processes

Code that waits keeps its own place. An [async function](async.md) that is called has the calls that were waiting
where it began under it, so that after an `await` the stack still shows who is waiting for it, on whichever thread it
carries on. A [process](processes.md) is a line of control of its own, however many take turns on the one thread that
runs them.

- **Threads.** The editor's *Call Stack* lists a thread called `main`, and one for each process that is alive, named
  with its pid and the name it was registered under, such as `process 3 (worker)`. Select one to see where it is. A
  process that is waiting in `receive` shows the line of your code that it is waiting at, and the calls above it. This
  is the quickest way to see what each process of a program is doing.
- **Stops.** When the program stops in a process, the *Stopped* message says which, and the editor selects its thread.
  A breakpoint in a function that several processes run stops in each as it reaches it, one at a time, and what is
  shown is that process's own calls and locals, never another's.
- **The process itself.** Beside *Locals*, a stopped process has a scope called `Process <pid>`, with what
  `process-info` tells of it: its `status`, `name`, `parent`, `links`, `monitoring`, `monitored-by`, `trap-exit`,
  `reductions` and `mailbox-length`, and the `mailbox`, which opens into the messages waiting in it. A message that no
  `receive` has taken is visible here, which is where a process that waits for ever is often found out.

A stop in a process stops the whole program, as there is only one thread that runs them: the others are paused where
they were.

```lisp
(define-async (handle name)
  (receive :go (println "got" name))   ; a breakpoint on the next line stops in each process as it carries on
  (println name))

(define a (spawn (async-lambda () (await (handle "a")))))
(define b (spawn (async-lambda () (await (handle "b")))))
(send b :go)
(await (wait-exit b))
(send a :go)
(await (wait-exit a))
```

With a breakpoint on the `println name` line, the program stops first in process `b`, which was sent its message first,
and `a` shows in the thread list as waiting in `receive`. Then it stops in `a`.

The code that a macro makes, as `receive` makes helper functions for its clauses, is not stepped into as if it were
yours: a line stops once, however many of these its code goes through.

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

## Debugging flows

A [flow](flows.md) that is running is shown by the debugger, whether the program is stopped or not. The debugger reads the
flows that `flow/start` has registered in the evaluator (`flow/registered`: those running, and the newest 16 that have ended),
which is also what the web host's flow endpoints read, so the ids are the same.

**The Flows scope.** When a flow is running, a *Flows* scope is offered beside *Locals*, for every frame and when no frame
is given. Each flow in it is a variable named `name (status)`, such as `demo (running)`, which opens into its `id`, its
`status`, its `nodes` and its `edges`, and, if it is stuck, `why-stuck`, which says why as `flow/why-stuck` does. A node
reads `blocked-on-put · 2/2 workers · in 301 out 297` and opens into its kind, state, workers, counts, rates and last
error. An edge reads `50/50 ▲4 waiting` (the depth over the capacity, then `▲` for puts that wait and `▼` for takes that
wait) and opens into the whole of what is known of it. The values are those of the moment the scope was opened, and are
taken again when you step or continue, as any variable is.

**Requests and an event.** The adapter answers three requests of its own and sends one event. Names and payloads use
camelCase, keywords are strings, and `nil` is `null`.

| Request | Arguments | Answer |
| --- | --- | --- |
| `lispish/flows` | none | `{ flows: [{ id, name, status, nodes, diagnosis }] }`, `nodes` being a count and `diagnosis` `{ bottleneck, reason }` or `null` |
| `lispish/flowGraph` | `{ id }` | `{ id, name, mermaid, mermaidIds, nodes: [{ id, kind, label, loc }] }` (`flow/graph-info`): the diagram of the flow as it is now (`flow/->mermaid` of a snapshot, so each node has the class of its state), the Mermaid id of each node id, and where each node was written as `"file:line"` or `null` |
| `lispish/flowControl` | `{ id, action }`, the action being `pause`, `resume`, `drain` or `stop` | `{ id, status, requested }`, the status at once afterwards (which may still be the old one: a stop or drain is finished by the workers, once the program runs) and the action asked for |

An id that no running flow has, or another action, is an error response.

`lispish/flowState` is an event with the body of a snapshot (`flow/inspect`, see the [flow specification](flow-spec.md)) as
JSON: `{ id, name, status, at, order, nodes, edges, diagnosis, final }`. `nodes` is an object from node id (as written, not changed) to its counters
(`kind`, `op`, `state`, `workers` as `[busy, total]`, `in`, `out`, `dropped`, `errors`, `lastError`, `rate` as `{ in, out }`),
`edges` an array (`from`, `to`, `port`, `into`, `buffer`, `overflow`, `depth`, `cap`, `pendingPuts`, `pendingTakes`, `closed`,
`error`, `in`, `out`, `dropped`), and `at` the time in milliseconds since the Unix epoch. The graph is left out; ask for
it with `lispish/flowGraph`. The adapter samples every flow on a timer, every `flowStateIntervalMs` (250, so at most four a
second), and sends a flow's state only when it differs from the last it sent, not counting `at` and the rates, which move
on their own. When a flow ends there is one more with `final: true` and the end status (`completed`, `stopped` or `failed`),
sent before the program's end is, if the program ends with it. A flow that starts and ends between two samples still gets
its first and its final event, unless the registry has already let it go, which it does once more than 16 have ended.

**While the program is stopped.** The program stops on the thread that holds the scheduler, so the flow's workers do not
advance while it is stopped. The adapter does not wait for them: a snapshot only reads atoms and the state of channels, and
is taken on the adapter's own thread, as `evaluate` is, and a sample is a timer and not `flow/subscribe`, whose calls are made
by a process that would wait for the scheduler. So the scope, the requests and the event all work at a breakpoint, and show
the flow as it was held. A control request changes the flow's state at once (a paused flow reads `paused`, a stopped one has
its channels closed), and the workers act on it, and a stopped flow ends, once the program goes on.

**Limits.** A flow's workers are not threads. A node runs as tasks of the scheduler, not as processes, and a task has no
pid to give a thread an id, so the *Threads* list shows only the program and its processes, and each node is shown under
the Flows scope instead. A flow that has ended stays listed, with its end status, until the registry lets it go, and its last state is the final event. The adapter runs the
program itself, so only the flows of that program are shown.

In VS Code, the extension has a *Lispish: Show running flows* command, which asks the active session for `lispish/flows`
and shows the one you pick in the [live flows panel](editor-setup.md#watching-flows-live), which also opens by itself
when a session starts a flow (`lispish.flow.autoOpen`) and follows the `lispish/flowState` events, drawing the graph once
(from `lispish/flowGraph`) and then only patching the state of each node and edge onto it. Its pause, resume, drain and
stop buttons send `lispish/flowControl`. The extension also passes each `lispish/flowState` event of every Lispish session to
whoever listens, so that a view of a flow can be built on it: what `activate` returns has
`flows.onFlowState(listener)`, called with `{ session, state }` (`state` being the body above), `flows.onSessionEnded(listener)`,
called with the session, and `flows.request(session, command, args)` for the three requests.

## Breakpoints in flows

A breakpoint can be set on a node of a [flow](flows.md), and it stops when an item **enters** the node, before the node's
function runs. There are two ways to set one.

- **On the line of the node's clause.** A breakpoint on the line where a clause of a `flow` form or a step of a `pipeline` form
  begins is a node breakpoint. It stops at each item that enters the node, and not where the line is evaluated as the program
  defines the flow. A line breakpoint in the body of the node's function is an ordinary line breakpoint, and stops as
  always, if that is on another line than the clause. The usual condition and hit count of an editor's breakpoint work on it.
- **By name.** A function breakpoint named `flow:<flow>/<node>`, such as `flow:orders/validate`. Either part may be `*`. The
  flow is the name that `flow/start` gives it (`:name`, else the graph's own). A name that does not look like this is not verified.
  Add `!error` (`flow:orders/validate!error`) to stop when the node's function fails on an item instead. Setting
  `breakOnFlowError` does that for every node.

A *condition* is an expression evaluated with the item as `item`, for instance `(> (get item :total) 1000)`. An item that
does not satisfy it does not count. A *hit count* says which of the items that count stop: `3` or `==3`, `>=3`, `>3`, `<3`,
`<=3` or `%3` (every third). A condition that fails with an error stops.

A stop is an ordinary one, with the reason `breakpoint` (a line), `function breakpoint` (a name) or `exception` (a failed
node, with the message of the error as `text`), on the thread and in the frame of the code that called the node. The top
frame is `flow <name>/<node>`, at the line the node is written on. Its locals are `item`, `attempt` (1, or the attempt that
failed), `node`, `flow` and `stats` (the node's counters, as the Flows scope shows them), and for a failure `error` and
`message`. You can evaluate in it, and `item` is what it is called with. Step into goes into the node's function, which is
Lispish code, and stepping works as usual. Continue lets the item go on and the flow on to its end. The program stops as a
whole, so every node is held while it is stopped.

When no node breakpoint is set and nothing is being stepped, a flow makes one check of a flag for each item and does no
more. Run without a debugger, it does not even know.

## Stepping items

`lispish/flowStep` lets one item of a **paused** flow go on a step, which is a stronger gate than `flow/pause`. A paused flow
stops its sources, and the nodes finish what they have. Stepping a flow holds every item at the node it is about to enter,
and at a source at the point of putting what it took onto its channel. The first step lifts the pause and starts the gate, and
`lispish/flowControl` with `resume` (or `drain` or `stop`) ends it, letting everything go.

| Request | Arguments | Answer |
| --- | --- | --- |
| `lispish/flowStep` | `{ id, mode }`, the mode being `node` or `item` | `{ id, mode }` at once. An error if the flow is not paused (or is stepped by a step that has not said where it is) |
| `lispish/flowStepped` (event) | | `{ id, from, node, ended, itemSummary, path }` |

A step admits **one item through one node at a time**. Which: the one waiting at the node furthest along the graph, then the one
that came first, so an item is taken to its end before another is taken from a source. In mode `node` the item goes through
the function of the node it is at and the step is over when it waits at the next node it can go on to. In mode `item` the
same item goes on from node to node, through all of them, to the end of its path. The event says where the step ended:
`from` is the last node the item was through, `node` the one it waits at (`null` and `ended: true` if its path is over:
a sink, an item that a filter dropped, or a node, such as a batch, that holds it), `itemSummary` the item as written (the
item that waits at `node`, or the one that was in `from`), and `path` the nodes it was taken through. A step that sees
no arrival at a next node settles after 150 milliseconds and says it ended. Nodes without a function of the program (merge,
mult, pub, batch and the like) hold nothing: the item is followed through them. The event is sent when the flow has taken the
step, so while the program is stopped it comes once the program goes on.

With `:parallel` and `:ordered` stages the gate is in front of the node, so a step admits one item to the stage, and the
other workers idle: the function is never run by two workers while stepping, and `:ordered` stages put their results in the
order they would anyway. Resuming the flow lets the workers go as they were.

## Errors

An error that ends the program is printed to the debug console, in the form `lispish` prints it, and the session ends.
Code in the library that fails is still reported at the place in your program that called it, as it is elsewhere. Its
own lines are for the debugger.

## Debugging from C#

A program that hosts the evaluator can attach a debugger of its own, to build a tool other than a Debug Adapter
Protocol server. `Debugger` stops the program on the thread that is running it, and does what the handler returns.

```csharp
using var evaluator = new Evaluator();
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

As with any `Evaluator`, [dispose of it](embedding.md#disposing-of-an-evaluator) when you are finished.

The handler runs on the thread of the program, which waits until it returns. To let a person choose, wait in it. A
debugger that is attached costs a check at each call. Without one there is none to speak of.

A `Stop` has `Frames`, innermost first, each with the `Locals()` of its scope, and a `ThreadId`: 1 for the program, and
one more than the pid for a process. When the stop is in a process, `Stop.Process` says what it is, with the
`Details` that `process-info` gives and its mailbox. `debugger.Threads()` gives every line of control that is alive,
with the calls each has waiting, and so where each process waits, while the program is stopped.

`EmbeddedSources.Read("lispish-embedded:/core/lists.lsp")` gives the text of one of the library's files, and
`EmbeddedSources.All()` lists them.
