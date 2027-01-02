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

A [library](making-libraries.md) has no `project.lsp`, so its `.csproj` says it. Add this line beside the one that
names `Lispish`:

```xml
<AssemblyMetadata Include="LispishLanguage" Value=":types :loose" />
```

The `Value` is what you would write after `language` in a file.

When strict mode has reported something, `lispish check` ends by telling you which of these to write.

`:types` is the only setting that `language` has so far. It can be `:strict`, the default, or `:loose`. Put
`(language ...)` first in the file, or straight after `(module ...)`.

A file's setting overrides the project's or the library's. A file with `(language :types :strict)` is strict in a
loose project.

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

The same applies to the items that a function passes to your typed function. So `(map double xs)` is reported where
`xs` is declared `List`. Declaring it `(List Integer)` fixes it. This covers `apply`, `map`, `mapcat`, `filter`,
`remove`, `reduce`, `some`, `every?`, `any?`, `take-while` and `sort-by`.

Your own function is covered when a type variable links its parameters, as `A` does here. So is a call of a parameter
that has a function type, such as `(h (first xs))`:

```lisp no-run
(defn each<A> [(h :type (fn [A] A)) (xs :type (List A))] :returns Any
  (map h xs))

(defn double [(n :type Integer)] :returns Integer
  (* n 2))

(defn run [(xs :type List)] :returns Any
  (each double xs))   ; error: the type of each item of xs is unknown until it runs
```

A function type also says what a call gives, and `check` reads it. Here `(price 2)` is an `Integer`, and `(price "tea")`
is reported:

```lisp no-run
(defn total [(price :type (fn [Integer] Integer))] :returns Integer
  (+ (price 2) (price "tea")))   ; error: this is a String
```

A number that a parameter would [convert](types.md#types-and-net) is converted in such a call too, as it runs. So
`(price 2)` passes `2.0` where `price` is a `(fn [Double] Double)`.

This works where the name you call is declared with the function type, or with that type `or` `nil`. A function that
you take out of a collection isn't checked in this way, so what it gives is unknown. Check that result with
[`expect`](checking-values.md).

A parameter of type `Object` takes anything but `nil`, so it can't be given a value of unknown type either.

To fix it, declare the parameter, as in `(n :type Integer)`. For a value from outside your program, check it with
[`expect`](checking-values.md), or test it with `matches?` before the call. This rule doesn't apply to .NET calls.

A declared result works the same way. If a function says `:returns Integer`, you can't return a value of unknown type
from it:

```lisp no-run
(defn age-of [person] :returns Integer
  person)   ; error: the type of person is unknown until it runs
```

To fix it, declare what the value comes from, as in `(person :type Integer)`, or check the result with `expect`.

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

You don't need to declare everything. Lispish works out the types of `loop` variables and rest parameters. When it
knows what a collection holds, it also knows what `nth`, `get` and [destructuring](destructuring.md) take out of it. It
knows what `apply` returns when it knows what the function returns. In a [`receive`](processes.md), if a pattern names a
[union](unions.md) case, its variables get the types of that case's fields. A call to a [protocol](protocols.md)
function gives the `:returns` that the protocol declares.

A .NET method has a known type when it returns a string, a character, a Boolean, an integer, a `Double` or a `Decimal`.
So does a method that returns an array or a collection of those, such as `List<T>`. A generic method doesn't. For a
type that Lispish doesn't know, say what it is with [`expect`](checking-values.md), as
[text and files](text-and-files.md#strict-mode-and-arrays) shows. A static .NET method that returns nothing gives `nil`.

An empty `{}` doesn't say what the map will hold. In a `reduce` that starts with one, check what `get` returns, as in
`(expect Integer (get counts word 0))`.

A variable of `let` that you change with `set!` has the types of every value that you give it. Here `total` is an
`Integer`:

```lisp
(defn sum-to [(n :type Integer)] :returns Integer
  (let [total 0]
    (dotimes [i n]
      (set! total (+ total i)))
    total))

(sum-to 4)   ;=> 6
```

Its type stays unknown if one of the values is unknown or may be `nil`.

It knows what `deref` returns for an atom or [agent](atoms.md#agents), if the file only uses it through its name. This
doesn't work for an agent created with options such as `:error-handler`.

When you `await` a call to a `defn-async` function, you get the type in its `:returns`, or the type worked out from its body. The same is true if you give
the task a name and `await` it later. A [`call` to a server](servers.md#typed-replies) works the same way, with the
`:returns` of the clause that answers it.

The [flow](flows.md) that `flow` or `pipeline` defines has the type `Flow`. You can write that type on a parameter or
after `:returns`. The parameters of a [`defendpoints`](web-services.md) route have the types that you write for them.

You can't pass a [union](unions.md) where one specific case is needed, such as a `shape` to a parameter of type
`circle`. Use `match` to get the case first.

### Function results

In strict mode, every function needs a result type. Either declare it with `:returns`, or let Lispish work it out from
the body. Your editor shows a worked-out type as a hint, with a fix that writes it into your code.

Lispish can work out a recursive function too. This one returns an `Integer`. It gets that from the branch that stops,
and then checks that the other branch agrees:

```lisp
(defn factorial [(n :type Integer)]
  (if (= n 0) 1 (* n (factorial (- n 1)))))

(factorial 5)   ;=> 120
```

The same goes for functions that call each other, for recursive functions with type variables, and for `defn-async`
functions that `await` themselves.

A `defn-async` function that calls itself without `await` returns a task. Lispish can't work that out, so `await` the
call.

A function with type variables can be worked out. `(defn pair<T> [(x :type T)] [x x])` returns a `(Vector T)`, so
`(pair 1)` is a vector of integers.

If Lispish can't work it out, that's an error. This happens with a function that returns an untyped parameter, and with a
function that never returns anything but its own result. If a function can return anything, write
`:returns Any`. Callers then have to check the value before passing it to a typed parameter.

## Other reports

Strict mode also asks a `match` to handle every case, and reports values that may be `nil` or of another type. See
[missing cases and values that may not fit](strict-mode-values.md).

An [atom or a tref](type-names.md#atoms-trefs-and-tasks) keeps the type that it's first declared with, and so does a
[mutable dictionary](collections.md#declaring-the-types-of-a-dictionary). Strict mode reports two things that might break
that while the program runs:

```lisp
(language :types :strict)

(defn bump [(a :type (Atom Integer))] :returns Any (swap! a inc))
(defn reset-hits [(a :type Atom)] :returns Any (bump a))
```

Here `a` may already keep a `String`. Declare it as `(Atom Integer)`. Strict mode also reports a value with no declared
type that you pass as two different types, such as an atom that you pass as an `(Atom Integer)` and then as an
`(Atom Number)`. It asks the same of a record's field, of a `def` or `set!` with a type, and of a declared result. It
also looks inside other types, such as a `(Vector (Atom Integer))`, a map, a shape or a tuple.

For a [mutable dictionary](collections.md#declaring-the-types-of-a-dictionary), strict mode also reports one declared
with `Int32` values that you pass where `Integer` is declared, and the other way round.

## What it doesn't find

Strict mode doesn't check that every value will fit. See [what strict mode doesn't find](strict-mode-limits.md).
