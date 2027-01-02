# Functions

`(defn name [parameter...] body...)` defines a function. Its parameters go in a vector. It returns the value of the last
expression in its body.
There's no `return`.
`(width :type Number)` declares that `width` is a number.

```lisp
(defn area [(width :type Number) (height :type Number)]
  (* width height))

(area 3 4)
;=> 12
(area 3)
;error> takes 2 argument(s) but was given 1
```

To make a function without a name, see [Functions as values](lambdas.md).

## Parameters

A parameter can [declare its type](typed-parameters.md), as in `(width :type Integer)`. It can also be a [pattern](destructuring.md) that takes its argument apart, as in `(defn area [[width height]] ...)`.

### Any number of arguments

A parameter after `&` collects the remaining arguments into a list.

```lisp
(defn report [title & items]
  (list title items))

(report "Fruit" "apple" "pear")
;=> ("Fruit" ("apple" "pear"))
(report "Nothing")
;=> ("Nothing" ())
```

### Optional parameters

Parameters after `&optional` may be left out. A missing one is `nil`, unless you write it as `(name default)`. The
default is evaluated at each call that needs it, and it can use the parameters before it.

```lisp
(defn greet [name &optional (greeting "Hello") punctuation]
  (list greeting name punctuation))

(greet "Ada")
;=> ("Hello" "Ada" nil)
(greet "Ada" "Hi" "!")
;=> ("Hi" "Ada" "!")

(defn span [from &optional (to (+ from 10))]
  (list from to))

(span 1)
;=> (1 11)
```

### Named parameters

Parameters after `&key` are passed as `:name value` pairs, in any order. They can have defaults too.

```lisp
(defn connect [host &key (port 80) secure]
  (list host port secure))

(connect "example.org")
;=> ("example.org" 80 nil)
(connect "example.org" :secure true :port 443)
;=> ("example.org" 443 true)
(connect "example.org" :prot 1)
;error> connect: unknown keyword :prot; it takes :port, :secure
```

A string after the default describes the parameter. Editors and `(doc name)` show it with the function's
documentation.

```lisp
(defn connect
  "Connects to a host."
  [host &key (port 80 "the port to use") (secure nil "whether to use TLS")]
  (list host port secure))

(connect "example.org" :secure true)
;=> ("example.org" 80 true)
```

A keyword given twice, or one without a value, is an error. `&key` can follow `&optional`. A word starting with `&` that
isn't one of these three is an error.

`&` can come before `&key`, as in Common Lisp. The `&` parameter then holds the pairs as they were written, which is
useful for passing them on.

```lisp
(defn chart [data & options &key title (width 600)]
  (list title width options))

(chart "sales" :title "Sales")
;=> ("Sales" 600 (:title "Sales"))
```

## Docstrings

A string before the parameters is the function's **docstring**. A string at the start of the body is one too, when more
body follows it. `fn` and `defmacro` take theirs after the parameters. A lone string, as in `(defn name [] "Ann")`, is
the return value.

```lisp
(defn area-of-circle
  "The area of a circle of radius r.\nIt uses pi from System.Math."
  [(r :type Number)]
  (* System.Math:PI r r))

(doc area-of-circle)
;out> (area-of-circle (r :type Number))
;out> Returns Number.
;out> Effect: pure.
;out> The area of a circle of radius r.
;out> It uses pi from System.Math.
(doc-string 'inc)
;=> "(inc x)\nTypes: x Number. Returns Number.\nx plus 1."
```

`(doc name)` prints how a function or form is written, then its docstring. For your own function it also prints its
[effect](effects.md), its metadata and, when it was read from a file, where it is. It works on built-in names too.
`doc-string` returns the same text as a string, for a quoted name.

`(signature name)` gives how a name is called as data, for a program to read. It returns a list with a map for each way
of calling the name, and each map lists the `:parameters`.

```lisp
(language :types :loose)   ; signature shows what is declared, and greet declares nothing
(defn greet [name &key (greeting "Hi")]
  (str greeting " " name))

(def greet-signature (first (signature greet)))
(map :name (:parameters greet-signature))
;=> ("name" "greeting")
(map :kind (:parameters greet-signature))
;=> (:positional :key)
(:knowledge greet-signature)
;=> :unknown
```

A map also has `:name`, `:doc`, `:result`, `:effect`, `:knowledge` and `:reason`, and each parameter has `:type`,
`:default` and `:doc`. `greet` [declares no types](types.md), so `:type` and `:result` are `nil` and `:knowledge` is `:unknown`.

The REPL and the editors in the browser show the signature and the first line of the docstring beside each name they
offer to complete.

## Ignoring the arguments

`(constantly value)` makes a function that returns `value` whatever it's called with. Use it where a function is wanted
but the answer is always the same.

```lisp
(def answer (constantly 42))

(answer "any" "arguments")
;=> 42
(map (constantly 0) (list 1 2 3))
;=> (0 0 0)
```

## Scope

A function sees the names around the place where it was written, and keeps them after that code has finished.

```lisp
(defn make-adder [(n :type Integer)] :returns Function
  (fn [(x :type Integer)] (+ x n)))

(def add-three (make-adder 3))
(add-three 4)
;=> 7
```

A `def` inside a function makes a local name.

A name is looked up when the code runs. A function can use a name that's defined after it, and it sees a global that
has since been redefined.

```lisp
(defn greet [] :returns String greeting)
(def greeting "Hello")
(greet)
;=> "Hello"
(def greeting "Hi")
(greet)
;=> "Hi"
```

To bind names for a few lines, or to change a variable, see [Defining names](names.md).
