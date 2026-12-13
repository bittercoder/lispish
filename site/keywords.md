# Keywords and symbols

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
