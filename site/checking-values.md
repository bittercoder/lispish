# Checking values

A value from parsed JSON or a file could be anything. Check it where it arrives, before the rest of your program uses
it. `expect` returns the value if it fits a [type](typed-parameters.md), and throws if it doesn't.

```lisp
(defrecord order [id total])

(def numbers (expect (List Integer) (list 1 2 3)))
(expect (List Integer) (list 1 "two"))   ;error> expect: item 2 of the value must be Integer, but is "two", a String
```

The error names the item or key that doesn't fit. Lispish has no way to assign a type to a value without checking it.

## Testing a value

`matches?` returns `true` if a value is of a type.

```lisp
(matches? (List Integer) (list 1 2))   ;=> true
(matches? {:total Decimal} {:total "12.50"})   ;=> false
```

When you call `matches?` as the test of a `when`, `if`, `and` or `cond`, Lispish knows the value's type in the code that
runs after the test passes. [`lispish check`](typed-parameters.md) uses this. Your editor also suggests the members of a
.NET type:

```lisp
(defn host-of [address] :returns (or String nil)
  (when (matches? System.Uri address)
    (expect String address.Host)))
```

## What doesn't fit

`expect` stops at the first problem. To get all of them, for example to show a user what to fix, call `explain`:

```lisp
(def found (first (explain (List {:total Decimal}) (list {:total "12.50"}))))
(:at found)   ;=> [0 :total]
(:got found)   ;=> "12.50"
(:type found)   ;=> String
```

Each problem is a dictionary. `:at` is the path to the wrong value, with list positions counted from 0. `:got` is the
value and `:type` is its type.

For a missing key, `:missing` names it. If the value has a key that looks like a misspelling of it, `:meant` holds that
key. Checking `{:totl 1M}` against `{:total Decimal}` returns `:missing :total` and `:meant :totl`.

`fits?` compares two types instead of a value and a type. It returns `true` if every value of the first type can be used
as the second.

```lisp
(fits? Integer Number)   ;=> true
(fits? Number Integer)   ;=> false
```

## Lazy sequences and large lists

A lazy sequence produces items only when you ask for them, and may never end. So `expect` checks each item when it's
used. An item that doesn't fit throws at that point.

```lisp
(def squares (expect (LazySeq Integer) (map (fn [n] (* n n)) (range))))
(first (rest squares))   ;=> 1
```

`matches?` and `explain` don't check items that the sequence hasn't produced yet. A lazy sequence inside another value, such as under a dictionary key, doesn't have its items checked.

Checking a long list again and again would be slow. A list, vector, dictionary or set remembers the type it was found to fit.
For example, a recursive function with a `(List Integer)` parameter can call itself with `(rest numbers)`, and each item
is still checked only once. When you add to the collection, only what you add is checked.

This doesn't apply to a `where` test or your own [constraint](constraints.md), which run every time. Tuples and .NET
collections are also checked every time.
