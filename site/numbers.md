# Numbers

Lispish numbers are .NET numbers, plus exact ratios. How you write one decides its type.

| Written | Type | .NET type |
| --- | --- | --- |
| `42`, `-7`, `0xFF`, `2r1010` | integer | `long` |
| `42N` | big integer | `BigInteger` |
| `1/3` | ratio | exact fraction |
| `1.5`, `1e3` | double | `double` |
| `1.5M` | decimal | `decimal` |
| `1.5f` | float | `float` |
| `255b` | byte | `byte` |
| `#C(1 2)` | complex | `System.Numerics.Complex` |

`0x` is hexadecimal. `2r1010` is 1010 in base 2, and the base can be from 2 to 36. `##Inf`, `##-Inf` and `##NaN` are
the special doubles. A float that isn't finite is shown the same way, such as `##NaN`.

## Other spellings

`#x1F`, `#o17` and `#b101` are integers in base 16, 8 and 2, as are `0o17` and `0b101`. An exponent written with `d`
makes a double. One written with `s` or `f` makes a float.

```lisp
(list #x1F #o17 #b101 0b11)
;=> (31 15 5 3)
(list 3.5d0 1.5s2)
;=> (3.5 150f)
```

`#C(re im)` is a complex number, with both parts held as doubles. `+`, `-`, `*` and `/` work on them, alone or mixed
with real numbers. `number?` returns `false` for one.

```lisp
(+ #C(1 2) #C(6 -4))
;=> #C(7 -2)
(* #C(1 2) #C(3 4))
;=> #C(-5 10)
```

## Integers and ratios

Integers never overflow. A result too big for a `long` becomes a big integer. Dividing integers is exact, and returns
a ratio when the answer isn't whole.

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

Dividing an integer or decimal by zero throws `Division by zero`. Dividing a double by zero returns `##Inf`, `##-Inf`
or `##NaN`, as in C#.

## Mixing types

When you mix types, the result takes the broader one. From narrowest to broadest they are byte, integer, big integer,
decimal, ratio, float and double.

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

There's one exception. The result stays a decimal when the float or double can't hold the decimal's digits, and can
itself be converted to a decimal exactly.

```lisp
(+ 1.1234567890M 1.0f)
;=> 2.1234567890M
```

Convert with `int`, `double`, `float`, `decimal` and `byte`. `int` drops the fraction. These take numbers only, so
parse text with a .NET method.

```lisp
(int -3.9)
;=> -3
(double 1/3)
;=> 0.3333333333333333
(decimal 1/4)
;=> 0.25M
(long:Parse "42")
;=> 42
```

## Arithmetic functions

`inc` and `dec` add and subtract one. `abs` drops the sign, and `min` and `max` pick from one or more numbers.
`zero?`, `pos?`, `neg?`, `even?` and `odd?` test a number. `number?` and `integer?` test what kind of value you have.

```lisp
(inc 41)
;=> 42
(max 3 9 4)
;=> 9
(even? 10)
;=> true
(integer? 1/2)
;=> false
```

`quot` divides and drops the fraction, towards zero. `rem` returns the remainder, with the sign of the first number.
`mod` returns it with the sign of the second, so it's never negative for a positive divisor.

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

Compare numbers with `<`, `>`, `<=`, `>=` and `=`. Each takes any number of arguments. [Equality](truth.md#equality)
covers `=`.

```lisp
(< 1 2 3)
;=> true
```
