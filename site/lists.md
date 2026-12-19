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
