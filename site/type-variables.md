# Type variables

A function that works on any type can still say how its types are related. Write variables after its name, as in
`first-or<A>`, and use them as types.

```lisp
(defn first-or<A> [(items :type (List A)) (fallback :type A)] :returns A
  (if (empty? items) fallback (first items)))

(first-or (list 1 2) 0)
;=> 1
```

A variable stands for whatever a call gives it, so it refuses nothing when the program runs. The parts around it are
still checked: `(List A)` has to be a list. Two arguments of one variable may differ, and then `A` covers both.

`(where-type A T)` in `declare` holds a variable to a .NET type:

```lisp
(defn larger<A> [(a :type A) (b :type A)]
  (declare (where-type A System.IComparable<A>))
  (if (> a b) a b))

(larger 3 9)
;=> 9
(larger (atom 1) 2)
;error> larger: a must be System.IComparable
```

`deftype` and `defunion` take variables too. Apply one as `(Pair Integer String)`.

```lisp
(deftype Pair<A,B> (Tuple A B))

(defn name-of [(pair :type (Pair Integer String))]
  (second pair))

(name-of [1 "tea"])
;=> "tea"
```

## Types that are worked out

`lispish check` and your editor follow types through calls, so a local needs no type of its own. The functions that
walk a collection keep the type of its items.

```lisp
(defrecord Order [(total :type Decimal)])

(defn totals [(orders :type (List Order))]
  (let [amounts (map :total orders)]    ; amounts is (Seq Decimal)
    (reduce + 0M amounts)))
```

Your editor shows the type beside each name, and on hover. A value is reported only when it can never fit, such as a
list of strings where numbers are taken, or `(:totl order)` for a record with no such key. Nothing is said of a type
that isn't known. `(infer (first [1 2]))` gives the type of an expression.

## Option and Result

`lispish.results` has two unions: `(Option T)`, which is `Some` or `None`, and `(Result T)`, which is `Ok` or
`Failure`. Lispish uses `nil` for a missing value, so use these where you want `match` to make each case be handled.

```lisp
(require lispish.results :as results)

(defn halve [(n :type Integer)]
  (if (even? n)
    (results/Ok (quot n 2))
    (results/Failure "odd")))

(match (halve 8)
  (results/Ok value) value
  (results/Failure reason) reason)
;=> 4
```

The type of a case's value, such as the `T` of `Ok`, isn't checked when the program runs.
