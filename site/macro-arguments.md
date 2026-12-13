# Taking arguments apart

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
