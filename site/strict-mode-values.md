# Missing cases and values that may not fit

[Strict mode](strict-mode.md) also reports mistakes where Lispish knows the type of a value. A `match` may leave out a
case, or a value may be `nil` or of another type than the code takes. Strict mode is on by default.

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

Strict mode asks this of every type it knows, except `Any`. No list of clauses can name every `Integer` or `String`.
Add `:else`, or a [type pattern](pattern-matching.md#constants-and-types) that takes the whole type. A `case` on such a
value needs a default.

```lisp no-run
(defn word [(n :type Integer)] :returns String
  (match n 1 "one"))   ; error: missing Integer
```

Inside a clause with a type pattern, strict mode also knows the type of the value you matched. A later clause knows
what it isn't.

```lisp
(defn size [(x :type (or String Integer))] :returns Integer
  (match x
    (String _) (count x)
    :else (+ x 1)))
```

You can only read a key from a union if every possible case has it. Otherwise, use `match`, or test for the case
first:

```lisp no-run
(defunion Payment (paid amount) (refused reason))

(defn amount-of [(p :type Payment)]
  (:amount p))   ; error: refused has no key :amount
```

## Values that may be nil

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

Lispish knows the keys of a map that you write out, such as `{:host "localhost"}`. Reading a key that the map doesn't
have gives `nil`. Using that `nil` where it isn't accepted always fails, so loose mode reports it too.

A default that you give to `get` takes the place of the `nil`:

```lisp
(def defaults {:host "localhost"})

(defn port [] :returns Integer
  (get defaults :port 80))
```

A key that is a name or a call is only known when the program runs. It could be the key that you ask for. Lispish
doesn't assume that such a map lacks a key.

## Another member of an or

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

These errors have the code `other-case`. Strict mode reports them when the `(or ...)` comes from a type that you
declared. The value can be the declared name or a copy of it, such as `shown` in `(let [shown id] ...)`. It can also be
a record field such as `(:id order)` or a call to a function with an `(or ...)` in its `:returns`. It can also be
an item of a declared collection, such as `(first ids)` where `ids` is a `(Vector (or String Integer))`.
Some cases are missed: see [what strict mode doesn't find](strict-mode-limits.md#values-that-may-not-fit).

They're also reported when your own branches give different types, as in `(if ready 1 "a")` passed where a string is
taken.

A lookup is reported too when only its `nil` would be accepted. `count` takes `nil` but no number, so this fails for
every list that has an item:

```lisp no-run
(defn digits [(ids :type (List Integer))] :returns Integer
  (count (first ids)))   ; error: (first ids) may be another type
```

A test narrows the type in the code that it guards. This works on a field too, so after `(matches? String (:id order))`,
`(:id order)` is a string.

## A broader type

A type that you declared can take more than the code wants. A `Number` may not be an `Integer`:

```lisp no-run
(defn half [(n :type Integer)] :returns Number
  (/ n 2))

(defn f [(x :type Number)] :returns Number
  (half x))   ; error: x may be another type
```

Test it first, as in `(if (integer? x) (half x) 0)`, or declare `x` as an `Integer`.

The same applies to a `(Seq Integer)` where a list is taken, and to an `Object` where a string is taken. It also applies
to a shape that may lack a key that's needed. These have the code `other-case` too.

Some broader types aren't reported:

- an `Integer` where a sized type such as `Int32` is taken
- a plain `Map` where a shape is taken
- a plain `List` where a `(List Integer)` is taken, as nothing is known of its items
