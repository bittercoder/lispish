# Throwing and catching

A function sometimes can't do what it was asked, such as withdrawing more money than an account holds. Returning a
made-up result would hide the problem. Instead, the function *throws* an exception. That stops it, and each caller in
turn, until one of them *catches* the exception and decides what to do. If none does, the program shows an
[error message](error-messages.md).

Lispish errors are .NET exceptions, as in C#. You can throw any .NET exception or [define your own](exceptions.md).

## Throwing

`(throw exception)` takes a .NET exception object, made with `new`. You can't throw a string or a number. In this
example, `when` runs the `throw` only if `amount` is more than `balance`.

```lisp
(defn withdraw [(balance :type Number) (amount :type Number)]
  (when (> amount balance)
    (throw (new System.InvalidOperationException "Not enough money")))
  (- balance amount))

(withdraw 100 30)
;=> 70
(withdraw 100 130)
;error> Not enough money
```

When the problem is a bad argument, `check-arg` is shorter than `when` and `throw`. Write
`(check-arg amount (> amount 0) "a positive number")` at the start of `withdraw`. It throws if `amount` isn't more than
0, and the error underlines what the caller passed. [Raising your own errors](raising-errors.md) shows the message.

## Catching

`(try body... (catch Type name handler...))` evaluates the body. If the body throws an exception of that type, `name` is
bound to the exception and the handler's value is the value of the `try`.

```lisp
(defn parse-number [text]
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
(defn attempt [(text :type String)] :returns Any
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
(defn check [name]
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
