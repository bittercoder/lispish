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

## nil? and null?

`nil?` asks whether a value is `nil`, and nothing else is. In particular the empty list is not.

```lisp
(nil? nil)
;=> true
(nil? ())
;=> false
(nil? 0)
;=> false
```

`null?` asks whether there is nothing there: it is true of `nil` and of the empty list, and false of every other
value, including `0` and `""`. Unlike `empty?`, it does not fail when given something that is not a sequence.

```lisp
(null? ())
;=> true
(null? nil)
;=> true
(null? (list 1 2))
;=> false
(null? "")
;=> false
(empty? 5)
;error> mismatch
```

It is the usual test for the end of a list in a recursive function.

```lisp
(define (length-of items)
  (if (null? items)
    0
    (+ 1 (length-of (rest items)))))

(length-of (list 1 2 3))
;=> 3
```

## Equality

`equals` is true when two values have the same type and value. It never fails.

`=` compares numbers by value, much as `==` does in C#, so `1` equals `1.0`. It raises an error for values of
different kinds, rather than answering false. Anything may be compared with `nil`. Lists are compared item by item, and maps and sets by what they hold, in any order.

```lisp
(= 1 1.0)
;=> true
(equals 1 1.0)
;=> false
(= (list 1 2) (list 1 2))
;=> true
(= {:a 1 :b 2} {:b 2 :a 1})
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

## not= and xor

`not=` is true when its arguments are not all equal. `xor` is true when exactly one of its two arguments is true.

```lisp
(not= 1 2)
;=> true
(not= 1 1)
;=> false
(xor true false)
;=> true
(xor true true)
;=> false
```
