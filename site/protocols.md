# Protocols

`defprotocol` declares several generic functions under one name. `extend` gives a type a method for every one of
them, choosing by the first argument. `satisfies?` asks whether a value has them.

```lisp
(defrecord square (side))

(defprotocol shape
  (area (s))
  (scale (s factor)))

(extend square shape
  (area (s) (* (square-side s) (square-side s)))
  (scale (s factor) (square (* factor (square-side s)))))

(area (scale (square 2) 3))
;=> 36
(satisfies? shape (square 1))
;=> true
(satisfies? shape 1)
;=> false
```

`extend` checks that nothing is missing:

```lisp
(defrecord dot ())

(defprotocol shape
  (area (s))
  (scale (s factor)))

(extend dot shape
  (area (s) 0))
;error> dot is missing scale from protocol shape
```

## Making a record a sequence

`seq` is a built-in protocol with the functions `empty?`, `first` and `rest`. A record that is extended with it can
be used wherever a [sequence](sequences.md) can.

```lisp
(defrecord countdown (n))

(extend countdown seq
  (empty? (c) (= (countdown-n c) 0))
  (first (c) (countdown-n c))
  (rest (c) (countdown (- (countdown-n c) 1))))

(map (=> x (* x 10)) (countdown 3))
;=> (30 20 10)
(cons 4 (countdown 3))
;=> (4 3 2 1)
```

A protocol is for Lispish code. For an interface that C# code can use, see [`definterface`](interfaces.md).
