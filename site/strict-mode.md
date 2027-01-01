# Strict mode

Strict mode asks `lispish check` and your editor to report code whose types can't be told before it runs. Turn it on for
one file with `(language :types :strict)` at the top:

```lisp
(language :types :strict)

(defn total [(prices :type (List Integer))] :returns Integer
  (reduce + 0 prices))

(total (list 3 4))   ;=> 7
```

To turn it on for every file of a [project](projects.md), add `(:language :types :strict)` to `project.lsp`. A program
runs the same way in strict mode as out of it.

## Language settings

`language` takes names and values in pairs. `:types` is the only setting so far, and it is `:strict` or `:loose`.
`:loose` is the default.

A file's `(language ...)` is its first form, or the one straight after `(module ...)`. It overrides the project's
`(:language ...)`. Each file is judged by its own settings, so a strict project reports nothing about the code of a
library it uses.

```lisp no-run
(language :types :loose)   ; this file only, in a strict project
```

## Function results

Every function needs a result type, either declared with `:returns` or worked out from its body. Where Lispish works
one out, your editor shows it as a hint, with a fix that writes it down. A result it can't work out is an error, such as
that of a recursive function or of one that gives back an untyped parameter.

## Unknown values

A value of unknown type can't be given to a parameter that has a type, including a built-in function's:

```lisp no-run
(defn double [n] :returns Integer
  (* n 2))   ; error: the type of n is unknown until it runs
```

Declare the parameter, as in `(n :type Integer)`. For a value from outside, check it with
[`expect`](checking-values.md), or ask with `matches?` before the call. .NET calls aren't held to this.

## Every case

A `match` over an [enum or a set of values](value-sets.md), or over a [union](unions.md) of records, has to cover every
case, or end with `:else`. An enum that allows `nil` needs a clause for `nil` too.

The declared type also asks for each member of an `(or ...)`, for `true` and `false`, and for empty and non-empty
lists. A .NET enum can hold a number that has no name, so it needs `:else` or `_`. Strict mode warns about a clause
that no value of the type fits.

```lisp no-run
(defenum Colour :red :green)

(defn name-of [(c :type Colour)] :returns String
  (match c :red "R"))   ; error: missing :green
```

A key of a union has to be in every case that the value can be. Take the value apart with `match`, or test it first:

```lisp no-run
(defunion Payment (paid amount) (refused reason))

(defn amount-of [(p :type Payment)]
  (:amount p))   ; error: refused has no key :amount
```

## Before you turn it on

`(strict-check my.module)` lists what strict mode would report of a loaded module. Without a module it looks at what is
written and defined here.

```lisp
(defn id [x] x)

(:title (first (strict-check)))
;=> "Result of unknown type"
```
