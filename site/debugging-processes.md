# Debugging processes and async code

The [debugger](debugging.md) keeps a separate call stack for each [process](processes.md), and follows an
[async function](async.md) across its waits. This program starts two processes:

```lisp
(define-async (handle name)
  (receive :go (println "got" name))   ; a breakpoint on the next line stops in each process
  (println name))

(define a (spawn (async-lambda () (await (handle "a")))))
(define b (spawn (async-lambda () (await (handle "b")))))
(send b :go)
(await (wait-exit b))
(send a :go)
(await (wait-exit a))
```

With a breakpoint on the `(println name)` line, the program stops first in process `b`, which got its message first.
The thread list shows `a` held, waiting in `receive`. Then it stops in `a`.

## Call stacks and threads

The editor's *Call Stack* lists a thread called `main` and one for each live process. A process is named with its pid
and registered name, such as `process 3 (worker)`.

When the program stops in a process, select any other process to see where it is. One waiting in `receive` shows the
line of your code it's waiting at and the calls above it.

When the program stops in a process, the editor selects its thread. A breakpoint in a function that several processes
run stops in each one as it gets there, one at a time. You see that process's own calls and locals.

After an `await`, an async function's stack still shows the calls that were waiting when it was called, on whatever
thread it resumes. The helper functions that a macro such as `receive` generates don't stop twice on your line.

## What a stop pauses

The debugger runs all processes on one thread, so a stop in a process pauses the other processes. Each shows as
`Held by a stop in process 2`. Normally processes run on [a thread per core](processes.md#threads-and-turns).

A stop doesn't pause everything else. The program's main code, async functions and [flows](debugging-flows.md) that
aren't running in a process keep going, so `main` shows as running.

A stop in the main code leaves processes running too. VS Code shows no call stack for a running thread, so to look at
your processes, put a breakpoint inside one.

## Looking at a process

Next to *Locals*, a stopped process has a scope called `Process <pid>`. It holds what `process-info` tells you: its
status, name, parent, links, monitors, `trap-exit`, `reductions` and `mailbox-length`. The `mailbox` opens into the
waiting messages, so you can see a message that no `receive` has taken.

A process that isn't the stopped one shows only its pid and thread name.
