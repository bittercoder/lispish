# Errors and resources

Lispish errors are .NET exceptions. You catch them by .NET type, throw any .NET exception, and define your own.

## Error messages

An error that nothing catches stops what is running. It says what went wrong and shows the source, with the
expression that failed underlined:

```text
error: Unbound symbol
  ┌─ input:2:4
  │
2 │ (+ totl 1)
  │    ^^^^ nothing is named totl

Did you mean total?
```

Errors like this one add a hint where they can: a name that is spelt much the same, the module to `require`, what a
function takes when it was given too few or too many arguments, or the members a .NET type does have.

When a function is given the wrong type of value, the argument is underlined, and the error says what was expected
and what was given:

```text
error: Type mismatch
  ┌─ input:2:8
  │
2 │ (+ 100 name)
  │        ^^^^ this is a String

The + function expects arguments of this type:

    Number

But this argument has this value:

    "Ada"
```

The exception's message is one line, ending in the line and column. That is what `;error>` checks here and what a
`catch` sees.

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

An error raised inside functions also lists where they were called from, innermost first:

```text
Called from:

    input:2:27, calling price
    input:3:1, calling total
```

The list is partial. A call in [tail position](functions.md#loops-and-recursion) takes the place of the function that
made it, so it leaves no line.

Text that does not parse is shown the same way. A list that is never closed is marked at its `(`, and the
indentation is used to suggest where the `)` was meant to go:

```text
error: Parse error
  ┌─ input:1:1
  │
1 │ (define (f x)
  │ ^ Unterminated list, missing ')'
2 │   (+ x 1)
  │          - a ) is probably missing here

Line 4 is indented as if the list opened on line 1 had been closed.
```

## Raising your own

`(check-arg parameter test expected)` states what a function needs of an argument. When the test fails, the error
underlines what the caller wrote for it, even if the function is in another file.

```lisp
(define (withdraw balance amount)
  (check-arg amount (> amount 0) "a positive number")
  (- balance amount))

(withdraw 100 30)
;=> 70
(withdraw 100 -5)
;error> withdraw: expected a positive number, got -5
```

```text
error: Bad argument
  ┌─ input:1:15
  │
1 │ (withdraw 100 -5)
  │               ^^ this is an Integer

The withdraw function expects this argument to be:

    a positive number

But this argument has this value:

    -5
```

`(raise-error message option...)` raises such an error wherever it is reached. It and `check-arg` take these options:
`:title`, `:blame` (a parameter of the function), `:expected`, `:actual`, `:label`, `:hint` and `:exception`, for a
.NET exception that `catch` can match by type.

```lisp
(define (area shape)
  (case shape
    :square 1
    (raise-error "Unknown shape" :blame shape :hint "Try :square.")))

(try (area :blob)
  (catch System.Exception e (.Detail e)))
;=> "Unknown shape"
```

```lisp
(defexception OutOfRange (Limit))

(define (roll sides)
  (check-arg sides (< sides 100) "less than 100"
    :exception (new OutOfRange "Too many sides" 100))
  sides)

(try (roll 200)
  (catch OutOfRange e (.Limit e)))
;=> 100
```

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

## Your own exceptions

`(defexception Name (field...))` defines a .NET exception class. Make one with a message followed by the values of the
fields, and read each field as a property.

```lisp
(defexception OutOfStock (Item))

(try (throw (new OutOfStock "Sold out" "apples"))
  (catch OutOfStock e
    (list (.Message e) (.Item e))))
;=> ("Sold out" "apples")
```

A field holds any value, unless you give it a type, as in `(Quantity System.Int32)`. `:base` derives from another
exception class, so that a `catch` for the base catches both. The base's fields come first.

```lisp
(defexception OrderError (OrderId))
(defexception PaymentDeclined :base OrderError ((Amount System.Decimal)))

(try (throw (new PaymentDeclined "Card declined" 17 9.99M))
  (catch OrderError e
    (.OrderId e)))
;=> 17
```

## using

`(using (name value...) body...)` is like `let` for things that must be disposed of, such as files and streams. Each
is disposed of when the body is left, last first, even if it throws.

```lisp
(using (reader (new System.IO.StringReader "first\nsecond"))
  (.ReadLine reader))
;=> "first"
```

## Recursion that is too deep

A call that is not in [tail position](functions.md#loops-and-recursion) waits for the one inside it, and only so many
can wait. On your own machine the limit is 10,000, and the error says `Call depth exceeded 10000`, or
`The stack is full` if each call uses so much of the stack that it runs out first. In the browser the stack is much
smaller: the limit is a couple of hundred, and the error says `The stack is full`. Both can be caught, but the fix is
usually to carry a running total in a tail call, or to use a sequence function such as `reduce`.

```lisp
(define (length-of items so-far)
  (if (empty? items)
      so-far
      (length-of (rest items) (+ so-far 1))))

(length-of (apply list (System.Linq.Enumerable:Range 1 5000)) 0)
;=> 5000
```
