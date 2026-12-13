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
[`dict` and `hash-set`](collections.md) make dictionaries and sets.
