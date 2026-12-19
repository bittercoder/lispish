# Raising your own errors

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

The underline is in the caller's file, not in the module that checks:

```lisp no-run
;; bank.lsp
(module bank (export withdraw))

(define (withdraw balance amount)
  (check-arg amount (> amount 0) "a positive number")
  (- balance amount))
```

```lisp no-run
;; main.lsp
(require "bank.lsp" :as bank)
(bank/withdraw 100 (- 0 5))
```

```text
error: Bad argument
  ┌─ main.lsp:2:20
  │
2 │ (bank/withdraw 100 (- 0 5))
  │                    ^^^^^^^ this is an Integer

The withdraw function expects this argument to be:

    a positive number

But this argument has this value:

    -5
```

## `raise-error` and the options

`(raise-error message option...)` raises such an error wherever it is reached. `check-arg` is a macro over it, and takes
the same options after what was expected. The message of `raise-error` may be `nil`, to have one made from the options.

| Option | What it does |
| --- | --- |
| `:title text` | the first line. It is `Bad argument` when a parameter is blamed or something was expected, else the message |
| `:blame parameter` | underlines what the caller wrote for this parameter of a function around the code |
| `:expected text` | what was expected |
| `:actual value` | what was found instead; a blamed parameter's value if not given |
| `:label text` | what to write under the underline; `this is a String`, and so on, if not given |
| `:hint text` | a paragraph at the end |
| `:exception exception` | a .NET exception to raise, so that `catch` can match its type |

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

## Where the underline goes

`:blame` names the parameter itself, so it works from a function written inside the one that has it. Where there is no
expression for the argument, the whole call is underlined and the value shown: with `apply`, a function passed to `map`,
or a function that Lispish's library or .NET calls. A rest parameter is underlined only when it took exactly one
argument. A call in tail position is underlined like any other. Without `:blame`, the check itself is underlined.

The error's position is that of the argument from the moment it is raised, so a `catch` inside the function sees it
too, and so does a check in a `lazy-seq` that is read later.

Raising an error does not read a lazy sequence in order to show it, as it may be endless: what has not been produced
yet is shown as `...`. A call that passes its checks pays only for the test.

## Checking only after a failure

`(check-on-error parameter test expected expression)` gives the value of the expression. Only if that fails is the test
tried, and if it is false the parameter is blamed. Otherwise the original error stands, as does any exception that .NET
threw, to be caught by its type. Use it where the test costs too much to run every time. `get`, `has?` and `put!` do.

```lisp
(define (double-it n)
  (check-on-error n (instance? (typeof System.Int64) n) "a whole number"
    (* 2 n)))

(double-it 4)
;=> 8
(double-it "four")
;error> double-it: expected a whole number, got "four"
```
