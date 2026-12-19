# Collections

Lists are the basic collection. Three more never change once they are made: vectors, written `#(1 2 3)`, maps, written
`{:a 1}`, and sets, written `#{1 2}`. Because they never change, they can be shared between processes, and sent in a
message without being copied, so they are the ones to use. When something does have to change, keep it in an atom, which
holds one of them and swaps it for another, or in a server process (see [processes](processes.md)).

The items of a literal are evaluated, as in Clojure, so `{:total (+ 1 2)}` is `{:total 3}`. Quote one to get the data:
`'{:total (+ 1 2)}`. For a collection that is changed in place there are `mutable-dict` and `mutable-set`, further down,
and any other .NET collection.

## Vectors

`#(1 2 3)` and `(vector 1 2 3)` are vectors: a fixed run of values that never changes. The items of a literal
`#(...)` are evaluated, as the items of `(vector ...)` are, and `'#(...)` is the data. A vector is a sequence, so `first`,
`rest`, `nth`, `count`, `map`, `filter` and `concat` take it (and give lists), and it is `=` to a list of the same items.
`vector?` tells one.

```lisp
#(1 2 3)
;=> #(1 2 3)
(vector 1 (+ 1 1) 3)
;=> #(1 2 3)
(map inc #(1 2 3))
;=> (2 3 4)
(list (count #(1 2 3)) (nth 1 #(1 2 3)) (vector? #(1)))
;=> (3 2 true)
#(1 (+ 1 1))
;=> #(1 2)
'#(1 (+ 1 1))
;=> #(1 (+ 1 1))
```

## Maps and sets

`{:a 1}` is a map and `#{1 2}` a set, and neither ever changes. `assoc`, `dissoc`, `conj` and `disj` give another one and
leave the first as it was. They are built on .NET's `System.Collections.Immutable`, so the new one shares most of its
storage with the old, and sending one to a process copies nothing.

What is in `{...}` and `#{...}` is evaluated, keys as well as values, and `'{...}` is the data. `hash-map` and `set`
give the same from their arguments. A map's keys can be any value, but a key cannot be there twice: that is an error where
it is read if the keys are written the same, and where it is evaluated if two expressions give the same key.

```lisp
(define m {:a 1})

(count (assoc m :b 2))
;=> 2
m
;=> {:a 1}
(dissoc m :a)
;=> {}
(get m :a)
;=> 1
(get m :z 0)
;=> 0
(has? m :a)
;=> true
(hash-map :n (+ 1 2))
;=> {:n 3}
{:n (+ 1 2)}
;=> {:n 3}
'{:n (+ 1 2)}
;=> {:n (+ 1 2)}
(count (conj #{1} 2 2))
;=> 2
(disj #{1 2} 1)
;=> #{2}
(has? #{1 2} 2)
;=> true
(= {:a 1 :b 2} (hash-map :b 2 :a 1))
;=> true
```

A map or set has no set order, and is a sequence: of entries, each a two item vector, for a map, and of its items for a
set. `keys` and `vals` give the lists of a map's keys and values.

```lisp
(first {:a 1})
;=> #(:a 1)
(map first {:a 1})
;=> (:a)
(count #{1 2 3})
;=> 3
(keys {:a 1})
;=> (:a)
(vals {:a 1})
;=> (1)
```

`hash-map?` and `set?` tell one.

`match` has no pattern for a map yet. The `dict` pattern fits a .NET dictionary such as a `mutable-dict`, and does not fit a
map, so use `get` on a map instead.

## Atoms

An atom is a cell that holds one value and can be read and changed from any process. Keep an immutable value in it, such as a
number, a map or a vector, and change it by giving `swap!` a function. `swap!` gives the new value, and never loses a change
that another process made at the same time: if the atom changed while the function ran, the function is run again on what
the atom holds now. So the function should have no effect of its own.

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
(atom? counter)
;=> true
```

`immutable?` tells whether a value is safe to share, because nothing in it can be changed. It is true for numbers, strings,
keywords, symbols, pids, atoms, maps, sets, vectors, lists and records, so long as what they hold is. It is false for
`mutable-dict`, `mutable-set` and other .NET objects, for a lazy sequence, and for a function that holds the variables of the function
it was made in.

```lisp
(immutable? {:a #(1 2)})
;=> true
(immutable? (mutable-dict ("a" 1)))
;=> false
(immutable? (list 1 (mutable-set 2)))
;=> false
```

## Mutable dictionaries

`mutable-dict` makes a .NET `Dictionary`. Unlike a map, it is changed in place, so keep it to one process: the arguments of `spawn`, and what a spawned function uses, are shared, while a message is copied. Give each entry as `(key value)`. Keys and values are expressions.

```lisp
(define ages (mutable-dict ("Ada" 36) ("Alan" 41)))

(get ages "Ada")
;=> 36
(get ages "Grace")
;=> nil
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

The types are those that all the keys share, and that all the values share, or else `object`. To choose them, write
them first, which an empty dictionary usually needs.

```lisp
(define scores (mutable-dict (string int)))
(put! scores "Ada" 10)

(get scores "Ada")
;=> 10
scores
;=> #<System.Collections.Generic.Dictionary<System.String,System.Int32>>
```

Giving a key twice in `mutable-dict` is an error. `put!` replaces the value of a key that is already there.

## Mutable sets

`mutable-set` makes a .NET `HashSet`, which holds each item once. As with `mutable-dict`, the type can be written first or left to the items.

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
(map identity tags)
;=> ("a" "b" "c")
```

A name is read as a type only if the program has not defined it, so a variable called `object` or `guid` is an item
or a key like any other. In the same way, a program's own `mutable-dict` or `mutable-set` is called instead of these.

These were called `dict` and `hash-set`. Those names still work, and say once that they are old. The `dict` pattern of `match` keeps its name.

## Other .NET collections

`mutable-dict` and `mutable-set` give ordinary .NET objects, so all their members can be used. Other collections are made with
`new`, giving the types of their items in `<>`.

```lisp
(define queue (new System.Collections.Generic.Queue<string> (list "a" "b")))

(.Dequeue queue)
;=> "a"
```

The sequence functions work on any .NET collection, and give lazy sequences rather than changing it. A string is not
treated as a sequence; use `.ToCharArray` to get its characters.

```lisp
(map identity (.ToCharArray "hi"))
;=> (#\h #\i)
```
