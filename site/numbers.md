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

An integer with no [size](#sized-integers) never overflows. A result too big for a `long` becomes a big integer. Dividing integers is exact, and returns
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

## Sized integers

A column in a database or a field in a file often holds only so many bits. An integer that has to fit one can be given a
size: `Byte`, `Int16`, `Int32` or `Int64`, or .NET's `System.SByte`, `System.UInt16` or `System.UInt32`. A size comes from `cast`, or from a declared
type, such as a parameter, a record field, a `def` or a result. A `byte` has one from the start.

Arithmetic on two sized integers gives a sized integer. If the result doesn't fit, that's an error:

```lisp
(defn add [(a :type Int32) (b :type Int32)]
  (+ a b))

(type-of (add 2 3))
;=> Int32
(add 2000000000 2000000000)
;error> +: 4000000000 does not fit in an Int32
```

A plain integer, such as `2`, has no size. Mixing the two gives a plain integer, so `(* count 2)` can grow without
limit. It gets a size again where it is passed or returned as an `Int32`, if it fits:

```lisp
(defn double-it [(count :type Int32)] :returns Int32
  (* count 2))

(double-it 21)
;=> 42
(double-it 2000000000)
;error> double-it: the result must be Int32
```

The rules for two sizes are:

- The larger size wins, so an `Int16` and an `Int32` give an `Int32`.
- If neither size holds the other, as with `Int32` and `System.UInt32`, the result has no size.
- A size stays when the value is passed as an `Integer`.
- Division gives a ratio when the answer isn't whole.
- A sized integer equals the plain one, and prints the same way.

## Sizes in collections

A declared type also sizes what a collection holds. `[1 2]` is accepted as a `(Vector Int32)`, and the function gets a
copy whose items are `Int32`. Your own vector isn't changed:

```lisp
(defn first-type [(xs :type (Vector Int32))]
  (type-of (first xs)))

(first-type [1 2])
;=> Int32

(defn total [(xs :type (List Int32))]
  (reduce + xs))

(total (list 2000000000 2000000000))
;error> +: 4000000000 does not fit in an Int32
```

To total many items, start from a plain integer, as in `(reduce + 0 xs)`.

The same goes for lists, sets, maps, tuples, shapes and generic records. A value that is copied once isn't copied
again. What you add with `conj` has no size until the collection is passed again. A .NET array or collection is never
copied, so what you read from it is a plain integer.

Two bytes give a byte, so adding up a list of bytes fails past 255. Start from a plain integer instead, as in
`(reduce + 0 bytes)`.

A .NET method that takes a number is given the .NET type of the size, so the size picks the overload:

```lisp
(.Length (System.BitConverter:GetBytes (cast Int32 1)))
;=> 4
(.Length (System.BitConverter:GetBytes 1))
;=> 8
```

Where a method takes an `Object`, it is given a `long`, as for other integers. What .NET returns has no size. A generic method takes its type from the size too, so `(System.Tuple:Create n)` of an
`Int32` is a `Tuple<int>`, which .NET doesn't count as equal to a `Tuple<long>`.

`System.UInt64` has no size yet. A value declared as one is only checked to be in its range.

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
