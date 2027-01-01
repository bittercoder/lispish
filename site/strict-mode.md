# Strict mode

When Lispish can't tell what type a value has, a mistake there shows up only when the program runs.
*Strict mode* makes `lispish check` and your editor report every place where a type is unknown. It's on by default, so
you don't have to write anything:

```lisp
(defn total [(prices :type (List Integer))] :returns Integer
  (reduce + 0 prices))

(total (list 3 4))   ;=> 7
```

Strict mode doesn't change how your program runs. A program with reports still runs.

## Turning it off

To turn strict mode off for one file, write `(language :types :loose)` at the top. `check` and your editor then stop
asking about unknown types. They still report a value that can't fit:

```lisp
(language :types :loose)

(defn double [n] (* n 2))

(double 4)   ;=> 8
```

To turn it off for every file of a [project](projects.md), add `(:language :types :loose)` to `project.lsp`.

`:types` is the only setting that `language` has so far. It can be `:strict`, the default, or `:loose`. Put
`(language ...)` first in the file, or straight after `(module ...)`.

A file's setting overrides the project's. A file with `(language :types :strict)` is strict in a loose project.

Problems inside the packages that you use aren't reported. A call from your code is still checked, so you may have to
check what a package returns with [`expect`](checking-values.md).

While a form is still missing a closing bracket, strict mode says nothing about the file.

### Listing the reports

To get strict mode's reports as data, call `(strict-check my.module)` on a loaded module. With no argument, it checks
your own definitions. It works in a loose file too, so you can try strict mode before you turn it back on.

```lisp
(defn id [x] x)

(:title (first (strict-check)))
;=> "Result of unknown type"
```

## Unknown values

You can't pass a value of unknown type to a parameter that has a type. This includes the parameters of built-in
functions:

```lisp no-run
(defn double [n] :returns Integer
  (* n 2))   ; error: the type of n is unknown until it runs
```

To fix it, declare the parameter, as in `(n :type Integer)`. For a value from outside your program, check it with
[`expect`](checking-values.md), or test it with `matches?` before the call. This rule doesn't apply to .NET calls.

A test in your code also tells Lispish the type. After a test such as `matches?`, `number?` or `list?`, the type is
known in the code that runs when it's true. With [`check-arg`](raising-errors.md), it's known in all the code that
follows:

```lisp
(defn double [n] :returns Number
  (check-arg n (number? n) "a number")
  (* n 2))
```

The same happens after a `when` or `unless` that throws. The code below it only runs if the test let it through:

```lisp
(defn half [n] :returns Number
  (unless (number? n) (raise-error "half needs a number"))
  (/ n 2))

(half 8)   ;=> 4
```

You don't need to declare everything. Lispish works out the types of `loop` variables, destructured names and rest
parameters. It also knows what `nth`, `get`, `apply` and static .NET methods return. In a [`receive`](processes.md), if a
pattern names a [union](unions.md) case, its variables get the types of that case's fields.

It knows what `deref` returns for an atom or [agent](atoms.md#agents), if the file only uses it through its name. This
doesn't work for an agent created with options such as `:error-handler`.

When you `await` a call to a `defn-async` function, you get the type in its `:returns`. The same is true if you give
the task a name and `await` it later.

The [flow](flows.md) that `flow` or `pipeline` defines has the type `Flow`. You can write that type on a parameter or
after `:returns`. The parameters of a [`defendpoints`](web-services.md) route have the types that you write for them.

You can't pass a [union](unions.md) where one specific case is needed, such as a `shape` to a parameter of type
`circle`. Use `match` to get the case first.

### Function results

In strict mode, every function needs a result type. Either declare it with `:returns`, or let Lispish work it out from
the body. Your editor shows a worked-out type as a hint, with a fix that writes it into your code.

If Lispish can't work it out, that's an error. This happens with a recursive function, or one that returns an untyped
parameter. If a function can return anything, write `:returns Any`. Callers then have to check the value before passing it
to a typed parameter.

## Every case

A `match` on a [union](unions.md)
must always handle every case or end with `:else`. Strict mode asks the same of a `match` on an
[enum or a `one-of`](value-sets.md). If the value can also be `nil`, add a clause for `nil`.

The same applies to other declared types. Handle each type in an `(or ...)`, both `true` and `false`, and both empty and
non-empty lists. A .NET enum can hold numbers without a name, so it always needs `:else` or `_`. Strict mode also warns
about a clause that can never match.

```lisp no-run
(defenum Colour :red :green)

(defn name-of [(c :type Colour)] :returns String
  (match c :red "R"))   ; error: missing :green
```

You can only read a key from a union if every possible case has it. Otherwise, use `match`, or test for the case
first:

```lisp no-run
(defunion Payment (paid amount) (refused reason))

(defn amount-of [(p :type Payment)]
  (:amount p))   ; error: refused has no key :amount
```

## Values that might not fit

Strict mode also reports some values whose type is known, but might still be wrong where you use them.

### Values that may be nil

In strict mode, you can't use a value that may be `nil` where `nil` isn't accepted:

```lisp no-run
(defn greet [(name :type (or String nil))] :returns String
  name)   ; error: name may be nil
```

You can fix this in three ways. Give a fallback value with `??`, test the value with `some?` or `if-let`, or declare the
result as `(or String nil)`. This example uses `??`:

```lisp
(defn greet [(name :type (or String nil))] :returns String
  (?? name "friend"))
```

A test also works on a key. Test `(:name p)` with `some?`, and `(:name p)` is not `nil` in the code that the test
guards:

```lisp
(deftype Person {:name (or String nil) :nick (Optional String)})

(defn greet [(p :type Person)] :returns String
  (if (some? (:name p)) (:name p) "friend"))
```

A key marked `Optional`, such as `:nick`, may be missing, so `(:nick p)` may be `nil`. Check for it with
`(has? p :nick)`. You can also stop early. After `(when (nil? x) (raise-error "no name"))`, strict mode knows that `x` is not `nil`. This
works inside a function and at the top level of a file.

These errors have the code `may-be-nil`. Where the fix is to declare a type that takes `nil`, your editor offers it as a
quick fix.

`first`, `second`, `last`, `nth` and `get` return `nil` when there's nothing to return, such as the first item of an empty
list. Using that `nil` where it isn't accepted has its own code, `nil-lookup`. Reading a key that a shape declares with
`get` is the exception. It is reported as `may-be-nil`, as `(:nick p)` is. You can change how your editor shows
either code with `lispish.diagnostics.severity`.

The `nil` keeps that code when it passes through `if`, `cond` or `??`. It also keeps it when you read a key from it, as
in `(:name (first people))`.

### Another member of an or

Say `id` is a string or a number, and your function has to return a string. Returning `id` is wrong when it's a number:

```lisp no-run
(defn label [(id :type (or String Integer))] :returns String
  id)   ; error: id may be another type
```

Test which type it is first, with [`match`](pattern-matching.md) or `matches?`:

```lisp
(defn label [(id :type (or String Integer))] :returns String
  (if (matches? String id) id (str "#" id)))
```

These errors have the code `other-case`. This is only reported for a name whose type you declared.

## What it doesn't find

Strict mode doesn't check that every value will fit. It doesn't report the following mistakes, which can still cause an
error or a wrong value when the program runs:

- A function's result or a `let` name that may be of another type.
- A misspelled key of a map shape, such as `(:nam o)`.
- Using `set!` to give a property a value of the wrong type, in some places. Lispish reports it when the object was made
  with `new`, is the first parameter of a method, or is a parameter declared with a class, as in `(box :type Box)`. The
  class has to declare the property itself, with `defclass` in the same file. Other objects aren't checked, such as those
  of a .NET class.
- A misspelled member of a .NET value whose type may have subclasses, such as a `System.IO.Stream`. See
  [.NET members](editor-warnings.md#net-members).
- A function declared to return a type variable, such as `A`, that returns something else. This is missed when the value
  comes from a call that was passed an `A`. It's also missed after an `if`, `cond` or `match` that tests such a value.

`Int32` limits a number to a range, but arithmetic can leave that range. `(+ x 1)` is an `Integer`, so it may not fit a
result declared `Int32`. Dividing two integers can return a ratio. Use `Integer` and `Number` for your own values, and
`Int32` or `Double` where .NET requires them.
