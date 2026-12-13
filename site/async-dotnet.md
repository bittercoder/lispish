# Async with .NET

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
