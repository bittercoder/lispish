# Functions

`(define (name parameter...) body...)` defines a function. It returns the value of the last expression in its body;
there is no `return`.

```lisp
(define (area width height)
  (* width height))

(area 3 4)
;=> 12
(area 3)
;error> takes 2 argument(s) but was given 1
```

`define` also gives a name to any other value: `(define name expression)`. The names of predicates usually end in
`?`.

A parameter after `&` collects the remaining arguments into a list.

```lisp
(define (report title & items)
  (list title items))

(report "Fruit" "apple" "pear")
;=> ("Fruit" ("apple" "pear"))
(report "Nothing")
;=> ("Nothing" ())
```

After the required parameters, `&optional` starts parameters that may be left out. An optional parameter is `nil` when
it is left out, or `(name default)` gives it the value of an expression. The default is worked out when the function is
called, and can use the parameters before it.

```lisp
(define (greet name &optional (greeting "Hello") punctuation)
  (list greeting name punctuation))

(greet "Ada")
;=> ("Hello" "Ada" nil)
(greet "Ada" "Hi" "!")
;=> ("Hi" "Ada" "!")
(define (span from &optional (to (+ from 10)))
  (list from to))
(span 1)
;=> (1 11)
```

`&key` starts named parameters, which are given as `:name value` pairs in any order. They can have defaults in the same
way. A keyword that is not one of the names, a keyword given twice, or a name without a value is an error. `&key` can
follow `&optional`, but it cannot be combined with `&`, and a `&` word that is not one of these markers is an error.

```lisp
(define (connect host &key (port 80) secure)
  (list host port secure))

(connect "example.org")
;=> ("example.org" 80 nil)
(connect "example.org" :secure true :port 443)
;=> ("example.org" 443 true)
(connect "example.org" :prot 1)
;error> connect: unknown keyword :prot; it takes :port, :secure
```


## Saying what a function does

A string before the rest of the body is the function's doc. `defmacro` and `lambda` take one in the same way. As in
Clojure, it only counts when more body forms follow it: `(define (name) "Ann")` still gives the string back.

```lisp
(define (area-of-circle r)
  "The area of a circle of radius r.\nIt uses pi from System.Math."
  (* System.Math:PI r r))

(define (greeting) "hello")

(greeting)
;=> "hello"
```

`(doc name)` prints the signature of what the name is bound to, and then its doc. It works on the built-in names as
well, special forms and macros included. `doc-string` gives the same text as a string, for a quoted name.

```lisp
(define (area-of-circle r)
  "The area of a circle of radius r.\nIt uses pi from System.Math."
  (* System.Math:PI r r))

(doc area-of-circle)
;out> (area-of-circle r)
;out> The area of a circle of radius r.
;out> It uses pi from System.Math.
(doc-string 'inc)
;=> "(inc x)\nx plus 1."
```

The REPL and the editors in the browser show the signature and the first line of the doc beside each name they
offer to complete.

## Ignoring the arguments

`(constantly value)` makes a function that gives the value back whatever it is called with. Use it where a function is
wanted but the answer is always the same.

```lisp
(define answer (constantly 42))

(answer)
;=> 42
(answer "any" "arguments")
;=> 42
(map (constantly 0) (list 1 2 3))
;=> (0 0 0)
```

## Scope

`let` binds names for the length of its body. Each value can use the names before it.

```lisp
(let (price 20
      total (* price 3))
  (+ total 5))
;=> 65
```

A `define` inside a function makes a local name too. A function sees the names around the place where it was
written, and keeps them after that code has finished.

```lisp
(define (make-adder n)
  (lambda (x) (+ x n)))

(define add-three (make-adder 3))
(add-three 4)
;=> 7
```

A name is looked up when the code runs, so a function may use one that is defined after it, and sees a global that
has since been redefined.

```lisp
(define (greet) greeting)
(define greeting "Hello")
(greet)
;=> "Hello"
(define greeting "Hi")
(greet)
;=> "Hi"
```

To change a variable, use `(set! name value)`, which assigns an existing local or global, or pass the changing value
to the [next call](recursion.md). See [names](names.md#names-are-not-variables-you-reassign).
