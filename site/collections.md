# Collections

Vectors, maps and sets are Lispish's immutable collections. Together with [lists](lists.md), they're the ones to use
by default. They can be sent between [processes](processes.md) without being copied.

```lisp
[1 2 3]        ; a vector
;=> [1 2 3]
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

A vector is a fixed run of values that you read by position. Write `[...]`, or call `vector`.

```lisp
[1 (+ 1 1) 3]
;=> [1 2 3]

(def v (vector 1 (+ 1 1) 3))

v
;=> [1 2 3]
(nth v 1)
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

`assoc` also replaces the item of a vector at an index. `conj` adds to the end of a vector, the front of a list, and
entries to a map.

```lisp
(conj [1 2] 3)
;=> [1 2 3]
(conj (list 1 2) 0)
;=> (0 1 2)
(assoc [1 2] 0 :a)
;=> [:a 2]
```

```lisp
(def book {:title "Emma"})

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
(def book {:title "Emma"})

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

`get` also reads a vector or string by index, and returns a member of a set. It returns `nil`, or your default, for
anything it doesn't find.

```lisp
(get [10 20] 1)
;=> 20
(get #{1} 2 :none)
;=> :none
```

A list has no keys, so `get` fails on one, and on a .NET `List` too. Read an item of a list by its position with `nth`:
`(nth (list 10 20) 1)` returns `20`.

`hash-map` builds a map from keys and values. `set` makes a set of the items of one collection. A key can be any value. Writing a key twice in `{...}`, or an item
twice in `#{...}`, is an error.

```lisp
(hash-map :n (+ 1 2))
;=> {:n 3}
(set [1 2 2])
;=> #{1 2}
```

A map or set is a sequence in no particular order. The items of a map are its entries, each a two item vector. `keys`
and `vals` return a map's keys and values, and `hash-map?` and `set?` test the type.

```lisp
(first {:a 1})
;=> [:a 1]
(keys {:a 1})
;=> (:a)
(vals {:a 1})
;=> (1)
```

[`match`](matching-data.md#dictionaries) has no pattern for a map yet, so read one with `get`. Maps and sets are built
on `System.Collections.Immutable`, so a changed copy shares most of its storage with the original.

## Atoms, agents and trefs

A collection never changes. To hold state that does, put it in an [atom or an agent](atoms.md). When several values have
to change together, use [trefs](transactions.md).

## Mutable collections

For state that changes in place, use a .NET collection. A process shares one that you give it in `spawn`, and gets a
copy of a dictionary or set that you `send`. See [Copying and sharing](process-sharing.md).

### Mutable dictionaries

`mutable-dict` makes a .NET `Dictionary`. Give each entry as `(key value)`. `put!` adds a key or replaces its value.

```lisp
(def (ages :type (MutableDictionary String Integer)) (mutable-dict ("Ada" 36) ("Alan" 41)))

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
(map (fn [pair] (.Key pair)) ages)
;=> ("Ada" "Alan" "Grace")
```

The key type is the one all the keys share, or else `object`, and the same goes for values. You can write the types
first, which an empty dictionary usually needs. Writing a key twice is an error.

```lisp
(def scores (mutable-dict (String Int32)))
(put! scores "Ada" 10)

scores
;=> #<System.Collections.Generic.Dictionary<System.String,System.Int32>>
```

### Declaring the types of a dictionary

A dictionary's contents change, so `lispish check` doesn't guess its types from the entries it starts with. Without a
declaration, it says nothing when you `put!` the wrong thing into a dictionary.

`(MutableDictionary K V)` is the type of a dictionary with keys of type `K` and values of type `V`. Write it for a
`def` or a parameter:

```lisp
(defn add-visit [(visits :type (MutableDictionary String Integer)) (name :type String)] :returns Integer
  (put! visits name (+ (get visits name 0) 1))
  (get visits name 0))

(add-visit (mutable-dict) "Ada")
;=> 1
```

`lispish check` now reports `(put! visits name "once")`, because the value isn't an `Integer`. It holds the .NET
members to the same types: `.Item`, `.Add`, `.TryAdd` and `set!` of an `.Item`. It also knows that
`get` returns an `Integer` here, or `nil` if you give no default and the key is missing.

A dictionary keeps the types that you first declare for it. When you pass it in, every entry that it holds has to fit.
From then on, every write is checked, even through a parameter declared only `MutableDictionary`:

```lisp
(defn count-visit [(visits :type (MutableDictionary String Integer))] :returns Any (put! visits "Ada" 1))
(defn spoil [(d :type MutableDictionary)] :returns Any (put! d "Ada" "once"))

(def visits (mutable-dict))
(count-visit visits)
;=> 1
(spoil visits)
;error> put!: expected a value of type Integer, got "once"
```

The types have to match exactly. A dictionary that keeps `Integer` values can't be passed as a
`(MutableDictionary String Number)`. Write `Any` for the keys or the values to take a dictionary with any type there.

A dictionary that `new` or a .NET method made has the types that .NET gave it. A
`System.Collections.Generic.Dictionary<String,Object>` can't be passed as a `(MutableDictionary String Integer)`.
Such a dictionary can't be passed where the keys or values have a bound or a `where` test either. Make the dictionary
with `mutable-dict` instead.

The types written in `mutable-dict`, such as `(String Int32)`, declare the same thing to `lispish check`. .NET keeps
to them too, so it also refuses a wrong `put!` while the program runs. `(MutableDictionary K V)` takes any type of
Lispish's, such as `Keyword` or a record.

### Mutable sets

`mutable-set` makes a .NET `HashSet`. You can write the item type first, or leave it to the items.

```lisp
(def tags (mutable-set "a" "b" "a"))
(def sizes (mutable-set int 1 2 3))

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
(def queue (new System.Collections.Generic.Queue<string> (list "a" "b")))

(.Dequeue queue)
;=> "a"
(map identity queue)
;=> ("b")
```
