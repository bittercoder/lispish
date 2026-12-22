# Records, protocols and macros

## Records

`defrecord` takes its fields in parentheses and defines a constructor, a test and a reader for each field, rather than
making a class you call with `->name`.

```compare clojure
(defrecord Book [title pages])
(->Book "Dune" 412)
(:pages b)
---
(defrecord book (title pages))
(book "Dune" 412)
(book-pages b)
```

```lisp
(defrecord book (title pages))

(define b (book "Dune" 412))
(book? b)
;=> true
(book-pages b)
;=> 412
```

## Protocols and multimethods

`defprotocol` and `extend` are there, as in Clojure. In place of `defmulti`, a generic function dispatches on the types of
**all** its arguments, with `defgeneric` and `defmethod`. See [Protocols](protocols.md) and [Generic functions](generics.md).

```lisp
(defrecord circle (radius))
(defrecord rect (width height))

(defgeneric area (shape))
(defmethod area ((c circle)) (* 3 (circle-radius c) (circle-radius c)))
(defmethod area ((r rect)) (* (rect-width r) (rect-height r)))

(area (rect 2 5))
;=> 10
```

## Unions and `match`

Clojure has no union type and leaves it to a protocol or a tagged map. Lispish has `defunion`, and `match` to take one
apart. See [Unions](unions.md) and [Pattern matching](pattern-matching.md).

## Macros

`defmacro` works as you expect, with the backquote described in [the first page](clojure.md#quoting). Macro expansion
is visible: [Writing macros](macros.md) shows how to see what a call expands to.

## Modules, not namespaces

There is no `ns`. A file is a module when it starts `(module name (export ...))`, and `require` takes the file, with `:as`
and `:refer` as in Clojure. A qualified name is `alias/name`. See [Modules](modules.md).

```compare clojure
(ns acme.app
  (:require [acme.strings :as s]))
(s/shout "hi")
---
(require acme.strings :as s)
(s/shout "hi")
```

## Threading

`->` and `->>` are there. See [Pipelines](pipelines.md).
