# Protocols

A protocol is a group of [generic functions](generics.md) that a type implements together.

`defprotocol` declares the functions. `extend` gives a type a method for every one of them, chosen by the first
argument. `satisfies?` returns `true` if a value has them.

```lisp
(defrecord square [(side :type Number)])

(defprotocol shape
  (area [s])
  (scale [s (factor :type Number)]))

(extend square shape
  (area [s] (* (:side s) (:side s)))
  (scale [s factor] (square (* factor (:side s)))))

(area (scale (square 2) 3))
;=> 36
(satisfies? shape (square 1))
;=> true
(satisfies? shape 1)
;=> false
```

The type can be a record or a built-in type such as `int`. `extend` checks that nothing is missing.

```lisp
(defrecord dot [])

(defprotocol shape
  (area [s])
  (scale [s factor]))

(extend dot shape
  (area [s] 0))
;error> dot is missing scale from protocol shape
```

## Protocols as types

A protocol's name is a type, which takes whatever `satisfies?` it. A signature may say the types of the parameters after
the first, which chooses the method, and `:returns` says what every method gives:

```lisp
(defprotocol Show
  (show [x (indent :type Integer)] :returns String))

(extend int Show
  (show [x indent] (str indent ": " x)))

(defn print-all [(xs :type (List Show))]
  (map (fn [x] (show x 2)) xs))

(print-all (list 1 2))
;=> ("2: 1" "2: 2")
(print-all (list "a"))
;error> item 1 of xs must be a value that satisfies Show
```

The types are checked on every call of the protocol's functions, and a method that returns something else is reported
with the line of the protocol that declares the result. Your editor and `lispish check` find such a method before the
program runs. Since `extend` can add a type at any time, they say that a value does not satisfy a protocol only in
[strict mode](strict-mode.md). .NET sees a value of a protocol type as `object`; for an interface, use
[`definterface`](interfaces.md).

## Making a record a sequence

`seq` is a built-in protocol with the functions `empty?`, `first` and `rest`. A record you extend with it works wherever
a [sequence](sequences.md) does. It also prints like a list and equals a list with the same items.

```lisp
(defrecord countdown [(n :type Integer)])

(extend countdown seq
  (empty? [c] (= (:n c) 0))
  (first [c] (:n c))
  (rest [c] (countdown (- (:n c) 1))))

(map (fn [(x :type Integer)] (* x 10)) (countdown 3))
;=> (30 20 10)
(cons 4 (countdown 3))
;=> (4 3 2 1)
```

Only records can be made sequences.

A protocol is for Lispish code. For an interface that C# code can use, see [`definterface`](interfaces.md).
