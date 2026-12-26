# Taking arguments apart

A [macro](macros.md) parameter can be a vector of names. It matches a vector or a list in the call and binds each name to a
part of it. `dotimes`, `doseq` and `if-let` get their shape this way.

```lisp
(defmacro for-each [[name coll] & body]
  `(map (fn [~name] ~@body) ~coll))

(for-each [n (list 1 2 3)]
  (* n n))
;=> (1 4 9)
```

Here `[name coll]` matches `[n (list 1 2 3)]`. The [template](templates.md) puts both parts into a call to `map`.

A call of the wrong shape is an error. A [declared shape](macro-shapes.md) makes the error say which part is wrong.

```lisp
(defmacro for-each [[name coll] & body]
  `(map (fn [~name] ~@body) ~coll))

(for-each 5 nil)
;error> expects [name coll] here
```

```lisp
(defmacro for-each [[name coll] & body]
  `(map (fn [~name] ~@body) ~coll))

(for-each [n] n)
;error> takes 2 argument(s) for [name coll] but was given 1
```

A vector parameter can use `&` too, and can hold another vector. Here `result` collects whatever follows `n`.

```lisp
(defmacro parts [[i n & result]]
  `(list '~i ~n '~result))

(parts [x 5])
;=> (x 5 ())
(parts [x 5 done])
;=> (x 5 (done))
```

A macro has no `&optional` or `&key` parameters. Use `&` and take the arguments apart yourself.
