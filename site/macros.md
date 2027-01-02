# Writing macros

A macro is a function that writes code. It gets its arguments as they're written, before anything is evaluated. The
code it returns is evaluated in place of the call.

Use a macro when a function can't do the job: a form that decides whether, when or how often its arguments run.

## Macros and functions

A function's arguments are all evaluated before it's called. This `my-unless` prints even when it shouldn't.

```lisp
(defn my-unless [(test :type Boolean) value] :returns Any
  (if test nil value))

(my-unless true (println "too late"))
;out> too late
```

`defmacro` makes a macro. This one returns an `if` form, so the body runs only if the `if` reaches it.

```lisp
(defmacro my-unless [test value]
  (list 'if test nil value))

(my-unless true (println "too late"))
;=> nil
(my-unless false "runs")
;=> "runs"
```

Code is made of lists and symbols, so `list` and `'` are enough to build it. A [template](templates.md) is easier to
read for anything longer.

## Seeing the expansion

`macroexpand-1` returns the code a macro call turns into. Quote the call, so that it doesn't run first.

```lisp
(macroexpand-1 '(when ready (go)))
;=> (if ready (do (go)))
```

`macroexpand-1` expands once. `macroexpand` repeats until the form is no longer a macro call. `macroexpand-all` also
expands the calls inside it.

```lisp
(macroexpand-1 '(-> x (f 1) g))
;=> (-> (f x 1) g)
(macroexpand '(-> x (f 1) g))
;=> (g (f x 1))
(macroexpand-all '(do (when a (unless b c))))
;=> (do (if a (do (if b nil (do c)))))
```

## Rules for macros

- Define a macro before the code that calls it runs.
- A macro can [declare its shape](macro-shapes.md), so that wrong calls are reported and editors understand them.
- You can't pass a macro to `map` or `apply`.
- A local name hides a macro of the same name.

Each call is expanded the first time it runs, and the result is reused. Don't count on the macro's body running again.
Redefining the macro expands its calls again.

```lisp
(defmacro noisy [x]
  (println "expanding")
  x)

(defn run [] :returns Integer (expect Integer (noisy 1)))

(run)
;out> expanding
;=> 1
(run)
;=> 1
```
