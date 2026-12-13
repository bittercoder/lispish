# True, false, nil and equality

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
