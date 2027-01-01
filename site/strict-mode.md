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
that of a recursive function or of one that gives back an untyped parameter. For a function that can return any value,
write `:returns Any`. Its caller then has to check the value before it passes it to a typed parameter.

## Unknown values

A value of unknown type can't be given to a parameter that has a type, including a built-in function's:

```lisp no-run
(defn double [n] :returns Integer
  (* n 2))   ; error: the type of n is unknown until it runs
```

Declare the parameter, as in `(n :type Integer)`. For a value from outside, check it with
[`expect`](checking-values.md), or ask with `matches?` before the call. .NET calls aren't held to this.

A test in code tells the type too. `matches?`, `number?` and `list?` do it for the code that runs when they're true.
[`check-arg`](raising-errors.md) does it for the code after it:

```lisp
(defn double [n] :returns Number
  (check-arg n (number? n) "a number")
  (* n 2))
```

Lispish works out the types of `loop` names, names taken apart by a pattern, rest parameters, and what `nth`, `get`,
`apply` and static .NET methods return. In a [`receive`](processes.md), a pattern that names a case of a
[union](unions.md) gives its names the types of that case's fields.

It also works out what `deref` returns for an atom or [agent](atoms.md#agents) that the file only uses by name. An
agent that's made with anything but its value, such as `:error-handler`, isn't followed.

`await` of a call to a `defn-async` function has the type that the function declares with `:returns`.

A [union](unions.md) can't be given where one of its cases is wanted, such as a `shape` to a parameter declared
`circle`. Take it apart with `match` first.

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

## Values that may be nil

A value that may be `nil` can't be used where `nil` isn't taken:

```lisp no-run
(defn greet [(name :type (or String nil))] :returns String
  name)   ; error: name may be nil
```

Give a value for `nil` with `??`, test with `some?` or `if-let`, or declare `(or String nil)`:

```lisp
(defn greet [(name :type (or String nil))] :returns String
  (?? name "friend"))
```

These errors have the code `may-be-nil`. You can change how your editor shows them with
`lispish.diagnostics.severity`. The `nil` that `first`, `second`, `last`, `nth` and `get` give when there's nothing to give has its own
code, `nil-lookup`, so you can turn it down by itself.

## Another member of an or

A value declared as an `(or ...)` can't be used where only some of its members are taken:

```lisp no-run
(defn label [(id :type (or String Integer))] :returns String
  id)   ; error: id may be another type
```

Test which it is first, with [`match`](pattern-matching.md) or `matches?`:

```lisp
(defn label [(id :type (or String Integer))] :returns String
  (if (matches? String id) id (str "#" id)))
```

These errors have the code `other-case`. Only a name whose type you declared is reported this way.

## What it doesn't find

Strict mode asks whether a type is known, whether a value may be `nil` and whether a declared `(or ...)` fits. Any other known type that only might fit
passes, and so do the mistakes below. A program with one of them can fail a type check when it runs, or give a wrong
value.

- A function's result or a `let` name that may be of another type.
- A misspelled key of a map shape, such as `(:nam o)`.
- `set!` giving a property another type, where the object's class isn't known, as with an untyped parameter.
- A misspelled member of a .NET value whose type may have subclasses, such as a `System.IO.Stream`. See
  [.NET members](editor-warnings.md#net-members).
- A function declared to return a type variable, such as `A`, that returns the result of a call which is given an `A`,
  or returns another type after an `if`, `cond` or `match` that tests such a value.

`Int32` is a range that's checked, and arithmetic doesn't stay inside it: `(+ x 1)` is an `Integer`, so it may not fit
a result declared `Int32`. Dividing two integers can give a ratio. Use `Integer` and `Number` for your own values, and
`Int32` or `Double` where .NET asks for them.

## Before you turn it on

`(strict-check my.module)` lists what strict mode would report of a loaded module. Without a module it looks at what is
written and defined here.

```lisp
(defn id [x] x)

(:title (first (strict-check)))
;=> "Result of unknown type"
```
