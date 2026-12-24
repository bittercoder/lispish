# Records, protocols and macros

Lispish has records, protocols and macros like Clojure's. They differ in the details below, and it adds unions.

## Records

`defrecord` takes its fields in parentheses. It defines a constructor with the record's own name, a test, and a reader
for each field.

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

A record isn't a map, so `get` doesn't read its fields.

## Protocols and multimethods

`defprotocol` and `extend` work much as in Clojure. See [Protocols](protocols.md).

In place of `defmulti`, use `defgeneric` and `defmethod`. A **generic function** picks a method from the types of all
its arguments. It can't dispatch on the result of a function, as a multimethod can. See
[Generic functions](generics.md).

```lisp
(defrecord circle (radius))
(defrecord rect (width height))

(defgeneric area (shape))
(defmethod area ((c circle)) (* 3 (circle-radius c) (circle-radius c)))
(defmethod area ((r rect)) (* (rect-width r) (rect-height r)))

(area (rect 2 5))
;=> 10
```

## Unions and match

A **union** is a type with a fixed set of cases, which Clojure has no form for. `defunion` declares one and `match`
takes it apart. See [Unions](unions.md) and [Pattern matching](pattern-matching.md).

## Macros and threading

`defmacro` works as you'd expect, with the [backquote syntax](clojure.md#reader-syntax). `macroexpand-1` shows what a
call [expands to](macros.md#seeing-the-expansion).

`->` and `->>` are there. `some->`, `as->` and `cond->` aren't. See [Pipelines](pipelines.md).

## Modules, not namespaces

There's no `ns`. A file is a [module](modules.md) when it starts with `(module name (export ...))`, and only what it
exports is visible outside it.

`require` takes `:as` and `:refer`, as in Clojure. The name `acme.strings` means the file `acme/strings.lsp`, and you
can write a path string instead. A qualified name is `alias/name`. Modules that ship with Lispish have
[names that start `lispish.`](loading.md#built-in-modules), as in `(require lispish.frames :as f)`.

```compare clojure
(ns acme.app
  (:require [acme.strings :as s]))
(s/shout "hi")
---
(require acme.strings :as s)
(s/shout "hi")
```
