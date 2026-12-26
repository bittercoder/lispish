# Templates and names

A template is code written as it should look, with a few parts filled in. Start it with a backquote. Inside it, `,x`
is replaced by the value of `x`, and `,@xs` adds the items of `xs` to the surrounding list.

```lisp
(define name "Ada")
(define numbers (list 2 3))

`(hello ,name)
;=> (hello "Ada")
`(+ 1 ,@numbers 4)
;=> (+ 1 2 3 4)
```

You can also write them as `~x` and `~@xs`, as in Clojure.

```lisp
(define numbers (list 2 3))

`(+ 1 ~@numbers ~(+ 2 2))
;=> (+ 1 2 3 4)
```

`,x` and `,@xs` also work inside a vector or set. A map takes `,x` only.

```lisp
(define n 2)

`#(1 ,n ,@(list 3 4))
;=> #(1 2 3 4)
`{:count ,n}
;=> {:count 2}
```

Templates are how most [macros](macros.md) build code. The parameter after `&` collects the remaining arguments, so
this `my-unless` takes any number of expressions. `when` and `unless` are defined this way.

```lisp
(defmacro my-unless (test & body)
  `(if ,test nil (do ,@body)))

(my-unless (> 1 2)
  (println "first")
  (println "second"))
;out> first
;out> second
```

## Names in templates

A plain name in a template means what it meant where the macro was written. A local name at the call can't change it.

```lisp
(defmacro two-items (a b)
  `(list ,a ,b))

(let (list "not a function")
  (two-items 1 2))
;=> (1 2)
```

A template can't bind a plain name.

```lisp
(defmacro twice (x)
  `(let (v ,x) (+ v v)))

(twice 5)
;error> Cannot bind v
```

## Fresh names

When the code needs a local name, end it with `#`. Each expansion gets a new name that can't clash with the caller's.

```lisp
(defmacro or-else (value fallback)
  `(let (v# ,value)
     (if v# v# ,fallback)))

(define v "mine")
(or-else nil v)
;=> "mine"
```

A `#` name is fresh for one template only. To share a fresh name between several templates, make it with `gensym`, as
`case` and `doto` do.

```lisp
(defmacro square-once (x)
  (let (value (gensym))
    `(let (,value ,x)
       (* ,value ,value))))

(square-once (+ 1 2))
;=> 9
```

## Choosing names on purpose

To bind a name the caller can use, write `,'it`. It puts the plain name `it` into the code.

```lisp
(defmacro aif (test then)
  `(let (,'it ,test)
     (if ,'it ,then nil)))

(aif (some (=> x (if (> x 2) x nil)) (list 1 2 3))
  (* it 10))
;=> 30
```

`symbol` makes a name from a string. The name means what it means where the macro is used. `defunion` uses this to
name functions such as `circle?`.

```lisp
(defmacro value-of (name)
  `(+ ,(symbol (str name "-value")) 0))

(define sheep-value 4)
(value-of sheep)
;=> 4
```
