# Numbers

| Written | Type | .NET type |
| --- | --- | --- |
| `42`, `-7`, `0xFF`, `2r1010` | integer | `long` |
| `42N` | big integer | `BigInteger` |
| `1/3` | ratio | exact fraction |
| `1.5`, `1e3` | double | `double` |
| `1.5M` | decimal | `decimal` |
| `1.5f` | float | `float` |
| `255b` | byte | `byte` |
| `3.5d0`, `2d3` | double | `double` |
| `3.5s0`, `3.5f0` | float | `float` |
| `#C(1 2)` | complex | `System.Numerics.Complex` |

`0x` is hexadecimal, and `2r1010` is 1010 in base 2 (any base from 2 to 36). `##Inf`, `##-Inf` and `##NaN` are the
special doubles.

Common Lisp's spellings are read as well. `#x1F`, `#o17` and `#b101` are integers in base 16, 8 and 2, as are `0o17` and
`0b101`. An exponent written with `d` is a double, and one with `s` or `f` is a float, so `3.5d0` is the double `3.5`
and `1.5s2` is the float `150f`. `#C(re im)` is a complex number of two real numbers, which hold as doubles; `+`, `-`,
`*` and `/` take complex numbers, alone or with a real one, and it is written back as `#C(7 -2)` when its parts are
whole.

```lisp
(list #x1F #o17 #b101 0b11)
;=> (31 15 5 3)
(list 3.5d0 1.5s2)
;=> (3.5 150f)
(+ #C(1 2) #C(6 -4))
;=> #C(7 -2)
(* #C(1 2) #C(3 4))
;=> #C(-5 10)
```

Integers never overflow: a result too big for a `long` becomes a big integer. Dividing integers is exact, giving a
ratio when the answer is not whole.

```lisp
(+ 9223372036854775807 1)
;=> 9223372036854775808N
(/ 10 4)
;=> 5/2
(/ 10 5)
;=> 2
(+ 1/3 1/6)
;=> 1/2
```

When types are mixed, the result takes the broader one. From narrowest to broadest they are byte, integer, big
integer, decimal, ratio, float and double.

```lisp
(/ 10.0 4)
;=> 2.5
(+ 1/2 0.25)
;=> 0.75
(+ 0.1 0.2)
;=> 0.30000000000000004
(+ 0.1M 0.2M)
;=> 0.3M
```

One exception protects decimals: where a float or double would lose digits of the decimal, and can itself be
converted to a decimal exactly, the result stays decimal.

Convert explicitly with `int`, `double`, `float`, `decimal` and `byte`. `int` drops the fraction.

```lisp
(int -3.9)
;=> -3
(double 1/3)
;=> 0.3333333333333333
(decimal 1/4)
;=> 0.25M
```

## Arithmetic functions

`inc` and `dec` add and subtract one, `abs` drops the sign, and `min` and `max` pick from one or more numbers.
`zero?`, `pos?`, `neg?`, `even?` and `odd?` test a number, and `number?` and `integer?` say what kind of value it is.

```lisp
(inc 41)
;=> 42
(abs -3)
;=> 3
(max 3 9 4)
;=> 9
(even? 10)
;=> true
(number? 1/2)
;=> true
(integer? 1/2)
;=> false
```

`quot` divides and drops the fraction, towards zero. `rem` is what is left over, with the sign of the first number,
and `mod` is what is left over with the sign of the second, so `mod` is never negative for a positive divisor.

```lisp
(quot -7 2)
;=> -3
(rem -7 3)
;=> -1
(mod -7 3)
;=> 2
(mod 7.5 2)
;=> 1.5
```
