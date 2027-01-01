# Generic unions

A generic union is a [union](unions.md) that's named with type variables, such as `Tree<A>`. A declaration then says
which type it wants, as in `(Tree Int32)`.

## A record with type variables

`defrecord` takes no type variables. For a record with them, write a union with one case and give the case the union's
name:

```lisp
(defunion Cell<A>
  (Cell (value :type A)))

(defn doubled [(c :type (Cell Integer))] :returns Integer
  (* 2 (:value c)))

(doubled (Cell 4))
;=> 8
```

`(Cell 4)` makes the value, and `:value` reads its field. `lispish check` reports `(doubled (Cell "four"))`.

## Checking the whole value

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
reported as unreachable. The declared type also applies when the program runs, so `match` asks for the same cases there.
Where nothing is declared, the patterns show which instance is matched: with `(lit n)` and `(pick c a b)`, `match`
doesn't ask for `is-zero`.

In [strict mode](strict-mode.md), each branch of a `match` on an `(Expr T)` is checked against what its case says `T`
is. A function that returns `T` must return an `Integer` for `lit`. The check covers the `match` that the function ends
with. It needs `:returns`: nothing works the result out without it.

A case's fields can use only the union's type parameters.

## What patterns bind

`lispish check` and your editor fill in the type arguments for the names in a pattern. In `(node l v r)` of a
`(Tree Int32)`, `v` is an `Int32`.
