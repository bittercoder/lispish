# Column expressions

`f/where`, `f/with` and `f/sort-by` take an *expression* that's worked out for every row. In it, a keyword is a column
and a symbol is an ordinary variable. [Selecting and changing](frames-selecting.md) covers the verbs themselves.

```lisp
(require lispish.frames :as f)
(define stock (f/columns :fruit #("apple" "pear") "Unit Price" #(0.50M 0.75M)))
(define limit 0.60M)

(f/column (f/where stock (< (col "Unit Price") limit)) :fruit)
;=> #("apple")
```

`col` names a column that can't be written as a keyword. `(lit :x)` means the keyword `:x` itself.

```lisp
(require lispish.frames :as f)
(define jobs (f/columns :id #(1 2) :state #(:open :done)))

(f/column (f/where jobs (= :state (lit :open))) :id)
;=> #(1)
```

## Functions

You can call any function. It gets the values from one row, and is called once for each row. Lispish works out
[some core functions](frames-kernels.md#which-expressions-have-a-kernel), such as `inc`, over whole columns instead. A
function of the whole row works too: pass it instead of an expression, and it gets the row as a map.

```lisp
(require lispish.frames :as f)
(define stock (f/columns :fruit #("apple" "fig") :count #(3 40)))
(define (label n) (if (> n 10) "plenty" "low"))

(f/column (f/with stock :state (label :count)) :state)
;=> #("low" "plenty")
(f/column (f/where stock (=> row (= (get row :fruit) "fig"))) :count)
;=> #(40)
```

A part that names no column runs once, and its value is used in every row. To call a function such as a counter for each
row, give it a column or pass a function of the row.

`if`, `cond`, `and`, `or`, `let`, `when` and `->` work as usual. A branch runs only for the rows that take it, so a test
can guard what follows.

```lisp
(require lispish.frames :as f)
(define t (f/columns :sold #(6 3) :days #(2 0)))

(f/column (f/with t :rate (if (> :days 0) (/ :sold :days) 0.0)) :rate)
;=> #(3.0 0.0)
```

Forms that define, assign or catch, such as `define`, `set!` and `try`, throw an error in an expression. Put them in a
function and call that.

## Missing values

Arithmetic on `nil` returns `nil`, and a comparison with `nil` is `false`, including `=` and `/=`. Use `nil?` to find
missing values. `if`, `and` and `or` treat `nil` as false.

```lisp
(require lispish.frames :as f)
(define t (f/columns :n #(1 nil)))

(f/column (f/with t :x (+ :n 1)) :x)
;=> #(2 nil)
(f/column (f/with t :x (> :n 0)) :x)
;=> #(true false)
(f/column (f/with t :x (nil? :n)) :x)
;=> #(false true)
```

A .NET member, such as `.ToUpper` or `System.Math:Sqrt`, returns `nil` when a column value it's given is `nil`. Your own
functions are passed the `nil`.

## Numbers

Arithmetic mixes types [as it does elsewhere](numbers.md), with two things to know about columns. `/` on two integers
returns a double, because a column has no ratios. Use `quot` for a whole number.

```lisp
(require lispish.frames :as f)
(define t (f/columns :n #(7 8)))

(f/column (f/with t :x (/ :n 2)) :x)
;=> #(3.5 4.0)
(f/column (f/with t :x (quot :n 2)) :x)
;=> #(3 4)
```

Dividing integers or decimals by zero throws. Dividing doubles by zero returns `Infinity` or `NaN`. An integer result too large
for 64 bits becomes a `BigInteger`, and the column's type becomes `:any`.

With two or more values, `min` and `max` compare them within a row. With one column, they [summarise
it](frames-grouping.md#summaries-in-other-verbs), as `sum` and `mean` do.

## Text and dates

Use .NET members and the usual functions on text and dates. `=` works on text, but `<` throws, as it does elsewhere in
Lispish. To put text in order, use `f/sort-by`.

```lisp
(require lispish.frames :as f)
(define t (f/columns :name #("Ada") :born (list (new System.DateOnly 1815 12 10))))

(f/column (f/with t :x (str (.ToUpper :name) " " (.Year :born))) :x)
;=> #("ADA 1815")
(f/column (f/with t :x (< :born (new System.DateOnly 1900 1 1))) :x)
;=> #(true)
```
