# Raising your own errors

`(check-arg parameter test expected)` states what a function needs of an argument. When the test fails, the error
underlines what the caller wrote for it, even in another file.

```lisp
(defn withdraw [(balance :type Number) (amount :type Number)]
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

If `withdraw` were in a module, the underline would still be in the caller's file.

```lisp no-run
;; bank.lsp
(module bank (export withdraw))

(defn withdraw [(balance :type Number) (amount :type Number)]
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

`(raise-error message option...)` raises the same kind of error wherever the program reaches it. `check-arg` is a macro
over it and takes the same options. The message can be `nil`, to have one made from the options.

| Option | What it sets |
| --- | --- |
| `:title text` | the first line. The default is `Bad argument` if a parameter is blamed or something is expected, else the message |
| `:blame parameter` | the parameter whose argument is underlined |
| `:item index` | which argument of a blamed rest parameter is underlined, counting from 0 |
| `:expected text` | what was expected |
| `:actual value` | what was found instead. The default is the blamed parameter's value |
| `:explanation text` | the paragraph under the first line. The default is the message. `nil` leaves it out |
| `:label text` | the text under the underline, such as `this is a String` |
| `:hint text` | a paragraph at the end |
| `:exception exception` | a .NET exception to throw, so that `catch` can match its type |
| `:fix code` | code to put in place of the blamed argument |
| `:fixes codes` | a list of pieces of code, when more than one would do |
| `:fix-title text` | what a single fix does. The default is `Replace ... with ...` |
| `:confidence level` | `:certain`, `:likely` (the default) or `:suggestion`, for a single fix |

```lisp
(defn area [(shape :type Keyword)] :returns Integer
  (case shape
    :square 1
    (raise-error "Unknown shape" :blame shape :hint "Try :square.")))

(try (area :blob)
  (catch System.Exception e (.Detail e)))
;=> "Unknown shape"
```

```lisp
(defexception OutOfRange [Limit])

(defn roll [(sides :type Integer)]
  (check-arg sides (< sides 100) "less than 100"
    :exception (new OutOfRange "Too many sides" 100))
  sides)

(try (roll 200)
  (catch OutOfRange e (.Limit e)))
;=> 100
```

A **fix** is shown as your line with the new code in place of the argument. Give the code as a string.

```lisp
(defn set-volume [(level :type Integer)]
  (check-arg level (<= level 10) "a number from 0 to 10" :fix "10")
  level)

(set-volume 11)
;error> set-volume: expected a number from 0 to 10, got 11
```

The error ends like this:

```text
Replace 11 with 10

    (set-volume 10)
```

If there's a `:hint`, it introduces the code in place of the title. `:fix` needs `:blame`. No fix is shown when there's
no expression for the argument.

## Where the underline goes

`:blame` names a parameter of a function around the code, so an inner function can blame it too. Without `:blame`, the
`check-arg` or `raise-error` itself is underlined.

The whole call is underlined, and the value shown, when there's no expression for the argument. That happens with
`apply`, a function passed to `map`, and calls made by Lispish's library or by .NET. When a rest parameter took more
than one argument, say which to underline with `:item`.

A `catch` inside the function sees the argument's line and column too. So does a check in a
[`lazy-seq`](lazy.md) that's read later.

The error never reads a lazy sequence to show it, as it may be endless. What hasn't been produced is shown as `...`. A
call that passes its checks only pays for the test.

### In a macro

In [a macro](macros.md), `:blame` can name one of the macro's parameters. The underline goes under the code that was
passed for it.

```lisp
(defmacro defconstant [name value]
  (check-arg name (symbol? name) "a name")
  `(def ~name ~value))

(defconstant 5 10)
;error> defconstant: expected a name, got 5
```

A `raise-error` or `throw` in a macro that blames nothing is shown at the call of the macro.

## Checking only after a failure

`(check-on-error parameter test expected expression)` returns the value of the expression. The test runs only if the
expression fails. Use it where the test costs too much to run every time, as `get`, `has?` and `put!` do.

```lisp
(language :types :loose)   ; the check is on a value that could be anything
(defn double-it [n]
  (check-on-error n (instance? (typeof System.Int64) n) "a whole number"
    (* 2 n)))

(double-it 4)
;=> 8
(double-it "four")
;error> double-it: expected a whole number, got "four"
```

If the test is false, the parameter is blamed. Otherwise you get the original error. An exception thrown by .NET is
always left as it is, so you can catch it by type.
