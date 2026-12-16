# Records

A record is a named bundle of values, much like a C# `record`.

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

For a value that is one of several kinds of record, use a [union](unions.md). For a type with mutable state, methods or
.NET interfaces, use [`defclass`](classes.md).
