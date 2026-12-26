# Collections

Vectors, maps and sets are Lispish's immutable collections. Together with [lists](lists.md), they're the ones to use
by default. They can be sent between [processes](processes.md) without being copied.

```lisp
#(1 2 3)        ; a vector
;=> #(1 2 3)
{:name "Ada"}   ; a map
;=> {:name "Ada"}
#{1}            ; a set
;=> #{1}
```

The items of a literal are evaluated, as in Clojure. Quote a literal to get the data instead.

```lisp
{:total (+ 1 2)}
;=> {:total 3}
'{:total (+ 1 2)}
;=> {:total (+ 1 2)}
```

## Vectors

A vector is a fixed run of values that you read by position. Write `[...]` or `#(...)`, or call `vector`.

```lisp
[1 (+ 1 1) 3]
;=> #(1 2 3)
```

```lisp
(define v (vector 1 (+ 1 1) 3))

v
;=> #(1 2 3)
(nth 1 v)
;=> 2
(count v)
;=> 3
(vector? v)
;=> true
(= v (list 1 2 3))
;=> true
```

A vector is a [sequence](sequences.md). Functions such as `map` and `filter` take one and return a lazy sequence.

## Maps and sets

A map holds values by key, and a set holds each item once. `assoc` and `dissoc` return a changed copy of a map. `conj`
and `disj` do the same for a set. The original stays as it was.

```lisp
(define book {:title "Emma"})

(count (assoc book :year 1815))
;=> 2
(dissoc book :title)
;=> {}
book
;=> {:title "Emma"}
(conj #{1} 1)
;=> #{1}
(disj #{1 2} 1)
;=> #{2}
```

`get` reads a map's value by key, and you can give it a default. `has?` tests for a key in a map or an item in a set.

```lisp
(define book {:title "Emma"})

(get book :title)
;=> "Emma"
(get book :year 0)
;=> 0
(has? book :title)
;=> true
(has? #{1 2} 2)
;=> true
```

A map, set or vector can also be [called to look something up](keywords.md#looking-things-up).

To read a list, vector or string by position, use `nth` or `.ToCharArray`. `get` only reads dictionaries, and `has?`
only dictionaries and sets.

```lisp
(get #(1 2) 0)
;error> get: expected a dictionary
```

```lisp
(get #{1} 1)
;error> get: expected a dictionary
```

`hash-map` and `set` build from their arguments. A key can be any value. Writing a key twice in `{...}`, or an item
twice in `#{...}`, is an error.

```lisp
(hash-map :n (+ 1 2))
;=> {:n 3}
(set 1 2 2)
;=> #{1 2}
```

A map or set is a sequence in no particular order. The items of a map are its entries, each a two item vector. `keys`
and `vals` return a map's keys and values, and `hash-map?` and `set?` test the type.

```lisp
(first {:a 1})
;=> #(:a 1)
(keys {:a 1})
;=> (:a)
(vals {:a 1})
;=> (1)
```

[`match`](matching-data.md#dictionaries) has no pattern for a map yet, so read one with `get`. Maps and sets are built
on `System.Collections.Immutable`, so a changed copy shares most of its storage with the original.

## Atoms

An atom holds one value that any process can read and change. Put an immutable value in it, such as a number or a map.
`swap!` replaces the value with what a function returns for it. `(deref counter)` returns the value, and `@counter`
is short for it.

```lisp
(define counter (atom 0))

(swap! counter inc)
;=> 1
(swap! counter + 10)
;=> 11
(deref counter)
;=> 11
(reset! counter 0)
;=> 0
(compare-and-set! counter 0 5)
;=> true
(compare-and-set! counter 0 6)
;=> false
```

`swap!` never loses another process's change. If the atom changed while your function ran, it runs the function again
on the new value. So the function shouldn't have side effects.

`atom?` tests for an atom. `immutable?` returns `true` if a value is safe to share because nothing in it can be changed.

```lisp
(immutable? {:a #(1 2)})
;=> true
(immutable? (list 1 (mutable-set 2)))
;=> false
(immutable? (pair 1 2))
;=> false
```

It returns `false` for .NET objects such as `mutable-dict`, for pairs, for lazy sequences, and for functions made
inside another function or `let`.

## Mutable collections

For state that changes in place, use a .NET collection. A process shares one that you give it in `spawn`, and gets a
copy of a dictionary or set that you `send`. See [Copying and sharing](process-sharing.md).

### Mutable dictionaries

`mutable-dict` makes a .NET `Dictionary`. Give each entry as `(key value)`. `put!` adds a key or replaces its value.

```lisp
(define ages (mutable-dict ("Ada" 36) ("Alan" 41)))

(get ages "Ada")
;=> 36
(get ages "Grace" 0)
;=> 0
(has? ages "Grace")
;=> false
(put! ages "Grace" 45)
;=> 45
(.Count ages)
;=> 3
(map (=> pair (.Key pair)) ages)
;=> ("Ada" "Alan" "Grace")
```

The key type is the one all the keys share, or else `object`, and the same goes for values. You can write the types
first, which an empty dictionary usually needs. Writing a key twice is an error.

```lisp
(define scores (mutable-dict (string int)))
(put! scores "Ada" 10)

scores
;=> #<System.Collections.Generic.Dictionary<System.String,System.Int32>>
```

### Mutable sets

`mutable-set` makes a .NET `HashSet`. You can write the item type first, or leave it to the items.

```lisp
(define tags (mutable-set "a" "b" "a"))
(define sizes (mutable-set int 1 2 3))

(.Count tags)
;=> 2
(has? tags "b")
;=> true
(.Add tags "c")
;=> true
(.Add tags "a")
;=> false
```

A name such as `object` or `guid` is read as a type only if your program hasn't defined it. If you define your own
`mutable-set` or `mutable-dict`, calls go to yours.

### Other .NET collections

Make any other collection with `new`, giving the item types in `<>`. You can call all its members, and the sequence
functions read it without changing it.

```lisp
(define queue (new System.Collections.Generic.Queue<string> (list "a" "b")))

(.Dequeue queue)
;=> "a"
(map identity queue)
;=> ("b")
```
