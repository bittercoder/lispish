# Generic functions

A generic function chooses what to run from the types of all its arguments. C# chooses from the object before the dot.
The word "generic" here is unrelated to `List<T>`.

`defgeneric` declares a function and its parameters. Each `defmethod` adds a version of it. Write a parameter as
`(name type)` to say which values it's for.

```lisp
(defrecord circle [(radius :type Integer)])
(defrecord rect [(width :type Integer) (height :type Integer)])

(defgeneric area [shape])

(defmethod area [(c circle)]
  (* 3 (:radius c) (:radius c)))

(defmethod area [(r rect)]
  (* (:width r) (:height r)))

(map area (list (circle 2) (rect 2 5)))
;=> (12 10)

(area "square")
;error> area: no method for argument types (string)
```

## Types

A type is a [record](records.md) or one of these built-in names:

- Numbers: `byte`, `int`, `bigint`, `decimal`, `ratio`, `float`, `double`
- Text and names: `string`, `char`, `symbol`, `keyword`
- Collections: `list`, `lazy-seq`, `vector`, `hash-map`, `set`, `enumerable` (other .NET collections)
- The rest: `boolean`, `nil`, `function`, `atom`, `tref`, `pid`, `ref`

A [union](unions.md) name or a .NET type isn't allowed. Specialize on each case record instead. `int` is a 64-bit
integer and doesn't accept a `bigint`.

A parameter with no type accepts anything, so you can use it as the fallback.

```lisp
(defgeneric describe [x])
(defmethod describe [x] "something")
(defmethod describe [(x int)] "a whole number")
(defmethod describe [(x nil)] "nothing")

(map describe (list 1 nil "a"))
;=> ("a whole number" "nothing" "something")
```

## Choosing a method

All the arguments count. When more than one method fits, the types are compared from the left, and the first method
with a type where the other has none wins.

```lisp
(defrecord rock [])
(defrecord paper [])

(defgeneric beats [a b])
(defmethod beats [a b] false)
(defmethod beats [(a paper) (b rock)] true)

(beats (paper) (rock))
;=> true
(beats (rock) (paper))
;=> false
```

## Adding and replacing methods

You can add a method at any time after the `defgeneric`, so a new type can join without changing old code. Defining a
method again for the same types replaces it. Running `defgeneric` again makes a new function with no methods.

Every method takes the same number of parameters as the generic function. `&` isn't allowed.
