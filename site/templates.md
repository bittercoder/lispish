# Templates and names

A backquote writes the code as it should look. Inside it, `,x` is replaced by the value of `x`, and `,@xs` splices
the items of a list into the surrounding list.

```lisp
(define name "Ada")
(define numbers (list 2 3))

`(hello ,name)
;=> (hello "Ada")
`(+ 1 ,@numbers 4)
;=> (+ 1 2 3 4)
```

A template can hold a vector, a map or a set, and `,x` and `,@xs` work inside it too:

```lisp
(define n 2)

`#(1 ,n ,@(list 3 4))
;=> #(1 2 3 4)
`{:count ,n}
;=> {:count 2}
```

With `&` to collect the body, `my-unless` can take any number of expressions:

```lisp
(defmacro my-unless (test & body)
  `(if ,test nil (do ,@body)))

(my-unless (> 1 2)
  (System.Console:WriteLine "first")
  (System.Console:WriteLine "second"))
;out> first
;out> second
```

This is how `when` and `unless` are defined in Lispish itself.

## Names in templates

A plain name in a template means what it meant where the macro was written. A local name at the place of the call
cannot change it:

```lisp
(defmacro pair (a b)
  `(list ,a ,b))

(let (list "not a function")
  (pair 1 2))
;=> (1 2)
```

So a template cannot bind a plain name. When the code needs a local name, end it with `#`, and each expansion gets a
fresh name that cannot clash with yours.

```lisp
(defmacro or-else (value fallback)
  `(let (v# ,value)
     (if v# v# ,fallback)))

(define v "mine")
(or-else nil v)
;=> "mine"
```

Without the `#`, the mistake is reported:

```lisp
(defmacro twice (x)
  `(let (v ,x) (+ v v)))

(twice 5)
;error> Cannot bind v
```

`v#` is only for use inside one template. To share a fresh name between several templates, make it with `gensym`,
as `case` and `doto` do:

```lisp
(defmacro square-once (x)
  (let (value (gensym))
    `(let (,value ,x)
       (* ,value ,value))))

(square-once (+ 1 2))
;=> 9
```

A macro can also make a name from text, as `defunion` does for `circle?` and `circle-radius`: `(symbol "name")` is the
name `name`, which means what that name means where the macro is used.

```lisp
(defmacro twice-of (name)
  `(+ ,(symbol (str name "-value")) ,(symbol (str name "-value"))))

(define sheep-value 4)
(twice-of sheep)
;=> 8
```

Sometimes you want the caller to see a name. `,'it` puts the plain name `it` into the code:

```lisp
(defmacro aif (test then)
  `(let (,'it ,test)
     (if ,'it ,then nil)))

(aif (some (=> x (if (> x 2) x nil)) (list 1 2 3))
  (* it 10))
;=> 30
```
