# Common Lisp names

The `lispish.common-lisp` module adds the Common Lisp names and shapes of commonly used forms, so that examples
from a Common Lisp tutorial run. Lispish follows Clojure, so without the module they don't. The module is written in
Lispish, ships with the language and changes nothing for a program that doesn't require it.

## Asking for it

`require` finds the module by name, like any [module](modules.md). Refer the names you want:

```lisp
(require lispish.common-lisp :refer (defun defparameter mapcar remove-if-not evenp t))

(defparameter *numbers* '(1 2 3 4 5 6))
(defun square (x) (* x x))
(mapcar #'square (remove-if-not #'evenp *numbers*))
;=> (4 16 36)
```

`#'f` is read as `f`, with or without the module, because you name a function by its symbol in Lispish. The module
[ships with Lispish](loading.md#built-in-modules), so a file of your own can't take its place.

A top-level `require` of the module also changes how the rest of the file is read. `~` and `@` become ordinary
characters in names, `,` and `,@` unquote, and `#(...)` is a vector, as in Common Lisp. In the REPL, this lasts for
later entries too.

Code in such a file can also use `define` and `lambda`, and list names in parentheses as `let` does in Common Lisp.
Elsewhere these are errors that say what to write.

## What it gives

| Names | Meaning |
| --- | --- |
| `defun`, `defparameter`, `defvar` | `defn` for `defun`, and `def` for the others. `defun` takes `&rest` and ignores a docstring. `defvar` keeps a value the name already has. |
| `setf` | `set!` for any number of pairs. A place is a defined name, a member such as `(.Capacity sb)`, or an element. |
| `t`, `let`, `let*`, `cond` | the Common Lisp shapes, shown below |
| `mapcar`, `funcall`, `1+`, `1-`, `evenp`, `oddp` | `map`, a call, `inc`, `dec`, `even?`, `odd?` |
| `equal`, `eql` | `equals`. For lists and strings, `eql` is true only if they're one object. |
| `remove-if`, `remove-if-not`, `every`, `butlast` | `every` takes several lists, as `mapcar` does |
| `member`, `adjoin`, `union`, `intersection`, `set-difference` | on lists, with `:test` |
| `concatenate` | to `'string`, `'list` or `'vector` |
| `null`, `length` | `null` is true of `nil` and `()`. `length` is `count`. |
| `expt`, `pi`, `log` | `expt` is exact for integers. `(log x base)` takes a base. |
| `intern` | a symbol with the given name |
| `dolist`, `dotimes`, `loop`, `return`, `defstruct` | [loops and structures](common-lisp-forms.md) |
| `make-hash-table`, `gethash`, `make-array`, `aref`, `elt`, `vector-push-extend` | [tables and arrays](common-lisp-forms.md) |
| `values`, `multiple-value-bind`, `typep`, `typecase`, `type-of`, `cl-typep` | [values and types](common-lisp-forms.md#values-and-types) |
| `cons`, `car`, `cdr` | [dotted pairs](common-lisp-forms.md#dotted-pairs) |
| `defclass`, `make-instance`, `slot-value`, `defmethod`, `describe` | [classes and methods](common-lisp-classes.md) |

## Binding and conditions

`let` takes a list of bindings, and makes all the values before it binds any. A binding with more than a name and a
value is an error.

A `cond` clause holds a test and its results. A clause with no result returns the value of the test.

```lisp
(require lispish.common-lisp :refer (let cond t defun))

(defun classify (n)
  (cond ((< n 0) 'negative)
        ((= n 0) 'zero)
        (t 'positive)))

(let ((a 1) (b -5))
  (list (classify a) (classify b) (classify 0)))
;=> (positive negative zero)
```

`defvar` leaves an existing value alone:

```lisp
(require lispish.common-lisp :refer (defvar setf))

(defvar *count* 1)
(defvar *count* 100)
(setf *count* (+ *count* 1))
*count*
;=> 2
```

`let` and `cond` are Lispish's own forms until you refer the module's, which [hide them](names.md#built-in-forms). The
module's apply only to the code you write, including the templates of your macros. Write `lisp/let` or `lisp/cond`
there for Lispish's. Macros from elsewhere and the language's library keep their meaning.

## Format and differences

`format` is Lispish's own, with or without the module. Given `nil` or `t` first, it reads Common Lisp's `~`
directives. `t` prints and returns `nil`. It can't write to a stream or string builder.

```lisp
(format nil "~A scored ~D~%" "Ann" 7)
;=> "Ann scored 7\n"
```

[Lispish for Common Lisp developers](common-lisp.md) lists how the language differs from Common Lisp.
