# Interfaces and reify

`definterface` makes a .NET interface. A class has to implement the members that have no body. A member with a body
is a default that the class gets.

```lisp
(definterface IShape
  (Area [this] double)
  (property Name string get)
  (Describe [this] string
    (System.String:Concat (.Name this) " of area " (.ToString (.Area this)))))

(defclass Square
  (:implements IShape
    (Area [this] (* (.Side this) (.Side this))))
  (property Side double)
  (property Name string (get [this] "square")))

(.Describe (new Square 3))
;=> "square of area 9"
```

A `property` or `event` written outside the clause, such as `Name` here, satisfies an interface or abstract member
of the same name.

## Other members

An interface can also extend other interfaces, be generic, and have generic methods, static methods and events.

```lisp no-run
(definterface IShape<T>
  (:extends System.IDisposable)
  (Area [this] double)
  (Scale<U> [this (by U)] T)                        ; generic method
  (property Name string get set)                    ; get, set and init; get set if none
  (property Kind string (get [this] "shape"))       ; default property
  (event Changed System.EventHandler)
  (static Origin [] int 0))
```

An interface can't have [fields](classes.md#properties-and-fields).

## reify

`reify` makes one object of an unnamed class. It takes the `:extends`, `:implements`, property, event and method
clauses of [`defclass`](classes.md), but no constructors, fields or static methods. Its methods can use the
variables around it.

```lisp
(defn by-distance-from [(target :type Integer)] :returns System.Collections.Generic.IComparer<int>
  (reify
    (:implements System.Collections.Generic.IComparer<int>
      (Compare [this (a int) (b int)]
        (- (abs (- a target)) (abs (- b target)))))))

(def numbers (new System.Collections.Generic.List<int> (list 1 9 4 6)))
(.Sort numbers (by-distance-from 5))
(System.String:Join " " numbers)
;=> "4 6 1 9"
```

If the base class's constructor takes arguments, pass them as `(:args ...)` in the `:extends` clause.

```lisp
(def e (reify (:extends System.Exception (:args "boom"))))
(.Message e)
;=> "boom"
```
