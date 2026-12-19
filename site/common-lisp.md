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
| `concatenate` | `'string`, `'list` and `'vector` |
| `null`, `length` | true of `nil` and of `()`, and `count` |
| `make-hash-table`, `gethash` | a dictionary; `(gethash key table default)` gives the default for a missing key. `(setf (gethash k table) v)` sets. |
| `values`, `multiple-value-bind` | see below |
| `typecase`, `typep`, `type-of` | on the Common Lisp type names (`integer`, `string`, `float`, `symbol`, `list`, `null`, `number`, ...) |
| `intern` | a symbol of the name, as `(intern "aaa")` |
| `expt`, `pi`, `log` | exact for integers (`(expt 2 100)` is a big integer, `(expt 2 -1)` is `1/2`); `(log x base)` |
| `elt`, `aref`, `make-array`, `vector-push-extend` | arrays and vectors; see below |
| `dolist`, `loop`, `return`, `defstruct` | Iteration, a loop with extended clauses, and a record with a keyword constructor; see below. |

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

## Loops, formatting and structures

```lisp
(require common-lisp :refer (defparameter defstruct dolist dotimes loop return evenp))

(dolist (x '(1 2 3) 'done) (println x))
;=> done
(dotimes (i 3 :finished) i)
;=> :finished
(loop for x in '(1 2 3 4) when (evenp x) collect (* x x))
;=> (4 16)
(loop for i from 1 to 5 sum i)
;=> 15
(loop :for x = 1 :then (* x 2) :repeat 5 :collect x)
;=> (1 2 4 8 16)
(loop for x in '(1 2 3) do (when (> x 1) (return x)))
;=> 2
(loop for x in '(1 2 3) sum x finally (return 99))
;=> 99
(dotimes (i 10) (when (> i 3) (return i)))
;=> 4
(defparameter *calls* 0)
(dotimes (i (do (set! *calls* (+ *calls* 1)) 3) *calls*)
  i)
;=> 1
(format nil "~A scored ~D~%" "Ann" 7)
;=> "Ann scored 7\n"
(defstruct dog name breed (age 1))
(defparameter *rover* (make-dog :name "rover" :age 5))
(list (dog-name *rover*) (dog-age (make-dog)) (dog-p *rover*) (dog-p 1))
;=> ("rover" 1 true false)
```

A clause may be a keyword (`:for`) or a bare word (`for`). `(return value)` leaves the nearest `loop` by throwing, so it
works from any depth, and `(loop form...)` repeats its forms until one returns. A `return` clause, or a `finally` that
returns, gives the value of the loop, and otherwise it is the `collect`, `append`, `sum` or `count`, or `nil`.

## Vectors and arrays

The reader takes Common Lisp's number, character and vector syntax with or without the module: `#x1F`, `#b101`,
`3.5d0`, `#C(1 2)`, `#\u03BB` and `#(1 2 3)`. See [numbers](numbers.md) and [vectors](collections.md#vectors). A `#(...)`
vector is immutable, and its items are evaluated, where Common Lisp takes them as constants.

`make-array` takes a size or a list of sizes. It gives a `System.Array` of that rank, with every element `0` unless
`:initial-element` or `:initial-contents` (nested lists) say otherwise. With `:adjustable` or `:fill-pointer` it gives a
`List<object>` instead, which `vector-push-extend` grows and gives the index of the new item; a fill pointer is the
whole length, or the number it is given. `elt` takes a list, string, vector or array, and `aref` any of them with one
index for each dimension. `(setf (aref a i j) v)` and `(setf (elt a i) v)` set an element of an array, but not of a
list, string or vector.

```lisp
(require common-lisp :refer (aref elt make-array vector-push-extend setf defparameter concatenate t))

(defparameter grid (make-array '(2 2) :initial-element 0))
(setf (aref grid 1 0) 5)
(list (aref grid 1 0) (aref grid 0 0))
;=> (5 0)
(defparameter items (make-array '(3) :initial-contents '(1 2 3) :adjustable t :fill-pointer t))
(vector-push-extend 4 items)
;=> 3
(list (elt items 3) (elt "Apple" 0) (elt #(7 8 9) 1))
;=> (4 #\A 8)
(concatenate 'vector #(1 2 3) '(4 5))
;=> #(1 2 3 4 5)
```

## Dotted pairs

```lisp
(require common-lisp :refer (cons car cdr))

(list (car (cons 'a 'b)) (cdr (cons 'a 'b)))
;=> (a b)
(cons 1 '(2 3))
;=> (1 2 3)
(cdr (cons 1 (cons 2 nil)))
;=> (2)
(pair? (cons 1 (mutable-set 2)))
;=> false
(pair? (cons 1 2))
;=> true
```

`cl-typep` is the function behind the `typep` macro, so it can be passed to `map`:

```lisp
(require common-lisp :refer (cl-typep))

(map (lambda (x) (cl-typep x 'integer)) '(1 "a" 2))
;=> (true false true)
```

## Classes

`defclass`, `make-instance`, `defmethod` and `describe` are in the module. A class is a .NET class of the language's own
`defclass`, named in PascalCase (`human-powered-conveyance` is `HumanPoweredConveyance`), with an `object` property for each
slot, and a subclass has the slots of its superclass. A slot is a name, or a name with `:accessor`, `:reader`, `:writer`,
`:initarg`, `:initform` and `:documentation`. `:accessor` gives a function, and `setf` of it. The `(:documentation ...)`
option of the class is kept, for `describe`.

```lisp
(require common-lisp :refer (defclass make-instance defmethod describe setf defparameter))
(defclass shape () ((name :accessor shape-name :initarg :name :initform "shape" :documentation "what it is")))
;=> shape
(defclass square (shape) ((side :accessor side :initarg :side :initform 1)))
;=> square
(defparameter s (make-instance 'square :side 3))
(list (shape-name s) (side s))
;=> ("shape" 3)
(setf (side s) 4)
;=> 4
(side s)
;=> 4
```

`defmethod` makes its generic function when there is none, and chooses a method by the class of every required argument:
a class from `defclass` (a subclass counts as its superclass), a type name such as `integer` or `string`, or `t` or nothing
for any. The most specific runs. `:before` methods run first, most specific first, and `:after` methods last, least
specific first. Parameters after `&rest` are not specialised.

```lisp
(require common-lisp :refer (defclass make-instance defmethod defparameter))
(defclass shape () ((name :initarg :name :initform "shape")))
;=> shape
(defclass square (shape) ((side :accessor side :initarg :side :initform 1)))
;=> square
(defparameter s (make-instance 'square :side 4))
(defmethod area ((s square)) (* (side s) (side s)))
;=> area
(area s)
;=> 16
(defmethod describe-it (x) "something")
(defmethod describe-it ((x integer)) "an integer")
(defmethod describe-it ((x shape)) "a shape")
(list (describe-it 1) (describe-it "a") (describe-it s))
;=> ("an integer" "something" "a shape")
```

An `:around` method wraps the others: it runs first, and `(call-next-method)` runs the next one, ending at the primary
method with its `:before` and `:after` methods. It may change the result or not call it at all. `(call-next-method)`
with no arguments passes the same arguments on, or give new ones. In a primary method `call-next-method` reaches the
less specific method, and `(next-method-p)` says whether there is one. `:default-initargs` on a class gives
`make-instance` keywords it was not given, and a subclass's replace those of its superclass. `(slot-value o 'name)`
reads a slot by name, and `(setf (slot-value o 'name) v)` sets it; a missing slot is an error.

```lisp
(require common-lisp :refer (defclass make-instance defmethod setf slot-value defparameter))
(defclass shape () ((name :initarg :name :initform "shape")))
;=> shape
(defclass square (shape) ((side :accessor side :initarg :side)) (:default-initargs :side 5))
;=> square
(defparameter sq (make-instance 'square))
(setf (slot-value sq 'side) 6)
;=> 6
(list (slot-value sq 'side) (slot-value sq 'name) (side (make-instance 'square :side 2)))
;=> (6 "shape" 2)
(defparameter *made* 0)
(defclass tagged () ((id :initarg :id)) (:default-initargs :id (do (set! *made* (+ *made* 1)) *made*)))
(make-instance 'tagged :id 7)
(slot-value (make-instance 'tagged :id 7) 'id)
;=> 7
*made*
;=> 0
(defmethod size ((s shape)) 10)
;=> size
(defmethod size ((s square)) (+ 1 (call-next-method)))
;=> size
(defmethod size :around ((s shape)) (* 2 (call-next-method)))
;=> size
(size sq)
;=> 22
(defmethod has-next ((s shape)) (next-method-p))
;=> has-next
(defmethod has-next ((s square)) (next-method-p))
;=> has-next
(list (has-next sq) (has-next (make-instance 'shape)))
;=> (true false)
```

A `defmethod` on a name the language already has as a generic function (such as `empty?`) adds a core method, so the
language's own methods keep working. The specialisers are then core types (`integer`, `character` and `null` are read
as `int`, `char` and `nil`; a record type works), and `&rest`, qualifiers and a class from `defclass` are rejected
with an error.

```lisp
(require common-lisp :refer (defmethod))
(defmethod empty? ((x integer)) (= x 0))
;=> empty?
(list (empty? 0) (empty? 5) (empty? '()))
;=> (true false true)
```

`make-instance` calls the `:after` methods of `initialize-instance` for the class and its superclasses, with the object and
the keyword arguments, once the slots are set.

```lisp
(require common-lisp :refer (defclass make-instance defmethod setf))
(defclass boxed () ((count :accessor boxed-count :initarg :count) (twice :accessor boxed-twice)))
;=> boxed
(defmethod initialize-instance :after ((b boxed) &rest args) (setf (boxed-twice b) (* 2 (boxed-count b))))
;=> initialize-instance
(boxed-twice (make-instance 'boxed :count 4))
;=> 8
```

`(describe 'square)` prints the class, its superclasses, its documentation and its slots, and `(describe s)` an instance with
the value of each slot. A class that is defined again gives new instances of the new class; old instances keep the old one.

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
* There is no `tagbody` or `go`, as there are no jumps. Use `while`, `loop` or recursion.
* `defmacro` takes no `&optional` or `&key` parameters.
* `&body` is read as `&` in any parameter list, with or without the module.
* `format` is the language's own, which now also takes `nil` or `t` where Common Lisp puts the destination, and then
  reads Common Lisp's `~` directives as `cl-format` does. Any other destination (a string or stream) is not supported:
  it is read as the control string, as it always was, so `~A` in it is not understood. `(format t ...)` gives `nil`.
* `dotimes` is the module's own, which takes a result form (the counter is `n` there, and the count is evaluated once). Refer it from the module to get it.
* `typep` reads `or`, `and`, `not`, `member` and `(integer lo hi)` (`*` for no bound), and `(satisfies f)` only where the
  type is written out in the call (`typep` is a macro, so a type held in a variable is not read, and it cannot be passed to `map` or `apply`:
  refer `cl-typep`, the function it expands to, for that, which reads `(satisfies f)` only with `f` as a function); other
  compound specifiers raise an error.
* `dolist`, `dotimes` and `loop` catch a `(return)`. `do` does not. `await` works inside the body of `dolist` and
  `dotimes`, but not inside `loop`. Of the extended `loop` clauses it does not read `on`, `into`, `maximize`,
  `minimize`, `thereis`, `always`, `named`, destructuring, or `and` joining clauses.
* A `defstruct` makes a record, which cannot be changed, so there is no `(setf (dog-name d) ...)`, and no `:include`
  or slot options. The accessors are those of the record, `dog-name`, and `dog-p` is `dog?`.
* `cons`, `car` and `cdr` are exported by the module and make a dotted pair (`(cons 'a 'b)`) or a list, as Common Lisp does.
  They shadow the language's own once referred, which `require :refer` allows for a name the language already defines;
  without the module `(cons 'a 'b)` is an error. A pair is not a list: `(cdr (cons 1 2))` is `2`. `cons` is the language's own wherever that accepts the tail, and makes a pair only where it refuses.
  The shadowing is global, not local to the requiring scope: a name is one binding for the whole evaluator, so once `cons`,
  `car` or `cdr` is referred, the language's own library and other modules see the module's version too. That is a
  limitation of how `require :refer` links names, and it is why only these three names are exported over core's.
* `aref` and `elt` on a vector or list walk to the item, which is slow for a long one; an array from `make-array` is read directly. A fill pointer is not kept apart from the length,
  and an array with several dimensions has no `#2A(...)` form: it prints as a .NET object.
* Classes are described under Classes above. Not done: `change-class`, slot `:allocation`, `defgeneric` with options, and `print-object`.
