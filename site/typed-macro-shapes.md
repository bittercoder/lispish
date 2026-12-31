# Types in a macro's shape

A [macro's shape](macro-shapes.md) can say the types of its parts. `lispish check` and the editor then check a call as
you wrote it, and complete inside it, without expanding the macro.

```lisp
(defmacro shout [word]
  (declare (shape (:expr word String)
                  (:example (shout "hi"))))
  `(str ~word "!"))

(println (shout "hi"))
;out> hi!
```

Writing `(shout 5)` is reported on the `5` by `lispish check` and the editor. Running the program ignores these types.

## The typed parts

| Part | What it says |
|---|---|
| `(:expr x T)` | an expression that gives a `T` |
| `(:name x T)`, `(:binding x T)` | a bound name, or pattern, that holds a `T` |
| `(:body x R)` | the body, whose last form gives an `R` |
| `(:body x R :when test)` | the body runs only where the part named `test` passed |
| `(:outside x T)` | an expression that doesn't see the names the call binds |
| `(:type x)` | a type name, which fills `x` when `x` is a type variable |
| `(:define name :function (fn [T] R))` | the function that the call defines |

Three entries describe the whole call. `(:forall [T R])` names the type variables. `(:returns T)` is what the call
gives. `(:introduces it T)` is a name that the macro binds, though the call doesn't write it.

```lisp
(defmacro if-some [[name value] & body]
  (declare (shape [(:binding name T) (:expr value (or T nil))] & (:body body R)
                  (:forall [T R])
                  (:returns (or R nil))))
  `(when-let [~name ~value] ~@body))

(println (if-some [n 1] (inc n)))
;out> 2
```

In `if-some`, `T` comes from `value` with `nil` taken off. So `name` is known not to be `nil` in the body. A value
written after a bound name in a vector doesn't see that name.

`(:in-turn (:binding x T) (:expr items (Seq T)))` types each pair on its own, so a later pair can use an earlier name.
This is how `for` and `doseq` are declared.

## Macros that define functions

With `:define`, calls of the new function are checked too.

```lisp
(defmacro defhandler [name [arg type] & body]
  (declare (shape (:define name :function (fn [T] R))
                  [(:binding arg T) (:type T)]
                  & (:body body R)
                  (:forall [T R])))
  `(defn ~name [~arg] ~@body))

(defhandler double-it [n Integer] (* n 2))
(println (double-it 4))
;out> 8
```

## Keeping a shape honest

`lispish check` and the editor test the shape against the macro that declares it:

- The `:example` has to fit the types.
- A macro whose body is one template is checked with the declared types in place of its parameters. A shape that the
  template contradicts is a warning on the macro.

A macro with no typed shape and one template is checked by expanding it. Only findings inside what you wrote are
reported.

The `->`, `->>` and `match` forms are typed by the checker itself. A shape can't describe `cond->`.
