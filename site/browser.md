# Browser limitations

The examples and the [Try It!](repl.md) page run the real interpreter in your browser, compiled to WebAssembly. Most things
behave as they do on your own machine, apart from the limits below. An example that is only there to be read isn't an
editor, and doesn't run.

## What's missing

### Packages and web servers

`package` isn't available. Nor are the web host forms `serve`, `service`, `configure-services`, `configure-app` and
`defendpoints`, which [Serving HTTP](web.md) covers. Using one says so:

```lisp no-run
(package "Humanizer" "2.14.1")
;error> package is not available in the browser
```

### .NET libraries and input

Only the types of libraries loaded in advance can be found. These include collections, LINQ, immutable collections,
`System.Threading.Channels`, `BigInteger`, regular expressions, JSON, XML and `HttpClient`. Others are unknown, such
as `System.Data`, sockets, processes and `Parallel`:

```lisp no-run
(new System.Data.DataTable)
;error> Unknown .NET type: System.Data.DataTable
```

There's no console input, so `System.Console:ReadLine` fails. Web requests go through the browser. They only succeed
if the site you ask allows requests from other sites.

### Your files

You can write and read files, but they're in memory, not on your disk. They last until you leave the page or press
**Stop**.

```lisp
(System.IO.File:WriteAllText "note.txt" "kept in memory")
(System.IO.File:ReadAllText "note.txt")
;=> "kept in memory"
```

## One thread

There's one thread. You can't start a `System.Threading.Thread`, or block while waiting for a task that hasn't
finished:

```lisp no-run
(defn-async slow []
  (await (System.Threading.Tasks.Task:Delay 10))
  1)

(.Result (slow))
;error> Operation is not supported on this platform
```

Use [`await`](async.md) instead. A task that nothing awaits runs after the code that started it has finished, so what
it prints can appear after the run has ended.

## Stack depth

Recursion that isn't in tail position runs out of stack much sooner than in the terminal. It stops after about 150
nested calls, and can stop sooner in [async functions](async.md).

```lisp no-run
(defn sum [(n :type Integer)] (if (= n 0) 0 (+ n (sum (- n 1)))))
(sum 1000)
;error> The stack is full
```

A call in tail position uses no stack, so it can repeat forever:

```lisp
(defn sum [(n :type Integer) (total :type Integer)] :returns Integer
  (if (= n 0)
      total
      (sum (- n 1) (+ total n))))

(sum 1000 0)
;=> 500500
```

## Speed

The WebAssembly runtime interprets the interpreter. Expect code that computes a lot to take ten to thirty times as
long as on your own machine.

## Stopping

An example that runs as you type is limited to 300,000 steps, so that an unfinished loop doesn't hold up the next run.
It tells you when it was stopped. **Ctrl+Enter** (**Cmd+Enter** on a Mac) runs it without the limit.

In an example, **Stop** appears when a run has been going for two seconds. In Playground mode, **Stop** can be pressed
while code is running. It ends the code by throwing away the runtime and starting another. In the REPL, you lose what you
had defined. The examples on a page share one runtime, so stopping one stops the others.

Work that was started and never awaited can continue after its run has ended. If it holds up the next run of an example,
**Stop** appears and ends it. In the REPL, **Reset** ends it too.
