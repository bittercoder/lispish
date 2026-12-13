# Records, generics and protocols

A record is a named bundle of values. A generic function picks what to run from the types of its arguments, and a
protocol groups generic functions that belong together.

## Records

`(defrecord name (field...))` defines a constructor `name`, a test `name?`, and a reader `name-field` for each
field.

```lisp
(defrecord book (title pages))

(define b (book "Dune" 412))
b
;=> #<book :title "Dune" :pages 412>
(book-title b)
;=> "Dune"
(book? b)
;=> true
(book? "Dune")
;=> false
```

Records cannot be changed. To get a different value, make a new record:

```lisp
(defrecord book (title pages))

(define (add-pages b n)
  (book (book-title b) (+ (book-pages b) n)))

(define old (book "Dune" 412))
(add-pages old 8)
;=> #<book :title "Dune" :pages 420>
(book-pages old)
;=> 412
```

Two records of the same type with equal fields are equal. Using a reader on the wrong kind of value is an error.

```lisp
(defrecord point (x y))
(defrecord size (x y))

(= (point 1 2) (point 1 2))
;=> true
(equals (point 1 2) (size 1 2))
;=> false
(point-x (size 1 2))
;error> point-x: expected a point
```

For a type with mutable state, methods or .NET interfaces, use [`defclass`](classes.md).

## Generic functions

`defgeneric` declares a function and its parameters. Each `defmethod` adds a version of it: write a parameter as
`(name type)` to say which values it is for.

```lisp
(defrecord circle (radius))
(defrecord rect (width height))

(defgeneric area (shape))

(defmethod area ((c circle))
  (* 3 (circle-radius c) (circle-radius c)))

(defmethod area ((r rect))
  (* (rect-width r) (rect-height r)))

(map area (list (circle 2) (rect 2 5)))
;=> (12 10)

(area "square")
;error> area: no method for argument types (string)
```

A type is a record, or one of the built-in names: `byte`, `int`, `bigint`, `decimal`, `ratio`, `float`, `double`,
`string`, `char`, `symbol`, `keyword`, `boolean`, `nil`, `list`, `lazy-seq` and `function`. A parameter with no type
accepts anything, so it can serve as the fallback.

```lisp
(defgeneric describe (x))
(defmethod describe (x) "something")
(defmethod describe ((x int)) "a whole number")
(defmethod describe ((x nil)) "nothing")

(map describe (list 1 nil "a"))
;=> ("a whole number" "nothing" "something")
```

All the arguments count. When more than one method fits, one with a type beats one without, comparing parameters
from the left.

```lisp
(defrecord rock ())
(defrecord paper ())

(defgeneric beats (a b))
(defmethod beats (a b) false)
(defmethod beats ((a paper) (b rock)) true)

(beats (paper) (rock))
;=> true
(beats (rock) (paper))
;=> false
```

A method can be added at any time after the `defgeneric`, so new types can join without changing old code. Defining
a method again for the same types replaces it. Every method takes the same number of parameters as the generic
function; `&` is not allowed.

## Protocols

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

A protocol is for Lispish code. For an interface that C# code can use, see [`definterface`](classes.md#interfaces).
