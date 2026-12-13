# Values and literals

A program is made of expressions, and each gives a value. Numbers, strings, characters, keywords, `true`, `false`,
`nil` and the empty list evaluate to themselves. A symbol gives what it is bound to, and any other list is a call.

```lisp
42
;=> 42
"text"
;=> "text"
(+ 1 (* 2 3))
;=> 7
```

Values are shown as you would write them, so strings have their quotes. Printing a string writes only its characters.

## Numbers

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

## Strings and characters

Strings are .NET strings, so their methods and properties work on them. The escapes are `\\`, `\"`, `\n`, `\r`,
`\t`, `\uXXXX` and `\u{X...}`.

```lisp
(.Length "lispish")
;=> 7
(.ToUpper "lispish")
;=> "LISPISH"
(System.String:Concat "Total: " 42)
;=> "Total: 42"
(System.Console:WriteLine "one\ntwo")
;out> one
;out> two
```

A character is written with `#\`. Some have names: `#\space`, `#\newline`, `#\tab`, `#\return` and `#\nul`. Any can be
given by its code, as in `#\x41`. A character is a whole Unicode code point, so an emoji is one character.

```lisp
#\a
;=> #\a
#\x41
;=> #\A
```

## true, false and nil

Only `false` and `nil` count as false. Everything else is true, including `0`, `""` and the empty list.

```lisp
(if 0 "true" "false")
;=> "true"
(if () "true" "false")
;=> "true"
(if nil "true" "false")
;=> "false"
```

`nil` stands for no value, and is .NET's `null`. Unlike Common Lisp, it is not the same as the empty list `()`,
although the sequence functions treat it as empty.

```lisp
(equals nil ())
;=> false
(empty? nil)
;=> true
```

## Keywords and symbols

A keyword, such as `:name`, is a constant that stands for itself. A symbol is a name, and evaluating it looks up
what it is bound to. Both are case-sensitive.

Quoting with `'` gives an expression as it is written, without evaluating it.

```lisp
(define answer 42)

answer
;=> 42
'answer
;=> answer
:answer
;=> :answer
'(+ 1 answer)
;=> (+ 1 answer)
```

## Lists

Lists are immutable linked lists. Make one with `list`, or quote one. `cons` puts an item in front, `first` and
`rest` take a list apart (`car` and `cdr` also work), and the original is never changed.

```lisp
(define numbers (list 1 (+ 1 1) 3))

numbers
;=> (1 2 3)
(cons 0 numbers)
;=> (0 1 2 3)
(first numbers)
;=> 1
(rest numbers)
;=> (2 3)
(.Count numbers)
;=> 3
'(a (b 1) "c")
;=> (a (b 1) "c")
```

There are no vector, map or set literals. For those, use .NET's collections.
[`dict` and `hash-set`](sequences.md#sets-and-dictionaries) make dictionaries and sets.

## Equality

`equals` is true when two values have the same type and value. It never fails.

`=` compares numbers by value, much as `==` does in C#, so `1` equals `1.0`. It raises an error for values of
different kinds, rather than answering false. Anything may be compared with `nil`. Lists are compared item by item.

```lisp
(= 1 1.0)
;=> true
(equals 1 1.0)
;=> false
(= (list 1 2) (list 1 2))
;=> true
(equals 1 "1")
;=> false
(= 1 "1")
;error> cannot compare
```

Some pairs of numbers cannot be compared with `=`, `<` and the rest without converting one first, as in C#: a decimal
or big integer with a float or double, for example.

```lisp
(= 0.5M (decimal 0.5))
;=> true
(= 0.5M 0.5)
;error> convert one first
```

## Comments

`;` starts a comment that runs to the end of the line. `#|` and `|#` surround a block comment, and these can be
nested.

```lisp
#| Not evaluated, #| not even this |# |#
(+ 1 2) ; three
;=> 3
```
