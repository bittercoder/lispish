# Interfaces and reify

`definterface` declares members without a body, which a class has to implement, and members with a body, which it
gets as defaults.

```lisp
(definterface IShape
  (Area (this) double)
  (property Name string get)
  (Describe (this) string
    (System.String:Concat (.Name this) " of area " (.ToString (.Area this)))))

(defclass Square
  (:implements IShape
    (Area (this) (* (.Side this) (.Side this))))
  (property Side double)
  (property Name string (get (this) "square")))

(.Describe (new Square 3))
;=> "square of area 9"
```

A top-level `property` or `event`, such as `Name` here, satisfies an interface or abstract member of the same name.

An interface can also extend other interfaces, be generic, and have generic methods, static methods and events. This
shows the forms:

```lisp no-run
(definterface IShape<T>
  (:extends System.IDisposable)
  (Area (this) double)
  (Scale<U> (this (by U)) T)                        ; generic method
  (property Name string get set)                    ; get, set and init; get set if none
  (property Kind string (get (this) "shape"))       ; default property
  (event Changed System.EventHandler)
  (static Origin () int 0))
```

## reify

`reify` makes one object of an unnamed class. It takes the same clauses as `defclass`, and its methods can see the
variables around it.

```lisp
(define (by-distance-from target)
  (reify
    (:implements System.Collections.Generic.IComparer<int>
      (Compare (this a b)
        (- (System.Math:Abs (- a target)) (System.Math:Abs (- b target)))))))

(define numbers (new System.Collections.Generic.List<System.Int32> (list 1 9 4 6)))
(.Sort numbers (by-distance-from 5))
(System.String:Join " " numbers)
;=> "4 6 1 9"
```

For a base class with a constructor that takes arguments, give them as `(:args ...)` in the `:extends` clause:

```lisp
(define e (reify (:extends System.Exception (:args "boom"))))
(.Message e)
;=> "boom"
```
