# Macros

A macro is a function that writes code. It is given its arguments as they are written, before anything is
evaluated, and the code it returns is evaluated in its place. Use one when a function will not do: to add a form of
your own that decides whether, when or how often its arguments run.

## Why a function is not enough

The arguments of a function are all evaluated before it is called, so this `my-unless` runs its body even when it
should not:

```lisp
(define (my-unless test value)
  (if test nil value))

(my-unless true (System.Console:WriteLine "too late"))
;out> too late
```

A macro made with `defmacro` returns the `if` itself, so the body only runs if the `if` reaches it:

```lisp
(defmacro my-unless (test value)
  (list 'if test nil value))

(my-unless true (System.Console:WriteLine "too late"))
;=> nil
(my-unless false "runs")
;=> "runs"
```

Code is made of lists and symbols, so `list` and `'` are enough to build it.

## Templates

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

## Seeing the expansion

`macroexpand-1` shows what a macro call turns into. Quote the call, so that it is not run first. `macroexpand` goes
on expanding until the whole form is no longer a macro call, and `macroexpand-all` expands the calls inside it too.

```lisp
(macroexpand-1 '(when ready (go)))
;=> (if ready (do (go)))

(macroexpand-1 '(-> x (f 1) g))
;=> (-> (f x 1) g)
(macroexpand '(-> x (f 1) g))
;=> (g (f x 1))
```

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

Sometimes you want the caller to see a name. `,'it` puts the plain name `it` into the code:

```lisp
(defmacro aif (test then)
  `(let (,'it ,test)
     (if ,'it ,then nil)))

(aif (some (=> x (if (> x 2) x nil)) (list 1 2 3))
  (* it 10))
;=> 30
```

## Taking arguments apart

A parameter can be a list, which takes apart a list in the call. This is how `dotimes`, `doseq` and `if-let` get
their shape.

```lisp
(defmacro for-each ((name coll) & body)
  `(map (lambda (,name) ,@body) ,coll))

(for-each (n (list 1 2 3))
  (* n n))
;=> (1 4 9)
```

A call of the wrong shape is an error:

```lisp
(defmacro for-each ((name coll) & body)
  `(map (lambda (,name) ,@body) ,coll))

(for-each 5 nil)
;error> expects (name coll) here
```

## Things to know

- A call is expanded the first time it runs and the result is reused, so don't rely on the macro's own code running
  again. Redefining the macro expands the calls again.
- A macro is not a function: it cannot be passed to `map` or `apply`.
- Define a macro before the code that calls it runs.
- A local name hides a macro of the same name.
