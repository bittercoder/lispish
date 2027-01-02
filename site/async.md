# Async

`await` waits for a .NET task without blocking the thread. `defn-async` defines a function that can use it.
`fn-async` creates one without a name.

```lisp
(defn-async later [(ms :type Integer) (value :type String)] :returns String
  (await (System.Threading.Tasks.Task:Delay ms))
  value)

(await (later 20 "done"))
;=> "done"
```

A call runs the function up to the first task it has to wait for, then returns a `Task<object>`. To run several
things at once, call them all and then await them.

```lisp
(defn-async later [(ms :type Integer) (value :type Integer)] :returns Integer
  (await (System.Threading.Tasks.Task:Delay ms))
  value)

(defn-async both []
  (let [a (later 20 1)
        b (later 10 2)]
    (+ (await a) (await b))))

(await (both))
;=> 3
```

## `await`

`(await x)` takes a `Task` or `ValueTask` and returns its result, or `nil` if it has none. Anything else throws an
error.

A task that failed or was cancelled throws at the `await`. Catch it with `try`, by the .NET exception's type.

```lisp
(defn-async fail [] :returns Integer
  (await (System.Threading.Tasks.Task:Delay 10))
  (throw (new System.InvalidOperationException "no")))

(defn-async safe [] :returns Integer
  (try (await (fail))
       (catch System.InvalidOperationException e -1)))

(await (safe))
;=> -1
```

An error inside an async function is stored in its task, and whatever awaits the task gets it.

## Errors nothing looks at

A task from [`go`](channels.md), [`ch/each` or `ch/sink`](channel-stages.md) that fails while nothing looks at it is
reported on standard error.

```lisp no-run
(go (first 5))
```

```text
A go block failed and nothing was waiting for it:
error: Type mismatch
  ┌─ report.lsp:1:12
  │
1 │ (go (first 5))
  │ -------------- in the go block started here
  │            ^ this is an Integer

The first function expects this argument to be of this type:

    List

But this argument has this value:

    5

To handle it, await the task go gives, or catch the error inside the block.
```

You look at a task by awaiting it, reading a member such as `.IsFaulted`, or passing it to a .NET method such as
`Task:WhenAll`.

The report comes about a second after the failure, or when your script ends. A task that you `await` later than that has
already been reported, and `await` still throws its error. To avoid the report, catch the error inside the block.

Cancellations and process exits aren't reported. Neither are errors in other tasks, such as one from `defn-async`
that nothing awaits.

## Where it can be written

You can use `await` at the top level, in `defn-async` and `fn-async`, and in a
[method that returns a task](class-members.md#async-methods). It works inside `if`, `cond`, `and`, `or`, `do`, `let`,
`def`, `try` (including `catch` and `finally`), `using`, `raise-error`, `check-on-error`, `dotimes`, `doseq`, calls,
and macros that expand to these. The same goes for forms that await for you, such as [`<!` and `select`](channels.md).

You can't use it in a `fn` or `lazy-seq`, even one written inside an async function. To await something for each
item of a list, use `doseq`.

To run them all at once, start the tasks first. `map` is lazy, so use `(apply list ...)` to make all the calls before
the first `await`.

```lisp
(defn-async later [(ms :type Integer) (value :type Integer)] :returns Integer
  (await (System.Threading.Tasks.Task:Delay ms))
  value)

(defn-async show-all []
  (doseq [t (apply list (map (fn [n] (later 10 n)) (list 1 2 3)))]
    (System.Console:WriteLine (await t))))

(await (show-all))
;out> 1
;out> 2
;out> 3
```

A `catch` pattern can't use `await`. Neither can forms that don't evaluate their contents in the usual way, such as
`quasiquote`. The error message names the form.

`dotimes` and `doseq` run a body that awaits one item at a time, in order. In tail position, awaiting a call of an
async function uses no stack and builds no chain of tasks. Such recursion can go on forever.

```lisp
(defn-async count-down [(n :type Integer)] :returns Keyword
  (if (= n 0)
      :done
      (await (count-down (- n 1)))))

(await (count-down 10000))
;=> :done
```

Keep the `await`. Without it, `(count-down (- n 1))` returns a task, not a `Keyword`. `lispish check` reports that.

In an async function, or in top-level code that awaits, [`using`](resources.md) disposes of an `IAsyncDisposable`
asynchronously.

## Asking whether code awaits

A [macro](macros.md) that puts its body inside a `fn` breaks an `await` written there. `(awaits? code)` returns
`true` if the code has an `await` once its macros are expanded. An `await` inside a function written in the code
doesn't count.

The macro can then write a `fn-async` instead.

```lisp
(defmacro twice [& body]
  (if (awaits? `(do ~@body))
      `(let [f# (fn-async [] ~@body)]
         (await (f#))
         (await (f#)))
      `(let [f# (fn [] ~@body)]
         (f#)
         (f#))))

(defn-async greet [] :returns Any
  (twice
    (await (System.Threading.Tasks.Task:Delay 10))
    (System.Console:WriteLine "hello")))

(await (greet))
;out> hello
;out> hello
```

## The top level

A script, a loaded or required file (including a [module](modules.md)) and the REPL can all await. They wait there
before going on.

A script doesn't wait for tasks that were started and never awaited. It can end while they're still running.
