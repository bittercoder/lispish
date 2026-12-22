# Throwing and catching

Lispish errors are .NET exceptions. You catch them by .NET type, throw any .NET exception, and can
[define your own](exceptions.md).

## Throwing

`(throw exception)` takes a .NET exception object, made with `new`. You can't throw a string or a number.

```lisp
(define (withdraw balance amount)
  (when (> amount balance)
    (throw (new System.InvalidOperationException "Not enough money")))
  (- balance amount))

(withdraw 100 30)
;=> 70
(withdraw 100 130)
;error> Not enough money
```

To report a bad argument, use [`check-arg`](raising-errors.md). It underlines what the caller wrote.

## Catching

`(try body... (catch Type name handler...))` evaluates the body. If the body throws an exception of that type, `name` is
bound to the exception and the handler's value is the value of the `try`.

```lisp
(define (parse-number text)
  (try (System.Int32:Parse text)
    (catch System.FormatException e
      :not-a-number)))

(parse-number "42")
;=> 42
(parse-number "forty")
;=> :not-a-number
```

You can write several `catch` clauses. The first that matches wins, so put specific types before general ones. `or`
matches any of several types.

```lisp
(define (attempt text)
  (try (/ 100 (System.Int32:Parse text))
    (catch System.DivideByZeroException e "zero")
    (catch (or System.FormatException System.OverflowException) e "not a number")
    (catch System.Exception e (.Message e))))

(map attempt (list "5" "0" "x"))
;=> (20 "zero" "not a number")
```

`(throw e)` inside a handler throws the same exception again. For cleanup that always runs, add a
[`finally` clause](resources.md).

## Matching on properties

A pattern can require values of the exception's properties, as `(Type :Property value...)`. `:when` adds any test you
like. A clause that doesn't match is passed over.

```lisp
(define (check name)
  (try (throw (new System.ArgumentException "Bad value" name))
    (catch (System.ArgumentException :ParamName "age") e "check the age")
    (catch System.ArgumentException e :when (= (.ParamName e) "name") "check the name")
    (catch System.ArgumentException e "something else")))

(map check (list "age" "name" "size"))
;=> ("check the age" "check the name" "something else")
```

## What you catch

An error from Lispish itself, such as an unknown name, is caught by `System.Exception`. Its `.Message` ends with the
line and column. `.Detail` leaves them off.

```lisp
(try (no-such-function)
  (catch System.Exception e (.Detail e)))
;=> "Unbound symbol: no-such-function"
```

When a .NET method throws, you catch the .NET exception itself. It has .NET's message and no `.Detail`. Dividing by
zero throws a `System.DivideByZeroException` whose message is `Division by zero`.

```lisp
(try (.Substring "abc" 5)
  (catch System.ArgumentOutOfRangeException e (.ParamName e)))
;=> "startIndex"
```

To see what an uncaught error shows, read [error messages](error-messages.md).
