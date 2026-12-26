# Pipelines

Nested calls read from the inside out. A pipeline lets you write the steps in the order they happen, much like a chain
of LINQ methods.

`->` passes a value through a series of calls as the first argument of each. `->>` passes it as the last.

```lisp
(-> 10 (- 1) (/ 3))
;=> 3
(->> (list 1 2 3 4)
     (filter (fn [x] (> x 1)))
     (map (fn [x] (* x x))))
;=> (4 9 16)
```

A step that is a name on its own is called with the value. A lambda needs a second pair of parentheses, because the
value is added inside the step.

```lisp
(-> 5 inc ((fn [x] (* x x))))
;=> 36
```

`doto` runs each step on the same value and returns that value. Use it to set up a .NET object.

```lisp
(def names
  (doto (new System.Collections.Generic.List<System.String>)
    (.Add "Ada")
    (.Add "Alan")))

(.Count names)
;=> 2
```
