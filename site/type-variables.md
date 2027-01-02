# Type variables

A function that returns the first item of a list, or a fallback, works for numbers, strings or anything else. If you declare its result as `Any`, Lispish no longer knows that you get a number back from a list of numbers. A *type
variable* solves this. Write it
after the function's name, as in `first-or<A>`, and use it as a type.

```lisp
(defn first-or<A> [(items :type (List A)) (fallback :type A)] :returns A
  (if (empty? items) fallback (first items)))

(first-or (list 1 2) 0)
;=> 1
```

Here `A` stands for the item type. In the call `(first-or (list 1 2) 0)` it's a whole number, so the result is one too.

When the program runs, `A` on its own accepts any value. The type around it is still checked, so `(List A)` must be a
list. If two arguments for `A` have different types, `A` stands for either of them.

To require more of `A`, such as that its values can be compared, write `(where-type A SomeDotNetType)` inside `declare`:

```lisp
(defn larger<A> [(a :type A) (b :type A)] :returns A
  (declare (where-type A System.IComparable<A>))
  (if (> a b) a b))

(larger 3 9)
;=> 9
(larger (atom 1) 2)
;error> larger: a must be System.IComparable
```

`deftype` and `defunion` can have type variables too. To use one, give a type for each variable, as in
`(Pair Integer String)`:

```lisp
(deftype Pair<A,B> (Tuple A B))

(defn name-of [(pair :type (Pair Integer String))] :returns String
  (let [[_ name] pair]
    name))

(name-of [1 "tea"])
;=> "tea"
```

## Types that are worked out

You don't have to write a type on every local variable. `lispish check` and your editor work out types from the
functions you call. When you go through a collection, for example with `for`, the type of its items is kept:

```lisp
(defrecord Order [(id :type Int32) (total :type Decimal)])

(defn large [(orders :type (List Order))]
  (for [o orders
        :when (> (:total o) 100M)]   ; o is an Order
    (:id o)))                        ; (large orders) is (Seq Int32)
```

They can also work out what a function returns when it has no `:returns`. The type of an `if`, `when`, `cond`,
`match`, `try`, `let`, `for`, `->` or `->>` comes from its branches or body.

Tests narrow a type too. After a test, Lispish knows more about the value in the code that runs only when the test
passes, or only when it fails. This works with:

- `nil?`, `some?` and `matches?`
- `=` and `/=` with a literal
- type tests such as `string?`, and the test for a record or a union case
- `not`, `and` and `or` of these
- `if-let`, `when-let` and the patterns of `match`

```lisp
(defunion Payment<A> (paid (amount :type A)) (refused (reason :type String)))

(defn summary [(p :type (Payment Integer))]
  (if (paid? p)
    (str (+ (:amount p) 0))   ; p is paid here
    (:reason p)))             ; and refused here

(summary (refused "no funds"))   ;=> "no funds"
```

If every case of a union has the same key, you can read it without a test. Its type can be any of the types that the
cases give it. [Strict mode](strict-mode.md) reports reading a key that only some cases have.

Your editor shows these types beside names and when you hover, and suggests members based on them. It reports a value
only when it can never fit. Examples are a list of strings where numbers are needed, a `String` used as a condition, or
`(:totl order)` for a record with no `totl` field. When a type isn't known, nothing is reported. To see the type of an
expression, call `(infer (if true 1 2))`.

## Option and Result

Lispish usually uses `nil` for a missing value, and nothing forces you to handle it. Use these types when you want
`match` to require both cases. The `lispish.results` module has `(Option T)`, which is `Some` or `None`, and
`(Result T)`, which is `Ok` or `Failure`.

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

If you declare a type as `(results/Result Integer)`, the value inside an `Ok` is checked to be an `Integer`, as for any
[generic union](generic-unions.md).
