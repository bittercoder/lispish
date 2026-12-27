# Common Lisp loops and data

The [`lispish.common-lisp` module](common-lisp-module.md) gives loops, structures, tables, arrays and type tests their
Common Lisp shapes. Each example requires the names it uses.

## Loops

`dolist` and `dotimes` take a result form. `(return value)` leaves the nearest loop.

```lisp
(require lispish.common-lisp :refer (dolist dotimes return))

(dolist (x '(1 2 3) 'done) (println x))
;=> done
(dotimes (i 3 :finished) i)
;=> :finished
(dotimes (i 10) (when (> i 3) (return i)))
;=> 4
```

`loop` has clauses that are keywords (`:for`) or bare words (`for`). `(loop form...)` repeats its forms until one
returns.

```lisp
(require lispish.common-lisp :refer (loop return evenp))

(loop for x in '(1 2 3 4) when (evenp x) collect (* x x))
;=> (4 16)
(loop for i from 1 to 5 sum i)
;=> 15
(loop :for x = 1 :then (* x 2) :repeat 5 :collect x)
;=> (1 2 4 8 16)
(loop for x in '(1 2 3) do (when (> x 1) (return x)))
;=> 2
```

A loop returns its `collect`, `append`, `sum` or `count`, or else `nil`. A `return` clause, or a `finally` that
returns, replaces that value.

`return` works by throwing, but it isn't an error: a `catch System.Exception` inside the loop lets it through, and a
`finally` still runs. Lispish's `do` doesn't catch it. `await` works in the body of `dolist` and `dotimes`, but not in
`loop`.

`loop` doesn't read `on`, `into`, `maximize`, `minimize`, `thereis`, `always`, `named`, destructuring, or `and` joining
clauses.

## Structures

`defstruct` makes a [record](records.md), with a keyword constructor and a `-p` test.

```lisp
(require lispish.common-lisp :refer (defstruct defparameter))

(defstruct dog name breed (age 1))
(defparameter *rover* (make-dog :name "rover" :age 5))
(list (dog-name *rover*) (dog-age (make-dog)) (dog-p *rover*) (dog-p 1))
;=> ("rover" 1 true false)
```

A record can't be changed, so there's no `(setf (dog-name d) ...)`. There's also no `:include` and no slot options.

## Tables, vectors and arrays

A hash table is a dictionary. `gethash` returns its default for a missing key.

```lisp
(require lispish.common-lisp :refer (make-hash-table gethash setf defparameter))

(defparameter *m* (make-hash-table))
(setf (gethash 'a *m*) 1)
(list (gethash 'a *m*) (gethash 'd *m* :none))
;=> (1 :none)
```

`make-array` takes a size or a list of sizes, and returns a `System.Array`. Elements are `0` unless you give
`:initial-element` or `:initial-contents`. With `:adjustable` or `:fill-pointer` it returns a `List<object>`, which
`vector-push-extend` can grow.

```lisp
(require lispish.common-lisp :refer (aref elt make-array vector-push-extend setf defparameter concatenate t))

(defparameter grid (make-array '(2 2) :initial-element 0))
(setf (aref grid 1 0) 5)
(list (aref grid 1 0) (aref grid 0 0))
;=> (5 0)
(defparameter items (make-array '(3) :initial-contents '(1 2 3) :adjustable t :fill-pointer t))
(vector-push-extend 4 items)
;=> 3
(list (elt items 3) (elt "Apple" 0) (elt #(7 8 9) 1))
;=> (4 \A 8)
(concatenate 'vector #(1 2 3) '(4 5))
;=> [1 2 3 4 5]
```

`setf` can change an element of an array, but not of a list, string or vector. `aref` and `elt` walk to an item of a
list or vector, which is slow for a long one. An index past the end throws an error. A fill pointer is the length of the list, and an array with several
dimensions prints as a .NET object.

Common Lisp's [numbers](numbers.md), such as `#x1F`, read with or without the module. Its characters and vectors,
such as `#\u03BB` and `#(1 2 3)`, read only in a file that requires it. Elsewhere, write `\u03BB` and `[1 2 3]`. A
`#(...)` vector is immutable and its items are evaluated.

## Values and types

`multiple-value-bind` takes apart what `values` returns. Written directly around a `gethash`, it also gets whether the
key was found.

```lisp
(require lispish.common-lisp :refer (values multiple-value-bind make-hash-table gethash t let))

(multiple-value-bind (value found) (gethash 'd (make-hash-table)) (list value found))
;=> (nil false)
(multiple-value-bind (q r) (values 7 2) (list r q))
;=> (2 7)
```

Anywhere else, the result of `(values a b)` is an ordinary value, not `a`.

```lisp
(require lispish.common-lisp :refer (typecase typep type-of t let))

(list (type-of 1) (typep "a" 'string) (typep 1 'number))
;=> (integer true true)
(typecase 1.5 (string :string) (integer :int) (t :other))
;=> :other
```

`typep` knows the types of numbers, strings, characters, symbols, keywords, lists and `nil`. Any other value has the
name of its record or .NET class. It also reads `or`, `and`, `not`, `member`, `(integer lo hi)` and `(satisfies f)`,
and throws for other compound types. It also throws for a name that no type has, such as `'integr`.

`typep` is a macro, so you can't pass it to `map`. Pass `cl-typep`, the function behind it. `(satisfies f)` with a
function's name works only where the type is written out in the `typep` call.

```lisp
(require lispish.common-lisp :refer (cl-typep))

(map (lambda (x) (cl-typep x 'integer)) '(1 "a" 2))
;=> (true false true)
```

## Dotted pairs

`cons` makes a list where Lispish's own `cons` can, and a dotted pair where it can't. `car` and `cdr` read both.

```lisp
(require lispish.common-lisp :refer (cons car cdr))

(list (car (cons 'a 'b)) (cdr (cons 'a 'b)))
;=> (a b)
(cons 1 '(2 3))
;=> (1 2 3)
(cdr (cons 1 (cons 2 nil)))
;=> (2)
(pair? (cons 1 2))
;=> true
```

Without the module, `(cons 'a 'b)` is an error. A pair isn't a list.

Referred at the top level, these three replace the language's own for the whole program, including other modules and
the language's library. Referred inside a module, they apply to that module only.
