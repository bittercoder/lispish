# Generic functions

A generic function picks what to run from the types of all its arguments, where C# picks from the object before the dot. The word "generic" here is unrelated to `List<T>`.

`defgeneric` declares a function and its parameters. Each `defmethod` adds a version of it: write a parameter as
`(name type)` to say which values it is for.

```lisp
(defrecord circle (radius))
(defrecord rect (width height))

(defgeneric area (shape))

(defmethod area ((c circle))
  (* 3 (circle-radius c) (circle-radius c)))

(defmethod area ((r rect))
  (* (rect-width r) (rect-height r)))

(map area (list (circle 2) (rect 2 5)))
;=> (12 10)

(area "square")
;error> area: no method for argument types (string)
```

A type is a record, or one of the built-in names: `byte`, `int`, `bigint`, `decimal`, `ratio`, `float`, `double`,
`string`, `char`, `symbol`, `keyword`, `boolean`, `nil`, `list`, `lazy-seq` and `function`. A parameter with no type
accepts anything, so it can serve as the fallback.

```lisp
(defgeneric describe (x))
(defmethod describe (x) "something")
(defmethod describe ((x int)) "a whole number")
(defmethod describe ((x nil)) "nothing")

(map describe (list 1 nil "a"))
;=> ("a whole number" "nothing" "something")
```

All the arguments count. When more than one method fits, one with a type beats one without, comparing parameters
from the left.

```lisp
(defrecord rock ())
(defrecord paper ())

(defgeneric beats (a b))
(defmethod beats (a b) false)
(defmethod beats ((a paper) (b rock)) true)

(beats (paper) (rock))
;=> true
(beats (rock) (paper))
;=> false
```

A method can be added at any time after the `defgeneric`, so new types can join without changing old code. Defining
a method again for the same types replaces it. Every method takes the same number of parameters as the generic
function; `&` is not allowed.
