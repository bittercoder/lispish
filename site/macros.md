# Writing macros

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

## Things to know

- A call is expanded the first time it runs and the result is reused, so don't rely on the macro's own code running
  again. Redefining the macro expands the calls again.
- A macro is not a function: it cannot be passed to `map` or `apply`.
- Define a macro before the code that calls it runs.
- A local name hides a macro of the same name.
