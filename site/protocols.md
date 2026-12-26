# Protocols

A protocol is a group of [generic functions](generics.md) that a type implements together.

`defprotocol` declares the functions. `extend` gives a type a method for every one of them, chosen by the first
argument. `satisfies?` returns `true` if a value has them.

```lisp
(defrecord square [side])

(defprotocol shape
  (area [s])
  (scale [s factor]))

(extend square shape
  (area [s] (* (square-side s) (square-side s)))
  (scale [s factor] (square (* factor (square-side s)))))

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

## Making a record a sequence

`seq` is a built-in protocol with the functions `empty?`, `first` and `rest`. A record you extend with it works wherever
a [sequence](sequences.md) does. It also prints like a list and equals a list with the same items.

```lisp
(defrecord countdown [n])

(extend countdown seq
  (empty? [c] (= (countdown-n c) 0))
  (first [c] (countdown-n c))
  (rest [c] (countdown (- (countdown-n c) 1))))

(map (fn [x] (* x 10)) (countdown 3))
;=> (30 20 10)
(cons 4 (countdown 3))
;=> (4 3 2 1)
```

Only records can be made sequences.

A protocol is for Lispish code. For an interface that C# code can use, see [`definterface`](interfaces.md).
