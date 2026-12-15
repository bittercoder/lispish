# Common Lisp names

Lispish is Clojure-flavoured, so a program written for Common Lisp does not run as it is. The `common-lisp` module is
a layer you opt into that gives the Common Lisp names and shapes of the commonly used forms, so that the examples in a
Common Lisp tutorial run. It is written in Lispish, ships with the language, and changes nothing for a program that does
not ask for it.

## Asking for it

`require` finds it by name, as it finds any [module](modules.md), unless a file called `common-lisp.lsp` is found first.
Refer the names you want, or all of them:

```lisp
(require common-lisp :refer (defun defparameter mapcar remove-if-not evenp t))

(defparameter *numbers* '(1 2 3 4 5 6))
(defun square (x) (* x x))
(mapcar #'square (remove-if-not #'evenp *numbers*))
;=> (4 16 36)
```

`#'f` is read as `f`, with or without the module, since a function is named by its symbol in Lispish.

## What it gives

| Names | Meaning |
| --- | --- |
| `defun`, `defparameter` | `define`. `defun` takes `&rest` for `&`, and ignores a docstring. |
| `defvar` | `define`, unless the name already has a value. |
| `setf` | `set!`, for any number of place and value pairs. A place is a name or a member such as `(.Capacity sb)`. |
| `t` | `true` |
| `let`, `let*` | `(let ((a 1) (b 2)) ...)`. `let` makes all its values before it binds any, as Common Lisp does. |
| `cond` | `(cond (test result...) ... (t result...))`. A clause with no result gives its test. |
| `mapcar`, `funcall`, `equal`, `1+`, `1-`, `evenp`, `oddp` | `map`, `apply` with the arguments spread, `equals`, `inc`, `dec`, `even?`, `odd?` |
| `eql` | `equal` for numbers and symbols, but two lists or strings are the same only if they are one object |
| `remove-if`, `remove-if-not`, `every` | `every` takes several lists, as `mapcar` does |
| `butlast`, `member`, `adjoin`, `union`, `intersection`, `set-difference` | on lists. `member` gives the tail of the list that starts at the item, or `nil`. They take `:test`. |
| `concatenate` | `'string` and `'list` |
| `null`, `length` | `null?`, `count` |
| `make-hash-table`, `gethash` | a dictionary; `(gethash key table default)` gives the default for a missing key. `(setf (gethash k table) v)` sets. |
| `values`, `multiple-value-bind` | see below |
| `typecase`, `typep`, `type-of` | on the Common Lisp type names (`integer`, `string`, `float`, `symbol`, `list`, `null`, `number`, ...) |
| `intern` | a symbol of the name, as `(intern "aaa")` |
| `expt`, `pi`, `log` | exact for integers (`(expt 2 100)` is a big integer, `(expt 2 -1)` is `1/2`); `(log x base)` |

```lisp
(require common-lisp :refer (let cond t defun))

(defun classify (n)
  (cond ((< n 0) 'negative)
        ((= n 0) 'zero)
        (t 'positive)))

(let ((a 1) (b -5))
  (list (classify a) (classify b) (classify 0)))
;=> (positive negative zero)
```

```lisp
(require common-lisp :refer (defvar defparameter setf))

(defvar *count* 1)
(defvar *count* 100)        ; already has a value, so is left alone
(setf *count* (+ *count* 1))
*count*
;=> 2
```

```lisp
(require common-lisp :refer (member union intersection set-difference adjoin concatenate expt log))

(list (member 2 '(1 2 3))
      (union '(1 2 3) '(3 4))
      (intersection '(1 2 3) '(2 3 4))
      (set-difference '(1 2 3) '(2))
      (adjoin 1 '(2 3)))
;=> ((2 3) (1 2 3 4) (2 3) (1 3) (1 2 3))
(concatenate 'string "ab" "cd")
;=> "abcd"
(list (expt 2 10) (expt 2 -1) (log 8 2))
;=> (1024 1/2 3.0)
```

```lisp
(require common-lisp :refer (defparameter make-hash-table gethash setf values multiple-value-bind typecase typep type-of t let))

(defparameter *m* (make-hash-table))
(setf (gethash 'a *m*) 1)
(list (gethash 'a *m*) (gethash 'd *m* :none))
;=> (1 :none)
(multiple-value-bind (value found) (gethash 'd *m*) (list value found))
;=> (nil false)
(multiple-value-bind (q r) (values 7 2) (list r q))
;=> (2 7)
(list (type-of 1) (typep "a" 'string) (typep 1 'number))
;=> (integer true true)
(typecase 1.5 (string :string) (integer :int) (t :other))
;=> :other
```

## Where it differs from Common Lisp

* `(values a b)` is a tuple that only `multiple-value-bind` takes apart; elsewhere it is an ordinary value, not its
  first value as in Common Lisp. `(values a)` is `a`, and a plain value is read as one value, so ordinary functions work
  in `multiple-value-bind`. `gethash` gives one value, but `multiple-value-bind` written directly around a `(gethash ...)`
  form also gets whether the key was found; a `gethash` hidden behind your own function does not.
* `typep` and `typecase` know the types of the numbers, strings, symbols, keywords, lists and `nil`, plus `or`, `and`,
  `not`, and `t`; any other value has the name of its record or .NET class. `(type-of 1)` is `integer`, not a range.

* `let` and `cond` are Lispish's own forms until you refer the module's. The module's apply in the code you write, and
  not in what a macro's template or the language's own library writes, so `(require common-lisp :refer (let))` does
  not change what other macros mean. A module may do this for `let` and `cond` and for no other special form.
* `nil` is false, but `()` is true, as everywhere in Lispish. `(if (remove-if ...) ...)` is therefore true for an empty
  result. Test with `null` or `empty?`.
* Case is kept: `'Foo` and `'foo` are different symbols.
* `eql` is only exact for numbers, symbols, and lists and strings by identity; `(member "a" '("a"))` finds it, since
  `member` uses `equal`.
* Not here yet: `aref` and `make-array` (they need vectors), `loop`, `format` with `~A`
  (use `cl-format`), `defstruct`, `defclass` slot options.
