# What strict mode doesn't find

[Strict mode](strict-mode.md) reports every place where a type is unknown, with some exceptions. It doesn't check that
every value will fit, either. So a file with no reports can still fail when it runs.

Here `half` takes an `Integer`. `f` passes it a `Number`, which could be `1.5`. Strict mode says nothing, and the call
fails:

```lisp
(defn half [(n :type Integer)] :returns Number
  (/ n 2))

(defn f [(x :type Number)] :returns Number
  (half x))

(f 1.5)
;error> half: n must be Integer
```

## Values that may not fit

None of these is reported:

- A value that fails a `where` test, such as an odd number given where `(where Integer even? "an even number")` is wanted. Only running
  the test can tell.
- A broader type than the code takes: a `Number` for an `Integer`, an `Object` for a `String`, or a `(Seq Integer)` for
  a `(List Integer)`. This is so for a type that you declared and for one that Lispish worked out. A
  [union](unions.md) given where one of its cases is wanted is the exception, and it's reported.
- A key that may be missing. A plain `Map`, a map with an `Optional` key, or a map shape without the key can go where
  `{:name String}` is wanted.
- A value that may be of another type, when you didn't declare the `(or ...)`. One example is `(if ready 1 "a")`, passed
  where a string is taken.
- What `(expect Any x)` returns. `Any` means that every value is accepted, so `expect` checks nothing.

A declared `(or ...)` is different, and strict mode reports
[another member of an or](strict-mode-values.md#another-member-of-an-or). It misses one case: an item that `first`
returns and `??` passes on, as in `(?? (first ids) 0)`.

Numbers can also outgrow their type. `Int32` limits a number to a range, and `(+ x 1)` may leave it. Dividing two
integers can return a ratio. This means `(/ x 2)` may not fit a result declared `Integer`.

Use `Integer` and `Number` for your own values. Use `Int32` or `Double` where .NET requires them.

## Functions and unknown values

A parameter declared with a function type, `Function` or `Object` accepts a value of unknown type without a report.
`Object` refuses `nil`, and the unknown value may be `nil`. The
same is true of a function that declares `:returns Object` or `:returns Function`.

Strict mode also doesn't check what a function is given when other code calls it. That happens when you call a parameter
such as `g` here. It also happens with `apply`, and with `map` on a plain `List`:

```lisp
(defn half [(n :type Integer)] :returns Number
  (/ n 2))

(defn call-it [(g :type Function)] :returns Any
  (g "a"))

(call-it half)
;error> half: n must be Integer
```

## .NET, maps and objects

- An argument of a .NET call isn't checked, even one that can never fit, such as `(System.Math:Sqrt "a")`. .NET picks
  the method when the program runs. The [members of a typed dictionary](collections.md#declaring-the-types-of-a-dictionary) are checked.
- A misspelled key of a map shape, such as `(:nam o)`, returns `nil`.
- A misspelled member of a .NET value whose type may have subclasses, such as a `System.IO.Stream`, isn't reported. See
  [.NET members](editor-warnings.md#net-members).
- Using `set!` to give a property a value of the wrong type is reported for some objects only. The class has to declare
  the property with `defclass` in the same file. The object has to be made with `new`, be the first parameter of a
  method, or be a parameter declared with that class, as in `(box :type Box)`.

## Atoms

An `(Atom Integer)` can be passed to a parameter declared `Atom`. That function can put a `String` in it without a
report.

## Type variables

A function declared to return a type variable, such as `A`, may return something else. This is missed when the value
comes from a call that was passed an `A`. It's also missed after an `if`, `cond` or `match` that tests such a value, or after `set!` changes the name that's returned.
