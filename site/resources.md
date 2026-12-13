# Cleaning up

## finally

A `finally` clause comes last. It runs however the body is left, and does not change the value of the `try`.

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

A call inside `try` or `using` is not a tail call, so do not put the recursive call of a long loop there.

## using

`(using (name value...) body...)` is like `let` for things that must be disposed of, such as files and streams. Each
is disposed of when the body is left, last first, even if it throws.

```lisp
(using (reader (new System.IO.StringReader "first\nsecond"))
  (.ReadLine reader))
;=> "first"
```
