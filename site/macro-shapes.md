# Declaring a macro's shape

A *shape* says how a call of a [macro](macros.md) is written. With one, a mistake in a call is reported as it is for a
built-in form, and the editor knows which parts are names, which are code and where the body starts.

Write the shape in `declare`, first in the macro's body, after the doc string.

```lisp
(defmacro for-range [[name from to] & body]
  "Evaluates the body with the name counting from one number up to another."
  (declare (shape [(:name name) from to] & body
                  (:example (for-range [i 0 3] (println i)))))
  `(dotimes [~name (- ~to ~from)]
     (let [~name (+ ~name ~from)] ~@body)))

(for-range [i 2 4] (println i))
;out> 2
;out> 3
```

A call that doesn't fit is an error before the macro runs. The error underlines the wrong part, and shows the shape and
the example.

```lisp
(defmacro for-range [[name from to] & body]
  (declare (shape [(:name name) from to] & body))
  `(dotimes [~name (- ~to ~from)] ~@body))

(for-range [i 2] (println i))
;error> to is missing from [name from to]
```

A macro without a `declare` works as before. A shape can also say [the types of its parts](typed-macro-shapes.md).

## Writing the parts

A shape lists what comes after the macro's name, in order. A name on its own is an expression.

| Part | What is written in the call |
|---|---|
| `test` | an expression |
| `(:name x)` | a name that the macro binds, seen by the parts after it |
| `(:binding x)` | a name, or a [pattern](destructuring.md) that takes a value apart |
| `(:names params)` | a name, or a vector of names, that the macro binds |
| `(:define x :function)` | a name that the macro defines. The kind can be `:value`, `:function`, `:macro`, `:record` or `:class` |
| `(:outside x)` | an expression that doesn't see the names the call binds |
| `(:data x)` | anything, which isn't read as code |
| `(:type x)` | the name of a type |
| `:in` or `'in` | that keyword or word, written as it is |
| `[a b]` | a vector made of these parts |
| `(a b)` | a list made of these parts, such as a clause, which may also be a vector |
| `(:each name value)` | one list with these parts over and over, such as `(a 1 b 2)` |
| `(:in-turn name value)` | [names bound one after another](#names-bound-in-turn), as in `let` |
| `(:clause else & body)` | a list that starts with `else`, found by that word |

The markers work as they do among parameters. Parts after `&optional` may be left out. The part after `&` may be
written any number of times. A clause follows the same two rules. A part named `body` is indented as a body.
After `&key`, `step` is the option `:step` and the value written after it. The markers go in that order, and `&key`
comes last.

```lisp
(defmacro repeat-by [times & body]
  (declare (shape times & body &key label))
  nil)

(repeat-by 3 :lable "x" 1)
;error> unknown option :lable
```

A shape only checks and describes a call. The macro's parameters still receive the arguments, so take options out of a
`&` parameter yourself. The shape has to take a number of arguments that the parameters accept.

## Names bound in turn

`(:in-turn name value)` is a vector of names and values, such as `[a 1 b (inc a)]`. Each name is seen by the values
after it and by the parts that follow the vector. The editor and `lispish check` assume that an `fn` written as a value can't call its own
name, as in `loop`. A name can be a [pattern](destructuring.md). The two words in the
part, here `name` and `value`, are what signature help and errors call each half.

List `:when`, `:let` or `:while` after the two words to allow them among the names, as `for` and `doseq` do. The shape
only checks them, so the macro has to give them their meaning. This one passes its bindings on to `doseq`.

```lisp
(language :types :loose)   ; strict mode can't follow the names that a macro of your own binds
(defmacro each-of [bindings & body]
  "Evaluates the body for each item, as doseq does, without :while."
  (declare (shape (:in-turn name items :when :let) & body))
  (cons 'doseq (cons bindings body)))

(each-of [x [1 2 3] :when (odd? x) :let [y (* x 10)]]
  (println y))
;out> 10
;out> 30
```

A vector with modifiers needs at least one name and value before the first modifier. A modifier that isn't listed is an
error.

```lisp
(defmacro each-of [bindings & body]
  (declare (shape (:in-turn name items :when :let) & body))
  (cons 'doseq (cons bindings body)))

(each-of [x [1 2 3] :while (< x 2)] (println x))
;error> :while is not a modifier
```

## What uses the shape

- Running the program checks each call when it's expanded, once.
- `lispish check` and the editor check calls without running your program, including calls of macros that you
  `require` with `:as` or `:refer`.
- Completion offers the names that the call binds, and the words of its clauses.
- Signature help and `doc` show the shape.
- The editor's go to definition, references and rename follow the names that the call binds. The outline lists what
  `(:define x)` defines.
- The formatter indents the body.

`when`, `unless`, `while`, `dotimes`, `for`, `doseq`, `doseq-chan`, `loop`, `if-let` and `when-let` declare their
shapes this way.

## Limits

- `lispish fmt` reads only the macros of the file that it formats. The REPL also reads the macros defined earlier in
  the session, and the editor the ones you require.
- A name that `(:define x)` makes in one file isn't listed for a third file that requires it.
- A declaration is read from the code, so a macro that another macro writes has no shape in the editor.
- A name that the macro binds without it being written, such as `it`, is reported as not defined unless the shape
  lists it with [`:introduces`](typed-macro-shapes.md).

A form written in C# describes itself in the same way. See [native forms](native-forms.md).
