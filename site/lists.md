# Lists

Lists are immutable linked lists. Make one with `list`, or quote one.

`cons` returns a list with an item put in front. `first` and `rest` take a list apart, and you can also call them
`car` and `cdr`. None of them changes the original.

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

The second argument of `cons` has to be a sequence or `nil`. There are no dotted pairs as in Common Lisp.

```lisp
(cons 1 nil)
;=> (1)
(first ())
;=> nil
(rest ())
;=> ()
```

To read items by position, use a vector, `#(1 2 3)`. For keys and values use a map, `{:a 1}`, and for a set
`#{1 2}`. These [collections](collections.md) are immutable too.

## What is a list

`list?` returns `true` if a value is a list. It returns `false` for `nil`, and for the [lazy sequences](lazy.md) that
`map`, `filter` and `range` return, even with another item put in front.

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

Functions such as `cadr` take several steps into a list at once. Read the letters from the right: an `a` takes the
`first` and a `d` takes the `rest`. `cadr` is the first of the rest, which is the second item. `second` does the same.

There is one for every combination of two and three letters, plus `cadddr` and `cddddr`.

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

Past the end of a list, an `a` returns `nil` and a `d` returns the empty list.

```lisp
(cadr (list 1))
;=> nil
(cddr (list 1))
;=> ()
```

## Pairs

A pair holds two values that you can replace. `pair` makes one, and `pair-first` and `pair-second` read it.
`set-pair-first!` and `set-pair-second!` replace a value. A pair is only equal to itself, even if another pair holds
the same values.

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
