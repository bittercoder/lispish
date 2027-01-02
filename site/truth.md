# True, false, nil and equality

## true, false and nil

A condition is `true` or `false`. `if`, `when`, `unless`, `cond`, `while`, `not`, `and`, `or`, `:when` and `:while` in
`for` and `doseq`, and the functions that functions such as `filter` call, all need one of the two. Anything else is an
error, including `nil`, `0` and `""`.

```lisp
(if 0 "true" "false")
;error> not a Boolean
```

To ask whether there is a value, use `some?`, and to take the first value that there is, use `??`.

```lisp
(def coupon nil)

(if (some? coupon) "discount" "full price")
;=> "full price"
(?? coupon "none")
;=> "none"
(?? false true)
;=> false
```

`??` skips only `nil`, so `false` is kept. It stops at the first value that isn't `nil`.

Where the editor or `lispish check` knows the type of a condition, such as a literal or a parameter declared `String`,
it reports the error before the code runs.

`nil` means no value, and is .NET's `null`. Unlike Common Lisp, it isn't the same as the empty list `()`,
although the sequence functions treat it as empty.

```lisp
(equals nil ())
;=> false
(empty? nil)
;=> true
```

## nil? and empty?

`nil?` returns `true` only for `nil`.

```lisp
(nil? nil)
;=> true
(nil? ())
;=> false
(nil? 0)
;=> false
```

`empty?` returns `true` for a sequence with nothing in it, including `nil` and the empty list. For a value that isn't
a sequence, such as a number or a string, it throws. Use it to test for the end of a list in a recursive function.

```lisp
(empty? ())
;=> true
(empty? nil)
;=> true
(empty? (list 1 2))
;=> false
(empty? 5)
;error> mismatch
```

```lisp
(defn length-of [(items :type (List Integer))] :returns Integer
  (if (empty? items)
    0
    (+ 1 (length-of (rest items)))))

(length-of (list 1 2 3))
;=> 3
```

## Equality

`=` compares numbers by value, much as `==` does in C#, so `1` equals `1.0`. It throws for values of different kinds.
`lispish check` reports this where it knows both kinds. A .NET collection, such as a `List<T>`, is never the same kind as
a vector. You can compare anything with `nil`.

```lisp
(= 1 1.0)
;=> true
(= 1 nil)
;=> false
(= 1 "1")
;error> cannot compare
```

Lists are compared item by item, and maps and sets by what they hold, in any order. The items inside have to be of the
same type to be equal.

```lisp
(= (list 1 2) (list 1 2))
;=> true
(= {:a 1 :b 2} {:b 2 :a 1})
;=> true
(= (list 1) (list 1.0))
;=> false
```

`equals` returns `true` only when two values have the same type and value. It never throws.

```lisp
(equals 1 1.0)
;=> false
(equals 1 "1")
;=> false
```

Some pairs of numbers can't be compared without converting one first. A decimal can only be compared with a decimal,
an integer or a byte. A big integer can't be compared with a float or double.

```lisp
(= 0.5M (decimal 0.5))
;=> true
(= 0.5M 0.5)
;error> convert one first
```

## Not equal, not and xor

`not` returns `true` for `false` and `false` for `true`. `xor` returns `true` when exactly one of
its two arguments is true.

```lisp
(not false)
;=> true
(xor true false)
;=> true
(xor true true)
;=> false
```

`not=` returns `true` when its arguments aren't all equal. `!=` is the same function, spelled as in C#. `/=` returns
`true` only when no two arguments are equal.

```lisp
(not= 1 2 1)
;=> true
(/= 1 2 1)
;=> false
```
