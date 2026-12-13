# Async

`await` waits for a .NET task without blocking the thread. `define-async` names a function that can use it, and
`async-lambda` makes one without a name.

```lisp
(define-async (later ms value)
  (await (System.Threading.Tasks.Task:Delay ms))
  value)

(await (later 20 "done"))
;=> "done"
```

Calling such a function runs it as far as the first task it has to wait for, and gives a `Task<object>` for the rest.
So to have several things under way at once, call them all and then await them:

```lisp
(define-async (later ms value)
  (await (System.Threading.Tasks.Task:Delay ms))
  value)

(define-async (both)
  (let (a (later 20 1)
        b (later 10 2))
    (+ (await a) (await b))))

(await (both))
;=> 3
```

## `await`

`(await x)` takes a `Task` or `ValueTask`, with a result or without, and gives the result, or `nil` if there is none.
Anything else is an error. A task that failed or was cancelled is an error at the `await`, which `try` catches by the
.NET exception's type:

```lisp
(define-async (fail)
  (await (System.Threading.Tasks.Task:Delay 10))
  (throw (new System.InvalidOperationException "no")))

(define-async (safe)
  (try (await (fail))
       (catch System.InvalidOperationException e -1)))

(await (safe))
;=> -1
```

An error inside an async function is in its task, so it is seen by whatever awaits it. An error in a task that nothing
awaits is not reported.

## Where it can be written

In the body of `define-async` or `async-lambda`, at the top level, and in a
[method that returns a task](classes.md#async-methods). It works inside `if`, `cond`, `and`, `or`, `do`, `let`,
`define`, `try` (including its `catch` and `finally`), `using`, `dotimes`, `doseq`, calls, and macros that expand to
these.

It cannot be used in a `lambda` or `lazy-seq`, even one written inside an async function. To await something for each
of a list of things, use `doseq`. To have them all under way at once, start the tasks first; `map` is lazy, so
`(apply list ...)` is what makes all the calls before the first is awaited:

```lisp
(define-async (later ms value)
  (await (System.Threading.Tasks.Task:Delay ms))
  value)

(define-async (show-all)
  (doseq (t (apply list (map (lambda (n) (later 10 n)) (list 1 2 3))))
    (System.Console:WriteLine (await t))))

(await (show-all))
;out> 1
;out> 2
;out> 3
```

It also cannot be used in a `catch` pattern, or in forms such as `quasiquote` that do not evaluate their contents in
the usual way; the error says so.

`dotimes` and `doseq` that await run their bodies one at a time, in order. An `await` of a call of an async function in
tail position uses neither stack nor a chain of tasks, so it can go on for as long as you like:

```lisp
(define-async (count-down n)
  (if (= n 0)
      :done
      (await (count-down (- n 1)))))

(await (count-down 100000))
;=> :done
```

`using` in an async function, or at a top level that awaits, disposes of an `IAsyncDisposable` asynchronously.

## The top level

A script, a file that is loaded or required (a [module](modules.md) too), and the REPL can all await. The script or
REPL waits there before going on. It does not wait for tasks that were started and never awaited, so a script can end
while they are still running.

## Given to .NET

An async function given as a delegate, or a method that returns a task, has its result converted to the type wanted;
one that cannot be converted fails the task. A delegate that returns nothing, such as an event handler, can't be waited
for, so an error in it is given to `Evaluator.UnhandledAsyncError`, which writes it to standard error unless a host
sets it.

```lisp
(await (System.Threading.Tasks.Task:Run
         (async-lambda ()
           (await (System.Threading.Tasks.Task:Delay 10))
           42)))
;=> 42
```

## In the browser

The browser runs your code on one thread, and `await` behaves there as it does in the terminal. The differences come
from having one thread:

- A task cannot be waited for by blocking, so `.Wait` and `.Result` fail on one that has not finished. Use `await`.
- Tasks that are not awaited get their turn after the code that started them has finished, so what they print can
  appear after the run has ended.
- Recursion through `await` that is not in tail position, where the calls do not have to wait, fails at about 45
  nested calls.

```lisp
(define-async (later)
  (await (System.Threading.Tasks.Task:Delay 20))
  (System.Console:WriteLine "second"))

(define task (later))
(System.Console:WriteLine "first")
```

See [Browser limitations](browser.md) for the rest.

## Making requests

.NET's `HttpClient` gives tasks, so it is used with `await`. In the browser, a request only succeeds if the site you
ask allows requests from other sites.

```lisp no-run
(import (System.Net.Http HttpClient))
(define client (new HttpClient))

(define-async (page-size url)
  (.Length (await (.GetStringAsync client url))))

(await (page-size "https://example.com"))
```

## Hosting

`Eval` and `EvalAll` block the calling thread while top-level code awaits. A host that has only one thread, or must not
block it, uses `EvalAsync` (one expression) or `EvalAllAsync` (source text), which give a `Task<SExprBase>`:

```csharp
var result = await evaluator.EvalAllAsync("(await (System.Threading.Tasks.Task:Delay 10)) 42");
```

These never wait on a task, including in the files that the code loads or requires. There is one limit: a `load` or
`require` called from inside a function that is not async cannot be suspended, so there, loading a file that awaits at
its top level is an error. The same goes for `load` passed to a function such as `map`. Load or require such files at
the top level, or in an async function.
