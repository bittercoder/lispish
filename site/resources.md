# Cleaning up

`finally` and `using` run cleanup code however a body is left, including by an exception.

## finally

A `finally` clause comes last in a [`try`](errors.md). It doesn't change the value of the `try`.

```lisp
(define (work)
  (try
    (System.Console:WriteLine "working")
    :result
    (finally
      (System.Console:WriteLine "tidying up"))))

(work)
;out> working
;out> tidying up
;=> :result
```

## using

`(using (name value...) body...)` is like `let` for things you must dispose of, such as files and streams. Each one is
disposed of when the body is left, last first.

```lisp
(using (reader (new System.IO.StringReader "first\nsecond"))
  (.ReadLine reader))
;=> "first"
```

A value can be `nil`, and nothing is disposed of for it. A value that can't be disposed of is an error.

```lisp
(using (n 5) n)
;error> using: 5 cannot be disposed
```

An `IAsyncDisposable` that isn't also `IDisposable` works only in [`define-async` or `async-lambda`](async-dotnet.md).

A call inside `try` or `using` isn't a [tail call](recursion.md). Don't put the recursive call of a long loop there.
