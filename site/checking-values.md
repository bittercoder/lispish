# Checking values

Use `expect` where a value arrives from somewhere that declares nothing about it, such as parsed JSON. It returns the
value if it is of the [type](typed-parameters.md), and throws if it isn't.

```lisp
(defrecord order [id total])

(def numbers (expect (List Integer) (list 1 2 3)))
(expect (List Integer) (list 1 "two"))   ;error> expect: item 2 of the value must be Integer, but is "two", a String
```

The error names the item or key that doesn't fit. There's no unchecked cast.

## Testing a value

`matches?` returns `true` if a value is of a type.

```lisp
(matches? (List Integer) (list 1 2))   ;=> true
(matches? {:total Decimal} {:total "12.50"})   ;=> false
```

Inside a `when`, `if`, `and` or `cond` that tests it, the name is known to have that type.
[`lispish check`](typed-parameters.md) uses it, and completion offers the members of a .NET type.

```lisp
(defn host-of [address]
  (when (matches? System.Uri address)
    address.Host))
```

## What doesn't fit

`explain` lists everything in a value that doesn't fit, where `expect` throws for the first.

```lisp
(def found (first (explain (List {:total Decimal}) (list {:total "12.50"}))))
(:at found)   ;=> [0 :total]
(:got found)   ;=> "12.50"
(:type found)   ;=> String
```

`:at` is the path to what's wrong, and positions count from 0. A key that isn't there is named by `:missing`. `:meant`
holds what you probably meant when something is spelled nearly right.

`fits?` compares two types. It returns `true` if every value of the first may be used as the second.

```lisp
(fits? Integer Number)   ;=> true
(fits? Number Integer)   ;=> false
```

## Lazy sequences and large lists

The items of a lazy sequence are checked as they're used, so a sequence with no end can be expected. An item that
doesn't fit throws when you reach it.

```lisp
(def squares (expect (LazySeq Integer) (map (fn [n] (* n n)) (range))))
(first (rest squares))   ;=> 1
```

`matches?` and `explain` don't look at items a lazy sequence hasn't made. A lazy sequence held inside something else,
such as under a key of a dictionary, isn't checked as it's used.

A list, vector, dictionary or set remembers the type it was found to fit. A recursive function with a `(List Integer)`
parameter that calls itself on `(rest numbers)` checks each item once. Adding to the collection checks what you add.

A `where` test or your own `defconstraint` runs every time. So do checks of tuples and of .NET collections, which can
change.
