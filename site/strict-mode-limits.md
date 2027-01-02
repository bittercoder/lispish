# What strict mode doesn't find

[Strict mode](strict-mode.md) doesn't check that every value will fit. A file with no reports can still fail when it runs.

Here `half` takes an `Integer`. `f` passes it `(+ x 1.5)`, which isn't a whole number. Lispish worked that type out, so
strict mode says nothing, and the call fails:

```lisp
(defn half [(n :type Integer)] :returns Number
  (/ n 2))

(defn f [(x :type Integer)] :returns Number
  (half (+ x 1.5)))

(f 1)
;error> half: n must be Integer
```

## Values that may not fit

None of these is reported:

- A value that fails a [`where` test](type-names.md#constraints-and-tests), such as an odd number given where `(where Integer even? "an even number")` is wanted. Only running
  the test can tell.
- A broader type that Lispish worked out, as in the example above. Only a
  [type that you declared](strict-mode-values.md#a-broader-type) is reported.
- A plain `Map` where `{:name String}` is wanted. It may not have the key.
- What `(expect Any x)` returns. `Any` means that every value is accepted, so `expect` checks nothing.

Numbers can also outgrow their type. `Int32` limits a number to a range, and `(+ x 1)` may leave it. Dividing two
integers can return a [ratio](numbers.md#integers-and-ratios), so `(/ x 2)` may not fit a result declared `Integer`.

## Functions and unknown values

A parameter declared with a function type or `Function` accepts a value of unknown type without a report. The same is
true of a function that declares `:returns Function`.

Strict mode also doesn't check what you pass when you call a parameter declared `Function`, such as `g` here. The same
goes for what `apply` passes to it:

```lisp
(defn half [(n :type Integer)] :returns Number
  (/ n 2))

(defn call-it [(g :type Function)] :returns Any
  (g "a"))

(call-it half)
;error> half: n must be Integer
```

## .NET, maps and objects

- An argument of a .NET call isn't reported when its type is unknown or broad, such as `Object`. .NET picks the method
  when the program runs. The [members of a typed dictionary](collections.md#declaring-the-types-of-a-dictionary) are
  checked.
- A misspelled key of a map shape, such as `(:nam o)`, returns `nil`.
- A misspelled member of a .NET value whose type may have subclasses, such as a `System.IO.Stream`, isn't reported. See
  [.NET members](editor-warnings.md#net-members).
- Using `set!` to give a property a value of the wrong type is reported for some objects only. The class has to declare
  the property with `defclass` in the same file. The object has to be made with `new`, be the first parameter of a
  method, or be a parameter declared with that class, as in `(box :type Box)`.

## Atoms

An [`(Atom Integer)`](type-names.md#atoms-trefs-and-tasks) can be passed to a parameter declared `Atom`. That function can put a `String` in it without a
report.

## Type variables

A function declared to return a type variable, such as `A`, may return something else. This is missed when the value
comes from a call that was passed an `A`. It's also missed after an `if`, `cond` or `match` that tests such a value, or after `set!` changes the name that's returned.
