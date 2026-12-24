# Common Lisp classes and methods

The [`lispish.common-lisp` module](common-lisp-module.md) has `defclass`, `make-instance` and `defmethod`. A class made
this way is a .NET class, with an `object` property for each slot.

## Classes

```lisp
(require lispish.common-lisp :refer (defclass make-instance setf defparameter))

(defclass shape () ((name :accessor shape-name :initarg :name :initform "shape")))
;=> shape
(defclass square (shape) ((side :accessor side :initarg :side :initform 1)))
;=> square
(defparameter s (make-instance 'square :side 3))
(list (shape-name s) (side s))
;=> ("shape" 3)
(setf (side s) 4)
;=> 4
```

A slot is a name, or a name with `:accessor`, `:reader`, `:writer`, `:initarg`, `:initform` and `:documentation`. A
subclass has the slots of its superclass. The .NET name is in PascalCase: `human-powered-conveyance` is
`HumanPoweredConveyance`.

`(slot-value o 'name)` reads a slot by name, and `setf` of it sets the slot. A missing slot is an error.
`:default-initargs` supplies keywords that `make-instance` wasn't given.

`make-instance` throws for a keyword that no slot takes. It passes every keyword on when you've defined an
`initialize-instance` method.

```lisp
(require lispish.common-lisp :refer (defclass make-instance setf slot-value defparameter))

(defclass square () ((side :initarg :side)) (:default-initargs :side 5))
;=> square
(defparameter sq (make-instance 'square))
(slot-value sq 'side)
;=> 5
(setf (slot-value sq 'side) 6)
;=> 6
```

`(describe 'square)` prints a class, its superclass, documentation and slots. `(describe s)` prints an instance with
the value of each slot. If you define a class again, new instances use the new class and old ones keep the old one.

## Methods

`defmethod` defines a method, and makes its generic function if there is none. The method is chosen by the classes of
all the required arguments, and the most specific one runs.

```lisp
(require lispish.common-lisp :refer (defclass make-instance defmethod))

(defclass shape () ())
;=> shape
(defmethod describe-it (x) "something")
(defmethod describe-it ((x integer)) "an integer")
(defmethod describe-it ((x shape)) "a shape")
(list (describe-it 1) (describe-it "a") (describe-it (make-instance 'shape)))
;=> ("an integer" "something" "a shape")
```

A specializer is a class from `defclass` (which includes its subclasses), a type name such as `integer` or `string`,
or `t` or nothing for any value. Parameters after `&rest` aren't specialized.

Methods you define on `initialize-instance` run when `make-instance` has set the slots. They're given the object and
the keyword arguments.

## Method combination

`:before` methods run first, most specific first. `:after` methods run last, least specific first. An `:around` method
wraps all of them.

```lisp
(require lispish.common-lisp :refer (defclass make-instance defmethod))

(defclass shape () ())
;=> shape
(defclass square (shape) ())
;=> square
(defmethod size ((s shape)) 10)
;=> size
(defmethod size ((s square)) (+ 1 (call-next-method)))
;=> size
(defmethod size :around ((s shape)) (* 2 (call-next-method)))
;=> size
(size (make-instance 'square))
;=> 22
```

`(call-next-method)` runs the next method, with the same arguments if you give none. `(next-method-p)` returns `true`
if there is one.

## Extending core functions

A `defmethod` on a generic function that the language already has, such as `empty?`, adds a method to it. The
language's own methods keep working.

```lisp
(require lispish.common-lisp :refer (defmethod))

(defmethod empty? ((x integer)) (= x 0))
;=> empty?
(list (empty? 0) (empty? 5) (empty? '()))
;=> (true false true)
```

The specializers are then [core types](generics.md) or record types, where `integer`, `character` and `null` mean
`int`, `char` and `nil`. `&rest`, qualifiers such as `:before`, and classes from `defclass` are errors.

## What's missing

There's no `change-class`, no `print-object` and no `defgeneric` with options. Every slot belongs to its instance, so
`:allocation :class` is an error, as is a slot option that isn't listed above. A slot's `:type` is accepted but not
checked.
