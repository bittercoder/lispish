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

`0x` is hexadecimal, and `2r1010` is 1010 in base 2 (any base from 2 to 36). `##Inf`, `##-Inf` and `##NaN` are the
special doubles.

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
