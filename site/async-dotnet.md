# Async with .NET

An [async function](async.md) returns a .NET task, so you can pass it to .NET code that expects one.

```lisp
(await (System.Threading.Tasks.Task:Run
         (fn-async []
           (await (System.Threading.Tasks.Task:Delay 10))
           42)))
;=> 42
```

## Delegates and methods

You can give an async function as a delegate, or use one in a method that returns a task. Its result is converted to the
type .NET expects. If it can't be converted, the task fails.

.NET can't wait for a delegate that returns nothing, such as an event handler. An error in one goes to
`Evaluator.UnhandledAsyncError`. It writes the error to standard error unless the host program sets it.

## Making requests

.NET's `HttpClient` returns tasks, so you use it with `await`.

```lisp no-run
(import (System.Net.Http HttpClient))
(def client (new HttpClient))

(defn-async page-size [(url :type String)] :returns Integer
  (.Length (await (.GetStringAsync client url))))

(await (page-size "https://example.com"))
```

## Hosting

A C# program can run Lispish code that awaits without blocking a thread. See
[Embedding Lispish](embedding-lifetime.md#code-that-awaits).

## In the browser

`await` works in the browser, where your code runs on one thread. You can't block on a task with `.Wait` or `.Result`,
and recursion is shallower. A request only succeeds if the site you call allows requests from other sites.

See [Browser limitations](browser.md) for the details.
