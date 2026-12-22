# Keywords and symbols

A keyword, such as `:name`, is a constant that evaluates to itself. A symbol is a name, and evaluating it looks up the
value it's bound to. Both are case-sensitive.

[Quoting](quoting.md) with `'` returns an expression as it's written, without evaluating it. That is how you get a
symbol as a value.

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

Keywords are the usual keys of a [map](collections.md). Unlike Clojure, a keyword isn't a function, so look an entry
up with `get`.

```lisp
(define book {:title "Emma"})

(get book :title)
;=> "Emma"
(:title book)
;error> Only a function can be called
```
