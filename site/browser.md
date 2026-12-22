# Browser limitations

The examples and the [REPL](repl.md) run the real interpreter, compiled to WebAssembly, in your browser. Most things
behave as they do on your own machine. This page lists what does not. Examples that only make sense to read are not
editors, and do not run.

## No packages or web servers

`package`, and the web host forms `serve`, `configure-services`, `configure-app` and
`defendpoints`, are not available ([Serving HTTP](web.md) covers them). Using one says so:

```lisp no-run
(package "Humanizer" "2.14.1")
;error> package is not available in the browser
```

## One thread

There is one thread. A new `System.Threading.Thread` cannot be started, and a task that has not finished cannot be
waited for by blocking:

```lisp no-run
(define-async (slow)
  (await (System.Threading.Tasks.Task:Delay 10))
  1)

(.Result (slow))
;error> Cannot wait on monitors
```

Use [`await`](async.md) instead. Tasks that are not awaited run after the code that started them has finished, so what
they print can appear after the run has ended.

## Only some .NET libraries

Only the types of the libraries that were loaded in advance can be found. These include collections, LINQ, immutable
collections, `System.Threading.Channels`, `BigInteger`, regular expressions, JSON, XML and `HttpClient`. Others, such as `System.Data`, sockets,
processes and `Parallel`, are unknown:

```lisp no-run
(new System.Data.DataTable)
;error> Unknown .NET type: System.Data.DataTable
```

There is no console input, so `System.Console:ReadLine` fails. Web requests go through the browser, so they only
succeed if the site you ask allows requests from other sites.

## Files are in memory

Files can be written and read, but they are not on your disk. They last until you leave the page or press **Stop**.

```lisp
(System.IO.File:WriteAllText "note.txt" "kept in memory")
(System.IO.File:ReadAllText "note.txt")
;=> "kept in memory"
```

## Stack depth

Recursion that is not in tail position runs out of stack much sooner than in the terminal: after about 180 nested
calls, or about 45 for [async functions](async.md) whose recursive calls do not have to wait.

```lisp no-run
(define (sum n) (if (= n 0) 0 (+ n (sum (- n 1)))))
(sum 1000)
;error> The stack is full
```

A call in tail position uses no stack, so it can go on for ever:

```lisp
(define (sum n total)
  (if (= n 0)
      total
      (sum (- n 1) (+ total n))))

(sum 1000 0)
;=> 500500
```

## Speed

The interpreter is itself interpreted by the WebAssembly runtime. Expect code that computes a lot to take ten to thirty
times as long as it would on your own machine.

## Stopping

An example that is run as you type is limited to 300,000 steps, so that a loop that you have not yet
finished writing does not hold up the next run; it says that it was stopped, and **Ctrl+Enter** (**Cmd+Enter** on a Mac) runs it without the limit.

**Stop** ends code that is running, by throwing away the runtime and starting another. In the REPL, what you had
defined is lost. The examples on a page share one runtime, so stopping one stops the others too.

**Stop** appears only while a run has been going for two seconds or more. Work that was started and never awaited may
go on after its run has ended. If it holds up the next run, **Stop** appears and ends it; in the REPL, **Reset** does
too.
