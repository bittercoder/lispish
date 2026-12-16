# Unions

A union is a type that is exactly one of a fixed set of cases, such as a shape that is a circle or a rectangle. It is
like a C# 15 `union`, or a Common Lisp `(or circle rect)`, with the cases kept together so that nothing is missed.

`(defunion name (case field...)...)` defines a [record](records.md) for each case, and `name?` to test for any of them.
`match` takes a value apart.

```lisp
(defunion shape
  (circle radius)
  (rect width height)
  (dot))

(define (area s)
  (match s
    (circle r) (* 3 r r)
    (rect w h) (* w h)
    (dot) 0))

(area (circle 2))
;=> 12
(area (rect 3 4))
;=> 12
(area (dot))
;=> 0
```

Each case is an ordinary record, so it has a constructor, a test and a reader for each field:

```lisp
(defunion shape (circle radius) (rect width height))

(circle 2)
;=> #<circle :radius 2>
(circle-radius (circle 2))
;=> 2
(circle? (rect 1 2))
;=> false
(shape? (rect 1 2))
;=> true
(shape? "a rect")
;=> false
```

## Matching

A clause is a pattern and a result. The pattern is a case with a name for each of its fields, which the result can use.
`_` takes the place of a field you don't need. `:else` stands for every case not written:

```lisp
(defunion shape (circle radius) (rect width height) (dot))

(match (rect 3 4)
  (rect _ h) h
  :else 0)
;=> 4
```

Without `:else`, every case has to be there. What is missing is an error before any of the code runs, so adding a case to
a union shows you each `match` to update:

```lisp
(defunion shape (circle radius) (rect width height) (dot))

(match (circle 1)
  (circle r) r)
;error> match: not exhaustive, missing rect and dot
```

A value that is none of the cases fits no clause, and throws `NoMatchingClause`:

```lisp
(defunion shape (circle radius) (rect width height))

(match 42
  (circle r) r
  (rect w h) w)
;error> match: no clause matches 42
```

A pattern has to name a case, with as many names as the case has fields. The cases of one `match` have to be of one
union, and each can be written once.

## Names

A case is known by its name alone, so two unions cannot share one, even in different modules. Defining a union again
replaces its cases.

```lisp
(defunion shape (circle radius))
(defunion drawing (circle diameter))
;error> defunion: circle is already a case of shape
```
