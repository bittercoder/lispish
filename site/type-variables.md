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
(defrecord Order [(id :type Int32) (total :type Decimal)])

(defn large [(orders :type (List Order))]
  (for [o orders
        :when (> (:total o) 100M)]   ; o is an Order
    (:id o)))                        ; (large orders) is (Seq Int32)
```

A function needs no `:returns` for a call of it to have a type. `if`, `when`, `cond`, `match`, `try`, `let`, `for`,
`->` and `->>` give what their branches or bodies can give.

A test also says something about the name it tests. This applies to `nil?`, `some?`, `matches?`, `=` and `/=` with a
literal, the test of a record or a union's case, and type tests such as `string?`. `not`, `and` and `or` of these count
too, and so do `if-let`, `when-let` and the patterns of `match`. The name has the narrower type in the code that runs
only when the test passed, or only when it failed.

```lisp
(defunion Payment<A> (paid (amount :type A)) (refused (reason :type String)))

(defn summary [(p :type (Payment Integer))]
  (if (paid? p)
    (str (+ (:amount p) 0))   ; p is paid here
    (:reason p)))             ; and refused here

(summary (refused "no funds"))   ;=> "no funds"
```

A key that every case of a union has can be read without a test. Its type is any of the types the cases give it.
[Strict mode](strict-mode.md) reports a key that only some cases have.

Your editor shows the type beside each name, and on hover, and completes members from it. A value is reported only when
it can never fit, such as a list of strings where numbers are taken, a `String` as a condition, or `(:totl order)` for a
record with no such key. Nothing is said of a type that isn't known. `(infer (if true 1 2))` gives the type of an
expression.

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

A declared `(results/Result Integer)` checks the value that an `Ok` holds, as [generic unions](generic-unions.md) are
checked.
