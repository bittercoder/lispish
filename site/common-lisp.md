# Lispish for Common Lisp developers

Lispish is a Lisp, but it follows Clojure's names and shapes more than Common Lisp's. This page lists the differences.

To run code from a Common Lisp tutorial, use the [`lispish.common-lisp` module](common-lisp-module.md). It adds `defun`,
`loop`, `defclass` and many other names. The Lispish side of this page is the language without it.

## Definitions

Use `def` for variables and `defn` for functions. `set!` assigns a name that exists.

```compare commonlisp
(defun square (x)
  (* x x))
(square 4)
---
(defn square [x]
  (* x x))
(square 4)
;=> 16
===
(defparameter *count* 1)
(setf *count* 2)
---
(def *count* 1)
(set! *count* 2)
*count*
;=> 2
===
(defun f (a &rest more) more)
---
(defn f [a & more] more)
(f 1 2 3)
;=> (2 3)
===
(defmacro m (&body body)
  `(progn ,@body))
---
(defmacro m [& body]
  `(do ~@body))
(m 1 2)
;=> 2
```

Functions take [`&optional` and `&key`](functions.md#optional-parameters) parameters. Macros don't.

## Forms

`let` and `cond` take their parts flat, without a list around each pair. A `let` puts them in a vector, as
a function does its parameters. `let` binds in order, as `let*` does.

```compare commonlisp
(let* ((a 1)
       (b (+ a 1)))
  b)
---
(let [a 1
      b (+ a 1)]
  b)
;=> 2
===
(cond ((< 5 0) "negative")
      (t "positive"))
---
(cond (< 5 0) "negative"
      :else "positive")
;=> "positive"
===
(progn (print "a") 2)
---
(do (println "a") 2)
;out> a
;=> 2
===
(mapcar #'1+ '(1 2 3))
---
(map inc '(1 2 3))
;=> (2 3 4)
===
(funcall f 1 2)
---
(f 1 2)
```

A name holds one value, whether it's a function or not. You pass a function by its name and call it like any other.
`#'f` is read as `f`.

## Values

`true` is `t`. `nil` and `false` are the only false values, so the empty list is true.

```compare commonlisp
(if '() "yes" "no")
; returns "no"
---
(if '() "yes" "no")
;=> "yes"
===
(eq 'Foo 'foo)
; returns t
---
(equals 'Foo 'foo)
;=> false
===
(equal '(1 2) '(1 2))
---
(= '(1 2) '(1 2))
;=> true
```

Test for an empty list with `empty?`. Case is kept, so `Foo` and `foo` are different names. A
[vector](collections.md#vectors) `[1 2 3]` can't be changed.

`car` and `cdr` work, and `first` and `rest` are the usual names. There are no dotted pairs without the module.

### Commas and `#(...)`

A comma is whitespace, and `#(...)` is a [short function](lambdas.md#short-functions). A template unquotes with `~` and
`~@`, a vector is written `[1 2 3]` and a character `\a`. Files that require `lispish.common-lisp` keep `,`, `,@`,
`#\a` and `#(...)` as in Common Lisp.

```compare commonlisp
`(a ,x ,@more)
#(1 2 3)
#\a
---
`(a ~x ~@more)
[1 2 3]
\a
```

## Errors and cleanup

Errors are .NET exceptions, caught with [`try`](exceptions.md).

```compare commonlisp
(handler-case (error "boom")
  (error (e) (format nil "~a" e)))
---
(try (raise-error "boom")
  (catch System.Exception e
    (.Detail e)))
;=> "boom"
===
(unwind-protect (+ 1 2)
  (print "done"))
---
(try (+ 1 2)
  (finally (println "done")))
;out> done
;=> 3
```

There are no restarts.

## What works differently

- [Modules](modules.md) take the place of packages.
- [Records](records.md) take the place of structures, and can't be changed.
- [Generic functions](generics.md) and [classes](classes.md) take the place of CLOS. Their syntax differs.
- There's no `loop` macro. Use [recursion](recursion.md), `while` or a [sequence function](sequences.md).
- There's no `tagbody` or `go`.

The module adds `loop`, [structures](common-lisp-forms.md#structures) and
[CLOS-style classes](common-lisp-classes.md).
