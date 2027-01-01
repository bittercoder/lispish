# How expressions are computed

Lispish works out a [column expression](frames-expressions.md) one column at a time. In `(* (+ :units 1) :price)`, it
adds 1 to the whole of `units`, then multiplies that column by the whole of `price`.

```lisp
(require lispish.frames :as f)
(def sales (f/columns :units [3 8] :price [0.5 2.0]))

(f/with sales :total (* (+ :units 1) :price))
```

The types are checked once for each step, and then a loop runs over plain arrays. Such a loop is called a *kernel*.
Each step also creates a whole new column, so a long expression creates several.

## Which expressions have a kernel

| Operation | Has a kernel for |
|---|---|
| `+` `-` `*` `/` | ints, doubles and decimals, but not a double with a decimal |
| `=` `/=` `<` `>` `<=` `>=` | numbers, but not a double with a decimal, and two dates of one kind |
| `=` `/=` | also strings and bools |
| `not` | bools with no missing values |
| `inc` `dec` `abs` `zero?` `pos?` `neg?` | ints, doubles and decimals |
| `min` `max` of two or more values in each row | ints, doubles and decimals, but not a double with a decimal |
| `quot` `rem` `mod` `even?` `odd?` `double` `int` | ints and doubles |

Every other function is called once for each row. Lispish creates a value for each argument, calls the function, and
builds a column from the results. That includes `str`, `float`, `decimal`, .NET members and your own functions. It
includes the functions in the table on other values too, such as `quot` of decimals.

```lisp
(require lispish.frames :as f)
(def t (f/columns :n [1 2]))
(defn next [(n :type Integer)] (+ n 1))

(f/column (f/with t :x (inc :n)) :x)    ; one loop over the array
;=> [2 3]
(f/column (f/with t :x (next :n)) :x)   ; a call for each row
;=> [2 3]
```

If your program redefines one of these functions, Lispish calls your definition for each row. Redefining `+` doesn't
change what `inc` does, as the [language's functions go on using their own](names.md#names-the-language-already-has).

`if`, `and` and `or` run each part only for the rows that need it. To do that they gather those rows into new, shorter
columns, and put the results back together.

## Overflow

Integer `+`, `-`, `*`, `inc`, `dec`, `abs` and `quot` check every result. So does `int` of a double. If a result doesn't
fit 64 bits, the kernel gives up and the step is done again row by row. The column becomes `:any`, and holds a `BigInteger` where one is needed.

```lisp
(require lispish.frames :as f)

(f/column (f/with (f/columns :n [9223372036854775807]) :x (+ :n 1)) :x)
;=> [9223372036854775808N]
```

## Several values at a time

A processor's *SIMD* instructions work on several values at once. Lispish uses them through .NET's `Vector<T>`, which
holds two `double` or `long` values on Arm and four on most x64 machines.

- arithmetic on doubles
- `+` and `-` on ints, with the overflow check, and so `inc` and `dec`
- `abs`, `min` and `max` of ints or doubles
- comparisons of two ints, two doubles or two dates
- turning an int column into doubles
- `sum` of ints, and `min` and `max` of doubles, for a whole frame with no missing values

The other loops take one value at a time, for these reasons.

- **Sums of doubles** are added in row order. Adding doubles in another order can change the last digits.
- **`quot`, `rem` and `mod`** divide, and no vector instruction divides 64-bit ints.
- **`min` and `max` of ints with doubles** compare each pair by exact value.
- **Integer `*`** needs the high half of each product to see an overflow. No vector instruction returns it.
- **Decimals, strings and `:any` columns** don't fit a vector.
- **The `min` and `max` summaries of ints** have no vector instruction for 64-bit values on Arm or AVX2.
- **Grouped summaries** add each row to its own group.
- **In the [browser](browser.md)**, comparisons and int-to-double conversion were slower with vectors.

A vector loop returns the same values as the plain loop. To run without SIMD, set the environment variable
`DOTNET_EnableHWIntrinsic=0`. That turns it off for all of .NET, including code outside frames.
[Benchmarks](frames-benchmarks.md#without-simd) shows the difference.
