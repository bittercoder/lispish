# Lists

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
[`mutable-dict` and `mutable-set`](collections.md) make dictionaries and sets.

## What is a list

`list?` says whether a value is a list. The [lazy sequences](lazy.md) that `map`, `filter` and `range` give are not,
even with another item put in front, and neither is `nil`.

```lisp
(list? (list 1 2))
;=> true
(list? (list))
;=> true
(list? (map inc (list 1 2)))
;=> false
(list? (cons 0 (range 3)))
;=> false
(list? nil)
;=> false
```

## car and cdr combined

`caar`, `cadr`, `cddr` and the other combinations of `car` and `cdr`, up to `cddddr`, take lists apart several steps
at once. The letters are read from the right: an `a` takes the `first` and a `d` takes the `rest`, so `cadr` is the
first of the rest, which is the second item. There are all the combinations of two and three, and `cadddr` and
`cddddr` of four.

```lisp
(define items (list (list "a" "b") "c" "d" "e"))

(caar items)
;=> "a"
(cadr items)
;=> "c"
(caddr items)
;=> "d"
(cadddr items)
;=> "e"
(cddr items)
;=> ("d" "e")
(cdar items)
;=> ("b")
```

Past the end of a list, the `first` of it is `nil` and the `rest` of it is empty.

```lisp
(cadr (list 1))
;=> nil
(cddr (list 1))
;=> ()
```

## Pairs

A list never changes. When you need two values that can be replaced, use a pair. `pair` makes one, `pair-first` and
`pair-second` read it, and `set-pair-first!` and `set-pair-second!` replace what it holds. A pair is only equal to
itself, as a .NET object is, even if another pair holds the same values.

```lisp
(define p (pair 1 2))
p
;=> #<pair 1 2>
(set-pair-first! p 10)
(pair-first p)
;=> 10
(pair? p)
;=> true
(pair? (list 1 2))
;=> false
(= p (pair 10 2))
;=> false
```

A pair can hold another pair, so pairs can be chained into structures that change.
