# Throwing and catching

# Errors and resources

Lispish errors are .NET exceptions. You catch them by .NET type, throw any .NET exception, and define your own.

## Error messages

An error that nothing catches stops what is running and says what went wrong, followed by the line and column.

```lisp
(define (add-one x) (+ x 1))
(add-one "a")
;error> +: not a number: "a"
```

```lisp
(.Substring "abc" 5)
;error> .Substring failed
```

The message of a .NET exception comes from .NET, and .NET chooses its wording.

## Throwing

`(throw exception)` takes a .NET exception object, made with `new`. It cannot throw a string or a number.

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

## Catching

`(try body... (catch Type name handler...))` runs the body. If it throws an exception of that type, `name` is bound to
the exception and the handler gives the value of the whole `try`.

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

There can be several `catch` clauses. The first that matches wins, so put specific types before general ones. `or`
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

A pattern can also require values of the exception's properties, as `(Type :Property value...)`. `:when` adds any
test you like. A clause that does not match is passed over.

```lisp
(define (check name)
  (try (throw (new System.ArgumentException "Bad value" name))
    (catch (System.ArgumentException :ParamName "age") e "check the age")
    (catch System.ArgumentException e :when (= (.ParamName e) "name") "check the name")
    (catch System.ArgumentException e "something else")))

(map check (list "age" "name" "size"))
;=> ("check the age" "check the name" "something else")
```

Errors from Lispish itself, such as an unknown name, are caught by `System.Exception`. Their `.Message` ends with the
line and column, and `.Detail` leaves that off.

```lisp
(try (no-such-function)
  (catch System.Exception e (.Detail e)))
;=> "Unbound symbol: no-such-function"
```

`(throw e)` inside a handler throws the same exception again.
