# Records

A record is a named bundle of values, much like a C# `record`.

`(defrecord name (field...))` defines three things: a constructor called `name`, a test called `name?`, and a reader
called `name-field` for each field.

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

## Changing a record

You can't change a record. To get a different value, make a new one.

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

Running `defrecord` again with the same name makes a new type. Records made before it aren't of the new type.

## Equality

Two records of one type are equal when their fields are equal.

```lisp
(defrecord point (x y))
(defrecord size (x y))

(= (point 1 2) (point 1 2))
;=> true
(equals (point 1 2) (size 1 2))
;=> false
(= (point 1 2) (size 1 2))
;error> =: cannot compare
```

`=` throws for records of two types. `equals` returns `false`.

A reader throws when it gets any other kind of value.

```lisp
(defrecord point (x y))
(defrecord size (x y))

(point-x (size 1 2))
;error> point-x: expected a point
```

## Related types

- For a value that is one of several kinds of record, use a [union](unions.md).
- For state that changes, methods or .NET interfaces, use [`defclass`](classes.md).
- To take a record apart, use [`match`](matching-data.md#unions-and-records).
