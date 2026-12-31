# Unions

A union is a type that is exactly one of a fixed set of cases, such as a shape that is a circle or a rectangle. It's
like a closed set of records in F# or Rust.

`(defunion name (case field...)...)` defines a [record](records.md) for each case, and `name?` to test for any of them.
`match` takes a value apart.

```lisp
(defunion shape
  (circle radius)
  (rect width height)
  (dot))

(defn area [s]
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

A union can also be made of types that already exist, such as `long` and `string`. See
[unions of .NET types](union-types.md). A runnable program with both is in `examples/unions/unions.lsp`.

## Cases

Each case is an ordinary [record](records.md), so it has a constructor and a test, and its fields are read by keyword.
A field can be typed, and can be of the union itself, as in `(Node (left :type Tree) (right :type Tree))`.

```lisp
(defunion shape (circle radius) (rect width height))

(circle 2)
;=> #<circle :radius 2>
(:radius (circle 2))
;=> 2
(circle? (rect 1 2))
;=> false
(shape? (rect 1 2))
;=> true
(shape? "a rect")
;=> false
```

Write a case with no fields with its parentheses, as `(dot)`. A common union is a value that is either a result or the
reason there is none.

```lisp
(defunion result
  (ok value)
  (failure reason))

(defn parse-age [text]
  (try (ok (int:Parse text))
    (catch System.FormatException e (failure (str text " is not a number")))))

(defn describe [r]
  (match r
    (ok age) (str "age " age)
    (failure why) why))

(describe (parse-age "42"))
;=> "age 42"
(describe (parse-age "x"))
;=> "x is not a number"
```

## Type arguments

A union named with variables, such as `Tree<A>`, can be asked for with a type in place of each, as in `(Tree Int32)`.
When the program runs, the whole value is checked, down to its last field.

```lisp
(defunion Tree<A>
  (leaf)
  (node (left :type (Tree A)) (v :type A) (right :type (Tree A))))

(defn total [(t :type (Tree Int32))]
  (match t
    (leaf) 0
    (node l v r) (+ v (total l) (total r))))

(total (node (node (leaf) 2 (leaf)) 1 (leaf)))
;=> 3
(total (node (node (leaf) "two" (leaf)) 1 (leaf)))
;error> total: field v of field left of t must be Int32, but is "two", a String
```

Each case remembers what it was found to hold, so a recursive function like `total` checks every node once however many
times it's passed on. A value checked against a `where` test is checked again each time, as the test's answer can change.

## Cases that say which type they make

A case of a generic union may end with `:as` and one instance of the union. The case then makes that instance only.

```lisp
(defunion Expr<T>
  (lit (n :type Integer) :as (Expr Integer))
  (is-zero (e :type (Expr Integer)) :as (Expr Boolean))
  (pick (c :type (Expr Boolean)) (a :type (Expr T)) (b :type (Expr T))))

(defn ev<T> [(e :type (Expr T))] :returns T
  (match e
    (lit n) n
    (is-zero x) (= (ev x) 0)
    (pick c a b) (if (ev c) (ev a) (ev b))))

(ev (pick (is-zero (lit 0)) (lit 1) (lit 2)))
;=> 1
(is-zero (is-zero (lit 0)))
;error> e must be (Expr Integer)
```

A `match` on a declared `(Expr Integer)` needs no clause for `is-zero`, which can't make one. A clause for it is
reported as unreachable. When the patterns alone show which instance is matched, as `(lit n)` and `(pick c a b)` do, the
`match` doesn't ask for `is-zero` either.

In [strict mode](strict-mode.md), each branch of a `match` on an `(Expr T)` is checked against what its case says `T`
is. A function that returns `T` must return an `Integer` for `lit`. The check covers the `match` that the function ends
with. It needs `:returns`: nothing works the result out without it.

A case's fields can use only the union's type parameters.

## Members

`(:members ...)` after the cases gives every case the methods, properties and interfaces written in it, as
[`defclass`](classes.md) writes them. A method's `this` is the case. You can match on it.

```lisp
(defunion shape
  (circle radius)
  (square side)
  (:members
    (method Area [this] Int32
      (match this
        (circle r) (* 3 r r)
        (square s) (* s s)))))

(.Area (circle 2))
;=> 12
(.Area (square 3))
;=> 9
```

Each case has its own copy of the members. Statics aren't allowed, so write a function outside the union instead.

A union of records can't be `:struct`. Its cases share a base class in .NET, and a struct can't have one.

## Matching

A clause is a pattern and a result. The pattern names the case and each of its fields. Use `_` for a field you don't
need, and `:else` for every case you haven't written.

```lisp
(defunion shape (circle radius) (rect width height) (dot))

(match (rect 3 4)
  (rect _ h) h
  :else 0)
;=> 4
```

Without `:else`, every case has to be there. A missing case is an error, so adding a case to a union shows you each
`match` to update.

```lisp
(defunion shape (circle radius) (rect width height) (dot))

(match (circle 1)
  (circle r) r)
;error> match: not exhaustive, missing rect and dot
```

A `match` is checked when the program first reaches it, before any of its clauses run. One inside a function that's
never called is never checked.

A value that is none of the cases fits no clause, and throws `NoMatchingClause`.

```lisp
(defunion shape (circle radius) (rect width height))

(match 42
  (circle r) r
  (rect w h) w)
;error> match: no clause matches 42
```

A pattern needs as many names as the case has fields. All the cases in one `match` have to belong to the same union, and
you can write each once. For guards, alternatives and patterns inside patterns, see
[pattern matching](pattern-matching.md) and [matching inside values](matching-data.md).

## Names

A union belongs to the [module](modules.md) that defines it. Within a module, two unions can't share a case name.

```lisp
(defunion shape (circle radius))
(defunion drawing (circle diameter))
;error> defunion: circle is already a case of shape
```

A case can't be named after another union, and a union can't be named after another union's case. A union with one case
can share its name, as in `(defunion point (point x y))`.

```lisp
(defunion shape (circle radius) (dot))
(defunion circle (big) (small))
;error> defunion: circle is already a case of shape
```

Defining a union again in the same module replaces its cases. A case you leave out is still a record.

Two modules can use the same union or case names, and `match` checks each against its own cases. In a pattern, write a
case's name as your code would call it, such as `s/circle` after `(require "shapes.lsp" :as s)`. If you use `:refer`
instead, refer the case's test, such as `circle?`.
